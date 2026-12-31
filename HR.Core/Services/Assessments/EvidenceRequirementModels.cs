using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// وضعیت پوشش مدرک برای یک معیار. کمبود مدرک نمره صفر نیست.
    /// </summary>
    public enum CriterionEvidenceStatus
    {
        Satisfied = 1,
        InsufficientEvidence = 2,
        NotRequired = 3
    }

    /// <summary>
    /// ردیف جایگزینی الزام مدرک برای یک نسخه شناسنامه شغل.
    /// </summary>
    public sealed class EvidenceRequirementDraft
    {
        public Guid? CompetencyId { get; set; }
        public string? KpiCode { get; set; }
        public string CriterionCode { get; set; } = string.Empty;
        public string? EvidenceType { get; set; }
        public int MinimumCount { get; set; }
        public int? MaxAgeDays { get; set; }
        public bool RequiresVerification { get; set; } = true;
        public string? Sensitivity { get; set; }
    }

    public sealed class EvidenceRequirementRecord
    {
        public Guid Id { get; init; }
        public Guid? JobProfileVersionId { get; init; }
        public Guid? CompetencyId { get; init; }
        public string? KpiCode { get; init; }
        public string CriterionCode { get; init; } = string.Empty;
        public string? EvidenceType { get; init; }
        public int MinimumCount { get; init; }
        public int? MaxAgeDays { get; init; }
        public bool RequiresVerification { get; init; }
        public string? Sensitivity { get; init; }
    }

    public static class CriterionEvidenceStatusLabels
    {
        public static string Persian(CriterionEvidenceStatus status) => status switch
        {
            CriterionEvidenceStatus.Satisfied => "پوشش مدرک کافی است",
            CriterionEvidenceStatus.InsufficientEvidence => "مدرک کافی نیست",
            CriterionEvidenceStatus.NotRequired => "الزام مدرک تعریف نشده است",
            _ => status.ToString()
        };
    }

    internal static class EvidenceRequirementRules
    {
        public static bool Qualifies(
            AssessmentEvidence evidence,
            EvidenceRequirement requirement,
            DateTime utcNow)
        {
            if (evidence.EmployeeId == Guid.Empty)
                return false;

            var effective = EvidenceVerificationStatuses.EffectiveStatus(
                evidence.VerificationStatus, evidence.ValidUntil, utcNow);
            if (effective != EvidenceVerificationStatuses.Verified)
                return false;

            if (requirement.RequiresVerification
                && !string.Equals(evidence.VerificationStatus, EvidenceVerificationStatuses.Verified, StringComparison.Ordinal))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(requirement.EvidenceType)
                && !string.Equals(evidence.EvidenceType, requirement.EvidenceType, StringComparison.Ordinal))
            {
                return false;
            }

            if (requirement.CompetencyId is Guid competencyId
                && evidence.CompetencyId != competencyId)
            {
                return false;
            }

            if (requirement.MaxAgeDays is int maxAge)
            {
                var oldest = utcNow.AddDays(-maxAge);
                if (evidence.RecordedAt < oldest)
                    return false;
            }

            return true;
        }
    }
}
