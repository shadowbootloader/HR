using System;

namespace HR.Data.Entities
{
    public static class EvaluationCycleLifecycleStatuses
    {
        public const string Draft = "Draft";
        public const string Open = "Open";
        public const string Submitted = "Submitted";
        public const string UnderReview = "UnderReview";
        public const string Calibrating = "Calibrating";
        public const string Appealed = "Appealed";
        public const string Finalized = "Finalized";
        public const string Superseded = "Superseded";
        public const string Cancelled = "Cancelled";
    }

    public static class AggregationMissingSourcePolicies
    {
        public const string Fail = "Fail";
        public const string Skip = "Skip";
        public const string Redistribute = "Redistribute";
    }

    public static class AggregationLateResponsePolicies
    {
        public const string Reject = "Reject";
        public const string AcceptUntilClose = "AcceptUntilClose";
    }

    public static class EvaluationAggregateStatuses
    {
        public const string Draft = "Draft";
        public const string Published = "Published";
        public const string Superseded = "Superseded";
    }

    public static class EvaluationAggregateResultDecisions
    {
        public const string Scored = "Scored";
        public const string InsufficientData = "InsufficientData";
    }

    public static class KpiObservationSourceKinds
    {
        public const string Manual = "Manual";
        public const string Import = "Import";
        public const string System = "System";
    }

    public static class KpiObservationStatuses
    {
        public const string Missing = "Missing";
        public const string PendingValidation = "PendingValidation";
        public const string Verified = "Verified";
        public const string Rejected = "Rejected";
        public const string Disputed = "Disputed";
        public const string Excluded = "Excluded";
    }

    public static class DecisionCaseTypes
    {
        public const string Promotion = "Promotion";
        public const string Bonus = "Bonus";
        public const string Succession = "Succession";
        public const string Other = "Other";
    }

    public static class DecisionCaseStatuses
    {
        public const string Pending = "Pending";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public const string Returned = "Returned";
    }

    public static class DecisionCaseVotes
    {
        public const string Approve = "Approve";
        public const string Reject = "Reject";
        public const string Abstain = "Abstain";
    }

    public static class ShadowPayInputScoreSources
    {
        public const string LatestAttempt = "LatestAttempt";
        public const string PublishedAggregate = "PublishedAggregate";
    }

