namespace HR.Services.Assessments
{
    public abstract class EvaluationAggregateAudienceView
    {
        public Guid CycleId { get; init; }
        public Guid EmployeeId { get; init; }
        public decimal? TotalScore { get; init; }
    }

    public sealed class EvaluationAggregateHrView : EvaluationAggregateAudienceView
    {
        public Guid AggregateId { get; init; }
        public Guid PolicyVersionId { get; init; }
        public Guid? JobProfileVersionId { get; init; }
        public string Status { get; init; } = string.Empty;
        public DateTime ComputedAt { get; init; }
        public string? ComputedBy { get; init; }
        public Guid? PreviousAggregateId { get; init; }
        public bool HasDisagreement { get; init; }
        public int DistinctValidPeerAssessorCount { get; init; }
        public bool SourceChangedSincePublish { get; init; }
        public IReadOnlyList<string> WarningCodes { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> WarningLabels { get; init; } = Array.Empty<string>();
        public IReadOnlyList<EvaluationAggregateHrSource> Sources { get; init; }
            = Array.Empty<EvaluationAggregateHrSource>();
        public IReadOnlyList<EvaluationAggregateHrComponent> Components { get; init; }
            = Array.Empty<EvaluationAggregateHrComponent>();
        public IReadOnlyDictionary<string, decimal> EffectiveWeights { get; init; }
            = new Dictionary<string, decimal>(StringComparer.Ordinal);
        public EvaluationAggregateHrView? CurrentDraft { get; init; }
        public string? PublishedBy { get; init; }
        public DateTime? PublishedAt { get; init; }
        public IReadOnlyList<Guid> OpenAppealAttemptIds { get; init; } = Array.Empty<Guid>();
    }

    public sealed class EvaluationAggregateHrSource
    {
        public string EvaluationType { get; init; } = string.Empty;
        public decimal? Score { get; init; }
        public int ValidResponseCount { get; init; }
        public int ExpectedResponseCount { get; init; }
        public decimal CoveragePercent { get; init; }
        public bool Missing { get; init; }
        public IReadOnlyList<string> MissingReasonCodes { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> MissingReasonLabels { get; init; } = Array.Empty<string>();
    }

    public sealed class EvaluationAggregateHrComponent
    {
        public Guid AttemptId { get; init; }
        public string EvaluationType { get; init; } = string.Empty;
        public decimal? Score { get; init; }
        public decimal? WeightApplied { get; init; }
        public bool Included { get; init; }
        public string? ReasonCode { get; init; }
        public string? ReasonLabel { get; init; }
    }

    public sealed class EvaluationAggregateManagerView : EvaluationAggregateAudienceView
    {
        public IReadOnlyList<EvaluationAggregateSourceValue> Sources { get; init; }
            = Array.Empty<EvaluationAggregateSourceValue>();
    }

    public sealed class EvaluationAggregateEmployeeView : EvaluationAggregateAudienceView
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<EvaluationAggregateSourceValue>? Sources { get; init; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? DetailsHiddenNote { get; init; }
    }

    public sealed class EvaluationAggregateSourceValue
    {
        public string EvaluationType { get; init; } = string.Empty;
        public decimal? Score { get; init; }
    }

    public sealed class EvaluationAggregatePublishResult
    {
        public EvaluationAggregateHrView Aggregate { get; init; } = null!;
        public IReadOnlyList<string> WarningCodes { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> WarningLabels { get; init; } = Array.Empty<string>();
        public string? Notice { get; init; }
    }

    public sealed class EvaluationAggregationReadiness
    {
        public Guid CycleId { get; init; }
        public bool OwnRowOmitted { get; init; }
        public IReadOnlyList<EvaluationAggregationReadinessRow> Employees { get; init; }
            = Array.Empty<EvaluationAggregationReadinessRow>();
    }

    public sealed class EvaluationAggregationReadinessRow
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public bool TotalPossible { get; init; }
        public IReadOnlyList<string> ReasonCodes { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> ReasonLabels { get; init; } = Array.Empty<string>();
    }
}
