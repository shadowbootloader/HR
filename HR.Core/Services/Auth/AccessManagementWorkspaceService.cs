using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Auth
{
    public sealed class AccessRoleMatrixRow
    {
        public string PermissionKey { get; init; } = string.Empty;
        public string ModuleTitle { get; init; } = string.Empty;
        public string PersianTitle { get; init; } = string.Empty;
        public Dictionary<string, bool> Grants { get; init; } = new(StringComparer.Ordinal);
    }

    public sealed class AccessUserOption
    {
        public Guid UserId { get; init; }
        public string Label { get; init; } = string.Empty;
        public string RoleLabel { get; init; } = string.Empty;
    }

    public sealed class AccessUserPreview
    {
        public Guid UserId { get; init; }
        public string PanelLabel { get; init; } = string.Empty;
        public IReadOnlyList<string> SidebarItems { get; init; } = Array.Empty<string>();
        public IReadOnlyList<EffectivePermission> Permissions { get; init; } = Array.Empty<EffectivePermission>();
    }

    public sealed class AccessAuditRow
    {
        public string WhenLabel { get; init; } = string.Empty;
        public string ActorName { get; init; } = string.Empty;
        public string TargetLabel { get; init; } = string.Empty;
        public string PermissionTitle { get; init; } = string.Empty;
        public string ChangeLabel { get; init; } = string.Empty;
    }

    /// <summary>
    /// منطق صفحه مدیریت دسترسی‌ها. هر عملیات زمینه را از کارخانه می‌سازد.
    /// </summary>
    public sealed class AccessManagementWorkspaceService
    {
        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly PermissionService _permissions;

        public AccessManagementWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _permissions = new PermissionService(factory);
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.UsersAndAccessManage);

        public async Task<IReadOnlyList<AccessRoleMatrixRow>> LoadRoleMatrixAsync()
        {
            AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage);
            await _permissions.EnsureReadyAsync();
            var byRole = new Dictionary<string, IReadOnlyDictionary<string, bool>>(StringComparer.Ordinal);
            foreach (var role in AppRoles.All)
                byRole[role] = await _permissions.GetRoleMatrixAsync(role);

            return PermissionKeys.All.Select(key => new AccessRoleMatrixRow
            {
                PermissionKey = key,
                ModuleTitle = PermissionKeys.ModuleTitle(key),
                PersianTitle = PermissionKeys.PersianTitle(key),
                Grants = AppRoles.All.ToDictionary(role => role, role => byRole[role][key], StringComparer.Ordinal)
            }).ToList();
        }

        public Task SetRoleGrantAsync(string roleName, string permissionKey, bool granted)
            => _permissions.SetRoleGrantAsync(roleName, permissionKey, granted);

        public async Task<IReadOnlyList<AccessUserOption>> LoadUsersAsync()
        {
            var users = await _permissions.ListUsersAsync();
            return users.Select(user => new AccessUserOption
            {
                UserId = user.AppUserId,
                Label = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName + " (" + user.Username + ")",
                RoleLabel = string.Join("، ", user.Roles.Select(link => AppRoles.PersianName(link.Role.Name)))
            }).ToList();
        }

        public async Task<AccessUserPreview> PreviewUserAsync(Guid userId)
        {
            AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage);
            var resolved = await _permissions.ResolveUserAsync(userId);
            await using var db = await _factory.CreateDbContextAsync();
            var user = await db.AppUsers.Include(item => item.Roles).ThenInclude(link => link.Role)
                .AsNoTracking()
                .FirstAsync(item => item.AppUserId == userId);
            var roles = user.Roles.Select(link => link.Role.Name).ToArray();
            bool Has(string key) => resolved.Any(item => item.PermissionKey == key && item.Allowed);
            var panel = PermissionCatalog.ClassifyPanel(roles, Has);
            var sidebar = PermissionCatalog.SidebarFor(Has);
            return new AccessUserPreview
            {
                UserId = userId,
                PanelLabel = PermissionCatalog.PanelLabel(panel),
                SidebarItems = VisibleSidebarLabels(sidebar),
                Permissions = resolved
            };
        }

        public Task SetUserOverrideAsync(Guid userId, string permissionKey, string effect)
            => _permissions.SetUserOverrideAsync(userId, permissionKey, effect);

        public Task ResetUserOverridesAsync(Guid userId)
            => _permissions.ResetUserOverridesAsync(userId);

        public async Task<IReadOnlyList<AccessAuditRow>> LoadAuditAsync()
        {
            var logs = await _permissions.ListAuditAsync();
            return logs.Select(item => new AccessAuditRow
            {
                WhenLabel = item.OccurredAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm"),
                ActorName = item.ActorName,
                TargetLabel = item.TargetKind == PermissionAuditTargets.Role
                    ? "نقش " + AppRoles.PersianName(item.TargetKey)
                    : "کاربر " + item.TargetKey,
                PermissionTitle = item.PermissionKey == "*" ? "بازنشانی استثناها" : PermissionKeys.PersianTitle(item.PermissionKey),
                ChangeLabel = item.OldValue + " ← " + item.NewValue
            }).ToList();
        }

        public static IReadOnlyList<string> VisibleSidebarLabels(SidebarItemVisibility sidebar)
        {
            var items = new List<string>();
            if (sidebar.Dashboard) items.Add("داشبورد");
            if (sidebar.Assessments) items.Add("آزمون‌ها");
            if (sidebar.EvaluationCycles) items.Add("چرخه‌های ارزیابی");
            if (sidebar.Employees) items.Add("پرسنل");
            if (sidebar.Users) items.Add("کاربران");
            if (sidebar.AccessManagement) items.Add("مدیریت دسترسی‌ها");
            if (sidebar.OrgChart) items.Add("چارت سازمانی");
            if (sidebar.Departments) items.Add("دپارتمان‌ها");
            if (sidebar.JobProfiles) items.Add("شناسنامه شغل");
            if (sidebar.Projects) items.Add("پروژه‌ها");
            if (sidebar.Recommendations) items.Add("پیشنهادها");
            if (sidebar.Career) items.Add("توسعه شغلی");
            if (sidebar.Reports) items.Add("گزارش‌ها");
            if (sidebar.Compensation) items.Add("حقوق و مزایا");
            if (sidebar.AiWorkspace) items.Add("هوش مصنوعی");
            if (sidebar.Settings) items.Add("تنظیمات");
            return items;
        }
    }
}
