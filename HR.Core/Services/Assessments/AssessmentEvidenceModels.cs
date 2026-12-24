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
    }

    public sealed class CriterionEvidenceGroup
    {
        public Guid? CompetencyId { get; init; }
        public string CriterionTitle { get; init; } = string.Empty;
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
}
