namespace HR.Services.Auth
{
    public enum AppPanelKind
    {
        Manager,
        Specialist,
        Employee
    }

    public sealed class SidebarItemVisibility
    {
        public bool Dashboard { get; init; }
        public bool Assessments { get; init; }
        public bool EvaluationCycles { get; init; }
        public bool Employees { get; init; }
        public bool Users { get; init; }
        public bool AccessManagement { get; init; }
        public bool OrgChart { get; init; }
        public bool Departments { get; init; }
        public bool Projects { get; init; }
        public bool Recommendations { get; init; }
        public bool Career { get; init; }
        public bool Reports { get; init; }
        public bool Compensation { get; init; }
        public bool Settings { get; init; }
        public bool JobProfiles { get; init; }
        public bool AiWorkspace { get; init; }
    }

    /// <summary>
    /// ماتریس پیش‌فرض نقش‌ها و طبقه‌بندی پنل. رفتار فعلی Admin/HR/Viewer حفظ می‌شود.
    /// </summary>
    public static class PermissionCatalog
    {
        public static IReadOnlyDictionary<string, IReadOnlySet<string>> DefaultRoleGrants { get; } =
            new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
            {
                [AppRoles.Admin] = new HashSet<string>(PermissionKeys.All, StringComparer.Ordinal),
                [AppRoles.Hr] = new HashSet<string>(PermissionKeys.All.Where(key =>
                    key != PermissionKeys.UsersAndAccessManage
                    && key != PermissionKeys.DepartmentsApproveChart), StringComparer.Ordinal),
                [AppRoles.DepartmentManager] = new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.DashboardExecutive,
                    PermissionKeys.EmployeesRead,
                    PermissionKeys.DepartmentsRead,
                    PermissionKeys.DepartmentsApproveChart,
                    PermissionKeys.ProjectsRead,
                    PermissionKeys.AssessmentsRead,
                    PermissionKeys.AssessmentsWrite,
                    PermissionKeys.AssessmentsVerifyEvidence,
                    PermissionKeys.EvaluationCyclesRead,
                    PermissionKeys.CompetenciesRead,
                    PermissionKeys.JobProfilesRead,
                    PermissionKeys.KpiReadUnit,
                    PermissionKeys.CareerDevelopmentRead,
                    PermissionKeys.CareerDevelopmentWrite,
                    PermissionKeys.ReportsRead,
                    PermissionKeys.RecommendationsRead
                },
                [AppRoles.Viewer] = ViewerReads(),
                [AppRoles.Employee] = new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.DashboardSelf,
                    PermissionKeys.AssessmentsRead,
                    PermissionKeys.CareerDevelopmentRead,
                    PermissionKeys.CompensationRead,
                    PermissionKeys.KpiReadSelf
                }
            };

        public static bool RoleDefaultAllows(IEnumerable<string>? roles, string permissionKey)
        {
            if (roles == null || string.IsNullOrWhiteSpace(permissionKey))
                return false;

            foreach (var role in roles)
            {
                if (DefaultRoleGrants.TryGetValue(role, out var grants) && grants.Contains(permissionKey))
                    return true;
            }

            return false;
        }

        public static AppPanelKind ClassifyPanel(IEnumerable<string>? roles, Func<string, bool> has)
        {
            if (has(PermissionKeys.UsersAndAccessManage) || AppRoles.CanManageUsers(roles))
                return AppPanelKind.Manager;

            if (AppRoles.CanManagePeople(roles)
                || roles?.Any(role => role == AppRoles.DepartmentManager) == true
                || PermissionKeys.All.Any(key => IsWriteKey(key) && has(key)))
                return AppPanelKind.Specialist;

            return AppPanelKind.Employee;
        }

        public static string PanelLabel(AppPanelKind kind) => kind switch
        {
            AppPanelKind.Manager => "پنل مدیریت",
            AppPanelKind.Specialist => "پنل کارشناس",
            _ => "پنل کاربری"
        };

        public static SidebarItemVisibility SidebarFor(Func<string, bool> has) => new()
        {
            Dashboard = has(PermissionKeys.DashboardExecutive) || has(PermissionKeys.DashboardSelf),
            Assessments = has(PermissionKeys.AssessmentsRead),
            EvaluationCycles = has(PermissionKeys.EvaluationCyclesRead),
            Employees = has(PermissionKeys.EmployeesRead) || has(PermissionKeys.DashboardSelf),
            Users = has(PermissionKeys.UsersAndAccessManage),
            AccessManagement = has(PermissionKeys.UsersAndAccessManage),
            OrgChart = has(PermissionKeys.DepartmentsRead),
            Departments = has(PermissionKeys.DepartmentsRead),
            Projects = has(PermissionKeys.ProjectsRead),
            Recommendations = has(PermissionKeys.RecommendationsRead),
            Career = has(PermissionKeys.CareerDevelopmentRead),
            Reports = has(PermissionKeys.ReportsRead),
            Compensation = has(PermissionKeys.CompensationRead),
            Settings = has(PermissionKeys.CompetenciesRead) || has(PermissionKeys.AiWorkspaceUse) || has(PermissionKeys.UsersAndAccessManage),
            JobProfiles = has(PermissionKeys.JobProfilesRead),
            AiWorkspace = has(PermissionKeys.AiWorkspaceUse) || has(PermissionKeys.AiWorkspaceConfigure)
        };

        public static bool IsWriteKey(string key)
            => key.EndsWith(".Write", StringComparison.Ordinal)
               || key is PermissionKeys.AiWorkspaceConfigure
                   or PermissionKeys.UsersAndAccessManage
                   or PermissionKeys.DepartmentsApproveChart
                   or PermissionKeys.AssessmentsVerifyEvidence
                   or PermissionKeys.KpiRecord
                   or PermissionKeys.KpiVerify
                   or PermissionKeys.EvaluationCyclesFinalize
                   or PermissionKeys.EvaluationCyclesWaive
                   or PermissionKeys.CommitteeDecide
                   or PermissionKeys.CommitteeVote;

        private static HashSet<string> ViewerReads() => new(StringComparer.Ordinal)
        {
            PermissionKeys.DashboardExecutive,
            PermissionKeys.EmployeesRead,
            PermissionKeys.DepartmentsRead,
            PermissionKeys.ProjectsRead,
            PermissionKeys.AssessmentsRead,
            PermissionKeys.EvaluationCyclesRead,
            PermissionKeys.CompetenciesRead,
            PermissionKeys.JobProfilesRead,
            PermissionKeys.CareerDevelopmentRead,
            PermissionKeys.ReportsRead,
            PermissionKeys.ReportsExport,
            PermissionKeys.RecommendationsRead
        };
    }
}
