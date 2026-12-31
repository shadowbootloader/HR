using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class EvaluationAggregationUiLabels
    {
        public const string PageTitle = "تجمیع نتایج ارزیابی";
        public const string Unassigned = "—";
        public const string PlannedStatus = "برنامه‌ریزی‌شده";
        public const string ActiveStatus = "فعال";
        public const string ClosedStatus = "بسته‌شده";
        public const string NoAggregate = "بدون نتیجه";
        public const string DraftStatus = "پیش‌نویس";
        public const string PublishedStatus = "منتشرشده";
        public const string StaleStatus = "منبع تغییر کرده";
        public const string MissingSource = "منبع ناقص";
        public const string OpenAppeal = "اعتراض باز";
        public const string PolicyLocked = "قفل‌شده پس از انتشار نتیجه";
        public const string NoPolicy = "بدون سیاست";
        public const string FailPolicy = "شکست در منبع ناقص";
        public const string SkipPolicy = "رد کردن منبع ناقص";
        public const string RedistributePolicy = "توزیع دوباره وزن";
        public const string RejectLate = "رد پاسخ دیرهنگام";
        public const string AcceptLate = "پذیرش تا بستن چرخه";

        public static string CycleStatus(string? status) => status switch
        {
            EvaluationCycleStatuses.Planned => PlannedStatus,
            EvaluationCycleStatuses.Active => ActiveStatus,
            EvaluationCycleStatuses.Closed => ClosedStatus,
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string MissingSourcePolicy(string? value) => value switch
        {
            AggregationMissingSourcePolicies.Fail => FailPolicy,
            AggregationMissingSourcePolicies.Skip => SkipPolicy,
            AggregationMissingSourcePolicies.Redistribute => RedistributePolicy,
            _ => string.IsNullOrWhiteSpace(value) ? Unassigned : value
        };

        public static string LateResponsePolicy(string? value) => value switch
        {
            AggregationLateResponsePolicies.Reject => RejectLate,
            AggregationLateResponsePolicies.AcceptUntilClose => AcceptLate,
            _ => string.IsNullOrWhiteSpace(value) ? Unassigned : value
        };

        public static string AggregateStatus(string? status) => status switch
        {
            EvaluationAggregateStatuses.Draft => DraftStatus,
            EvaluationAggregateStatuses.Published => PublishedStatus,
            EvaluationAggregateStatuses.Superseded => "جایگزین‌شده",
            _ => string.IsNullOrWhiteSpace(status) ? NoAggregate : status
        };

        public static string Score(decimal? value)
            => value is decimal score
                ? EvaluationCycleUiLabels.ToPersianDigits(score.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                : Unassigned;

        public static string PolicyVersion(string? code, string? title, int? versionNumber)
        {
            if (string.IsNullOrWhiteSpace(code) || versionNumber == null)
                return NoPolicy;
            var name = string.IsNullOrWhiteSpace(title) ? code.Trim() : title.Trim();
            return code.Trim() + " · " + name + " · نسخه " + EvaluationCycleUiLabels.ToPersianDigits(versionNumber.Value);
        }
    }

    public sealed class EvaluationAggregationWorkspaceSnapshot
    {
        public bool CanManagePolicies { get; init; }
        public bool CanComputeAndPublish { get; init; }
        public AggregationPolicyDraft StartingDraft { get; init; } = AggregationPolicyDraft.CreateStartingDraft(string.Empty, string.Empty);
        public IReadOnlyList<EvaluationAggregationPolicyRow> Policies { get; init; }
            = Array.Empty<EvaluationAggregationPolicyRow>();
        public IReadOnlyList<EvaluationAggregationCycleRow> Cycles { get; init; }
            = Array.Empty<EvaluationAggregationCycleRow>();
        public IReadOnlyList<EvaluationAggregationPolicyOption> MissingSourcePolicies { get; init; }
            = Array.Empty<EvaluationAggregationPolicyOption>();
        public IReadOnlyList<EvaluationAggregationPolicyOption> LateResponsePolicies { get; init; }
            = Array.Empty<EvaluationAggregationPolicyOption>();
    }

    public sealed class EvaluationAggregationPolicyRow
    {
        public Guid PolicyId { get; init; }
        public Guid VersionId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public int VersionNumber { get; init; }
        public string VersionLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public int MinPeerCount { get; init; }
        public decimal MinCoveragePercent { get; init; }
        public string MissingSourcePolicy { get; init; } = string.Empty;
        public string MissingSourcePolicyLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public string LateResponsePolicy { get; init; } = string.Empty;
        public string LateResponsePolicyLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public decimal? DisagreementThreshold { get; init; }
        public string DisagreementThresholdLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public string WeightsLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public string PublishedBy { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public IReadOnlyList<AggregationPolicySourceWeightRecord> Sources { get; init; }
            = Array.Empty<AggregationPolicySourceWeightRecord>();
    }

    public sealed class EvaluationAggregationCycleRow
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Status { get; init; } = EvaluationCycleStatuses.Planned;
        public string StatusLabel { get; init; } = EvaluationAggregationUiLabels.PlannedStatus;
        public Guid? AggregationPolicyVersionId { get; init; }
        public string PolicyLabel { get; init; } = EvaluationAggregationUiLabels.NoPolicy;
        public bool HasPublishedAggregate { get; init; }
        public bool PolicyLocked { get; init; }
        public string LockLabel { get; init; } = string.Empty;
        public bool CanAttachPolicy { get; init; }
        public string AttachBlockedReason { get; init; } = string.Empty;
        public bool CanCompute { get; init; }
        public string ComputeBlockedReason { get; init; } = string.Empty;
        public string DisplayLabel { get; init; } = string.Empty;
    }

    public sealed class EvaluationAggregationPolicyOption
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }

    public sealed class EvaluationAggregationReadinessSnapshot
    {
        public Guid CycleId { get; init; }
        public string CycleTitle { get; init; } = string.Empty;
        public string CycleStatus { get; init; } = EvaluationCycleStatuses.Planned;
        public string CycleStatusLabel { get; init; } = EvaluationAggregationUiLabels.PlannedStatus;
        public Guid? AggregationPolicyVersionId { get; init; }
        public string PolicyLabel { get; init; } = EvaluationAggregationUiLabels.NoPolicy;
        public bool HasPublishedAggregate { get; init; }
        public bool PolicyLocked { get; init; }
        public bool CanAttachPolicy { get; init; }
        public string AttachBlockedReason { get; init; } = string.Empty;
        public bool CanCompute { get; init; }
        public string ComputeBlockedReason { get; init; } = string.Empty;
        public string? ReadinessNotice { get; init; }
        public CycleQualitySummary QualitySummary { get; init; } = new();
        public IReadOnlyList<EvaluationAggregationEmployeeRow> Employees { get; init; }
            = Array.Empty<EvaluationAggregationEmployeeRow>();
    }

    public sealed class EvaluationAggregationEmployeeRow
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = EvaluationAggregationUiLabels.NoAggregate;
        public Guid? DraftAggregateId { get; init; }
        public Guid? PublishedAggregateId { get; init; }
        public decimal? DraftScore { get; init; }
        public decimal? PublishedScore { get; init; }
        public string DraftScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public string PublishedScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public bool SourceChanged { get; init; }
        public bool HasOpenAppeal { get; init; }
        public bool MissingSources { get; init; }
        public bool HasPublishedResult { get; init; }
        public bool CanCompute { get; init; }
        public bool CanPublish { get; init; }
        public IReadOnlyList<string> WarningLabels { get; init; } = Array.Empty<string>();
        public string IndicatorsLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public bool HasCoverageWarning { get; init; }
        public bool HasDisagreementWarning { get; init; }
        public string QualityBadgeLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public string QualityCoverageLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
    }

    public sealed class EvaluationAggregationHrBreakdown
    {
        public Guid CycleId { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public Guid? AggregateId { get; init; }
        public string Status { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = EvaluationAggregationUiLabels.NoAggregate;
        public decimal? TotalScore { get; init; }
        public string TotalScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public bool SourceChangedSincePublish { get; init; }
        public bool HasOpenAppeal { get; init; }
        public string? OpenAppealNotice { get; init; }
        public IReadOnlyList<string> WarningLabels { get; init; } = Array.Empty<string>();
        public IReadOnlyList<EvaluationAggregationHrSourceRow> Sources { get; init; }
            = Array.Empty<EvaluationAggregationHrSourceRow>();
        public IReadOnlyList<EvaluationAggregationHrWeightRow> EffectiveWeights { get; init; }
            = Array.Empty<EvaluationAggregationHrWeightRow>();
        public IReadOnlyList<EvaluationAggregationHrExcludedAttempt> ExcludedAttempts { get; init; }
            = Array.Empty<EvaluationAggregationHrExcludedAttempt>();
        public EvaluationAggregationHrBreakdown? CurrentDraft { get; init; }
        public string EmptyNotice { get; init; } = "برای این کارمند هنوز نتیجه تجمیع محاسبه نشده است.";
        public EmployeeQualityAssessment? Quality { get; init; }
        public IReadOnlyList<SourceQualityAssessment> QualitySources { get; init; }
            = Array.Empty<SourceQualityAssessment>();
        public IReadOnlyList<SourceDisagreementPair> QualityDisagreementPairs { get; init; }
            = Array.Empty<SourceDisagreementPair>();
        public string QualityDetailLabel { get; init; } = string.Empty;
        public IReadOnlyList<string> ExplanationLines { get; init; } = Array.Empty<string>();
    }

    public sealed class EvaluationAggregationHrSourceRow
    {
        public string EvaluationType { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public decimal? Score { get; init; }
        public string ScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public decimal EffectiveWeight { get; init; }
        public string EffectiveWeightLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
        public bool Missing { get; init; }
        public string MissingLabel { get; init; } = string.Empty;
        public IReadOnlyList<string> MissingReasonLabels { get; init; } = Array.Empty<string>();
    }

    public sealed class EvaluationAggregationHrWeightRow
    {
        public string EvaluationType { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public decimal WeightPercent { get; init; }
        public string WeightLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
    }

    public sealed class EvaluationAggregationHrExcludedAttempt
    {
        public Guid AttemptId { get; init; }
        public string EvaluationType { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public string ReasonCode { get; init; } = string.Empty;
        public string ReasonLabel { get; init; } = EvaluationAggregationLabels.UnknownLabel;
        public decimal? Score { get; init; }
        public string ScoreLabel { get; init; } = EvaluationAggregationUiLabels.Unassigned;
    }
}