    public class AggregationPolicy
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
    }

    public class AggregationPolicyVersion
    {
        public Guid Id { get; set; }
        public Guid PolicyId { get; set; }
        public int VersionNumber { get; set; }
        public string EvaluationTypeScope { get; set; } = "All";
        public int MinPeerCount { get; set; }
        public decimal MinCoveragePercent { get; set; }
        public string MissingSourcePolicy { get; set; } = string.Empty;
        public string LateResponsePolicy { get; set; } = string.Empty;
        public decimal? DisagreementThreshold { get; set; }
        public DateTime? PublishedAt { get; set; }
        public string? PublishedBy { get; set; }
        public bool IsImmutable { get; set; }
    }

    public class AggregationPolicySourceWeight
    {
        public Guid Id { get; set; }
        public Guid PolicyVersionId { get; set; }
        public string EvaluationType { get; set; } = string.Empty;
        public decimal WeightPercent { get; set; }
    }

    public class EvaluationSourceResult
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public Guid PolicyVersionId { get; set; }
        public string EvaluationType { get; set; } = string.Empty;
        public double? Score { get; set; }
        public int ValidResponseCount { get; set; }
        public int ExpectedResponseCount { get; set; }
        public decimal? CoveragePercent { get; set; }
        public bool MissingFlag { get; set; }
        public DateTime ComputedAt { get; set; }
    }

    public class EvaluationAggregate
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public Guid PolicyVersionId { get; set; }
        public Guid? JobProfileVersionId { get; set; }
        public double? Score { get; set; }
        public string Status { get; set; } = string.Empty;
        /// <summary>
        /// تصمیم صریح نتیجه. <c>InsufficientData</c> فقط با این مقدار پذیرفته می‌شود؛ نمرهٔ خالی به‌تنهایی کافی نیست.
        /// </summary>
        public string? ResultDecision { get; set; }
        public string? BreakdownJson { get; set; }
        public DateTime ComputedAt { get; set; }
        public string? ComputedBy { get; set; }
        public Guid? PreviousAggregateId { get; set; }
    }

    public class EvaluationAggregateComponent
    {
        public Guid Id { get; set; }
        public Guid AggregateId { get; set; }
        public Guid AttemptId { get; set; }
        public string EvaluationType { get; set; } = string.Empty;
        public double? RawScore { get; set; }
        public decimal? WeightApplied { get; set; }
        public bool Included { get; set; }
        public string? ExcludeReason { get; set; }
    }

    public class JobProfileVersion
    {
        public Guid Id { get; set; }
        public Guid JobProfileId { get; set; }
        public int VersionNumber { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string JobFamily { get; set; } = string.Empty;
        public string CareerTrack { get; set; } = string.Empty;
        public int Level { get; set; }
        public string? Purpose { get; set; }
        public string? Responsibilities { get; set; }
        public string? AuthorityLimits { get; set; }
        public short? DepartmentId { get; set; }
        public DateTime? PublishedAt { get; set; }
        public string? PublishedBy { get; set; }
        public string? ContentHash { get; set; }
    }

    public class JobProfileVersionKpi
    {
        public Guid Id { get; set; }
        public Guid JobProfileVersionId { get; set; }
        public Guid? SourceKpiId { get; set; }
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
        public string MissingDataPolicy { get; set; } = string.Empty;
    }

    public class JobProfileVersionCompetency
    {
        public Guid Id { get; set; }
        public Guid JobProfileVersionId { get; set; }
        public Guid CompetencyId { get; set; }
        public int RequiredLevel { get; set; }
        public bool IsCritical { get; set; }
    }

    public class EvaluationCycleSnapshot
    {
        public Guid Id { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public Guid? AggregationPolicyVersionId { get; set; }
        public DateTime TakenAt { get; set; }
        public string? TakenBy { get; set; }
    }

    public class EvaluationCycleEmployeeSnapshot
    {
        public Guid Id { get; set; }
        public Guid CycleSnapshotId { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? EmployeeJobAssignmentId { get; set; }
        public Guid? JobProfileVersionId { get; set; }
        public Guid? DirectManagerEmployeeId { get; set; }
        public short? DepartmentId { get; set; }
        public DateTime? EffectiveFrom { get; set; }
    }

    /// <summary>
    /// چشم‌پوشی صریح از الزام مدرک برای یک کارمند و معیار در یک چرخه. دلیل الزامی است.
    /// </summary>
    public class EvidenceRequirementWaiver
    {
        public Guid Id { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public Guid EmployeeId { get; set; }
        public string CriterionCode { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public DateTime WaivedAt { get; set; }
        public string? WaivedBy { get; set; }
    }

    /// <summary>
    /// تاریخچهٔ فقط‌افزودنی چشم‌پوشی مدرک یا تصمیم شاخص. ردیف قبلی بازنویسی نمی‌شود.
    /// </summary>
    public class CycleGateWaiverEvent
    {
        public Guid Id { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public Guid EmployeeId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public string Decision { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public DateTime RecordedAt { get; set; }
        public string? RecordedBy { get; set; }
    }

    public static class CycleGateWaiverKinds
    {
        public const string Evidence = "Evidence";
        public const string Kpi = "Kpi";
        public const string InsufficientData = "InsufficientData";
    }

    public static class CycleGateWaiverDecisions
    {
        public const string Waived = "Waived";
        public const string Missing = "Missing";
        public const string InsufficientData = "InsufficientData";
    }

    public class EvidenceRequirement
    {
        public Guid Id { get; set; }
        public Guid? JobProfileVersionId { get; set; }
        public Guid? CompetencyId { get; set; }
        public string? KpiCode { get; set; }
        public string CriterionCode { get; set; } = string.Empty;
        public string? EvidenceType { get; set; }
        public int MinimumCount { get; set; }
        public int? MaxAgeDays { get; set; }
        public bool RequiresVerification { get; set; }
        public string? Sensitivity { get; set; }
    }

    public class AssessmentEvidenceCriterionLink
    {
        public Guid Id { get; set; }
        public int EvidenceId { get; set; }
        public string CriterionCode { get; set; } = string.Empty;
        public Guid EvaluationCycleId { get; set; }
        public Guid EmployeeId { get; set; }
    }

    public class AssessmentEvidenceVerificationEvent
    {
        public int Id { get; set; }
        public int EvidenceId { get; set; }
        public string? FromStatus { get; set; }
        public string ToStatus { get; set; } = string.Empty;
        public string? Actor { get; set; }
        public string? Reason { get; set; }
        public string? SelfReviewNote { get; set; }
        public DateTime OccurredAt { get; set; }
    }

    public class KpiObservation
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public Guid JobProfileVersionId { get; set; }
        public Guid JobProfileVersionKpiId { get; set; }
        public string KpiCode { get; set; } = string.Empty;
        public DateTime PeriodStart { get; set; }
        public DateTime PeriodEnd { get; set; }
        public decimal? RawValue { get; set; }
        public string? Unit { get; set; }
        public decimal? NormalizedValue { get; set; }
        public string SourceKind { get; set; } = string.Empty;
        public string? SourceRef { get; set; }
        public DateTime? ObservedAt { get; set; }
        public DateTime RecordedAt { get; set; }
        public string? RecordedBy { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? VerifiedBy { get; set; }
        public DateTime? VerifiedAt { get; set; }
    }

    public class KpiObservationCorrection
    {
        public Guid Id { get; set; }
        public Guid ObservationId { get; set; }
        public decimal? PreviousRawValue { get; set; }
        public decimal? NewRawValue { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? ApprovedBy { get; set; }
        public DateTime CorrectedAt { get; set; }
        public string? CorrectedBy { get; set; }
    }

    public class DecisionCommittee
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int Quorum { get; set; }
        public int MinApproveVotes { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class DecisionCommitteeMember
    {
        public Guid Id { get; set; }
        public Guid CommitteeId { get; set; }
        public Guid EmployeeId { get; set; }
        public string Role { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    public class DecisionCase
    {
        public Guid Id { get; set; }
        public Guid CommitteeId { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public Guid? AggregateId { get; set; }
        public string CaseType { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime OpenedAt { get; set; }
        public string? OpenedBy { get; set; }
        public DateTime? ClosedAt { get; set; }
    }

    public class DecisionCaseConflict
    {
        public Guid Id { get; set; }
        public Guid CaseId { get; set; }
        public Guid MemberEmployeeId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public DateTime DeclaredAt { get; set; }
    }

    public class DecisionCaseVote
    {
        public Guid Id { get; set; }
        public Guid CaseId { get; set; }
        public Guid MemberEmployeeId { get; set; }
        public string Vote { get; set; } = string.Empty;
        public string? Reason { get; set; }
        public DateTime VotedAt { get; set; }
    }

    public class DecisionCaseMinutes
    {
        public Guid Id { get; set; }
        public Guid CaseId { get; set; }
        public string Body { get; set; } = string.Empty;
        public DateTime RecordedAt { get; set; }
        public string? RecordedBy { get; set; }
    }

    public class EvaluationCycleEvent
    {
        public Guid Id { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public string? FromStatus { get; set; }
        public string ToStatus { get; set; } = string.Empty;
        public string? Reason { get; set; }
        public string? Actor { get; set; }
        public DateTime OccurredAt { get; set; }
    }

    public class ShadowPayScenario
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? PolicyFingerprint { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public short? TargetDepartmentId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public string? AssumptionsJson { get; set; }
    }

    public class ShadowPayScenarioEmployee
    {
        public Guid Id { get; set; }
        public Guid ScenarioId { get; set; }
        public Guid EmployeeId { get; set; }
        public double? InputScore { get; set; }
        public string? InputScoreSource { get; set; }
        public decimal? CurrentSalary { get; set; }
        public decimal? SimulatedTotal { get; set; }
        public decimal? Delta { get; set; }
        public string? BreakdownJson { get; set; }
    }

    public class AssessmentQualityFlag
    {
        public Guid Id { get; set; }
        public Guid? AttemptId { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string FlagType { get; set; } = string.Empty;
        public string? Detail { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime? ResolvedAt { get; set; }
        public string? ResolvedBy { get; set; }
        public string? ResolutionReason { get; set; }
    }
}
