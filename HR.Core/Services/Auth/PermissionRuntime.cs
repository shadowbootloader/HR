namespace HR.Services.Auth
{
    /// <summary>
    /// حافظه نشست برای مجوزهای مؤثر. اگر بارگذاری نشده باشد از پیش‌فرض نقش استفاده می‌شود
    /// تا آزمون‌های آفلاین بدون پایگاه همان رفتار قبلی را داشته باشند.
    /// </summary>
    public static class PermissionRuntime
    {
        private static readonly object Gate = new();
        private static Guid? _userId;
        private static HashSet<string>? _granted;
        private static bool _lastAdminSafety;

        public static bool IsLoaded
        {
            get
            {
                lock (Gate)
                    return _granted != null;
            }
        }

        public static void Replace(Guid userId, IEnumerable<string> granted, bool lastAdminSafety)
        {
            lock (Gate)
            {
                _userId = userId;
                _granted = new HashSet<string>(granted, StringComparer.Ordinal);
                _lastAdminSafety = lastAdminSafety;
            }
        }

        public static void Clear()
        {
            lock (Gate)
            {
                _userId = null;
                _granted = null;
                _lastAdminSafety = false;
            }
        }

        public static bool Has(string permissionKey)
        {
            var current = AuthSession.Current;
            if (current == null || string.IsNullOrWhiteSpace(permissionKey))
                return false;

            lock (Gate)
            {
                if (_granted != null && (_userId == null || _userId == current.UserId || current.UserId == Guid.Empty))
                {
                    if (_lastAdminSafety && permissionKey == PermissionKeys.UsersAndAccessManage)
                        return true;
                    return _granted.Contains(permissionKey);
                }
            }

            if (permissionKey == PermissionKeys.UsersAndAccessManage && AppRoles.CanManageUsers(current.Roles))
                return true;

            return PermissionCatalog.RoleDefaultAllows(current.Roles, permissionKey);
        }

        public static bool HasAnyWrite()
            => PermissionKeys.All.Any(key => PermissionCatalog.IsWriteKey(key) && Has(key));
    }
}
