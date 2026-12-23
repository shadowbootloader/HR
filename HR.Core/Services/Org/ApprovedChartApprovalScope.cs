using HR.Data;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Org
{
    /// <summary>
    /// محدودهٔ تصویب چارت. Admin و نقش‌هایی غیر از مدیر واحد که مجوز دارند محدود نیستند.
    /// مدیر واحد فقط چارت واحد خودش یا زیرمجموعه‌اش را تصویب می‌کند؛ داده از نشست زنده و پایگاه خوانده می‌شود.
    /// </summary>
    public static class ApprovedChartApprovalScope
    {
        public const string UnlinkedEmployeeMessage = "حساب کاربری به هیچ کارمندی وصل نیست؛ تصویب چارت مجاز نیست.";
        public const string OutOfScopeMessage = "مدیر واحد فقط می‌تواند چارت واحد خودش یا واحدهای زیرمجموعه را تصویب کند.";
        public const string MissingDepartmentMessage = "واحد سازمانی یافت نشد.";

        public static bool IsUnrestrictedApprover()
        {
            var current = AuthSession.Current;
            if (current == null)
                return false;
            if (current.Roles.Any(role => role == AppRoles.Admin))
                return true;
            if (current.Roles.Any(role => role == AppRoles.DepartmentManager))
                return false;
            return PermissionRuntime.Has(PermissionKeys.DepartmentsApproveChart);
        }

        public static async Task<bool> CanCurrentUserApproveAsync(
            IDbContextFactory<PersonnelDbContext> factory,
            short departmentId,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(factory);
            if (!PermissionRuntime.Has(PermissionKeys.DepartmentsApproveChart))
                return false;

            await using var db = await factory.CreateDbContextAsync(ct);
            try
            {
                await EnsureCanApproveAsync(db, departmentId, ct);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        public static async Task EnsureCanApproveAsync(PersonnelDbContext db, short departmentId, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsApproveChart);

            var department = await db.Departments.AsNoTracking()
                .FirstOrDefaultAsync(item => item.DepartmentId == departmentId, ct);
            if (department == null)
                throw new InvalidOperationException(MissingDepartmentMessage);

            if (IsUnrestrictedApprover())
                return;

            var employeeId = await LoadLiveLinkedEmployeeIdAsync(db, ct);
            if (employeeId is not Guid linked)
                throw new UnauthorizedAccessException(UnlinkedEmployeeMessage);

            var parents = await db.Departments.AsNoTracking()
                .ToDictionaryAsync(item => item.DepartmentId, item => item.ParentDepartmentId, ct);
            var managers = await db.Departments.AsNoTracking()
                .ToDictionaryAsync(item => item.DepartmentId, item => item.ManagerEmployeeId, ct);

            var seen = new HashSet<short>();
            short? cursor = departmentId;
            while (cursor is short id && seen.Add(id))
            {
                if (managers.TryGetValue(id, out var managerId) && managerId == linked)
                    return;
                if (!parents.TryGetValue(id, out var parent))
                    break;
                cursor = parent;
            }

            throw new UnauthorizedAccessException(OutOfScopeMessage);
        }

        private static async Task<Guid?> LoadLiveLinkedEmployeeIdAsync(PersonnelDbContext db, CancellationToken ct)
        {
            var current = AuthSession.Current;
            if (current == null || current.UserId == Guid.Empty)
                return null;

            var user = await db.AppUsers.AsNoTracking()
                .FirstOrDefaultAsync(item => item.AppUserId == current.UserId, ct);
            if (user == null || !user.IsActive)
                return null;
            return user.EmployeeId;
        }
    }
}
