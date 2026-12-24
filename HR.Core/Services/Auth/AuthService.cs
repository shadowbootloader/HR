using System.Data;
using HR.Data;
using HR.Data.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using HR.Services.Logging;

namespace HR.Services.Auth
{
    public sealed class AuthService : IDisposable
    {
        public const int MinimumPasswordLength = 12;
        public const int MaximumPasswordLength = 128;

        // رایج‌ترین رمزها؛ جلوی «Password1234» را می‌گیرد بدون تحمیل قاعدهٔ پیچیدگی.
        private static readonly HashSet<string> CommonPasswords = new(StringComparer.Ordinal)
        {
            "password", "password1", "password123", "passw0rd", "p@ssw0rd", "12345678901",
            "123456789012", "1234567890123", "qwertyuiop", "qwerty123456", "administrator",
            "iloveyou123", "welcome12345", "letmein12345", "abc123456789", "1qaz2wsx3edc",
            "asdfghjkl123", "changeme1234", "iran12345678", "admin1234567"
        };

        public const string LastActiveAdminDemotionMessage = "آخرین مدیر فعال را نمی‌توان از نقش مدیر خارج کرد.";
        public const string LastActiveAdminDeactivationMessage = "آخرین مدیر فعال را نمی‌توان غیرفعال کرد.";
        public const string LastActiveAdminDeletionMessage = "آخرین مدیر فعال را نمی‌توان حذف کرد.";
        public const string LastActiveAdminLockFailedMessage = "قفل تغییر مدیران سامانه گرفته نشد. دوباره تلاش کنید.";
        public const string AdminMutationSqlFailedMessage = "تغییر مدیران سامانه انجام نشد. دوباره تلاش کنید.";
        public const string RecordedAssessmentsDeletionMessage =
            "این حساب ارزیابی ثبت کرده است و حذف نمی‌شود. به‌جای حذف، حساب را غیرفعال کنید.";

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

        public Task<bool> HasUsersAsync(CancellationToken cancellationToken = default)
            => RunAsync(db => db.AppUsers.AnyAsync(cancellationToken), cancellationToken);

        public Task EnsureRolesAsync(CancellationToken cancellationToken = default)
            => RunAsync(db => EnsureRolesCoordinatedAsync(db, cancellationToken), cancellationToken);

        public Task<CurrentUser> CreateInitialAdminAsync(
            string username,
            string password,
            string? displayName,
            CancellationToken cancellationToken = default)
            => RunAsync(
                db => CreateInitialAdminCoordinatedAsync(db, username, password, displayName, cancellationToken),
                cancellationToken);

        public Task<AppUser> CreateUserAsync(
            string username,
            string password,
            string? displayName,
            IEnumerable<string> roles,
            Guid? employeeId,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(
                db => CreateUserCoordinatedAsync(db, username, password, displayName, roles, employeeId, cancellationToken),
                cancellationToken);
        }

        public Task ResetPasswordAsync(Guid userId, string password, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(
                db => ExecutePerUserWriteAsync(
                    db,
                    userId,
                    AuthMutationKind.ResetPassword,
                    IsolationLevel.ReadCommitted,
                    cancellationToken,
                    async () =>
                    {
                        var user = await RequireFreshUserAsync(db, userId, cancellationToken);
                        ValidatePassword(password, user.Username);
                        ApplyPassword(user, password);
                        user.FailedAttemptCount = 0;
                        user.LockoutEndUtc = null;
                        await db.SaveChangesAsync(cancellationToken);
                    }),
                cancellationToken);
        }

        public Task SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                if (AuthSession.Current?.UserId == userId && !isActive)
                    throw new InvalidOperationException("نمی‌توانید حساب خود را غیرفعال کنید.");

                if (isActive)
                {
                    await ExecutePerUserWriteAsync(
                        db,
                        userId,
                        AuthMutationKind.SetActive,
                        IsolationLevel.ReadCommitted,
                        cancellationToken,
                        async () =>
                        {
                            var activated = await RequireFreshUserAsync(db, userId, cancellationToken);
                            activated.IsActive = true;
                            await db.SaveChangesAsync(cancellationToken);
                        });
                    return;
                }

