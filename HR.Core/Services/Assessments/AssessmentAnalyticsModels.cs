namespace HR.Services.Assessments
{
    public sealed class EmployeeCompetencyProfile
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public short? DepartmentId { get; init; }
        public string? DepartmentName { get; init; }
        public double? OverallAverageScore { get; init; }
        public int TotalCompletedAttempts { get; init; }
        public IReadOnlyList<EmployeeCompetencyScore> Competencies { get; init; } = Array.Empty<EmployeeCompetencyScore>();
    }

    public sealed class EmployeeCompetencyScore
    {
        public Guid CompetencyId { get; init; }
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public double LatestScore { get; init; }
        public double AverageScore { get; init; }
        public int AttemptCount { get; init; }
        public DateTime LastAssessedAt { get; init; }
    }

    public sealed class RoleCandidateMatch
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public short? DepartmentId { get; init; }
        public string? DepartmentName { get; init; }
        public double WeightedFitScore { get; init; }
        public bool MeetsAllMandatory { get; init; }
        public bool IsAlreadyActiveProjectMember { get; init; }
        public IReadOnlyList<CompetencyMatchBreakdown> CompetencyBreakdowns { get; init; } = Array.Empty<CompetencyMatchBreakdown>();
    }

    public sealed class CompetencyMatchBreakdown
    {
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public double RequiredScore { get; init; }
        public double? ActualScore { get; init; }
        public double Gap { get; init; }
        public decimal Weight { get; init; }
        public bool IsMandatory { get; init; }
        public bool IsMet { get; init; }
    }

    public sealed class ProjectCompetencyCoverage
    {
        public int ProjectId { get; init; }
        public string ProjectCode { get; init; } = string.Empty;
        public string ProjectTitle { get; init; } = string.Empty;
        public int ActiveMemberCount { get; init; }
        public int TotalRequirements { get; init; }
        public int CoveredRequirements { get; init; }
        public int UncoveredRequirements { get; init; }
        public bool MandatoryRequirementsMet { get; init; }
        public double TeamReadinessScore { get; init; }
        public IReadOnlyList<ProjectRequirementCoverageItem> Requirements { get; init; } = Array.Empty<ProjectRequirementCoverageItem>();
    }

    public sealed class ProjectRequirementCoverageItem
    {
        public string RoleTitle { get; init; } = string.Empty;
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public int MinimumScore { get; init; }
        public decimal Weight { get; init; }
        public bool IsMandatory { get; init; }
        public double? BestTeamScore { get; init; }
        public int CoveringEmployeeCount { get; init; }
        public bool IsCovered { get; init; }
        public double Gap { get; init; }
    }

    public sealed class EmployeeComparisonResult
    {
        public IReadOnlyList<string> CompetencyCodes { get; init; } = Array.Empty<string>();
        public IReadOnlyList<EmployeeComparisonEntry> Employees { get; init; } = Array.Empty<EmployeeComparisonEntry>();
    }

    public sealed class EmployeeComparisonEntry
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public short? DepartmentId { get; init; }
        public string? DepartmentName { get; init; }
        public double? OverallAverageScore { get; init; }
        public int TotalCompletedAttempts { get; init; }
        public IReadOnlyDictionary<string, double> CompetencyScores { get; init; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public EmployeeCompetencyProfile Profile { get; init; } = new();
    }

    public sealed class EmployeeScoreTrendPoint
    {
        public Guid AttemptId { get; init; }
        public Guid AssessmentId { get; init; }
        public string AssessmentCode { get; init; } = string.Empty;
        public string AssessmentTitle { get; init; } = string.Empty;
        public DateTime CompletedAt { get; init; }
        public double RawScore { get; init; }
        public double MaxScore { get; init; }
        public double NormalizedScore { get; init; }
        public double? DeltaFromPrevious { get; init; }
    }

    public sealed class DepartmentAssessmentSummary
    {
        public short DepartmentId { get; init; }
        public string DepartmentName { get; init; } = string.Empty;
        public int ActiveEmployeeCount { get; init; }
        public int CompletedAttemptCount { get; init; }
        public double? AverageNormalizedScore { get; init; }
        public int PendingAssignmentCount { get; init; }
        public int OverdueAssignmentCount { get; init; }
        public int ActiveProjectCount { get; init; }
        public double? AverageProjectProgress { get; init; }
    }
}
