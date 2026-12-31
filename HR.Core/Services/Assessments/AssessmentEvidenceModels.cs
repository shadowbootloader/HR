using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public sealed class EvidenceCoverageResult
    {
        public Guid AttemptId { get; init; }
        public int TotalCount { get; init; }
        public int PendingCount { get; init; }
        public int VerifiedCount { get; init; }
        public int RejectedCount { get; init; }
        public int ExpiredCount { get; init; }
        public int ActiveVerifiedCount { get; init; }
        public int MinimumRequired { get; init; }
        public bool IsRequirementMet { get; init; }
    }

    public sealed class BarrierGroupSummary
    {
        public int TotalCount { get; init; }
        public int ActiveCount { get; init; }
        public int ResolvedCount { get; init; }
        public int MaxSeverity { get; init; }
        public double AverageSeverity { get; init; }
    }

    public sealed class EvidenceReviewCandidate
    {
        public Guid UserId { get; init; }
        public string Username { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public Guid? EmployeeId { get; init; }
        public bool CanWrite { get; init; }
        public bool CanDecideAppeals { get; init; }
        public bool CanReadDirectory { get; init; }
        public bool IsHrOrAdmin { get; init; }
    }

    public sealed class EvidenceReviewerCatalog
    {
        private readonly IReadOnlyList<EvidenceReviewCandidate> _candidates;

        public EvidenceReviewerCatalog(IReadOnlyList<EvidenceReviewCandidate> candidates)
        {
            _candidates = candidates;
        }

        public bool HasAnotherAppealReviewer(Guid appellantEmployeeId, Guid? scorerEmployeeId)
        {
            var current = HR.Services.Auth.AuthSession.Current;
            foreach (var candidate in _candidates)
            {
                if (IsCurrentAccount(candidate, current))
                    continue;
                if (!candidate.CanDecideAppeals)
                    continue;
                if (!candidate.CanReadDirectory && candidate.EmployeeId != appellantEmployeeId)
                    continue;
                if (candidate.EmployeeId is Guid linked
                    && (linked == appellantEmployeeId || (scorerEmployeeId.HasValue && linked == scorerEmployeeId.Value)))
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        public bool HasAnotherReviewer(Guid employeeId, string? recordedBy)
        {
            var current = HR.Services.Auth.AuthSession.Current;
            foreach (var candidate in _candidates)
            {
                if (IsCurrentAccount(candidate, current))
                    continue;
                if (!candidate.CanWrite)
                    continue;
                if (!candidate.CanReadDirectory && candidate.EmployeeId != employeeId)
                    continue;
                if (MatchesSubmitter(recordedBy, candidate))
                    continue;
                return true;
            }

            return false;
        }

        public IReadOnlyList<EvidenceReviewCandidate> OtherAccountsThatCanWrite(Guid assessedEmployeeId)
        {
            var current = HR.Services.Auth.AuthSession.Current;
            var matches = new List<EvidenceReviewCandidate>();
            foreach (var candidate in _candidates)
            {
                if (IsCurrentAccount(candidate, current))
                    continue;
                if (!candidate.CanWrite)
                    continue;
                if (!candidate.CanReadDirectory && candidate.EmployeeId != assessedEmployeeId)
                    continue;
                if (candidate.EmployeeId == assessedEmployeeId)
                    continue;
                matches.Add(candidate);
            }

            return matches;
        }

        private static bool IsCurrentAccount(EvidenceReviewCandidate candidate, HR.Services.Auth.CurrentUser? current)
        {
            if (current == null)
                return false;
            if (current.UserId != Guid.Empty && candidate.UserId == current.UserId)
                return true;
            return string.Equals(candidate.Username, current.Username, StringComparison.Ordinal);
        }

        private static bool MatchesSubmitter(string? recordedBy, EvidenceReviewCandidate candidate)
        {
            if (string.IsNullOrWhiteSpace(recordedBy))
                return false;
            var submitter = recordedBy.Trim();
            return string.Equals(submitter, candidate.DisplayName, StringComparison.Ordinal)
                || string.Equals(submitter, candidate.Username, StringComparison.Ordinal);
        }
    }

    public sealed class CriterionEvidenceItem
    {
        public int EvidenceId { get; init; }
        public string Title { get; init; } = string.Empty;
        public string StoredStatus { get; init; } = string.Empty;
        public string EffectiveStatus { get; init; } = string.Empty;
        public DateTime? ValidUntil { get; init; }
        public string? CriterionCode { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public string? CycleTitle { get; init; }
    }

    public sealed class CriterionEvidenceGroup
    {
        public Guid? CompetencyId { get; init; }
        public string CriterionTitle { get; init; } = string.Empty;
        public string? CriterionCode { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public string? CycleTitle { get; init; }
        public IReadOnlyList<CriterionEvidenceItem> Evidence { get; init; } = Array.Empty<CriterionEvidenceItem>();
    }

    public sealed class ExternalBarrierSummary
    {
        public Guid EmployeeId { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public BarrierGroupSummary ExternalSystemic { get; init; } = new();
        public BarrierGroupSummary Individual { get; init; } = new();
        public int ManagerialCount { get; init; }
        public int ProcessCount { get; init; }
        public int ResourceCount { get; init; }
        public int ExternalCount { get; init; }
        public bool HasActiveExternalBarriers { get; init; }
    }

    public sealed class AssessmentEvidenceHistoryEvent
    {
        public int Id { get; init; }
        public DateTime OccurredAt { get; init; }
        public string OccurredAtText { get; init; } = string.Empty;
        public string? FromStatus { get; init; }
        public string FromStatusLabel { get; init; } = string.Empty;
        public string ToStatus { get; init; } = string.Empty;
        public string ToStatusLabel { get; init; } = string.Empty;
        public string? Actor { get; init; }
        public bool IsSelfReview { get; init; }
        public string SelfReviewLabel { get; init; } = string.Empty;
        public string? Text { get; init; }
    }

    public sealed class AssessmentEvidenceHistory
    {
        public int EvidenceId { get; init; }
        public string StoredStatus { get; init; } = string.Empty;
        public string? EmptyMessage { get; init; }
        public string? IncompleteHistoryMessage { get; init; }
        public IReadOnlyList<AssessmentEvidenceHistoryEvent> Events { get; init; }
            = Array.Empty<AssessmentEvidenceHistoryEvent>();
    }

    /// <summary>
    /// پیام‌های نبود سابقه بررسی. هیچ ردیف تاریخی حدس زده یا ساخته نمی‌شود.
    /// </summary>
    public static class AssessmentEvidenceHistoryMessages
    {
        public const string DecidedWithoutHistory =
            "این شاهد پیش از راه‌اندازی تاریخچه بررسی شده است؛ سابقه‌ای برای آن ثبت نشده است.";
        public const string PendingWithoutDecision =
            "این شاهد هنوز بررسی نشده است؛ سابقه‌ای برای آن ثبت نشده است.";
        public const string EarlierDecisionsNotRecorded =
            "نخستین ردیف تاریخچه از وضعیت در انتظار بررسی شروع نمی‌شود؛ تصمیم‌های پیش از آن ثبت نشده است.";
        public const string SelfReviewYes = "بازبینی توسط ثبت‌کننده";
        public const string SelfReviewNo = "بررسی عادی";

        public static string? EmptyHistoryMessage(string? storedStatus, int eventCount)
        {
            if (eventCount > 0)
                return null;
            return string.Equals(storedStatus, EvidenceVerificationStatuses.Pending, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(storedStatus)
                ? PendingWithoutDecision
                : DecidedWithoutHistory;
        }

        public static string? IncompleteHistoryMessage(string? firstFromStatus, int eventCount)
        {
            if (eventCount <= 0)
                return null;
            return string.Equals(firstFromStatus, EvidenceVerificationStatuses.Pending, StringComparison.Ordinal)
                ? null
                : EarlierDecisionsNotRecorded;
        }
    }

    /// <summary>
    /// نتیجه بارگذاری تاریخچه فقط وقتی اعمال می‌شود که همان شاهد هنوز باز باشد
    /// و درخواست تازه‌تری برای آن ردیف یا برای صفحه نیامده باشد.
    /// </summary>
    public static class AssessmentEvidenceHistoryLoad
    {
        public static bool ShouldApply(
            int requestedEvidenceId,
            int currentEvidenceId,
            int requestedLoadVersion,
            int currentLoadVersion,
            int requestedPageVersion,
            int currentPageVersion,
            bool historyStillOpen)
            => historyStillOpen
                && requestedEvidenceId == currentEvidenceId
                && requestedLoadVersion == currentLoadVersion
                && requestedPageVersion == currentPageVersion;
    }
}