                await ExecuteAdminSensitiveMutationAsync(db, userId, AuthMutationKind.SetActive, cancellationToken, async () =>
                {
                    var user = await RequireFreshUserWithRolesAsync(db, userId, cancellationToken);
                    if (user.IsActive && IsAdmin(user) && await CountOtherActiveAdminsAsync(db, userId, cancellationToken) == 0)
                        throw new InvalidOperationException(LastActiveAdminDeactivationMessage);

                    user.IsActive = false;
                    await db.SaveChangesAsync(cancellationToken);
                });
            }, cancellationToken);
        }

        public Task UpdateDisplayNameAsync(Guid userId, string? displayName, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(
                db => ExecutePerUserWriteAsync(
                    db,
                    userId,
                    AuthMutationKind.UpdateDisplayName,
                    IsolationLevel.ReadCommitted,
                    cancellationToken,
                    async () =>
                    {
                        var user = await RequireFreshUserAsync(db, userId, cancellationToken);
                        ApplyDisplayName(user, displayName);
                        await db.SaveChangesAsync(cancellationToken);
                    }),
                cancellationToken);
        }

        /// <summary>
        /// Saves the role assignment and display name as one unit on a single context and transaction.
        /// A failure in either write leaves both persisted values unchanged.
        /// </summary>
        public Task UpdateRolesAndDisplayNameAsync(
            Guid userId,
            IEnumerable<string> roles,
            string? displayName,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                await ExecuteAdminSensitiveMutationAsync(
                    db,
                    userId,
                    AuthMutationKind.UpdateRolesAndDisplayName,
                    cancellationToken,
                    async () =>
                    {
                        var user = await RequireFreshUserWithRolesAsync(db, userId, cancellationToken);
                        await ApplyRoleAssignmentAsync(db, user, roles, cancellationToken);
                        ApplyDisplayName(user, displayName);
                        await db.SaveChangesAsync(cancellationToken);
                    });
            }, cancellationToken);
        }

        public Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                if (AuthSession.Current?.UserId == userId)
                    throw new InvalidOperationException("نمی‌توانید حساب خود را حذف کنید.");

                await ExecuteAdminSensitiveMutationAsync(db, userId, AuthMutationKind.DeleteUser, cancellationToken, async () =>
                {
                    var user = await RequireFreshUserWithRolesAsync(db, userId, cancellationToken);
                    if (IsAdmin(user) && user.IsActive && await CountOtherActiveAdminsAsync(db, userId, cancellationToken) == 0)
                        throw new InvalidOperationException(LastActiveAdminDeletionMessage);

                    if (await db.AssessmentAttempts.AnyAsync(item => item.RecordedByUserId == userId, cancellationToken))
                        throw new InvalidOperationException(RecordedAssessmentsDeletionMessage);

                    db.UserRoles.RemoveRange(user.Roles);
                    db.AppUsers.Remove(user);
                    try
                    {
                        await db.SaveChangesAsync(cancellationToken);
                    }
                    catch (DbUpdateException ex) when (IsRecordedAssessmentDeleteConflict(ex))
                    {
                        throw new InvalidOperationException(RecordedAssessmentsDeletionMessage);
                    }
                });
            }, cancellationToken);
        }

        public Task AssignRolesAsync(Guid userId, IEnumerable<string> roles, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                await ExecuteAdminSensitiveMutationAsync(db, userId, AuthMutationKind.AssignRoles, cancellationToken, async () =>
                {
                    var user = await RequireFreshUserWithRolesAsync(db, userId, cancellationToken);
                    await ApplyRoleAssignmentAsync(db, user, roles, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                });
            }, cancellationToken);
        }

        public Task<IReadOnlyList<AppUser>> ListUsersAsync(CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db => (IReadOnlyList<AppUser>)await db.AppUsers
                .Include(user => user.Roles).ThenInclude(link => link.Role)
                .Include(user => user.Employee)
                .AsNoTracking()
                .OrderBy(user => user.Username)
                .ToListAsync(cancellationToken), cancellationToken);
        }

        public Task<(LoginOutcome Outcome, CurrentUser? User, string Message)> LoginAsync(
            string username,
            string password,
            CancellationToken cancellationToken = default)
            => EncryptedAudit.WatchAsync(
                "Auth.Login",
                "Login",
                "AppUser",
                () => RunAsync(db => LoginCoordinatedAsync(db, username, password, cancellationToken), cancellationToken),
                context: new Dictionary<string, string> { ["usernamePresent"] = string.IsNullOrWhiteSpace(username) ? "false" : "true" });

        private static async Task EnsureRolesCoordinatedAsync(PersonnelDbContext db, CancellationToken cancellationToken)
        {
            var owns = db.Database.CurrentTransaction == null;
            if (owns)
            {
                if (await AuthConcurrency.ObserveRoleCatalogCompleteAsync(db, cancellationToken))
                    return;
            }

            await AuthConcurrency.ExecuteOwnedRetryAsync(db, async () =>
            {
                db.ChangeTracker.DetectChanges();
                var snapshot = BorrowedContextTracker.Capture(db);
                var parked = BorrowedContextTracker.ParkAll(db);
                IDbContextTransaction? transaction = null;
                var began = false;
                try
                {
                    if (db.Database.CurrentTransaction == null)
                    {
                        transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                        began = true;
                    }

                    var grant = await AuthConcurrency.AcquireRoleCatalogAsync(
                        db,
                        joined: !began,
                        observedComplete: false,
                        seederMayInsert: true,
                        AuthLockCatalog.EnsureRolesTimeoutMs,
                        cancellationToken);
                    await AuthConcurrency.ApplyRoleCatalogAfterGrantAsync(db, grant, adminRecheckOnly: false, cancellationToken);

                    if (transaction != null)
                        await transaction.CommitAsync(cancellationToken);

                    parked.Restore(db);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                }
                catch
                {
                    snapshot.Restore(db);
                    if (transaction != null)
                        await transaction.RollbackAsync(cancellationToken);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    throw;
                }
                finally
                {
                    if (transaction != null)
                        await transaction.DisposeAsync();
                }
            }, cancellationToken);
        }

        private static async Task<CurrentUser> CreateInitialAdminCoordinatedAsync(
            PersonnelDbContext db,
            string username,
            string password,
            string? displayName,
            CancellationToken cancellationToken)
        {
            db.ChangeTracker.DetectChanges();
            BorrowedContextTracker.ThrowIfInitialAdminConflict(db);

            return await AuthConcurrency.ExecuteOwnedRetryAsync(db, async () =>
            {
                var snapshot = BorrowedContextTracker.Capture(db);
                var parked = BorrowedContextTracker.ParkAll(db);
                IDbContextTransaction? transaction = null;
                var began = false;
                bool? observedComplete = null;
                try
                {
                    var joined = db.Database.CurrentTransaction != null;
                    if (!joined)
                        observedComplete = await AuthConcurrency.ObserveRoleCatalogCompleteAsync(db, cancellationToken);

                    if (!joined)
                    {
                        transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                        began = true;
                    }

                    await AuthConcurrency.AcquireInitialAdminAsync(db, cancellationToken);
                    var grant = await AuthConcurrency.AcquireRoleCatalogAsync(
                        db,
                        joined,
                        observedComplete,
                        seederMayInsert: true,
                        AuthLockCatalog.DefaultTimeoutMs,
                        cancellationToken);
                    await AuthConcurrency.ApplyRoleCatalogAfterGrantAsync(db, grant, adminRecheckOnly: false, cancellationToken);
                    await AuthConcurrency.AcquireAppUserCreateAsync(db, cancellationToken);

                    if (await db.AppUsers.AnyAsync(cancellationToken))
                        throw new InvalidOperationException("کاربری از قبل وجود دارد. مدیر اولیه فقط وقتی ساخته می‌شود که جدول کاربران خالی باشد.");

                    var user = await CreateUserCoreAsync(
                        db, username, password, displayName, new[] { AppRoles.Admin }, employeeId: null, cancellationToken);

                    if (transaction != null)
                        await transaction.CommitAsync(cancellationToken);

                    BorrowedContextTracker.RebaseRestore(db, parked, targetUserId: null, AuthMutationKind.CreateInitialAdmin);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    return ToCurrent(user);
                }
                catch
                {
                    snapshot.Restore(db);
                    if (transaction != null)
                        await SafeRollbackAsync(transaction, cancellationToken);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    throw;
                }
                finally
                {
                    if (transaction != null)
                        await transaction.DisposeAsync();
                }
            }, cancellationToken);
        }

        private static async Task<AppUser> CreateUserCoordinatedAsync(
            PersonnelDbContext db,
            string username,
            string password,
            string? displayName,
            IEnumerable<string> roles,
            Guid? employeeId,
            CancellationToken cancellationToken)
        {
            db.ChangeTracker.DetectChanges();
            BorrowedContextTracker.ThrowIfCreateUserConflict(db, username);

            return await AuthConcurrency.ExecuteOwnedRetryAsync(db, async () =>
            {
                var snapshot = BorrowedContextTracker.Capture(db);
                var parked = BorrowedContextTracker.ParkAll(db);
                IDbContextTransaction? transaction = null;
                var began = false;
                bool? observedComplete = null;
                try
                {
                    var joined = db.Database.CurrentTransaction != null;
                    if (!joined)
                        observedComplete = await AuthConcurrency.ObserveRoleCatalogCompleteAsync(db, cancellationToken);

                    if (!joined)
                    {
                        transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                        began = true;
                    }

                    var grant = await AuthConcurrency.AcquireRoleCatalogAsync(
                        db,
                        joined,
                        observedComplete,
                        seederMayInsert: true,
                        AuthLockCatalog.DefaultTimeoutMs,
                        cancellationToken);
                    await AuthConcurrency.ApplyRoleCatalogAfterGrantAsync(db, grant, adminRecheckOnly: false, cancellationToken);
                    await AuthConcurrency.AcquireAppUserCreateAsync(db, cancellationToken);

                    if (employeeId.HasValue)
                    {
                        await AuthConcurrency.AcquireEmployeeAsync(db, employeeId.Value, cancellationToken);
                        if (!await db.Employees.AnyAsync(employee => employee.EmployeeId == employeeId, cancellationToken))
                            throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");
                    }

                    var user = await CreateUserCoreAsync(
                        db, username, password, displayName, roles, employeeId, cancellationToken);

                    if (transaction != null)
                        await transaction.CommitAsync(cancellationToken);

                    BorrowedContextTracker.RebaseRestore(db, parked, targetUserId: null, AuthMutationKind.CreateUser);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    return user;
                }
                catch
                {
                    snapshot.Restore(db);
                    if (transaction != null)
                        await SafeRollbackAsync(transaction, cancellationToken);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    throw;
                }
                finally
                {
                    if (transaction != null)
                        await transaction.DisposeAsync();
                }
            }, cancellationToken);
        }

        private static async Task<(LoginOutcome Outcome, CurrentUser? User, string Message)> LoginCoordinatedAsync(
            PersonnelDbContext db,
            string username,
            string password,
            CancellationToken cancellationToken)
        {
            var name = (username ?? string.Empty).Trim();
            db.ChangeTracker.DetectChanges();
            var discoveredId = await AuthConcurrency.DiscoverUserIdByUsernameAsync(db, name, cancellationToken);
            if (discoveredId is Guid firstId)
                BorrowedContextTracker.ThrowIfUserConflict(db, firstId, AuthMutationKind.Login);

            return await AuthConcurrency.ExecuteOwnedRetryAsync(db, async () =>
            {
                var snapshot = BorrowedContextTracker.Capture(db);
                var parked = BorrowedContextTracker.ParkAll(db);
                IDbContextTransaction? transaction = null;
                var began = false;
                bool? observedComplete = null;
                try
                {
                    var joined = db.Database.CurrentTransaction != null;
                    if (!joined)
                        observedComplete = await AuthConcurrency.ObserveRoleCatalogCompleteAsync(db, cancellationToken);

                    if (!joined)
                    {
                        transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                        began = true;
                    }

                    var grant = await AuthConcurrency.AcquireRoleCatalogAsync(
                        db,
                        joined,
                        observedComplete,
                        seederMayInsert: true,
                        AuthLockCatalog.LoginTimeoutMs,
                        cancellationToken);
                    await AuthConcurrency.ApplyRoleCatalogAfterGrantAsync(db, grant, adminRecheckOnly: false, cancellationToken);

                    var lockedId = await AuthConcurrency.DiscoverUserIdByUsernameAsync(db, name, cancellationToken);
                    if (lockedId == null)
                    {
                        // نام کاربری ناموجود هم باید همان هزینهٔ محاسباتی را بپردازد،
                        // وگرنه زمان پاسخ لو می‌دهد کدام نام‌ها وجود دارند.
                        await VerifyUnknownUserAsync(password);
                        if (transaction != null)
                            await transaction.CommitAsync(cancellationToken);
                        BorrowedContextTracker.RebaseRestore(db, parked, discoveredId, AuthMutationKind.Login);
                        if (began)
                            AuthConcurrency.ReleaseOwnedProcessGates(db);
                        return (LoginOutcome.InvalidCredentials, (CurrentUser?)null, "نام کاربری یا رمز عبور نادرست است.");
                    }

                    if (discoveredId != lockedId &&
                        snapshot.HasUserConflict(lockedId.Value, AuthMutationKind.Login))
                    {
                        throw new InvalidOperationException(BorrowedContextTracker.SameEntityConflictMessage);
                    }

                    await AuthConcurrency.AcquireAppUserAsync(
                        db, lockedId.Value, AuthLockCatalog.LoginTimeoutMs, cancellationToken);

                    var (user, roleNames) = await AuthConcurrency.LoadFreshLoginStateAsync(db, lockedId.Value, cancellationToken);
                    if (user == null || !string.Equals(user.Username, name, StringComparison.Ordinal))
                    {
                        await VerifyUnknownUserAsync(password);
                        if (transaction != null)
                            await transaction.CommitAsync(cancellationToken);
                        BorrowedContextTracker.RebaseRestore(db, parked, lockedId, AuthMutationKind.Login);
                        if (began)
                            AuthConcurrency.ReleaseOwnedProcessGates(db);
                        return (LoginOutcome.InvalidCredentials, (CurrentUser?)null, "نام کاربری یا رمز عبور نادرست است.");
                    }

                    var verify = await Task.Run(() => PasswordHasher.Verify(
                        password, user.PasswordEncoded, user.PasswordHash, user.PasswordSalt, user.Iterations), cancellationToken);
                    var matches = verify is PasswordVerifyResult.Success or PasswordVerifyResult.SuccessNeedsRehash;
                    var decision = LoginPolicy.Evaluate(
                        true,
                        user.IsActive,
                        user.FailedAttemptCount,
                        user.LockoutEndUtc,
                        matches,
                        DateTime.UtcNow);

                    if (decision.Outcome != LoginOutcome.Locked)
                    {
                        user.FailedAttemptCount = decision.FailedAttemptCount;
                        user.LockoutEndUtc = decision.LockoutEndUtc;
                        if (decision.Outcome == LoginOutcome.Success)
                        {
                            user.LastLoginAt = DateTime.UtcNow;

                            // هش قدیمی PBKDF2 همین‌جا به Argon2id ارتقا می‌یابد؛ رمز را در دست داریم.
                            if (verify == PasswordVerifyResult.SuccessNeedsRehash)
                                ApplyPassword(user, password);
                        }
                        await db.SaveChangesAsync(cancellationToken);
                    }
                    else if (decision.LockoutEndUtc != user.LockoutEndUtc)
                    {
                        user.FailedAttemptCount = decision.FailedAttemptCount;
                        user.LockoutEndUtc = decision.LockoutEndUtc;
                        await db.SaveChangesAsync(cancellationToken);
                    }

                    if (transaction != null)
                        await transaction.CommitAsync(cancellationToken);

                    BorrowedContextTracker.RebaseRestore(db, parked, lockedId, AuthMutationKind.Login);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);

                    var message = decision.Outcome switch
                    {
                        LoginOutcome.Success => "ورود انجام شد.",
                        LoginOutcome.Inactive => "این حساب غیرفعال است.",
                        LoginOutcome.Locked => "به‌خاطر تلاش‌های ناموفق، ورود تا مدتی قفل شد.",
                        _ => "نام کاربری یا رمز عبور نادرست است."
                    };

                    CurrentUser? current = null;
                    if (decision.Outcome == LoginOutcome.Success)
                    {
                        current = new CurrentUser
                        {
                            UserId = user.AppUserId,
                            Username = user.Username,
                            DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName,
                            EmployeeId = user.EmployeeId,
                            Roles = roleNames.Where(role => !string.IsNullOrWhiteSpace(role)).ToList()
                        };
                    }

                    return (decision.Outcome, current, message);
                }
                catch
                {
                    snapshot.Restore(db);
                    if (transaction != null)
                        await SafeRollbackAsync(transaction, cancellationToken);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    throw;
                }
                finally
                {
                    if (transaction != null)
                        await transaction.DisposeAsync();
                }
            }, cancellationToken);
        }

        private static async Task ExecutePerUserWriteAsync(
            PersonnelDbContext db,
            Guid userId,
            AuthMutationKind mutation,
            IsolationLevel isolation,
            CancellationToken cancellationToken,
            Func<Task> action)
        {
            db.ChangeTracker.DetectChanges();
            BorrowedContextTracker.ThrowIfUserConflict(db, userId, mutation);

            await AuthConcurrency.ExecuteOwnedRetryAsync(db, async () =>
            {
                var snapshot = BorrowedContextTracker.Capture(db);
                var parked = BorrowedContextTracker.ParkAll(db);
                IDbContextTransaction? transaction = null;
                var began = false;
                try
                {
                    if (db.Database.CurrentTransaction == null)
                    {
                        transaction = await db.Database.BeginTransactionAsync(isolation, cancellationToken);
                        began = true;
                    }

                    await AuthConcurrency.AcquireAppUserAsync(
                        db, userId, AuthLockCatalog.DefaultTimeoutMs, cancellationToken);
                    await action();

                    if (transaction != null)
                        await transaction.CommitAsync(cancellationToken);

                    BorrowedContextTracker.RebaseRestore(db, parked, userId, mutation);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                }
                catch
                {
                    snapshot.Restore(db);
                    if (transaction != null)
                        await SafeRollbackAsync(transaction, cancellationToken);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    throw;
                }
                finally
                {
                    if (transaction != null)
                        await transaction.DisposeAsync();
                }
            }, cancellationToken);
        }

        /// <summary>
        /// Holds the process gate, opens a serializable transaction, and on SQL Server also
        /// takes the catalog application locks before the last-admin recount.
        /// </summary>
        private static async Task ExecuteAdminSensitiveMutationAsync(
            PersonnelDbContext db,
            Guid userId,
            AuthMutationKind mutation,
            CancellationToken cancellationToken,
            Func<Task> action)
        {
            db.ChangeTracker.DetectChanges();
            BorrowedContextTracker.ThrowIfUserConflict(db, userId, mutation);

            await AdminMutationGate.WaitAsync(cancellationToken);
            try
            {
                await AuthConcurrency.ExecuteOwnedRetryAsync(db, async () =>
                {
                    var snapshot = BorrowedContextTracker.Capture(db);
                    var parked = BorrowedContextTracker.ParkAll(db);
                    IDbContextTransaction? transaction = null;
                    var began = false;
                    bool? observedComplete = null;
                    try
                    {
                        var joined = db.Database.CurrentTransaction != null;
                        if (joined)
                        {
                            await AuthConcurrency.ProveSerializableIfJoinedAsync(db, cancellationToken);
                        }
                        else
                        {
                            observedComplete = await AuthConcurrency.ObserveRoleCatalogCompleteAsync(db, cancellationToken);
                            transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                            began = true;
                        }

                        var grant = await AuthConcurrency.AcquireRoleCatalogAsync(
                            db,
                            joined,
                            observedComplete,
                            seederMayInsert: false,
                            AuthLockCatalog.DefaultTimeoutMs,
                            cancellationToken);
                        await AuthConcurrency.AcquireLastActiveAdminAsync(db, cancellationToken);
                        await AuthConcurrency.AcquireAppUserAsync(
                            db, userId, AuthLockCatalog.DefaultTimeoutMs, cancellationToken);
                        await AuthConcurrency.ApplyRoleCatalogAfterGrantAsync(
                            db, grant, adminRecheckOnly: true, cancellationToken);

                        await action();
                        if (transaction != null)
                            await transaction.CommitAsync(cancellationToken);
                        BorrowedContextTracker.RebaseRestore(db, parked, userId, mutation);
                        if (began)
                            AuthConcurrency.ReleaseOwnedProcessGates(db);
                    }
                    catch (Exception ex)
                    {
                        snapshot.Restore(db);
                        if (transaction != null)
                            await SafeRollbackAsync(transaction, cancellationToken);
                        if (began)
                            AuthConcurrency.ReleaseOwnedProcessGates(db);
                        throw MapAdminMutationLockFailureIfNeeded(ex);
                    }
                    finally
                    {
                        if (transaction != null)
                            await transaction.DisposeAsync();
                    }
                }, cancellationToken);
            }
            finally
            {
                AdminMutationGate.Release();
            }
        }

        private static async Task SafeRollbackAsync(IDbContextTransaction transaction, CancellationToken cancellationToken)
        {
            try
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            catch (Exception)
            {
                // The victim transaction may already have been rolled back by SQL Server.
            }
        }

        private static async Task<AppUser> CreateUserCoreAsync(
            PersonnelDbContext db,
            string username,
            string password,
            string? displayName,
            IEnumerable<string> roles,
            Guid? employeeId,
            CancellationToken cancellationToken)
        {
            var name = (username ?? string.Empty).Trim();
            if (name.Length < 3)
                throw new InvalidOperationException("نام کاربری باید حداقل ۳ نویسه باشد.");
            ValidatePassword(password, name);

            if (await db.AppUsers.AnyAsync(user => user.Username == name, cancellationToken))
                throw new InvalidOperationException("این نام کاربری قبلاً ثبت شده است.");

            if (employeeId.HasValue && !await db.Employees.AnyAsync(employee => employee.EmployeeId == employeeId, cancellationToken))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            var resolved = await ResolveRolesAsync(db, roles, cancellationToken);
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
            {
                var link = new UserRole { AppUserId = user.AppUserId, RoleId = role.RoleId, Role = role };
                db.UserRoles.Add(link);
                user.Roles.Add(link);
            }

            await db.SaveChangesAsync(cancellationToken);
            return user;
        }

        private static void ApplyDisplayName(AppUser user, string? displayName)
        {
            var name = displayName?.Trim();
            user.DisplayName = string.IsNullOrEmpty(name) ? null : name;
        }

        private static async Task ApplyRoleAssignmentAsync(
            PersonnelDbContext db,
            AppUser user,
            IEnumerable<string> roles,
            CancellationToken cancellationToken)
        {
            var wanted = await ResolveRolesAsync(db, roles, cancellationToken);
            var remainsAdmin = wanted.Any(role => role.Name == AppRoles.Admin);
            if (user.IsActive && IsAdmin(user) && !remainsAdmin &&
                await CountOtherActiveAdminsAsync(db, user.AppUserId, cancellationToken) == 0)
            {
                throw new InvalidOperationException(LastActiveAdminDemotionMessage);
            }

            db.UserRoles.RemoveRange(user.Roles.ToList());
            user.Roles.Clear();
            foreach (var role in wanted)
            {
                var link = new UserRole { AppUserId = user.AppUserId, RoleId = role.RoleId, Role = role };
                db.UserRoles.Add(link);
                user.Roles.Add(link);
            }
        }

        private static async Task<List<Role>> ResolveRolesAsync(
            PersonnelDbContext db,
            IEnumerable<string> roles,
            CancellationToken cancellationToken)
        {
            var names = roles.Where(role => !string.IsNullOrWhiteSpace(role)).Distinct(StringComparer.Ordinal).ToList();
            if (names.Count == 0)
                throw new InvalidOperationException("حداقل یک نقش لازم است.");

            var found = await db.Roles.Where(role => names.Contains(role.Name)).ToListAsync(cancellationToken);
            if (found.Count != names.Count)
                throw new InvalidOperationException("نقش ناشناخته است. نقش‌های مجاز: مدیر، منابع انسانی، بیننده.");

            return found;
        }

        private static async Task<AppUser> RequireFreshUserAsync(
            PersonnelDbContext db,
            Guid userId,
            CancellationToken cancellationToken)
            => await AuthConcurrency.ReloadTrackedUserAsync(db, userId, cancellationToken)
               ?? throw new InvalidOperationException("کاربر یافت نشد.");

        private static async Task<AppUser> RequireFreshUserWithRolesAsync(
            PersonnelDbContext db,
            Guid userId,
            CancellationToken cancellationToken)
            => await AuthConcurrency.ReloadTrackedUserWithRolesAsync(db, userId, cancellationToken)
               ?? throw new InvalidOperationException("کاربر یافت نشد.");

        private static bool IsAdmin(AppUser user)
            => user.Roles.Any(link => link.Role?.Name == AppRoles.Admin);

        private static Task<int> CountOtherActiveAdminsAsync(
            PersonnelDbContext db,
            Guid userId,
            CancellationToken cancellationToken)
            => db.AppUsers.CountAsync(item =>
                item.AppUserId != userId && item.IsActive &&
                item.Roles.Any(link => link.Role.Name == AppRoles.Admin), cancellationToken);

        /// <summary>
        /// Maps a SQL Server application-lock failure to a stable domain error.
        /// Timeout, cancel, deadlock, and parameter errors stay distinct.
        /// Unrelated SQL failures keep a different domain message. Both preserve the original exception.
        /// </summary>
        internal static Exception MapAdminMutationLockFailure(Exception exception)
        {
            ArgumentNullException.ThrowIfNull(exception);

            if (exception.GetType() == typeof(InvalidOperationException) &&
                exception.Message == LastActiveAdminLockFailedMessage)
            {
                return exception;
            }

            if (exception is AuthLockTimeoutException timeout &&
                timeout.Resource == AuthLockCatalog.LastActiveAdmin)
            {
                return new InvalidOperationException(LastActiveAdminLockFailedMessage, timeout);
            }

            if (exception is OperationCanceledException or AuthLockDeadlockException or AuthLockParameterException
                or AuthLockTimeoutException)
            {
                return exception;
            }

            if (IsAdminMutationLockFailure(exception))
                return new InvalidOperationException(LastActiveAdminLockFailedMessage, exception);

            return new InvalidOperationException(AdminMutationSqlFailedMessage, exception);
        }

        internal static bool IsAdminMutationLockFailure(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is AuthLockTimeoutException timeout &&
                    timeout.Resource == AuthLockCatalog.LastActiveAdmin)
                {
                    return true;
                }

                if (string.Equals(current.Message, LastActiveAdminLockFailedMessage, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static Exception MapAdminMutationLockFailureIfNeeded(Exception exception)
        {
            if (exception is AuthLockTimeoutException timeout &&
                timeout.Resource == AuthLockCatalog.LastActiveAdmin)
            {
                return new InvalidOperationException(LastActiveAdminLockFailedMessage, timeout);
            }

            if (exception is InvalidOperationException or OperationCanceledException or UnauthorizedAccessException
                or AuthLockDeadlockException or AuthLockParameterException or AuthLockTimeoutException
                or RoleCatalogRetryableException)
            {
                return exception;
            }

            if (exception is SqlException or DbUpdateException)
                return MapAdminMutationLockFailure(exception);

            return exception;
        }

        private Task RunAdminAsync(Func<PersonnelDbContext, Task> action, CancellationToken cancellationToken = default)
            => RunAsync(async db =>
            {
                await EmployeeReadAccess.EnsureLiveSessionAsync(db);
                AccessGuard.RequireAdmin();
                await action(db);
            }, cancellationToken);

        private Task<T> RunAdminAsync<T>(Func<PersonnelDbContext, Task<T>> action, CancellationToken cancellationToken = default)
            => RunAsync(async db =>
            {
                await EmployeeReadAccess.EnsureLiveSessionAsync(db);
                AccessGuard.RequireAdmin();
                return await action(db);
            }, cancellationToken);

        private async Task RunAsync(Func<PersonnelDbContext, Task> action, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_factory != null)
            {
                await using var db = _factory.CreateDbContext();
                await action(db);
                return;
            }

            await action(ExistingContext());
        }

        private async Task<T> RunAsync<T>(Func<PersonnelDbContext, Task<T>> action, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_factory != null)
            {
                await using var db = _factory.CreateDbContext();
                return await action(db);
            }

            return await action(ExistingContext());
        }

        private PersonnelDbContext ExistingContext()
            => _db ?? throw new InvalidOperationException("زمینه احراز هویت مشخص نیست.");

        private static PasswordVerifyResult VerifyUnknownUser(string? password)
        {
            PasswordHasher.BurnComparableTime(password);
            return PasswordVerifyResult.Failed;
        }

        private static Task VerifyUnknownUserAsync(string? password)
            => Task.Run(() => VerifyUnknownUser(password));

        private static void ValidatePassword(string? password, string? username)
        {
            var value = password ?? string.Empty;

            if (value.Length < MinimumPasswordLength)
                throw new InvalidOperationException($"رمز عبور باید حداقل {MinimumPasswordLength} نویسه باشد.");

            if (value.Length > MaximumPasswordLength)
                throw new InvalidOperationException($"رمز عبور نباید بیشتر از {MaximumPasswordLength} نویسه باشد.");

            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException("رمز عبور نباید فقط فاصله باشد.");

            if (username is not null && string.Equals(value, username.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("رمز عبور نباید با نام کاربری یکسان باشد.");

            if (CommonPasswords.Contains(value))
                throw new InvalidOperationException("این رمز عبور بسیار رایج است؛ رمز دیگری انتخاب کنید.");
        }

        private static void ApplyPassword(AppUser user, string password)
        {
            user.PasswordEncoded = PasswordHasher.Hash(password);
            user.PasswordHash = null;
            user.PasswordSalt = null;
            user.Iterations = 0;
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

        internal static bool IsRecordedAssessmentDeleteConflict(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                var message = current.Message ?? string.Empty;
                if (message.Contains("RecordedByUserId", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("FK_AssessmentAttempt_AppUser_RecordedByUserId", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (message.Contains("FOREIGN KEY constraint failed", StringComparison.OrdinalIgnoreCase)
                    && message.Contains("AssessmentAttempt", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public void Dispose()
        {
            if (_ownsContext) _db?.Dispose();
        }
    }
}
