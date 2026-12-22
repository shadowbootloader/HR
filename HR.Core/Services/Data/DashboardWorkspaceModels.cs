using HR.Data.Entities;
using HR.Services.Assessments;

namespace HR.Services.Data
{
    public static class DashboardUiLabels
    {
        public const string Unassigned = "—";
        public const string NoActiveCycle = "چرخه فعالی ثبت نشده";
        public const string GovernanceHidden = "خلاصه اعتراض و برنامه توسعه برای این حساب نمایش داده نمی‌شود.";
        public const string ProjectsEmptyTitle = "پروژه فعالی ثبت نشده است";
        public const string ProjectsEmptyHint = "پس از تعریف پروژه فعال، خلاصه پیشرفت اینجا دیده می‌شود.";
        public const string CyclesEmptyTitle = "چرخه ارزیابی فعالی نیست";
        public const string CyclesEmptyHint = "چرخه‌های فعال یا پیش‌رو پس از ثبت در این کارت نمایش داده می‌شوند.";
        public const string DepartmentsEmptyTitle = "دپارتمان فعالی ثبت نشده است";
        public const string DepartmentsEmptyHint = "توزیع نیرو پس از تعریف واحدهای سازمانی نمایش داده می‌شود.";

        public static string ToPersianDigits(int value)
            => CareerDevelopmentUiLabels.ToPersianDigits(value);

        public static string FormatDate(DateTime? value)
            => CareerDevelopmentUiLabels.FormatDate(value);

        public static string ProjectStatus(string? status) => status switch
        {
            ProjectStatuses.Active => "فعال",
            ProjectStatuses.Planned => "برنامه‌ریزی‌شده",
            ProjectStatuses.OnHold => "متوقف",
            ProjectStatuses.Completed => "تکمیل‌شده",
            ProjectStatuses.Cancelled => "لغوشده",
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string CycleStatus(string? status) => status switch
        {
            EvaluationCycleStatuses.Active => "فعال",
            EvaluationCycleStatuses.Planned => "پیش‌رو",
            EvaluationCycleStatuses.Closed => "بسته‌شده",
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };
    }

    public sealed class DashboardProjectRow
    {
        public int Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public int ProgressPercent { get; init; }
        public string ProgressLabel { get; init; } = string.Empty;
        public string DepartmentName { get; init; } = DashboardUiLabels.Unassigned;
        public string Meta { get; init; } = string.Empty;
    }

    public sealed class DashboardCycleRow
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public string DateRange { get; init; } = string.Empty;
        public bool IsActive { get; init; }
    }

    public sealed class DashboardDepartmentRow
    {
        public short DepartmentId { get; init; }
        public string Name { get; init; } = string.Empty;
        public int EmployeeCount { get; init; }
        public int PositionCount { get; init; }
        public int VacantCount { get; init; }
        public string Meta { get; init; } = string.Empty;
        public double SharePercent { get; init; }
    }

    public sealed class DashboardWorkspaceSnapshot
    {
        public string RoleLabel { get; init; } = string.Empty;
        public string CycleBadge { get; init; } = DashboardUiLabels.NoActiveCycle;
        public int ActiveEmployeeCount { get; init; }
        public int DepartmentCount { get; init; }
        public int OrgPositionCount { get; init; }
        public int VacantSeatCount { get; init; }
        public int ActiveProjectCount { get; init; }
        public int ActiveEvaluationCycleCount { get; init; }
        public int CompetencyCatalogCount { get; init; }
        public bool CanViewGovernance { get; init; }
        public int PendingAppealCount { get; init; }
        public int ActiveIdpCount { get; init; }
        public string GovernanceSummary { get; init; } = string.Empty;
        public bool ProjectsAreEmpty { get; init; }
        public bool CyclesAreEmpty { get; init; }
        public bool DepartmentsAreEmpty { get; init; }
        public string ProjectsEmptyTitle { get; init; } = DashboardUiLabels.ProjectsEmptyTitle;
        public string ProjectsEmptyHint { get; init; } = DashboardUiLabels.ProjectsEmptyHint;
        public string CyclesEmptyTitle { get; init; } = DashboardUiLabels.CyclesEmptyTitle;
        public string CyclesEmptyHint { get; init; } = DashboardUiLabels.CyclesEmptyHint;
        public string DepartmentsEmptyTitle { get; init; } = DashboardUiLabels.DepartmentsEmptyTitle;
        public string DepartmentsEmptyHint { get; init; } = DashboardUiLabels.DepartmentsEmptyHint;
        public IReadOnlyList<DashboardProjectRow> ActiveProjects { get; init; } = Array.Empty<DashboardProjectRow>();
        public IReadOnlyList<DashboardCycleRow> EvaluationCycles { get; init; } = Array.Empty<DashboardCycleRow>();
        public IReadOnlyList<DashboardDepartmentRow> DepartmentDistribution { get; init; } = Array.Empty<DashboardDepartmentRow>();
    }
}
