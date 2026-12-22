using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Auth
{
    public sealed class AuthService : IDisposable
    {
        public const int MinimumPasswordLength = 8;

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

        public Task EnsureRolesAsync() => RunAsync(EnsureRolesCoreAsync);

        public Task<CurrentUser> CreateInitialAdminAsync(string username, string password, string? displayName)
            => RunAsync(async db =>
            {
                if (await db.AppUsers.AnyAsync())
                    throw new InvalidOperationException("کاربری از قبل وجود دارد. مدیر اولیه فقط وقتی ساخته می‌شود که جدول کاربران خالی باشد.");

                var user = await CreateUserCoreAsync(db, username, password, displayName, new[] { AppRoles.Admin }, employeeId: null);
                return ToCurrent(user);
            });

        public Task<AppUser> CreateUserAsync(string username, string password, string? displayName, IEnumerable<string> roles, Guid? employeeId)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(db => CreateUserCoreAsync(db, username, password, displayName, roles, employeeId));
        }

        public Task ResetPasswordAsync(Guid userId, string password)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                ValidatePassword(password);
                var user = await RequireUserAsync(db, userId);
                ApplyPassword(user, password);
                user.FailedAttemptCount = 0;
                user.LockoutEndUtc = null;
                await db.SaveChangesAsync();
            });
        }

        public Task SetActiveAsync(Guid userId, bool isActive)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                if (AuthSession.Current?.UserId == userId && !isActive)
                    throw new InvalidOperationException("نمی‌توانید حساب خود را غیرفعال کنید.");

                var user = await RequireUserAsync(db, userId);
                user.IsActive = isActive;
                await db.SaveChangesAsync();
            });
        }

        public Task UpdateDisplayNameAsync(Guid userId, string? displayName)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                var user = await RequireUserAsync(db, userId);
                var name = displayName?.Trim();
                user.DisplayName = string.IsNullOrEmpty(name) ? null : name;
                await db.SaveChangesAsync();
            });
        }

        public Task DeleteUserAsync(Guid userId)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                if (AuthSession.Current?.UserId == userId)
                    throw new InvalidOperationException("نمی‌توانید حساب خود را حذف کنید.");

                var user = await db.AppUsers.Include(item => item.Roles).ThenInclude(link => link.Role)
                    .FirstOrDefaultAsync(item => item.AppUserId == userId)
                    ?? throw new InvalidOperationException("کاربر یافت نشد.");

                var isAdmin = user.Roles.Any(link => link.Role?.Name == AppRoles.Admin);
                if (isAdmin && user.IsActive)
                {
                    var otherAdmins = await db.AppUsers.CountAsync(item =>
                        item.AppUserId != userId && item.IsActive &&
                        item.Roles.Any(link => link.Role.Name == AppRoles.Admin));
                    if (otherAdmins == 0)
                        throw new InvalidOperationException("آخرین مدیر فعال را نمی‌توان حذف کرد.");
                }

                db.UserRoles.RemoveRange(user.Roles);
                db.AppUsers.Remove(user);
                await db.SaveChangesAsync();
            });
        }

        public Task AssignRolesAsync(Guid userId, IEnumerable<string> roles)
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db =>
            {
                var user = await db.AppUsers.Include(item => item.Roles).FirstOrDefaultAsync(item => item.AppUserId == userId)
                    ?? throw new InvalidOperationException("کاربر یافت نشد.");

                var wanted = await ResolveRolesAsync(db, roles);
                db.UserRoles.RemoveRange(user.Roles);
                foreach (var role in wanted)
                    db.UserRoles.Add(new UserRole { AppUserId = user.AppUserId, RoleId = role.RoleId });

                await db.SaveChangesAsync();
            });
        }

        public Task<IReadOnlyList<AppUser>> ListUsersAsync()
        {
            AccessGuard.RequireAdmin();
            return RunAdminAsync(async db => (IReadOnlyList<AppUser>)await db.AppUsers
                .Include(user => user.Roles).ThenInclude(link => link.Role)
                .Include(user => user.Employee)
                .OrderBy(user => user.Username)
                .ToListAsync());
        }

        public Task<(LoginOutcome Outcome, CurrentUser? User, string Message)> LoginAsync(string username, string password)
            => RunAsync(async db =>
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
            });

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

        private async Task<List<Role>> ResolveRolesAsync(PersonnelDbContext db, IEnumerable<string> roles)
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

        private Task RunAdminAsync(Func<PersonnelDbContext, Task> action)
            => RunAsync(async db =>
            {
                await EmployeeReadAccess.EnsureLiveSessionAsync(db);
                AccessGuard.RequireAdmin();
                await action(db);
            });

        private Task<T> RunAdminAsync<T>(Func<PersonnelDbContext, Task<T>> action)
            => RunAsync(async db =>
            {
                await EmployeeReadAccess.EnsureLiveSessionAsync(db);
                AccessGuard.RequireAdmin();
                return await action(db);
            });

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
