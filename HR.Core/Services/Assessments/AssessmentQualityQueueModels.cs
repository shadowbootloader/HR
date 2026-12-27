using System.Globalization;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class AssessmentQualityFlagStatuses
    {
        public const string Open = "Open";
        public const string InReview = "InReview";
        public const string Confirmed = "Confirmed";
        public const string Dismissed = "Dismissed";

        public static readonly string[] All = { Open, InReview, Confirmed, Dismissed };

        public static bool IsDefined(string? status)
            => status is Open or InReview or Confirmed or Dismissed;

        public static bool IsUnresolved(string? status)
            => status is Open or InReview;

        public static bool IsResolved(string? status)
            => status is Confirmed or Dismissed;

        public static bool RequiresResolutionReason(string? toStatus)
            => toStatus is Confirmed or Dismissed;

        public static bool CanTransition(string? fromStatus, string? toStatus)
        {
            if (!IsDefined(fromStatus) || !IsDefined(toStatus))
                return false;
            if (string.Equals(fromStatus, toStatus, StringComparison.Ordinal))
                return false;

            return fromStatus switch
            {
                Open => toStatus is InReview or Confirmed or Dismissed,
                InReview => toStatus is Confirmed or Dismissed or Open,
                Confirmed or Dismissed => toStatus is Open,
                _ => false
            };
        }
    }

    public static class AssessmentQualityFlagTypes
    {
        public const string FlatResponse = "FlatResponse";
        public const string ExtremeScore = "ExtremeScore";
        public const string LowResponseCoverage = "LowResponseCoverage";
        public const string ManualReview = "ManualReview";

        public const int MaxLength = 32;

        public static readonly string[] All =
        {
            FlatResponse, ExtremeScore, LowResponseCoverage, ManualReview
        };

        public static readonly string[] ScanTypes =
        {
            FlatResponse, ExtremeScore, LowResponseCoverage
        };

        public static bool IsDefined(string? flagType)
            => flagType is FlatResponse or ExtremeScore or LowResponseCoverage or ManualReview;
    }

    public static class AssessmentQualityQueueLabels
    {
        public const string PageTitle = "صف بررسی کیفیت ارزیابی‌ها";
        public const string AllFilter = "همه";
        public const string Unassigned = "—";
        public const string OpenStatus = "باز";
        public const string InReviewStatus = "در حال بررسی";
        public const string ConfirmedStatus = "تأییدشده";
        public const string DismissedStatus = "ردشده";
        public const string FlatResponseType = "پاسخ یکنواخت";
        public const string ExtremeScoreType = "نمره مرزی";
        public const string LowResponseCoverageType = "پوشش پاسخ ناکافی";
        public const string ManualReviewType = "بررسی دستی";
        public const string CompletedDisposition = "نتیجه تکمیل‌شده";

        public static string Status(string? status) => status switch
        {
            AssessmentQualityFlagStatuses.Open => OpenStatus,
            AssessmentQualityFlagStatuses.InReview => InReviewStatus,
            AssessmentQualityFlagStatuses.Confirmed => ConfirmedStatus,
            AssessmentQualityFlagStatuses.Dismissed => DismissedStatus,
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string FlagType(string? flagType) => flagType switch
        {
            AssessmentQualityFlagTypes.FlatResponse => FlatResponseType,
            AssessmentQualityFlagTypes.ExtremeScore => ExtremeScoreType,
            AssessmentQualityFlagTypes.LowResponseCoverage => LowResponseCoverageType,
            AssessmentQualityFlagTypes.ManualReview => ManualReviewType,
            _ => string.IsNullOrWhiteSpace(flagType) ? Unassigned : flagType
        };

        public static string? StatusValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter) ||
                string.Equals(filter.Trim(), AllFilter, StringComparison.Ordinal))
                return null;
            var value = filter.Trim();
            if (value is AssessmentQualityFlagStatuses.Open or OpenStatus)
                return AssessmentQualityFlagStatuses.Open;
            if (value is AssessmentQualityFlagStatuses.InReview or InReviewStatus)
                return AssessmentQualityFlagStatuses.InReview;
            if (value is AssessmentQualityFlagStatuses.Confirmed or ConfirmedStatus)
                return AssessmentQualityFlagStatuses.Confirmed;
            if (value is AssessmentQualityFlagStatuses.Dismissed or DismissedStatus)
                return AssessmentQualityFlagStatuses.Dismissed;
            return value;
        }

        public static string? FlagTypeValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter) ||
                string.Equals(filter.Trim(), AllFilter, StringComparison.Ordinal))
                return null;
            var value = filter.Trim();
            if (value is AssessmentQualityFlagTypes.FlatResponse or FlatResponseType)
                return AssessmentQualityFlagTypes.FlatResponse;
            if (value is AssessmentQualityFlagTypes.ExtremeScore or ExtremeScoreType)
                return AssessmentQualityFlagTypes.ExtremeScore;
            if (value is AssessmentQualityFlagTypes.LowResponseCoverage or LowResponseCoverageType)
                return AssessmentQualityFlagTypes.LowResponseCoverage;
            if (value is AssessmentQualityFlagTypes.ManualReview or ManualReviewType)
                return AssessmentQualityFlagTypes.ManualReview;
            return value;
        }

        public static string Score(double? value)
            => value is double score
                ? EvaluationCycleUiLabels.ToPersianDigits(score.ToString("0.##", CultureInfo.InvariantCulture))
                : Unassigned;

        public static string Timestamp(DateTime? value)
            => value is DateTime stamp
                ? EvaluationCycleUiLabels.ToPersianDigits(stamp.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture))
                : Unassigned;

        public static string Count(int value)
            => EvaluationCycleUiLabels.ToPersianDigits(value);
    }

    public sealed class AssessmentQualityQueueFilter
    {
        public string? Status { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public string? FlagType { get; init; }
        public string? SearchText { get; init; }
    }

    public sealed class AssessmentQualityQueueSnapshot
    {
        public IReadOnlyList<AssessmentQualityQueueItem> Items { get; init; }
            = Array.Empty<AssessmentQualityQueueItem>();
        public AssessmentQualityStatusCounts Counts { get; init; } = new();
        public IReadOnlyList<AssessmentQualityCycleOption> Cycles { get; init; }
            = Array.Empty<AssessmentQualityCycleOption>();
        public IReadOnlyList<AssessmentQualityEmployeeOption> Employees { get; init; }
            = Array.Empty<AssessmentQualityEmployeeOption>();
        public IReadOnlyList<AssessmentQualityOption> Statuses { get; init; }
            = Array.Empty<AssessmentQualityOption>();
        public IReadOnlyList<AssessmentQualityOption> FlagTypes { get; init; }
            = Array.Empty<AssessmentQualityOption>();
        public CycleQualitySummary? CycleQuality { get; init; }
    }

    public sealed class AssessmentQualityStatusCounts
    {
        public int Total { get; init; }
        public int Open { get; init; }
        public int InReview { get; init; }
        public int Confirmed { get; init; }
        public int Dismissed { get; init; }
        public string TotalLabel => AssessmentQualityQueueLabels.Count(Total);
        public string OpenLabel => AssessmentQualityQueueLabels.Count(Open);
        public string InReviewLabel => AssessmentQualityQueueLabels.Count(InReview);
        public string ConfirmedLabel => AssessmentQualityQueueLabels.Count(Confirmed);
        public string DismissedLabel => AssessmentQualityQueueLabels.Count(Dismissed);
    }

    public sealed class AssessmentQualityQueueItem
    {
        public Guid Id { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string EmployeeCode { get; init; } = AssessmentQualityQueueLabels.Unassigned;
        public Guid? EvaluationCycleId { get; init; }
        public string CycleTitle { get; init; } = AssessmentQualityQueueLabels.Unassigned;
        public Guid? AttemptId { get; init; }
        public string AssessmentName { get; init; } = AssessmentQualityQueueLabels.Unassigned;
        public string EvaluationType { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = AssessmentQualityQueueLabels.Unassigned;
        public DateTime? CompletedAt { get; init; }
        public string CompletedAtLabel { get; init; } = AssessmentQualityQueueLabels.Unassigned;
        public double? Score { get; init; }
        public string ScoreLabel { get; init; } = AssessmentQualityQueueLabels.Unassigned;
        public string? ResponseDisposition { get; init; }
        public string DispositionLabel { get; init; } = AssessmentQualityQueueLabels.Unassigned;
        public string Status { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public string FlagType { get; init; } = string.Empty;
        public string FlagTypeLabel { get; init; } = string.Empty;
        public string? Detail { get; init; }
        public DateTime CreatedAt { get; init; }
        public string CreatedAtLabel { get; init; } = string.Empty;
        public DateTime? ResolvedAt { get; init; }
        public string ResolvedAtLabel { get; init; } = AssessmentQualityQueueLabels.Unassigned;
        public string? ResolvedBy { get; init; }
        public string? ResolutionReason { get; init; }
        public bool CanStartReview { get; init; }
        public bool CanConfirm { get; init; }
        public bool CanDismiss { get; init; }
        public bool CanReopen { get; init; }
        public string AttemptSummary { get; init; } = AssessmentQualityQueueLabels.Unassigned;
    }

    public sealed class AssessmentQualityOption
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }

    public sealed class AssessmentQualityCycleOption
    {
        public Guid Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string DisplayLabel { get; init; } = string.Empty;
    }

    public sealed class AssessmentQualityEmployeeOption
    {
        public Guid EmployeeId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Code { get; init; } = string.Empty;
        public string DisplayLabel { get; init; } = string.Empty;
    }

    public sealed class AssessmentQualityAttemptOption
    {
        public Guid AttemptId { get; init; }
        public string DisplayLabel { get; init; } = string.Empty;
    }

    public sealed class CreateManualQualityFlagRequest
    {
        public Guid EmployeeId { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public Guid? AttemptId { get; init; }
        public string? FlagType { get; init; }
        public string? Detail { get; init; }
    }

    public sealed class AssessmentQualityScanResult
    {
        public int InspectedAttemptCount { get; init; }
        public int CreatedFlagCount { get; init; }
        public int SkippedDuplicateCount { get; init; }
        public IReadOnlyList<Guid> CreatedFlagIds { get; init; } = Array.Empty<Guid>();
        public string SummaryLabel { get; init; } = string.Empty;
    }

    public sealed class AssessmentQualityTransitionRequest
    {
        public Guid FlagId { get; init; }
        public string ToStatus { get; init; } = string.Empty;
        public string? ResolutionReason { get; init; }
    }
}
