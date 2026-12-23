using HR.Data;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Projects
{
    /// <summary>
    /// پروژه‌های صفحه کارمند. مجوز Projects.Read و خواندن پرونده (از جمله خودمحدودسازی)
    /// اینجا اعمال می‌شود. <see cref="ProjectService.GetEmployeeProjectsAsync"/> دست نخورده می‌ماند.
    /// </summary>
    public sealed class EmployeeProjectsService
    {
        public const string ProjectsDeniedMessage = "برای مشاهده پروژه‌های این کارمند مجوز مشاهده پروژه‌ها لازم است.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly ProjectService _projects;

        public EmployeeProjectsService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _projects = new ProjectService(factory);
        }

        public async Task<EmployeeProjectsSnapshot> LoadAsync(Guid employeeId)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.ProjectsRead))
            {
                var denied = new UnauthorizedAccessException(ProjectsDeniedMessage);
                HR.Services.Logging.EncryptedAudit.AccessDenied("EmployeeProjectsService.ProjectsRead", denied);
                throw denied;
            }

            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (!PermissionRuntime.Has(PermissionKeys.ProjectsRead))
            {
                var denied = new UnauthorizedAccessException(ProjectsDeniedMessage);
                HR.Services.Logging.EncryptedAudit.AccessDenied("EmployeeProjectsService.ProjectsRead", denied);
                throw denied;
            }

            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            var memberships = await _projects.GetEmployeeProjectsAsync(employeeId, includeInactive: true);
            var managed = await db.Projects.AsNoTracking()
                .Where(item => item.ManagerEmployeeId == employeeId)
                .ToListAsync();

            return new EmployeeProjectsSnapshot
            {
                EmployeeId = employeeId,
                Projects = EmployeeProjectList.Compose(
                    employeeId,
                    memberships.Select(EmployeeProjectList.FromMember),
                    managed),
                CanOpenProject = PermissionRuntime.Has(PermissionKeys.ProjectsRead)
            };
        }
    }
}
