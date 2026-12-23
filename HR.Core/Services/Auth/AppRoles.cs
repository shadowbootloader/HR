namespace HR.Services.Auth
{
    public static class AppRoles
    {
        public const string Admin = "Admin";
        public const string Hr = "HR";
        public const string Viewer = "Viewer";
        public const string DepartmentManager = "DepartmentManager";
        public const string Employee = "Employee";

        public static readonly string[] All = { Admin, Hr, DepartmentManager, Viewer, Employee };

        public static bool CanManagePeople(IEnumerable<string>? roles)
            => roles?.Any(role => role is Admin or Hr) == true;

        public static bool CanManageUsers(IEnumerable<string>? roles)
            => roles?.Any(role => role == Admin) == true;

        public static bool IsViewer(IEnumerable<string>? roles)
            => roles?.Any(role => role == Viewer) == true;

        public static string PersianName(string role) => role switch
        {
            Admin => "مدیر",
            Hr => "منابع انسانی",
            DepartmentManager => "مدیر دپارتمان",
            Viewer => "بیننده",
            Employee => "کارمند",
            _ => role
        };
    }

    public sealed class CurrentUser
    {
        public Guid UserId { get; init; }
        public string Username { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public Guid? EmployeeId { get; init; }
        public IReadOnlyList<string> Roles { get; init; } = Array.Empty<string>();

        public bool IsAdmin => PermissionRuntime.Has(PermissionKeys.UsersAndAccessManage);
        public bool CanManagePeople => PermissionRuntime.HasAnyWrite()
            || (!PermissionRuntime.IsLoaded && AppRoles.CanManagePeople(Roles));
        public bool IsViewer => AppRoles.IsViewer(Roles);

        public bool Has(string permissionKey) => PermissionRuntime.Has(permissionKey);

        public string RoleLabel => string.Join("، ", Roles.Select(AppRoles.PersianName));

        public string PanelLabel => PermissionCatalog.PanelLabel(
            PermissionCatalog.ClassifyPanel(Roles, PermissionRuntime.Has));
    }

    public static class AuthSession
    {
        public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(30);

        public static CurrentUser? Current { get; private set; }

        public static TimeSpan IdleTimeout { get; set; } = DefaultIdleTimeout;

        public static DateTime? SignedInAtUtc { get; private set; }

        public static DateTime? LastActivityUtc { get; private set; }

        /// <summary>
        /// When true, guarded operations re-read <c>AppUser.IsActive</c> and roles from the store.
        /// Login enables this so a deactivated or downgraded account cannot keep stale privileges.
        /// </summary>
        public static bool StoreRefreshEnabled { get; private set; }

        internal static Func<DateTime> UtcNow { get; set; } = static () => DateTime.UtcNow;

        public static bool IsExpired
        {
            get
            {
                if (Current == null || LastActivityUtc == null)
                    return Current == null;

                return UtcNow() - LastActivityUtc.Value > IdleTimeout;
            }
        }

        public static void SignIn(CurrentUser user)
        {
            Current = user ?? throw new ArgumentNullException(nameof(user));
            var now = UtcNow();
            SignedInAtUtc = now;
            LastActivityUtc = now;
        }

        public static void EnableStoreRefresh() => StoreRefreshEnabled = true;

        public static void Touch()
        {
            if (Current != null)
                LastActivityUtc = UtcNow();
        }

        public static void ReplaceCurrent(CurrentUser user)
        {
            Current = user ?? throw new ArgumentNullException(nameof(user));
        }

        public static void SignOut()
        {
            Current = null;
            SignedInAtUtc = null;
            LastActivityUtc = null;
            StoreRefreshEnabled = false;
            PermissionRuntime.Clear();
        }

        internal static void ResetForTests()
        {
            SignOut();
            IdleTimeout = DefaultIdleTimeout;
            UtcNow = static () => DateTime.UtcNow;
        }

        public static string ActorName
        {
            get
            {
                var current = Current;
                if (current == null) return "کاربر سامانه";
                return string.IsNullOrWhiteSpace(current.DisplayName) ? current.Username : current.DisplayName;
            }
        }
    }

    public static class AccessGuard
    {
        public static void RequireAuthenticated()
            => EmployeeReadAccess.RequireAuthenticated();

        public static void RequirePermission(string permissionKey)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (!PermissionRuntime.Has(permissionKey))
            {
                var denied = permissionKey == PermissionKeys.UsersAndAccessManage
                    ? new UnauthorizedAccessException("فقط مدیر سامانه به این بخش دسترسی دارد.")
                    : new UnauthorizedAccessException(PermissionService.DeniedMessage);
                HR.Services.Logging.EncryptedAudit.AccessDenied("AccessGuard.RequirePermission", denied);
                throw denied;
            }
        }

        public static void RequirePeopleManagement()
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.EmployeesWrite))
            {
                var denied = new UnauthorizedAccessException("برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.");
                HR.Services.Logging.EncryptedAudit.AccessDenied("AccessGuard.RequirePeopleManagement", denied);
                throw denied;
            }
        }

        public static void RequireAdmin()
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.UsersAndAccessManage))
            {
                var denied = new UnauthorizedAccessException("فقط مدیر سامانه به این بخش دسترسی دارد.");
                HR.Services.Logging.EncryptedAudit.AccessDenied("AccessGuard.RequireAdmin", denied);
                throw denied;
            }
        }
    }
}
