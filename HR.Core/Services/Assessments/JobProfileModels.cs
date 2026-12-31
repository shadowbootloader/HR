namespace HR.Services.Assessments
{
    public sealed class JobProfileRecord
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string JobFamily { get; set; } = string.Empty;
        public string CareerTrack { get; set; } = string.Empty;
        public int Level { get; set; }
        public string? Purpose { get; set; }
        public string? Responsibilities { get; set; }
        public string? AuthorityLimits { get; set; }
        public short? DepartmentId { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
        public IReadOnlyList<JobProfileKpiRecord> Kpis { get; set; } = Array.Empty<JobProfileKpiRecord>();
        public IReadOnlyList<JobProfileCompetencyRecord> CompetencyRequirements { get; set; } = Array.Empty<JobProfileCompetencyRecord>();
    }

    public sealed class JobProfileKpiRecord
    {
        public Guid Id { get; set; }
        public Guid JobProfileId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Dimension { get; set; } = string.Empty;
        public decimal WeightPercent { get; set; }
        public bool IsReverseScored { get; set; }
        public decimal TargetValue { get; set; }
        public decimal MinAcceptableValue { get; set; }
        public decimal MaxScoreValue { get; set; }
        public string? DataSource { get; set; }
        public string? Unit { get; set; }
        public string MissingDataPolicy { get; set; } = "Zero";
    }

    public sealed class JobProfileCompetencyRecord
    {
        public Guid Id { get; set; }
        public Guid JobProfileId { get; set; }
        public Guid CompetencyId { get; set; }
        public string? CompetencyCode { get; set; }
        public string? CompetencyTitle { get; set; }
        public int RequiredLevel { get; set; }
        public bool IsCritical { get; set; }
    }

    public sealed class EmployeeJobAssignmentRecord
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid JobProfileId { get; set; }
        public DateTime EffectiveFrom { get; set; }
        public DateTime? EffectiveTo { get; set; }
        public bool IsPrimary { get; set; }
        public JobProfileRecord? JobProfile { get; set; }
    }

    public sealed class JobProfileKpiScoreItem
    {
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Dimension { get; set; } = string.Empty;
        public decimal WeightPercent { get; set; }
        public decimal? ActualValue { get; set; }
        public decimal NormalizedScore { get; set; }
        public decimal WeightedContribution { get; set; }
        public bool IsMissing { get; set; }
        public bool IncludedInTotal { get; set; }
        public string MissingDataPolicy { get; set; } = "Zero";
    }

    public sealed class JobProfileKpiEvaluationResult
    {
        public decimal WeightedScore { get; set; }
        public bool IsComplete { get; set; }
        public IReadOnlyList<string> MissingKpiCodes { get; set; } = Array.Empty<string>();
        public IReadOnlyList<JobProfileKpiScoreItem> Items { get; set; } = Array.Empty<JobProfileKpiScoreItem>();
    }

    public sealed class JobProfileCoverageStats
    {
        public int ActiveEmployeeCount { get; set; }
        public int CoveredEmployeeCount { get; set; }
        public int UncoveredEmployeeCount { get; set; }
        public decimal CoveragePercent { get; set; }
    }
}
