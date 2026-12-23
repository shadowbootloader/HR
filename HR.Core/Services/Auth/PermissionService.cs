using HR.Data;
using HR.Data.Entities;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Auth
{
    public sealed class EffectivePermission
    {
        public string PermissionKey { get; init; } = string.Empty;
        public bool Allowed { get; init; }
        public string Source { get; init; } = string.Empty;
        public string OverrideEffect { get; init; } = PermissionOverrideEffects.Inherit;
        public string PersianTitle { get; init; } = string.Empty;
        public string ModuleTitle { get; init; } = string.Empty;
    }

    public interface IPermissionService
    {
        Task EnsureReadyAsync(CancellationToken cancellationToken = default);
        Task LoadCurrentAsync(CancellationToken cancellationToken = default);
        Task<bool> HasAsync(Guid userId, string permissionKey, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<EffectivePermission>> ResolveUserAsync(Guid userId, CancellationToken cancellationToken = default);
        Task<IReadOnlyDictionary<string, bool>> GetRoleMatrixAsync(string roleName, CancellationToken cancellationToken = default);
        Task SetRoleGrantAsync(string roleName, string permissionKey, bool granted, CancellationToken cancellationToken = default);
        Task SetUserOverrideAsync(Guid userId, string permissionKey, string effect, CancellationToken cancellationToken = default);
        Task ResetUserOverridesAsync(Guid userId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<PermissionAuditLog>> ListAuditAsync(int take = 200, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<AppUser>> ListUsersAsync(CancellationToken cancellationToken = default);
    }

    public sealed class PermissionService : IPermissionService
    {
        public const string DeniedMessage = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
        public const string LastAdminManageMessage = "نمی‌توان مجوز مدیریت کاربران و دسترسی‌ها را از آخرین مدیر فعال گرفت.";
        public const string AdminRoleManageLockedMessage = "نقش مدیر باید همیشه مدیریت کاربران و دسترسی‌ها را داشته باشد.";
        public const string UnknownPermissionMessage = "کلید مجوز نامعتبر است.";
        public const string UnknownRoleMessage = "نقش نامعتبر است.";
        public const string UnknownUserMessage = "کاربر پیدا نشد.";
        public const string InvalidOverrideMessage = "وضعیت استثنا باید ارث‌بری، مجاز یا غیرمجاز باشد.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public PermissionService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task EnsureReadyAsync(CancellationToken cancellationToken = default)
        {
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await PermissionSchema.EnsureAsync(db, cancellationToken);
        }

        public async Task LoadCurrentAsync(CancellationToken cancellationToken = default)
        {
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await LoadCurrentFromContextAsync(db, cancellationToken);
        }

        public static async Task LoadCurrentFromContextAsync(PersonnelDbContext db, CancellationToken cancellationToken = default)
        {
            var current = AuthSession.Current;
            if (current == null)
            {
                PermissionRuntime.Clear();
                return;
            }

            await PermissionSchema.EnsureAsync(db, cancellationToken);
            if (current.UserId == Guid.Empty)
            {
                var fallback = PermissionKeys.All.Where(key => PermissionCatalog.RoleDefaultAllows(current.Roles, key)).ToArray();
                PermissionRuntime.Replace(Guid.Empty, fallback, AppRoles.CanManageUsers(current.Roles));
                return;
            }

            var (resolved, lastAdmin) = await ResolveUserFromContextAsync(db, current.UserId, cancellationToken);
            PermissionRuntime.Replace(
                current.UserId,
                resolved.Where(item => item.Allowed).Select(item => item.PermissionKey),
                lastAdmin);
        }

        internal static async Task LoadCurrentFromKnownUserAsync(
            PersonnelDbContext db,
            AppUser user,
            CancellationToken cancellationToken = default)
        {
            var current = AuthSession.Current;
            if (current == null)
            {
                PermissionRuntime.Clear();
                return;
            }

            await PermissionSchema.EnsureAsync(db, cancellationToken);
            if (current.UserId == Guid.Empty)
            {
                var fallback = PermissionKeys.All.Where(key => PermissionCatalog.RoleDefaultAllows(current.Roles, key)).ToArray();
                PermissionRuntime.Replace(Guid.Empty, fallback, AppRoles.CanManageUsers(current.Roles));
                return;
            }

            var (resolved, lastAdmin) = await ResolveKnownUserAsync(db, user, cancellationToken);
            PermissionRuntime.Replace(
                current.UserId,
                resolved.Where(item => item.Allowed).Select(item => item.PermissionKey),
                lastAdmin);
        }

        public async Task<bool> HasAsync(Guid userId, string permissionKey, CancellationToken cancellationToken = default)
        {
            var resolved = await ResolveUserAsync(userId, cancellationToken);
            return resolved.Any(item => item.PermissionKey == permissionKey && item.Allowed);
        }

        public async Task<IReadOnlyList<EffectivePermission>> ResolveUserAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await PermissionSchema.EnsureAsync(db, cancellationToken);
            var (resolved, _) = await ResolveUserFromContextAsync(db, userId, cancellationToken);
            return resolved;
        }

        private static async Task<(IReadOnlyList<EffectivePermission> Items, bool LastAdmin)> ResolveUserFromContextAsync(
            PersonnelDbContext db,
            Guid userId,
            CancellationToken cancellationToken)
        {
            var user = await db.AppUsers
                .Include(item => item.Roles).ThenInclude(link => link.Role)
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.AppUserId == userId, cancellationToken)
                ?? throw new InvalidOperationException(UnknownUserMessage);

            return await ResolveKnownUserAsync(db, user, cancellationToken);
        }

        private static async Task<(IReadOnlyList<EffectivePermission> Items, bool LastAdmin)> ResolveKnownUserAsync(
            PersonnelDbContext db,
            AppUser user,
            CancellationToken cancellationToken)
        {
            var roles = user.Roles.Select(link => link.Role.Name).Where(name => !string.IsNullOrWhiteSpace(name)).ToArray();
            var rules = await db.RolePermissionRules.AsNoTracking().ToListAsync(cancellationToken);
            var overrides = await db.UserPermissionOverrides.AsNoTracking()
                .Where(item => item.AppUserId == user.AppUserId)
                .ToListAsync(cancellationToken);
            var lastAdmin = user.IsActive && await IsLastActiveAdminCoreAsync(db, user.AppUserId, roles, cancellationToken);

            var items = PermissionKeys.All.Select(key => ResolveOne(key, roles, rules, overrides, lastAdmin)).ToList();
            return (items, lastAdmin);
        }

        public async Task<IReadOnlyDictionary<string, bool>> GetRoleMatrixAsync(string roleName, CancellationToken cancellationToken = default)
        {
            EnsureKnownRole(roleName);
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await PermissionSchema.EnsureAsync(db, cancellationToken);
            var rows = await db.RolePermissionRules.AsNoTracking()
                .Where(item => item.RoleName == roleName)
                .ToListAsync(cancellationToken);
            var map = PermissionKeys.All.ToDictionary(key => key, key => PermissionCatalog.RoleDefaultAllows(new[] { roleName }, key), StringComparer.Ordinal);
            foreach (var row in rows)
                map[row.PermissionKey] = row.IsGranted;
            if (roleName == AppRoles.Admin)
                map[PermissionKeys.UsersAndAccessManage] = true;
            return map;
        }

        public async Task SetRoleGrantAsync(string roleName, string permissionKey, bool granted, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage);
            EnsureKnownRole(roleName);
            EnsureKnownPermission(permissionKey);

            if (roleName == AppRoles.Admin && permissionKey == PermissionKeys.UsersAndAccessManage && !granted)
                throw new InvalidOperationException(AdminRoleManageLockedMessage);

            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await PermissionSchema.EnsureAsync(db, cancellationToken);

            var row = await db.RolePermissionRules
                .FirstOrDefaultAsync(item => item.RoleName == roleName && item.PermissionKey == permissionKey, cancellationToken);
            var old = row?.IsGranted ?? PermissionCatalog.RoleDefaultAllows(new[] { roleName }, permissionKey);
            if (row == null)
            {
                row = new RolePermissionRule
                {
                    Id = Guid.NewGuid(),
                    RoleName = roleName,
                    PermissionKey = permissionKey
                };
                db.RolePermissionRules.Add(row);
            }

            row.IsGranted = granted;
            row.UpdatedAt = DateTime.UtcNow;
            row.UpdatedBy = AuthSession.ActorName;
            db.PermissionAuditLogs.Add(NewAudit(PermissionAuditTargets.Role, roleName, permissionKey, GrantLabel(old), GrantLabel(granted)));
            await db.SaveChangesAsync(cancellationToken);
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Category = "Auth.Permission",
                Operation = "SetRoleGrant",
                EntityType = "RolePermissionRule",
                EntityId = roleName,
                Outcome = "success",
                Context = new Dictionary<string, string>
                {
                    ["permissionKey"] = permissionKey,
                    ["granted"] = granted ? "true" : "false"
                }
            });
            await LoadCurrentAsync(cancellationToken);
        }

        public async Task SetUserOverrideAsync(Guid userId, string permissionKey, string effect, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage);
            EnsureKnownPermission(permissionKey);
            effect = NormalizeEffect(effect);

            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await PermissionSchema.EnsureAsync(db, cancellationToken);

            var user = await db.AppUsers
                .Include(item => item.Roles).ThenInclude(link => link.Role)
                .FirstOrDefaultAsync(item => item.AppUserId == userId, cancellationToken)
                ?? throw new InvalidOperationException(UnknownUserMessage);

            if (permissionKey == PermissionKeys.UsersAndAccessManage
                && effect == PermissionOverrideEffects.Deny
                && await IsLastActiveAdminCoreAsync(db, userId, user.Roles.Select(link => link.Role.Name), cancellationToken))
            {
                throw new InvalidOperationException(LastAdminManageMessage);
            }

            var row = await db.UserPermissionOverrides
                .FirstOrDefaultAsync(item => item.AppUserId == userId && item.PermissionKey == permissionKey, cancellationToken);
            var old = row?.Effect ?? PermissionOverrideEffects.Inherit;

            if (effect == PermissionOverrideEffects.Inherit)
            {
                if (row != null)
                    db.UserPermissionOverrides.Remove(row);
            }
            else if (row == null)
            {
                db.UserPermissionOverrides.Add(new UserPermissionOverride
                {
                    Id = Guid.NewGuid(),
                    AppUserId = userId,
                    PermissionKey = permissionKey,
                    Effect = effect,
                    UpdatedAt = DateTime.UtcNow,
                    UpdatedBy = AuthSession.ActorName
                });
            }
            else
            {
                row.Effect = effect;
                row.UpdatedAt = DateTime.UtcNow;
                row.UpdatedBy = AuthSession.ActorName;
            }

            db.PermissionAuditLogs.Add(NewAudit(PermissionAuditTargets.User, userId.ToString("D"), permissionKey, old, effect));
            await db.SaveChangesAsync(cancellationToken);
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Category = "Auth.Permission",
                Operation = "SetUserOverride",
                EntityType = "UserPermissionOverride",
                EntityId = userId.ToString("D"),
                Outcome = "success",
                Context = new Dictionary<string, string>
                {
                    ["permissionKey"] = permissionKey,
                    ["effect"] = effect
                }
            });
            await LoadCurrentAsync(cancellationToken);
        }

        public async Task ResetUserOverridesAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage);
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await PermissionSchema.EnsureAsync(db, cancellationToken);

            var rows = await db.UserPermissionOverrides.Where(item => item.AppUserId == userId).ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                db.PermissionAuditLogs.Add(NewAudit(
                    PermissionAuditTargets.User,
                    userId.ToString("D"),
                    row.PermissionKey,
                    row.Effect,
                    PermissionOverrideEffects.Inherit));
            }

            db.UserPermissionOverrides.RemoveRange(rows);
            db.PermissionAuditLogs.Add(NewAudit(
                PermissionAuditTargets.User,
                userId.ToString("D"),
                "*",
                rows.Count.ToString(),
                "Reset"));
            await db.SaveChangesAsync(cancellationToken);
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Category = "Auth.Permission",
                Operation = "ResetUserOverrides",
                EntityType = "UserPermissionOverride",
                EntityId = userId.ToString("D"),
                Outcome = "success"
            });
            await LoadCurrentAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<PermissionAuditLog>> ListAuditAsync(int take = 200, CancellationToken cancellationToken = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage);
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await PermissionSchema.EnsureAsync(db, cancellationToken);
            return await db.PermissionAuditLogs.AsNoTracking()
                .OrderByDescending(item => item.OccurredAt)
                .Take(Math.Clamp(take, 1, 500))
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<AppUser>> ListUsersAsync(CancellationToken cancellationToken = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage);
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            return await db.AppUsers
                .Include(item => item.Roles).ThenInclude(link => link.Role)
                .AsNoTracking()
                .OrderBy(item => item.Username)
                .ToListAsync(cancellationToken);
        }

        internal static EffectivePermission ResolveOne(
            string key,
            IReadOnlyCollection<string> roles,
            IReadOnlyCollection<RolePermissionRule> rules,
            IReadOnlyCollection<UserPermissionOverride> overrides,
            bool lastAdminSafety)
        {
            if (lastAdminSafety && key == PermissionKeys.UsersAndAccessManage)
            {
                return new EffectivePermission
                {
                    PermissionKey = key,
                    Allowed = true,
                    Source = "ایمنی آخرین مدیر",
                    OverrideEffect = PermissionOverrideEffects.Inherit,
                    PersianTitle = PermissionKeys.PersianTitle(key),
                    ModuleTitle = PermissionKeys.ModuleTitle(key)
                };
            }

            var ov = overrides.FirstOrDefault(item => item.PermissionKey == key);
            if (ov != null && ov.Effect == PermissionOverrideEffects.Deny)
            {
                return Result(key, false, "استثنای دستی", ov.Effect);
            }

            if (ov != null && ov.Effect == PermissionOverrideEffects.Allow)
            {
                return Result(key, true, "استثنای دستی", ov.Effect);
            }

            var roleRows = rules.Where(item => roles.Contains(item.RoleName) && item.PermissionKey == key).ToList();
            bool allowed;
            if (roleRows.Count > 0)
                allowed = roleRows.Any(item => item.IsGranted);
            else
                allowed = PermissionCatalog.RoleDefaultAllows(roles, key);

            return Result(key, allowed, "پیش‌فرض نقش", PermissionOverrideEffects.Inherit);
        }

        private static async Task<bool> IsLastActiveAdminAsync(PersonnelDbContext db, Guid userId, CancellationToken cancellationToken)
        {
            var user = await db.AppUsers.Include(item => item.Roles).ThenInclude(link => link.Role)
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.AppUserId == userId, cancellationToken);
            if (user == null || !user.IsActive)
                return false;
            return await IsLastActiveAdminCoreAsync(db, userId, user.Roles.Select(link => link.Role.Name), cancellationToken);
        }

        private static async Task<bool> IsLastActiveAdminCoreAsync(
            PersonnelDbContext db,
            Guid userId,
            IEnumerable<string> roles,
            CancellationToken cancellationToken)
        {
            if (!AppRoles.CanManageUsers(roles))
                return false;

            var activeAdmins = await db.AppUsers
                .Where(item => item.IsActive && item.Roles.Any(link => link.Role.Name == AppRoles.Admin))
                .Select(item => item.AppUserId)
                .ToListAsync(cancellationToken);
            return activeAdmins.Count == 1 && activeAdmins[0] == userId;
        }

        private static EffectivePermission Result(string key, bool allowed, string source, string effect) => new()
        {
            PermissionKey = key,
            Allowed = allowed,
            Source = source,
            OverrideEffect = effect,
            PersianTitle = PermissionKeys.PersianTitle(key),
            ModuleTitle = PermissionKeys.ModuleTitle(key)
        };

        private static PermissionAuditLog NewAudit(string kind, string target, string key, string oldValue, string newValue) => new()
        {
            Id = Guid.NewGuid(),
            ActorUserId = AuthSession.Current?.UserId == Guid.Empty ? null : AuthSession.Current?.UserId,
            ActorName = AuthSession.ActorName,
            TargetKind = kind,
            TargetKey = target,
            PermissionKey = key,
            OldValue = oldValue,
            NewValue = newValue,
            OccurredAt = DateTime.UtcNow
        };

        private static void EnsureKnownPermission(string key)
        {
            if (!PermissionKeys.IsKnown(key))
                throw new InvalidOperationException(UnknownPermissionMessage);
        }

        private static void EnsureKnownRole(string role)
        {
            if (!AppRoles.All.Contains(role, StringComparer.Ordinal))
                throw new InvalidOperationException(UnknownRoleMessage);
        }

        private static string NormalizeEffect(string effect)
        {
            if (string.Equals(effect, PermissionOverrideEffects.Allow, StringComparison.OrdinalIgnoreCase))
                return PermissionOverrideEffects.Allow;
            if (string.Equals(effect, PermissionOverrideEffects.Deny, StringComparison.OrdinalIgnoreCase))
                return PermissionOverrideEffects.Deny;
            if (string.Equals(effect, PermissionOverrideEffects.Inherit, StringComparison.OrdinalIgnoreCase))
                return PermissionOverrideEffects.Inherit;
            throw new InvalidOperationException(InvalidOverrideMessage);
        }

        private static string GrantLabel(bool granted) => granted ? "Allow" : "Deny";
    }
}
