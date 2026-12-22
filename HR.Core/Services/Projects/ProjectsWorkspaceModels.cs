using System.Globalization;
using HR.Data.Entities;

namespace HR.Services.Projects
{
    public static class ProjectUiLabels
    {
        public const string AllFilter = "همه";
        public const string Unassigned = "—";

        public static string Status(string? status) => status switch
        {
            ProjectStatuses.Planned => "برنامه‌ریزی‌شده",
            ProjectStatuses.Active => "فعال",
            ProjectStatuses.OnHold => "متوقف",
            ProjectStatuses.Completed => "تکمیل‌شده",
            ProjectStatuses.Cancelled => "بایگانی‌شده",
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string AssignmentStatus(string? status) => status switch
        {
            AssignmentStatuses.Assigned => "اختصاص‌یافته",
            AssignmentStatuses.InProgress => "در حال انجام",
            AssignmentStatuses.Submitted => "ارسال‌شده",
            AssignmentStatuses.Expired => "منقضی",
            AssignmentStatuses.Cancelled => "لغوشده",
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string EvaluationType(string? type) => type switch
        {
            EvaluationTypes.Self => "خودارزیابی",
            EvaluationTypes.Manager => "مدیر",
            EvaluationTypes.Peer => "همکار",
            EvaluationTypes.ThreeSixty => "۳۶۰ درجه",
            EvaluationTypes.TechnicalExam => "آزمون تخصصی",
            _ => string.IsNullOrWhiteSpace(type) ? Unassigned : type
        };

        public static string FormatDate(DateTime? value)
        {
            if (value == null)
                return Unassigned;

            var calendar = new PersianCalendar();
            var date = value.Value;
            return $"{calendar.GetYear(date):0000}/{calendar.GetMonth(date):00}/{calendar.GetDayOfMonth(date):00}";
        }

        public static string FormatScore(double? value)
            => value == null ? Unassigned : value.Value.ToString("0.##", CultureInfo.InvariantCulture);

        public static IReadOnlyList<string> AllowedNextStatuses(string current)
        {
            return current switch
            {
                ProjectStatuses.Planned => new[] { ProjectStatuses.Active, ProjectStatuses.OnHold, ProjectStatuses.Cancelled },
                ProjectStatuses.Active => new[] { ProjectStatuses.OnHold, ProjectStatuses.Completed, ProjectStatuses.Cancelled },
                ProjectStatuses.OnHold => new[] { ProjectStatuses.Active, ProjectStatuses.Completed, ProjectStatuses.Cancelled },
                _ => Array.Empty<string>()
            };
        }
    }

    public sealed class ProjectFormDraft
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public short? DepartmentId { get; set; }
        public Guid? ManagerEmployeeId { get; set; }
        public string Status { get; set; } = ProjectStatuses.Planned;
        public int ProgressPercent { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? PlannedEndDate { get; set; }
        public DateTime? ActualEndDate { get; set; }
    }

    public sealed class ProjectMemberDraft
    {
        public int MemberId { get; set; }
        public Guid EmployeeId { get; set; }
        public string RoleTitle { get; set; } = string.Empty;
        public int AllocationPercent { get; set; } = 100;
        public string? Notes { get; set; }
    }

    public sealed class ProjectRequirementDraft
    {
        public string CompetencyCode { get; set; } = string.Empty;
        public int MinimumScore { get; set; }
        public decimal Weight { get; set; } = 1;
        public bool IsMandatory { get; set; }
    }

    public sealed class ProjectLookupItem
    {
        public string Id { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }

    public sealed class ProjectDepartmentOption
    {
        public short DepartmentId { get; init; }
        public string Title { get; init; } = string.Empty;
    }

    public sealed class ProjectEmployeeOption
    {
        public Guid EmployeeId { get; init; }
        public string FullName { get; init; } = string.Empty;
        public string? DepartmentName { get; init; }
        public string DisplayLabel => string.IsNullOrWhiteSpace(DepartmentName)
            ? FullName
            : FullName + " — " + DepartmentName;
    }

    public sealed class ProjectCompetencyOption
    {
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string DisplayLabel => Title + " (" + Code + ")";
    }

    public sealed class ProjectAssessmentOption
    {
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string DisplayLabel => Title + " (" + Code + ")";
    }

    public sealed class ProjectListFilter
    {
        public string? Status { get; set; }
        public short? DepartmentId { get; set; }
        public Guid? ManagerEmployeeId { get; set; }
        public string? SearchText { get; set; }
    }

    public sealed class ProjectListMetrics
    {
        public int TotalProjects { get; init; }
        public int ActiveProjects { get; init; }
        public int PlannedProjects { get; init; }
        public int OnHoldProjects { get; init; }
        public int CompletedProjects { get; init; }
        public int ArchivedProjects { get; init; }
        public int AssignedMembers { get; init; }
        public int OpenRoleRequirements { get; init; }
        public int OpenRoles { get; init; }
        public double AverageActiveProgress { get; init; }
    }

    public sealed class ProjectListRow
    {
        public int Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public int ProgressPercent { get; init; }
        public string DepartmentName { get; init; } = ProjectUiLabels.Unassigned;
        public string ManagerName { get; init; } = ProjectUiLabels.Unassigned;
        public int ActiveMemberCount { get; init; }
        public int RoleRequirementCount { get; init; }
        public string PlannedEndLabel { get; init; } = ProjectUiLabels.Unassigned;
        public bool IsTerminal { get; init; }
    }

    public sealed class ProjectsListSnapshot
    {
        public bool CanManage { get; init; }
        public ProjectListMetrics Metrics { get; init; } = new();
        public IReadOnlyList<ProjectListRow> Projects { get; init; } = Array.Empty<ProjectListRow>();
        public IReadOnlyList<ProjectDepartmentOption> Departments { get; init; } = Array.Empty<ProjectDepartmentOption>();
        public IReadOnlyList<ProjectEmployeeOption> Managers { get; init; } = Array.Empty<ProjectEmployeeOption>();
        public IReadOnlyList<ProjectEmployeeOption> Employees { get; init; } = Array.Empty<ProjectEmployeeOption>();
    }

    public sealed class ProjectMemberRow
    {
        public int Id { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string RoleTitle { get; init; } = string.Empty;
        public int AllocationPercent { get; init; }
        public string JoinedLabel { get; init; } = string.Empty;
        public string LeftLabel { get; init; } = ProjectUiLabels.Unassigned;
        public bool IsActive { get; init; }
        public string? Notes { get; init; }
    }

    public sealed class ProjectRequirementRow
    {
        public int Id { get; init; }
        public string RoleTitle { get; init; } = string.Empty;
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public int MinimumScore { get; init; }
        public decimal Weight { get; init; }
        public bool IsMandatory { get; init; }
        public string MandatoryLabel => IsMandatory ? "اجباری" : "اختیاری";
    }

    public sealed class ProjectRoleGroup
    {
        public string RoleTitle { get; init; } = string.Empty;
        public int RequirementCount { get; init; }
        public int MandatoryCount { get; init; }
        public IReadOnlyList<ProjectRequirementRow> Requirements { get; init; } = Array.Empty<ProjectRequirementRow>();
    }

    public sealed class ProjectCoverageRow
    {
        public string RoleTitle { get; init; } = string.Empty;
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public int MinimumScore { get; init; }
        public decimal Weight { get; init; }
        public bool IsMandatory { get; init; }
        public string BestTeamScoreLabel { get; init; } = ProjectUiLabels.Unassigned;
        public int CoveringEmployeeCount { get; init; }
        public bool IsCovered { get; init; }
        public string CoverageLabel => IsCovered ? "پوشش داده شده" : "شکاف مهارتی";
        public double Gap { get; init; }
    }

    public sealed class ProjectCandidateRow
    {
        public Guid EmployeeId { get; init; }
        public string RoleTitle { get; init; } = string.Empty;
        public string EmployeeName { get; init; } = string.Empty;
        public string? DepartmentName { get; init; }
        public double WeightedFitScore { get; init; }
        public string FitScoreLabel { get; init; } = string.Empty;
        public bool MeetsAllMandatory { get; init; }
        public string MandatoryLabel => MeetsAllMandatory ? "شرایط اجباری برقرار است" : "کمبود شایستگی اجباری";
        public bool IsAlreadyActiveProjectMember { get; init; }
        public string MembershipLabel => IsAlreadyActiveProjectMember ? "عضو فعلی پروژه" : "قابل تخصیص";
        public string BreakdownSummary { get; init; } = string.Empty;
        public bool CanAssign { get; init; }
    }

    public sealed class ProjectRoleMatchGroup
    {
        public string RoleTitle { get; init; } = string.Empty;
        public IReadOnlyList<ProjectCandidateRow> Candidates { get; init; } = Array.Empty<ProjectCandidateRow>();
    }

    public sealed class ProjectAssignmentRow
    {
        public Guid AssignmentId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string AssessmentTitle { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = string.Empty;
        public string DueDateLabel { get; init; } = string.Empty;
        public bool CanCancel { get; init; }
    }

    public sealed class ProjectAttemptRow
    {
        public Guid AttemptId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string AssessmentTitle { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string ScoreLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string SubmittedLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string EvaluationTypeLabel { get; init; } = string.Empty;
    }

    public sealed class ProjectDetailSnapshot
    {
        public bool CanManage { get; init; }
        public int Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string? Description { get; init; }
        public short? DepartmentId { get; init; }
        public string DepartmentName { get; init; } = ProjectUiLabels.Unassigned;
        public Guid? ManagerEmployeeId { get; init; }
        public string ManagerName { get; init; } = ProjectUiLabels.Unassigned;
        public string Status { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public int ProgressPercent { get; init; }
        public DateTime? StartDate { get; init; }
        public DateTime? PlannedEndDate { get; init; }
        public DateTime? ActualEndDate { get; init; }
        public string StartDateLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string PlannedEndLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string ActualEndLabel { get; init; } = ProjectUiLabels.Unassigned;
        public bool IsTerminal { get; init; }
        public IReadOnlyList<string> AllowedNextStatuses { get; init; } = Array.Empty<string>();
        public int ActiveMemberCount { get; init; }
        public int RoleCount { get; init; }
        public IReadOnlyList<ProjectMemberRow> Members { get; init; } = Array.Empty<ProjectMemberRow>();
        public IReadOnlyList<ProjectRoleGroup> RoleGroups { get; init; } = Array.Empty<ProjectRoleGroup>();
        public IReadOnlyList<ProjectCoverageRow> Coverage { get; init; } = Array.Empty<ProjectCoverageRow>();
        public int CoveredRequirements { get; init; }
        public int UncoveredRequirements { get; init; }
        public double TeamReadinessScore { get; init; }
        public bool MandatoryRequirementsMet { get; init; }
        public IReadOnlyList<ProjectRoleMatchGroup> CandidateMatches { get; init; } = Array.Empty<ProjectRoleMatchGroup>();
        public IReadOnlyList<ProjectAssignmentRow> Assignments { get; init; } = Array.Empty<ProjectAssignmentRow>();
        public IReadOnlyList<ProjectAttemptRow> Attempts { get; init; } = Array.Empty<ProjectAttemptRow>();
        public IReadOnlyList<ProjectDepartmentOption> Departments { get; init; } = Array.Empty<ProjectDepartmentOption>();
        public IReadOnlyList<ProjectEmployeeOption> Employees { get; init; } = Array.Empty<ProjectEmployeeOption>();
        public IReadOnlyList<ProjectCompetencyOption> Competencies { get; init; } = Array.Empty<ProjectCompetencyOption>();
        public IReadOnlyList<ProjectAssessmentOption> Assessments { get; init; } = Array.Empty<ProjectAssessmentOption>();
        public IReadOnlyList<string> ExistingRoleTitles { get; init; } = Array.Empty<string>();
    }
}
