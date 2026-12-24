using System;

namespace HR.Data.Entities
{
    /// <summary>
    /// نوع مدرک ارزیابی. مقدار در پایگاه به‌صورت رشته ذخیره می‌شود تا با SQL Server و SQLite یکی بماند.
    /// </summary>
    public static class EvidenceTypes
    {
        public const string WorkSample = "WorkSample";
        public const string ProjectDeliverable = "ProjectDeliverable";
        public const string MeetingMinutes = "MeetingMinutes";
        public const string Document = "Document";
        public const string Approval = "Approval";
        public const string BehavioralExample = "BehavioralExample";

        public static readonly string[] All =
        {
            WorkSample,
            ProjectDeliverable,
            MeetingMinutes,
            Document,
            Approval,
            BehavioralExample
        };

        public static bool IsDefined(string? value)
            => value is WorkSample or ProjectDeliverable or MeetingMinutes
                or Document or Approval or BehavioralExample;
    }

    /// <summary>
    /// وضعیت راستی‌آزمایی مدرک. مقدار در پایگاه به‌صورت رشته ذخیره می‌شود.
    /// </summary>
    public static class EvidenceVerificationStatuses
    {
        public const string Pending = "Pending";
        public const string Verified = "Verified";
        public const string Rejected = "Rejected";
        public const string Expired = "Expired";

        public static readonly string[] All = { Pending, Verified, Rejected };

        public static bool IsDefined(string? value)
            => value is Pending or Verified or Rejected;

        public static bool IsFilterDefined(string? value)
            => IsDefined(value) || value is Expired;

        public static bool IsReviewOutcome(string? value)
            => value is Verified or Rejected;

        /// <summary>
        /// وضعیت مؤثر مدرک. تاریخ اعتبار به‌صورت UTC مقایسه می‌شود و خود لحظه
        /// <paramref name="validUntil"/> هنوز معتبر است (<c>ValidUntil &gt;= now</c>)،
        /// مطابق پوشش مدارک و اعتبار تلاش ارزیابی. ردشده حتی پس از انقضا ردشده می‌ماند.
        /// مقدار <see cref="Expired"/> فقط نمایشی است و در پایگاه ذخیره نمی‌شود.
        /// </summary>
        public static string EffectiveStatus(string? storedStatus, DateTime? validUntil, DateTime utcNow)
        {
            var stored = string.IsNullOrWhiteSpace(storedStatus) ? Pending : storedStatus.Trim();
            if (stored != Rejected && validUntil is DateTime until && until < utcNow)
                return Expired;
            return stored;
        }
    }

    /// <summary>
    /// دسته عامل مانع عملکرد. مقدار در پایگاه به‌صورت رشته ذخیره می‌شود.
    /// </summary>
    public static class BarrierFactorCategories
    {
        public const string Individual = "Individual";
        public const string Managerial = "Managerial";
        public const string Process = "Process";
        public const string Resource = "Resource";
        public const string External = "External";

        public static readonly string[] All =
        {
            Individual,
            Managerial,
            Process,
            Resource,
            External
        };

        public static readonly string[] ExternalSystemic =
        {
            Managerial,
            Process,
            Resource,
            External
        };

        public static bool IsDefined(string? value)
            => value is Individual or Managerial or Process or Resource or External;

        public static bool IsExternalSystemic(string? value)
            => value is Managerial or Process or Resource or External;
    }

    public class AssessmentEvidence
    {
        public int Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? AttemptId { get; set; }
        public int? ProjectId { get; set; }
        public Guid? CompetencyId { get; set; }
        public string EvidenceType { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? ReferencePathOrUrl { get; set; }
        public DateTime RecordedAt { get; set; }
        public string? RecordedBy { get; set; }
        public string VerificationStatus { get; set; } = EvidenceVerificationStatuses.Pending;
        public string? VerifiedBy { get; set; }
        public DateTime? VerifiedAt { get; set; }
        public DateTime? ValidUntil { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public Guid? JobProfileVersionId { get; set; }
        public string? CriterionCode { get; set; }
        public int? ContentVersion { get; set; }

        public Employee Employee { get; set; } = null!;
        public AssessmentAttempt? Attempt { get; set; }
        public Project? Project { get; set; }
        public Competency? Competency { get; set; }
    }

    public class PerformanceBarrierFactor
    {
        public int Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public Guid? AttemptId { get; set; }
        public string Category { get; set; } = string.Empty;
        public int Severity { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? ImpactNote { get; set; }
        public DateTime RecordedAt { get; set; }
        public string? RecordedBy { get; set; }
        public DateTime? ResolvedAt { get; set; }

        public Employee Employee { get; set; } = null!;
        public EvaluationCycle? EvaluationCycle { get; set; }
        public AssessmentAttempt? Attempt { get; set; }
    }
}
