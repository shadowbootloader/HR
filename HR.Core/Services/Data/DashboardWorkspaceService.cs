using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Org;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    /// <summary>
    /// منطق صفحه داشبورد: تجمیع داده زنده از سرویس‌های موجود با رعایت نشست و محدوده نقش.
    /// هیچ عدد ساختگی یا دادهٔ نمایشی تولید نمی‌شود.
    /// </summary>
    public sealed class DashboardWorkspaceService
    {
        public const int SnapshotTake = 6;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public DashboardWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanViewGovernance
            => AuthSession.Current != null
                && (PermissionRuntime.Has(PermissionKeys.CareerDevelopmentRead) || EmployeeReadAccess.IsSelfScoped);

        public async Task<DashboardWorkspaceSnapshot> LoadWorkspaceAsync(DateTime? today = null)
        {
            AccessGuard.RequireAuthenticated();
            var day = (today ?? DateTime.Today).Date;

            using var employees = new EmployeeService(_factory);
            using var departments = new DepartmentService(_factory);
            var positions = new OrgPositionService(_factory);
            var projects = new ProjectService(_factory);
            var cycles = new EvaluationCycleService(_factory);
            using var competencies = new CompetencyService(_factory);
            var governance = new GovernanceAndIdpService(_factory);

            var employeeRows = await employees.GetDashboardRosterAsync();
            var departmentRows = await departments.GetAllAsync(onlyActive: true);
            var positionRows = await positions.ListAsync();
            var projectRows = await projects.ListAsync();
            var cycleRows = await cycles.ListCyclesAsync(includeInactive: true);
            var competencyRows = await competencies.ListAsync();

            var activeEmployees = employeeRows
                .Where(employee => IsActiveEmployee(employee, day))
                .ToList();
            var activeProjects = projectRows
                .Where(project => string.Equals(project.Status, ProjectStatuses.Active, StringComparison.Ordinal))
                .OrderByDescending(project => project.ProgressPercent)
                .ThenBy(project => project.Title)
                .ToList();
            var visibleCycles = cycleRows
                .Where(cycle => cycle.Status is EvaluationCycleStatuses.Active or EvaluationCycleStatuses.Planned)
                .OrderByDescending(cycle => cycle.Status == EvaluationCycleStatuses.Active)
                .ThenBy(cycle => cycle.StartDate)
                .ThenBy(cycle => cycle.Title)
                .ToList();
            var activeCycle = visibleCycles.FirstOrDefault(cycle => cycle.Status == EvaluationCycleStatuses.Active);

            var canViewGovernance = CanViewGovernance;
            var pendingAppeals = 0;
            var activeIdps = 0;
            if (canViewGovernance)
            {
                var appeals = await governance.ListAppealsAsync();
                pendingAppeals = appeals.Count(item => !AppealStatuses.IsResolved(item.Status));
                var plans = await governance.ListIdpsAsync();
                activeIdps = plans.Count(item => item.Status == IdpStatuses.Active);
            }

            var departmentNames = departmentRows.ToDictionary(item => item.DepartmentId, item => item.Title);
            var employeesByDepartment = activeEmployees
                .Where(item => item.Supplement?.DepartmentId != null)
                .GroupBy(item => item.Supplement!.DepartmentId!.Value)
                .ToDictionary(group => group.Key, group => group.Count());
            var positionsByDepartment = positionRows
                .GroupBy(item => item.DepartmentId)
                .ToDictionary(group => group.Key, group => group.ToList());
            var maxEmployees = Math.Max(1, employeesByDepartment.Values.DefaultIfEmpty(0).Max());

            var distribution = departmentRows
                .Select(department =>
                {
                    employeesByDepartment.TryGetValue(department.DepartmentId, out var count);
                    positionsByDepartment.TryGetValue(department.DepartmentId, out var seats);
                    var positionCount = seats?.Count ?? 0;
                    var vacant = seats?.Count(item => item.IsVacant) ?? 0;
                    return new DashboardDepartmentRow
                    {
                        DepartmentId = department.DepartmentId,
                        Name = department.Title,
                        EmployeeCount = count,
                        PositionCount = positionCount,
                        VacantCount = vacant,
                        Meta = DashboardUiLabels.ToPersianDigits(count) + " نفر · "
                            + DashboardUiLabels.ToPersianDigits(vacant) + " جایگاه خالی",
                        SharePercent = Math.Round(count * 100.0 / maxEmployees, 1)
                    };
                })
                .OrderByDescending(item => item.EmployeeCount)
                .ThenBy(item => item.Name)
                .ToList();

            var current = AuthSession.Current;
            return new DashboardWorkspaceSnapshot
            {
                RoleLabel = string.IsNullOrWhiteSpace(current?.RoleLabel) ? "کاربر سامانه" : current!.RoleLabel,
                CycleBadge = activeCycle == null
                    ? DashboardUiLabels.NoActiveCycle
                    : activeCycle.Title,
                ActiveEmployeeCount = activeEmployees.Count,
                DepartmentCount = departmentRows.Count,
                OrgPositionCount = positionRows.Count,
                VacantSeatCount = positionRows.Count(item => item.IsVacant),
                ActiveProjectCount = activeProjects.Count,
                ActiveEvaluationCycleCount = cycleRows.Count(cycle => cycle.Status == EvaluationCycleStatuses.Active),
                CompetencyCatalogCount = competencyRows.Count,
                CanViewGovernance = canViewGovernance,
                PendingAppealCount = pendingAppeals,
                ActiveIdpCount = activeIdps,
                GovernanceSummary = canViewGovernance
                    ? DashboardUiLabels.ToPersianDigits(pendingAppeals) + " اعتراض باز · "
                        + DashboardUiLabels.ToPersianDigits(activeIdps) + " برنامه توسعه فعال"
                    : DashboardUiLabels.GovernanceHidden,
                ProjectsAreEmpty = activeProjects.Count == 0,
                CyclesAreEmpty = visibleCycles.Count == 0,
                DepartmentsAreEmpty = departmentRows.Count == 0,
                ActiveProjects = activeProjects.Take(SnapshotTake).Select(project => ToProjectRow(project, departmentNames)).ToList(),
                EvaluationCycles = visibleCycles.Take(SnapshotTake).Select(ToCycleRow).ToList(),
                DepartmentDistribution = distribution
            };
        }

        private static bool IsActiveEmployee(Employee employee, DateTime today)
        {
            if (employee.IsDeleted)
                return false;
            var endDate = employee.Supplement?.EndDate;
            return endDate == null || endDate.Value.Date >= today.Date;
        }

        private static DashboardProjectRow ToProjectRow(Project project, IReadOnlyDictionary<short, string> departmentNames)
        {
            var department = project.DepartmentId is short id && departmentNames.TryGetValue(id, out var name)
                ? name
                : DashboardUiLabels.Unassigned;
            return new DashboardProjectRow
            {
                Id = project.Id,
                Code = project.Code,
                Title = project.Title,
                StatusLabel = DashboardUiLabels.ProjectStatus(project.Status),
                ProgressPercent = project.ProgressPercent,
                ProgressLabel = DashboardUiLabels.ToPersianDigits(project.ProgressPercent) + "٪",
                DepartmentName = department,
                Meta = project.Code + " · " + department
            };
        }

        private static DashboardCycleRow ToCycleRow(EvaluationCycleRecord cycle)
            => new()
            {
                Id = cycle.Id,
                Code = cycle.Code,
                Title = cycle.Title,
                StatusLabel = DashboardUiLabels.CycleStatus(cycle.Status),
                DateRange = DashboardUiLabels.FormatDate(cycle.StartDate) + " تا " + DashboardUiLabels.FormatDate(cycle.EndDate),
                IsActive = cycle.Status == EvaluationCycleStatuses.Active
            };
    }
}
