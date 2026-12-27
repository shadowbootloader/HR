using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class EvaluationScoreExplanationLabels
    {
        public const string PageTitle = "توضیح نمره ارزیابی";
        public const string Unassigned = "—";
        public const string EmptyCycles = "چرخه قابل توضیحی برای این کارمند وجود ندارد.";
        public const string EmptyAggregate = "برای این چرخه نتیجه قابل نمایش وجود ندارد.";
        public const string RoleDeniedMessage = "مشاهده توضیح نمره ارزیابی برای این کارمند مجاز نیست.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string ContributingStatus = "در نمره کل لحاظ شده است.";
        public const string MissingStatus = "منبع ارزیابی ناقص است.";
        public const string RedactedStatus = AssessmentQualityLabels.LowPeerCoverageNotice;
        public const string ReweightedStatus = "وزن این منبع پس از کنار گذاشتن منبع ناقص دوباره توزیع شده است.";
        public const string AppealKindLabel = "اعتراض";
        public const string CalibrationKindLabel = "کالیبراسیون";
        public const string NoCorrectionLabel = "بدون اصلاح";

        public static string CorrectionKind(string? kind) => kind switch
        {
            AppealResultVersioning.AppealKind => AppealKindLabel,
            AppealResultVersioning.CalibrationKind => CalibrationKindLabel,
            _ => string.IsNullOrWhiteSpace(kind) ? NoCorrectionLabel : kind
        };

        public static string SourceStatus(bool missing, bool redacted, bool renormalized)
        {
            if (redacted)
                return RedactedStatus;
            if (missing)
                return MissingStatus;
            if (renormalized)
                return ReweightedStatus;
            return ContributingStatus;
        }

        public static string ExcludedSummary(string evaluationTypeLabel, string reasonLabel, int count)
            => evaluationTypeLabel + " · " + reasonLabel + " · " + AssessmentQualityLabels.Count(count) + " مورد";
    }

    public sealed class EvaluationScoreExplanation
    {
        public Guid CycleId { get; init; }
        public string CycleName { get; init; } = string.Empty;
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public Guid AggregateId { get; init; }
        public string Status { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = EvaluationAggregationUiLabels.NoAggregate;
        public decimal? TotalScore { get; init; }
        public string TotalScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public DateTime ComputedAtUtc { get; init; }
        public DateTime? PublishedAtUtc { get; init; }
        public string? PublishedBy { get; init; }
        public PolicyExplanation Policy { get; init; } = new();
        public IReadOnlyList<SourceContributionExplanation> Sources { get; init; }
            = Array.Empty<SourceContributionExplanation>();
        public IReadOnlyList<ExcludedAttemptExplanation> ExcludedAttempts { get; init; }
            = Array.Empty<ExcludedAttemptExplanation>();
        public EmployeeQualityAssessment Quality { get; init; } = new();
        public decimal OverallCoveragePercent { get; init; }
        public string? LowPeerNotice { get; init; }
        public IReadOnlyList<SourceDisagreementPair> DisagreementPairs { get; init; }
            = Array.Empty<SourceDisagreementPair>();
        public IReadOnlyList<AggregateVersionHistoryEntry> VersionChain { get; init; }
            = Array.Empty<AggregateVersionHistoryEntry>();
        public IReadOnlyList<string> ExplanationLines { get; init; } = Array.Empty<string>();
    }

    public sealed class PolicyExplanation
    {
        public Guid PolicyVersionId { get; init; }
        public string PolicyCode { get; init; } = string.Empty;
        public int VersionNumber { get; init; }
        public int MinPeerCount { get; init; }
        public decimal MinCoveragePercent { get; init; }
        public string MissingSourcePolicy { get; init; } = string.Empty;
        public string MissingSourcePolicyLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public string LateResponsePolicy { get; init; } = string.Empty;
        public string LateResponsePolicyLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public decimal? DisagreementThreshold { get; init; }
        public bool WeightsRenormalized { get; init; }
        public IReadOnlyList<PolicyWeightExplanation> Weights { get; init; }
            = Array.Empty<PolicyWeightExplanation>();
    }

    public sealed class PolicyWeightExplanation
    {
        public string EvaluationType { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public decimal ConfiguredWeightPercent { get; init; }
        public decimal EffectiveWeightPercent { get; init; }
    }

    public sealed class SourceContributionExplanation
    {
        public string EvaluationType { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public decimal ConfiguredWeightPercent { get; init; }
        public decimal EffectiveWeightPercent { get; init; }
        public decimal? RawScore { get; init; }
        public string RawScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public decimal? WeightedContribution { get; init; }
        public string WeightedContributionLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public int ValidResponseCount { get; init; }
        public int ExpectedResponseCount { get; init; }
        public decimal CoveragePercent { get; init; }
        public bool Missing { get; init; }
        public bool IsRedactedForConfidentiality { get; init; }
        public string StatusLabel { get; init; } = EvaluationScoreExplanationLabels.ContributingStatus;
    }

    public sealed class ExcludedAttemptExplanation
    {
        public Guid? AttemptId { get; init; }
        public string EvaluationType { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public string ReasonCode { get; init; } = string.Empty;
        public string ReasonLabel { get; init; } = EvaluationAggregationLabels.UnknownLabel;
        public int Count { get; init; } = 1;
        public decimal? Score { get; init; }
        public string SummaryLabel { get; init; } = string.Empty;
    }

    public sealed class AggregateVersionHistoryEntry
    {
        public Guid AggregateId { get; init; }
        public string Status { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = EvaluationAggregationUiLabels.NoAggregate;
        public decimal? TotalScore { get; init; }
        public string TotalScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public DateTime ComputedAtUtc { get; init; }
        public Guid? PreviousAggregateId { get; init; }
        public string? CorrectionKind { get; init; }
        public string CorrectionKindLabel { get; init; } = EvaluationScoreExplanationLabels.NoCorrectionLabel;
        public int? CorrectionAppealId { get; init; }
        public decimal? PreviousScore { get; init; }
        public decimal? AdjustedScore { get; init; }
        public string? CorrectionReason { get; init; }
        public DateTime? CorrectionAtUtc { get; init; }
        public string? CorrectionApprovedBy { get; init; }
        public string? CorrectionBy { get; init; }
        public string? PublishedBy { get; init; }
        public string TimelineLabel { get; init; } = string.Empty;
    }

    public sealed class EvaluationScoreExplanationCycleOption
    {
        public Guid CycleId { get; init; }
        public string CycleName { get; init; } = string.Empty;
        public string CycleStatus { get; init; } = string.Empty;
        public string CycleStatusLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public Guid AggregateId { get; init; }
        public string AggregateStatus { get; init; } = string.Empty;
        public string AggregateStatusLabel { get; init; } = EvaluationAggregationUiLabels.NoAggregate;
        public decimal? TotalScore { get; init; }
        public string TotalScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public string DisplayLabel { get; init; } = string.Empty;
    }

    public sealed class EvaluationScoreExplanationInput
    {
        public Guid CycleId { get; init; }
        public string CycleName { get; init; } = string.Empty;
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public bool ViewerIsHr { get; init; }
        public EvaluationScoreExplanationAggregateInput Head { get; init; } = new();
        public IReadOnlyList<EvaluationScoreExplanationAggregateInput> Aggregates { get; init; }
            = Array.Empty<EvaluationScoreExplanationAggregateInput>();
        public EvaluationScoreExplanationPolicyInput Policy { get; init; } = new();
        public IReadOnlyList<EvaluationScoreExplanationWeightInput> Weights { get; init; }
            = Array.Empty<EvaluationScoreExplanationWeightInput>();
        public IReadOnlyList<EvaluationScoreExplanationSourceInput> Sources { get; init; }
            = Array.Empty<EvaluationScoreExplanationSourceInput>();
        public IReadOnlyList<EvaluationScoreExplanationComponentInput> Components { get; init; }
            = Array.Empty<EvaluationScoreExplanationComponentInput>();
        public IReadOnlyDictionary<string, decimal> EffectiveWeights { get; init; }
            = new Dictionary<string, decimal>(StringComparer.Ordinal);
    }

    public sealed class EvaluationScoreExplanationAggregateInput
    {
        public Guid Id { get; init; }
        public string Status { get; init; } = string.Empty;
        public decimal? Score { get; init; }
        public DateTime ComputedAtUtc { get; init; }
        public Guid? PreviousAggregateId { get; init; }
        public string? BreakdownJson { get; init; }
        public string? PublishedBy { get; init; }
        public DateTime? PublishedAtUtc { get; init; }
        public string? CorrectionKind { get; init; }
        public int? CorrectionAppealId { get; init; }
        public decimal? PreviousScore { get; init; }
        public decimal? AdjustedScore { get; init; }
        public string? CorrectionReason { get; init; }
        public string? CorrectionApprovedBy { get; init; }
        public string? CorrectionBy { get; init; }
        public DateTime? CorrectionAtUtc { get; init; }
    }

    public sealed class EvaluationScoreExplanationPolicyInput
    {
        public Guid PolicyVersionId { get; init; }
        public string PolicyCode { get; init; } = string.Empty;
        public int VersionNumber { get; init; }
        public int MinPeerCount { get; init; }
        public decimal MinCoveragePercent { get; init; }
        public string MissingSourcePolicy { get; init; } = string.Empty;
        public string LateResponsePolicy { get; init; } = string.Empty;
        public decimal? DisagreementThreshold { get; init; }
    }

    public sealed class EvaluationScoreExplanationWeightInput
    {
        public string EvaluationType { get; init; } = string.Empty;
        public decimal WeightPercent { get; init; }
    }

    public sealed class EvaluationScoreExplanationSourceInput
    {
        public string EvaluationType { get; init; } = string.Empty;
        public decimal? Score { get; init; }
        public int ValidResponseCount { get; init; }
        public int ExpectedResponseCount { get; init; }
        public decimal? CoveragePercent { get; init; }
        public bool Missing { get; init; }
    }

    public sealed class EvaluationScoreExplanationComponentInput
    {
        public Guid AttemptId { get; init; }
        public string EvaluationType { get; init; } = string.Empty;
        public decimal? Score { get; init; }
        public bool Included { get; init; }
        public string? ReasonCode { get; init; }
    }
}
