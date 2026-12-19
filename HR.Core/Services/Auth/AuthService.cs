using System.Data;
using HR.Data;
using HR.Data.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HR.Services.Auth
{
    public sealed class AuthService : IDisposable
    {
        public const int MinimumPasswordLength = 8;
        public const string LastActiveAdminDemotionMessage = "آخرین مدیر فعال را نمی‌توان از نقش مدیر خارج کرد.";
        public const string LastActiveAdminDeactivationMessage = "آخرین مدیر فعال را نمی‌توان غیرفعال کرد.";
        public const string LastActiveAdminDeletionMessage = "آخرین مدیر فعال را نمی‌توان حذف کرد.";
        public const string LastActiveAdminLockFailedMessage = "قفل تغییر مدیران سامانه گرفته نشد. دوباره تلاش کنید.";
        public const string AdminMutationSqlFailedMessage = "تغییر مدیران سامانه انجام نشد. دوباره تلاش کنید.";
        internal const int SqlServerAdminMutationLockErrorNumber = 50001;

        /// <summary>
        /// Serializes admin-reducing mutations inside this process. SQL Server also takes a
        /// transaction-owned application lock so a second process cannot race the same invariant.
        /// </summary>
        private static readonly SemaphoreSlim AdminMutationGate = new(1, 1);

        private readonly PersonnelDbContext? _db;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;

        public AuthService(PersonnelDbContext? db = null)
        {
            if (db == null)
            {
                _db = new PersonnelDbContext();
                _ownsContext = true;
            }
            else
            {
                _db = db;
            }
        }

        public AuthService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task<bool> HasUsersAsync() => RunAsync(db => db.AppUsers.AnyAsync());

        public Task EnsureRolesAsync()
            => RunAsync(db => ExecuteBorrowedContextWriteAsync(db, () => EnsureRolesCoreAsync(db)));

        public Task<CurrentUser> CreateInitialAdminAsync(string username, string password, string? displayName)
            => RunAsync(db => ExecuteBorrowedContextWriteAsync(db, async () =>
            {
                if (await db.AppUsers.AnyAsync())
                    throw new InvalidOperationException("کاربری از قبل وجود دارد. مدیر اولیه فقط وقتی ساخته می‌شود که جدول کاربران خالی باشد.");

                var user = await CreateUserCoreAsync(db, username, password, displayName, new[] { AppRoles.Admin }, employeeId: null);
                return ToCurrent(user);
            }));

        public Task<AppUser> CreateUserAsync(string username, string password, string? displayName, IEnumerable<string> roles, Guid? employeeId)
        {
            AccessGuard.RequireAdmin();
            return RunAsync(db => ExecuteBorrowedContextWriteAsync(
                db,
                () => CreateUserCoreAsync(db, username, password, displayName, roles, employeeId)));
        }

        public Task ResetPasswordAsync(Guid userId, string password)
        {
            AccessGuard.RequireAdmin();
            return RunAsync(db => ExecuteBorrowedContextWriteAsync(db, async () =>
            {
                ValidatePassword(password);
                var user = await RequireUserAsync(db, userId);
                ApplyPassword(user, password);
                user.FailedAttemptCount = 0;
                user.LockoutEndUtc = null;
                await db.SaveChangesAsync();
            }));
        }

        public Task SetActiveAsync(Guid userId, bool isActive)
        {
            AccessGuard.RequireAdmin();
            return RunAsync(async db =>
            {
                if (AuthSession.Current?.UserId == userId && !isActive)
                    throw new InvalidOperationException("نمی‌توانید حساب خود را غیرفعال کنید.");

                if (isActive)
                {
                    await ExecuteBorrowedContextWriteAsync(db, async () =>
                    {
                        var activated = await RequireUserAsync(db, userId);
                        activated.IsActive = true;
                        await db.SaveChangesAsync();
                    });
                    return;
                }

                await ExecuteAdminSensitiveMutationAsync(db, async () =>
                {
                    var user = await RequireUserWithRolesAsync(db, userId);
                    if (user.IsActive && IsAdmin(user) && await CountOtherActiveAdminsAsync(db, userId) == 0)
                        throw new InvalidOperationException(LastActiveAdminDeactivationMessage);

                    user.IsActive = false;
                    await db.SaveChangesAsync();
                });
            });
        }

        public Task UpdateDisplayNameAsync(Guid userId, string? displayName)
        {
            AccessGuard.RequireAdmin();
            return RunAsync(db => ExecuteBorrowedContextWriteAsync(db, async () =>
            {
                var user = await RequireUserAsync(db, userId);
                ApplyDisplayName(user, displayName);
                await db.SaveChangesAsync();
            }));
        }

        /// <summary>
        /// Saves the role assignment and display name as one unit on a single context and transaction.
        /// A failure in either write leaves both persisted values unchanged.
        /// </summary>
        public Task UpdateRolesAndDisplayNameAsync(Guid userId, IEnumerable<string> roles, string? displayName)
        {
            AccessGuard.RequireAdmin();
            return RunAsync(async db =>
            {
                await ExecuteAdminSensitiveMutationAsync(db, async () =>
                {
                    var user = await RequireUserWithRolesAsync(db, userId);
                    await ApplyRoleAssignmentAsync(db, user, roles);
                    ApplyDisplayName(user, displayName);
                    await db.SaveChangesAsync();
                });
            });
        }

        public Task DeleteUserAsync(Guid userId)
        {
            AccessGuard.RequireAdmin();
            return RunAsync(async db =>
            {
                if (AuthSession.Current?.UserId == userId)
                    throw new InvalidOperationException("نمی‌توانید حساب خود را حذف کنید.");

                await ExecuteAdminSensitiveMutationAsync(db, async () =>
                {
                    var user = await RequireUserWithRolesAsync(db, userId);
                    if (IsAdmin(user) && user.IsActive && await CountOtherActiveAdminsAsync(db, userId) == 0)
                        throw new InvalidOperationException(LastActiveAdminDeletionMessage);

                    db.UserRoles.RemoveRange(user.Roles);
                    db.AppUsers.Remove(user);
                    await db.SaveChangesAsync();
                });
            });
        }

        public Task AssignRolesAsync(Guid userId, IEnumerable<string> roles)
        {
            AccessGuard.RequireAdmin();
            return RunAsync(async db =>
            {
                await ExecuteAdminSensitiveMutationAsync(db, async () =>
                {
                    var user = await RequireUserWithRolesAsync(db, userId);
                    await ApplyRoleAssignmentAsync(db, user, roles);
                    await db.SaveChangesAsync();
                });
            });
        }

        public Task<IReadOnlyList<AppUser>> ListUsersAsync()
        {
            AccessGuard.RequireAdmin();
            return RunAsync(async db => (IReadOnlyList<AppUser>)await db.AppUsers
                .Include(user => user.Roles).ThenInclude(link => link.Role)
                .Include(user => user.Employee)
                .OrderBy(user => user.Username)
                .ToListAsync());
        }

        public Task<(LoginOutcome Outcome, CurrentUser? User, string Message)> LoginAsync(string username, string password)
            => RunAsync(db => ExecuteBorrowedContextWriteAsync(db, async () =>
            {
                await EnsureRolesCoreAsync(db);
                var name = (username ?? string.Empty).Trim();
                var user = await db.AppUsers
                    .Include(item => item.Roles).ThenInclude(link => link.Role)
                    .FirstOrDefaultAsync(item => item.Username == name);

                var matches = user != null && PasswordHasher.Verify(password, user.PasswordHash, user.PasswordSalt, user.Iterations);
                var decision = LoginPolicy.Evaluate(
                    user != null,
                    user?.IsActive ?? false,
                    user?.FailedAttemptCount ?? 0,
                    user?.LockoutEndUtc,
                    matches,
                    DateTime.UtcNow);

                if (user != null && decision.Outcome != LoginOutcome.Locked)
                {
                    user.FailedAttemptCount = decision.FailedAttemptCount;
                    user.LockoutEndUtc = decision.LockoutEndUtc;
                    if (decision.Outcome == LoginOutcome.Success)
                        user.LastLoginAt = DateTime.UtcNow;
                    await db.SaveChangesAsync();
                }
                else if (user != null && decision.LockoutEndUtc != user.LockoutEndUtc)
                {
                    user.FailedAttemptCount = decision.FailedAttemptCount;
                    user.LockoutEndUtc = decision.LockoutEndUtc;
                    await db.SaveChangesAsync();
                }

                var message = decision.Outcome switch
                {
                    LoginOutcome.Success => "ورود انجام شد.",
                    LoginOutcome.Inactive => "این حساب غیرفعال است.",
                    LoginOutcome.Locked => "به‌خاطر تلاش‌های ناموفق، ورود تا مدتی قفل شد.",
                    _ => "نام کاربری یا رمز عبور نادرست است."
                };

                return (decision.Outcome, decision.Outcome == LoginOutcome.Success ? ToCurrent(user!) : null, message);
            }));

        private async Task EnsureRolesCoreAsync(PersonnelDbContext db)
        {
            var existing = await db.Roles.Select(role => role.Name).ToListAsync();
            var nextId = (byte)((await db.Roles.Select(role => (int?)role.RoleId).MaxAsync() ?? 0) + 1);
            foreach (var name in AppRoles.All)
            {
                if (existing.Contains(name)) continue;
                db.Roles.Add(new Role { RoleId = nextId++, Name = name });
            }

            if (db.ChangeTracker.HasChanges())
                await db.SaveChangesAsync();
        }

        private async Task<AppUser> CreateUserCoreAsync(PersonnelDbContext db, string username, string password, string? displayName, IEnumerable<string> roles, Guid? employeeId)
        {
            await EnsureRolesCoreAsync(db);
            var name = (username ?? string.Empty).Trim();
            if (name.Length < 3)
                throw new InvalidOperationException("نام کاربری باید حداقل ۳ نویسه باشد.");
            ValidatePassword(password);

            if (await db.AppUsers.AnyAsync(user => user.Username == name))
                throw new InvalidOperationException("این نام کاربری قبلاً ثبت شده است.");

            if (employeeId.HasValue && !await db.Employees.AnyAsync(employee => employee.EmployeeId == employeeId))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            var resolved = await ResolveRolesAsync(db, roles);
            var user = new AppUser
            {
                AppUserId = Guid.NewGuid(),
                Username = name,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? name : displayName.Trim(),
                EmployeeId = employeeId,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            ApplyPassword(user, password);
            db.AppUsers.Add(user);
            foreach (var role in resolved)
                db.UserRoles.Add(new UserRole { AppUserId = user.AppUserId, RoleId = role.RoleId });

            await db.SaveChangesAsync();
            user.Roles = resolved.Select(role => new UserRole { AppUserId = user.AppUserId, RoleId = role.RoleId, Role = role }).ToList();
            return user;
        }

        private static void ApplyDisplayName(AppUser user, string? displayName)
        {
            var name = displayName?.Trim();
            user.DisplayName = string.IsNullOrEmpty(name) ? null : name;
        }

        private static async Task ApplyRoleAssignmentAsync(PersonnelDbContext db, AppUser user, IEnumerable<string> roles)
        {
            var wanted = await ResolveRolesAsync(db, roles);
            var remainsAdmin = wanted.Any(role => role.Name == AppRoles.Admin);
            if (user.IsActive && IsAdmin(user) && !remainsAdmin &&
                await CountOtherActiveAdminsAsync(db, user.AppUserId) == 0)
            {
                throw new InvalidOperationException(LastActiveAdminDemotionMessage);
            }

            db.UserRoles.RemoveRange(user.Roles);
            foreach (var role in wanted)
                db.UserRoles.Add(new UserRole { AppUserId = user.AppUserId, RoleId = role.RoleId });
        }

        private static async Task<List<Role>> ResolveRolesAsync(PersonnelDbContext db, IEnumerable<string> roles)
        {
            var names = roles.Where(role => !string.IsNullOrWhiteSpace(role)).Distinct(StringComparer.Ordinal).ToList();
            if (names.Count == 0)
                throw new InvalidOperationException("حداقل یک نقش لازم است.");

            var found = await db.Roles.Where(role => names.Contains(role.Name)).ToListAsync();
            if (found.Count != names.Count)
                throw new InvalidOperationException("نقش ناشناخته است. نقش‌های مجاز: مدیر، منابع انسانی، بیننده.");

            return found;
        }

        private async Task<AppUser> RequireUserAsync(PersonnelDbContext db, Guid userId)
            => await db.AppUsers.FirstOrDefaultAsync(user => user.AppUserId == userId)
               ?? throw new InvalidOperationException("کاربر یافت نشد.");

        private static async Task<AppUser> RequireUserWithRolesAsync(PersonnelDbContext db, Guid userId)
            => await db.AppUsers.Include(item => item.Roles).ThenInclude(link => link.Role)
                   .FirstOrDefaultAsync(item => item.AppUserId == userId)
               ?? throw new InvalidOperationException("کاربر یافت نشد.");

        private static bool IsAdmin(AppUser user)
            => user.Roles.Any(link => link.Role?.Name == AppRoles.Admin);

        private static Task<int> CountOtherActiveAdminsAsync(PersonnelDbContext db, Guid userId)
            => db.AppUsers.CountAsync(item =>
                item.AppUserId != userId && item.IsActive &&
                item.Roles.Any(link => link.Role.Name == AppRoles.Admin));

        /// <summary>
        /// Holds the process gate, opens a serializable transaction, and on SQL Server also
        /// takes a transaction-owned exclusive application lock before the last-admin recount.
        /// </summary>
        private static async Task ExecuteAdminSensitiveMutationAsync(PersonnelDbContext db, Func<Task> action)
        {
            await AdminMutationGate.WaitAsync();
            db.ChangeTracker.DetectChanges();
            var trackerSnapshot = ChangeTrackerSnapshot.Capture(db);
            var parked = CallerPendingChanges.Park(db);
            try
            {
                try
                {
                    var ownsTransaction = db.Database.CurrentTransaction == null;
                    await using var transaction = ownsTransaction
                        ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
                        : null;
                    await AcquireSqlServerAdminMutationLockAsync(db);
                    await action();
                    if (transaction != null)
                        await transaction.CommitAsync();
                    parked.Restore(db);
                }
                catch
                {
                    trackerSnapshot.Restore(db);
                    throw;
                }
            }
            finally
            {
                AdminMutationGate.Release();
            }
        }

        /// <summary>
        /// Runs a borrowed-context write without flushing caller-owned pending Added,
        /// Modified, or Deleted entities. Failed writes restore the pre-call tracker.
        /// </summary>
        private static Task ExecuteBorrowedContextWriteAsync(PersonnelDbContext db, Func<Task> action)
            => ExecuteBorrowedContextWriteAsync(db, async () =>
            {
                await action();
                return true;
            });

        private static async Task<T> ExecuteBorrowedContextWriteAsync<T>(PersonnelDbContext db, Func<Task<T>> action)
        {
            db.ChangeTracker.DetectChanges();
            var trackerSnapshot = ChangeTrackerSnapshot.Capture(db);
            var parked = CallerPendingChanges.Park(db);
            try
            {
                var result = await action();
                parked.Restore(db);
                return result;
            }
            catch
            {
                trackerSnapshot.Restore(db);
                throw;
            }
        }

        private static async Task AcquireSqlServerAdminMutationLockAsync(PersonnelDbContext db)
        {
            if (!db.Database.IsSqlServer())
                return;

            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    """
                    DECLARE @lockResult int;
                    EXEC @lockResult = sp_getapplock
                        @Resource = N'HR.Auth.LastActiveAdmin',
                        @LockMode = N'Exclusive',
                        @LockOwner = N'Transaction',
                        @LockTimeout = 15000;
                    IF @lockResult < 0
                        THROW 50001, N'قفل تغییر مدیران سامانه گرفته نشد. دوباره تلاش کنید.', 1;
                    """);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw MapAdminMutationLockFailure(ex);
            }
        }

        /// <summary>
        /// Maps a SQL Server application-lock batch failure to a stable domain error.
        /// Lock acquisition failures keep <see cref="LastActiveAdminLockFailedMessage"/>.
        /// Unrelated SQL failures keep a different domain message. Both preserve the original exception.
        /// </summary>
        internal static Exception MapAdminMutationLockFailure(Exception exception)
        {
            ArgumentNullException.ThrowIfNull(exception);

            if (exception is InvalidOperationException alreadyMapped &&
                alreadyMapped.Message == LastActiveAdminLockFailedMessage)
            {
                return alreadyMapped;
            }

            if (IsAdminMutationLockFailure(exception))
                return new InvalidOperationException(LastActiveAdminLockFailedMessage, exception);

            return new InvalidOperationException(AdminMutationSqlFailedMessage, exception);
        }

        internal static bool IsAdminMutationLockFailure(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sqlException && SqlExceptionIsAdminLockFailure(sqlException))
                    return true;

                if (string.Equals(current.Message, LastActiveAdminLockFailedMessage, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static bool SqlExceptionIsAdminLockFailure(SqlException exception)
        {
            if (exception.Number == SqlServerAdminMutationLockErrorNumber)
                return true;

            foreach (SqlError error in exception.Errors)
            {
                if (error.Number == SqlServerAdminMutationLockErrorNumber)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Captures caller-owned tracked entities so a failed mutation can restore them
        /// without clearing unrelated pending changes that belong to the shared context caller.
        /// </summary>
        private sealed class ChangeTrackerSnapshot
        {
            private readonly List<TrackedEntrySnapshot> _entries;

            private ChangeTrackerSnapshot(List<TrackedEntrySnapshot> entries) => _entries = entries;

            public static ChangeTrackerSnapshot Capture(DbContext db)
            {
                db.ChangeTracker.DetectChanges();
                var entries = db.ChangeTracker.Entries()
                    .Select(entry => TrackedEntrySnapshot.From(entry))
                    .ToList();
                return new ChangeTrackerSnapshot(entries);
            }

            public void Restore(DbContext db)
            {
                var preserved = new HashSet<object>(
                    _entries.Select(entry => entry.Entity),
                    ReferenceEqualityComparer.Instance);

                foreach (var entry in db.ChangeTracker.Entries().ToList())
                {
                    if (!preserved.Contains(entry.Entity))
                        entry.State = EntityState.Detached;
                }

                foreach (var snapshot in _entries)
                    snapshot.Restore(db);
            }
        }

        /// <summary>
        /// Temporarily removes caller-owned pending work from the unit of work so a
        /// successful mutation SaveChanges cannot persist it, then puts that work back.
        /// </summary>
        private sealed class CallerPendingChanges
        {
            private readonly List<TrackedEntrySnapshot> _entries;

            private CallerPendingChanges(List<TrackedEntrySnapshot> entries) => _entries = entries;

            public static CallerPendingChanges Park(DbContext db)
            {
                db.ChangeTracker.DetectChanges();
                var pending = db.ChangeTracker.Entries()
                    .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                    .Select(entry => TrackedEntrySnapshot.From(entry))
                    .ToList();

                foreach (var snapshot in pending)
                    snapshot.Park(db);

                return new CallerPendingChanges(pending);
            }

            public void Restore(DbContext db)
            {
                foreach (var snapshot in _entries)
                    snapshot.Restore(db);
            }
        }

        private sealed class TrackedEntrySnapshot
        {
            private TrackedEntrySnapshot(
                object entity,
                EntityState state,
                PropertyValues currentValues,
                PropertyValues? originalValues,
                HashSet<string>? modifiedProperties)
            {
                Entity = entity;
                State = state;
                CurrentValues = currentValues;
                OriginalValues = originalValues;
                ModifiedProperties = modifiedProperties;
            }

            public object Entity { get; }
            private EntityState State { get; }
            private PropertyValues CurrentValues { get; }
            private PropertyValues? OriginalValues { get; }
            private HashSet<string>? ModifiedProperties { get; }

            public static TrackedEntrySnapshot From(EntityEntry entry)
            {
                PropertyValues? originalValues = null;
                if (entry.State is EntityState.Unchanged or EntityState.Modified or EntityState.Deleted)
                    originalValues = entry.OriginalValues.Clone();

                HashSet<string>? modifiedProperties = null;
                if (entry.State == EntityState.Modified)
                {
                    modifiedProperties = entry.Properties
                        .Where(property => property.IsModified)
                        .Select(property => property.Metadata.Name)
                        .ToHashSet(StringComparer.Ordinal);
                }

                return new TrackedEntrySnapshot(
                    entry.Entity,
                    entry.State,
                    entry.CurrentValues.Clone(),
                    originalValues,
                    modifiedProperties);
            }

            public void Park(DbContext db)
            {
                var entry = db.Entry(Entity);
                if (State == EntityState.Added)
                {
                    entry.State = EntityState.Detached;
                    return;
                }

                if (OriginalValues != null)
                    entry.CurrentValues.SetValues(OriginalValues);

                entry.State = EntityState.Unchanged;
            }

            public void Restore(DbContext db)
            {
                var entry = db.Entry(Entity);
                if (entry.State == EntityState.Detached)
                    db.Attach(Entity);

                entry = db.Entry(Entity);
                entry.CurrentValues.SetValues(CurrentValues);
                if (OriginalValues != null &&
                    entry.State is EntityState.Unchanged or EntityState.Modified or EntityState.Deleted)
                {
                    entry.OriginalValues.SetValues(OriginalValues);
                }

                entry.State = State;
                if (State == EntityState.Modified && ModifiedProperties != null)
                {
                    foreach (var property in entry.Properties)
                        property.IsModified = ModifiedProperties.Contains(property.Metadata.Name);
                }
            }
        }

        private async Task RunAsync(Func<PersonnelDbContext, Task> action)
        {
            if (_factory != null)
            {
                await using var db = _factory.CreateDbContext();
                await action(db);
                return;
            }

            await action(ExistingContext());
        }

        private async Task<T> RunAsync<T>(Func<PersonnelDbContext, Task<T>> action)
        {
            if (_factory != null)
            {
                await using var db = _factory.CreateDbContext();
                return await action(db);
            }

            return await action(ExistingContext());
        }

        private PersonnelDbContext ExistingContext()
            => _db ?? throw new InvalidOperationException("زمینه احراز هویت مشخص نیست.");

        private static void ValidatePassword(string password)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < MinimumPasswordLength)
                throw new InvalidOperationException($"رمز عبور باید حداقل {MinimumPasswordLength} نویسه باشد.");
        }

        private static void ApplyPassword(AppUser user, string password)
        {
            var hashed = PasswordHasher.Create(password);
            user.PasswordHash = hashed.Hash;
            user.PasswordSalt = hashed.Salt;
            user.Iterations = hashed.Iterations;
        }

        public static CurrentUser ToCurrent(AppUser user)
        {
            var roles = user.Roles
                .Select(link => link.Role?.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Cast<string>()
                .ToList();

            return new CurrentUser
            {
                UserId = user.AppUserId,
                Username = user.Username,
                DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName,
                EmployeeId = user.EmployeeId,
                Roles = roles
            };
        }

        public void Dispose()
        {
            if (_ownsContext) _db?.Dispose();
        }
    }
}
