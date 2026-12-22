using System.Globalization;

namespace HR.Services.Auth
{
    /// <summary>
    /// Frozen P0-6 application-lock catalog. Resource names are ASCII constants or a
    /// constant prefix plus <see cref="Guid"/> formatted with <c>ToString("N")</c>.
    /// </summary>
    internal static class AuthLockCatalog
    {
        public const string InitialAdmin = "HR.Auth.InitialAdmin";
        public const string RoleCatalog = "HR.Auth.RoleCatalog";
        public const string LastActiveAdmin = "HR.Auth.LastActiveAdmin";
        public const string AppUserCreate = "HR.Auth.AppUserCreate";
        public const string EmployeePrefix = "HR.Employee.";
        public const string AppUserPrefix = "HR.Auth.AppUser.";

        public const string ModeShared = "Shared";
        public const string ModeExclusive = "Exclusive";

        public const int OrderInitialAdmin = 1;
        public const int OrderRoleCatalog = 2;
        public const int OrderLastActiveAdmin = 3;
        public const int OrderAppUserCreate = 4;
        public const int OrderEmployee = 5;
        public const int OrderAppUser = 6;

        public const int LoginTimeoutMs = 5000;
        public const int EnsureRolesTimeoutMs = 5000;
        public const int DefaultTimeoutMs = 15000;

        public const int OwnedRetryLimit = 3;
        public const int HardDeleteRetryLimit = 3;

        public static string Employee(Guid employeeId)
            => EmployeePrefix + employeeId.ToString("N");

        public static string AppUser(Guid appUserId)
            => AppUserPrefix + appUserId.ToString("N");

        public static int CompareAppUserIds(Guid left, Guid right)
            => left.CompareTo(right);

        public static string FormatTimeout(int timeoutMs)
            => timeoutMs.ToString(CultureInfo.InvariantCulture);
    }

    internal enum AuthLockMode
    {
        Shared,
        Exclusive
    }

    internal readonly record struct AuthLockRequest(
        int Order,
        string Resource,
        AuthLockMode Mode,
        int TimeoutMs,
        Guid? AppUserId = null);
}
