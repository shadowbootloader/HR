using HR.Data.Entities;

namespace HR.Services.Ai
{
    public static class ResumeSkillCategories
    {
        public const string Technical = "مهارت فنی";
        public const string Soft = "مهارت نرم";
        public const string Competency = "شایستگی سازمانی";
    }

    public static class ResumeSkillSources
    {
        public const string Ai = "AI";
        public const string LocalParser = "LocalParser";
        public const string Manual = "Manual";
        public const string AiEditedBySpecialist = "AiEditedBySpecialist";

        public static readonly string[] All = { Ai, LocalParser, Manual, AiEditedBySpecialist };

        public static bool IsDefined(string? value)
            => value is Ai or LocalParser or Manual or AiEditedBySpecialist;

        public static string Normalize(string? value)
            => IsDefined(value?.Trim()) ? value!.Trim() : Manual;

        public static string ToPersian(string? value) => Normalize(value) switch
        {
            Ai => "AI",
            LocalParser => "پارسر داخلی",
            AiEditedBySpecialist => "ویرایش متخصص روی پیش‌نویس AI",
            _ => "ورود دستی"
        };
    }

    public static class SkillConfidenceLevels
    {
        public const string Low = "Low";
        public const string Medium = "Medium";
        public const string High = "High";

        public static readonly string[] All = { Low, Medium, High };

        public static bool IsDefined(string? value)
            => value is Low or Medium or High;

        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return Medium;

            var trimmed = value.Trim();
            if (IsDefined(trimmed))
                return trimmed;

            if (trimmed.Equals("low", StringComparison.OrdinalIgnoreCase)
                || trimmed is "پایین" or "کم")
                return Low;
            if (trimmed.Equals("high", StringComparison.OrdinalIgnoreCase)
                || trimmed is "بالا" or "زیاد")
                return High;
            if (trimmed.Equals("medium", StringComparison.OrdinalIgnoreCase)
                || trimmed is "متوسط")
                return Medium;

            if (int.TryParse(trimmed, out var numeric))
                return FromLegacyNumber(numeric);

            return Medium;
        }

        /// <summary>
        /// نگاشت هر عدد قدیمی مدل به سه سطح گسسته. عدد ۰ تا ۱۰۰ هرگز به‌عنوان اطمینان نمایش داده نمی‌شود.
        /// </summary>
        public static string FromLegacyNumber(int value)
        {
            if (value <= 3)
            {
                return value switch
                {
                    <= 1 => Low,
                    2 => Medium,
                    _ => High
                };
            }

            if (value <= 40)
                return Low;
            if (value <= 70)
                return Medium;
            return High;
        }

        public static string ToPersian(string? value) => Normalize(value) switch
        {
            Low => "پایین",
            High => "بالا",
            _ => "متوسط"
        };
    }

    public static class SkillVerificationStatuses
    {
        public const string Claimed = "Claimed";
        public const string Pending = "Pending";
        public const string Verified = "Verified";
        public const string Rejected = "Rejected";

        public static readonly string[] All = { Claimed, Pending, Verified, Rejected };

        public static bool IsDefined(string? value)
            => value is Claimed or Pending or Verified or Rejected;

        public static string Normalize(string? value)
            => IsDefined(value?.Trim()) ? value!.Trim() : Claimed;

        public static string ToPersian(string? value) => Normalize(value) switch
        {
            Pending => "در انتظار بررسی",
            Verified => "تأییدشده",
            Rejected => "ردشده",
            _ => "خوداظهاری"
        };

        public static double RankingWeight(string? value) => Normalize(value) switch
        {
            Verified => 1.0,
            Pending => 0.75,
            Claimed => 0.55,
            _ => 0
        };
    }

    public static class SkillsReviewContexts
    {
        public const string Hiring = "Hiring";
        public const string ProfileCompletion = "ProfileCompletion";
        public const string PeriodicReview = "PeriodicReview";

        public static string ToPersian(string? value) => value switch
        {
            Hiring => "جذب",
            PeriodicReview => "بازبینی دوره‌ای",
            _ => "تکمیل پرونده"
        };
    }

    public sealed class ResumeSkillItem
    {
        public bool Selected { get; set; } = true;
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = ResumeSkillCategories.Technical;
        public int ProficiencyLevel { get; set; } = 3;
        public string? CompetencyCode { get; set; }
        public Guid? CompetencyId { get; set; }
        public string Source { get; set; } = ResumeSkillSources.Manual;
        public string? EvidenceType { get; set; }
        public string? EvidenceQuote { get; set; }
        public string? SourceSection { get; set; }
        public string? ReferencePathOrUrl { get; set; }
        public string ConfidenceLevel { get; set; } = SkillConfidenceLevels.Medium;
        public bool QuoteVerified { get; set; }
        public string VerificationStatus { get; set; } = SkillVerificationStatuses.Claimed;
        public int? OriginalAiLevel { get; set; }
        public string? ReviewNote { get; set; }
        public string? RejectReason { get; set; }
        public bool UnknownCompetency { get; set; }
        public bool HumanOverride { get; set; }

        public string ProficiencyLabel => ProficiencyLevel switch
        {
            <= 1 => "مقدماتی",
            2 => "مقدماتی",
            3 => "متوسط",
            4 => "پیشرفته",
            _ => "حرفه‌ای"
        };

        public string SourceLabel => ResumeSkillSources.ToPersian(Source);
        public string ConfidenceLabel => SkillConfidenceLevels.ToPersian(ConfidenceLevel);
        public string VerificationLabel => SkillVerificationStatuses.ToPersian(VerificationStatus);
        public string EvidenceTypeLabel => EvidenceTypePersian.ToPersian(EvidenceType);
        public string GroundingLabel => QuoteVerified ? "تطابق نقل‌قول" : "هشدار: نقل‌قول نیازمند بررسی";
        public bool NeedsGroundingWarning =>
            !QuoteVerified
            || UnknownCompetency
            || (string.Equals(Source, ResumeSkillSources.Ai, StringComparison.Ordinal)
                && string.IsNullOrWhiteSpace(EvidenceQuote));

        public bool BlocksAutoApproval =>
            NeedsGroundingWarning && !HumanOverride;
    }

    public static class EvidenceTypePersian
    {
        public static string ToPersian(string? value) => value switch
        {
            EvidenceTypes.Document => "مدرک / گواهی",
            EvidenceTypes.WorkSample => "نمونه کار",
            EvidenceTypes.ProjectDeliverable => "خروجی پروژه",
            EvidenceTypes.MeetingMinutes => "صورتجلسه",
            EvidenceTypes.Approval => "تأیید سرپرست",
            EvidenceTypes.BehavioralExample => "نمونه رفتاری / مصاحبه",
            _ => "—"
        };
    }

    public sealed class ResumeExtractionResult
    {
        public Guid EmployeeId { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string RawText { get; set; } = string.Empty;
        public bool UsedAi { get; set; }
        public string SourceLabel { get; set; } = "منطق داخلی / بدون مدل";
        public string DraftSource { get; set; } = ResumeSkillSources.LocalParser;
        public string Summary { get; set; } = string.Empty;
        public List<ResumeSkillItem> Skills { get; set; } = new();
        public List<string> Experience { get; set; } = new();
        public List<string> Education { get; set; } = new();
        public List<string> Certifications { get; set; } = new();
        public string? Warning { get; set; }
        public bool HasGroundingWarnings => Skills.Any(item => item.NeedsGroundingWarning);
        public bool BlocksAutoApproval => Skills.Any(item => item.Selected && item.BlocksAutoApproval);
    }

    public sealed class ResumeApplyResult
    {
        public int SavedAbilities { get; init; }
        public int SavedCompetencyLinks { get; init; }
        public int SavedEvidence { get; init; }
        public int SavedClaimed { get; init; }
        public int SavedVerified { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    internal sealed class AiResumePayload
    {
        public List<AiResumeSkillPayload>? TechnicalSkills { get; set; }
        public List<AiResumeSkillPayload>? SoftSkills { get; set; }
        public List<AiResumeSkillPayload>? SuggestedCompetencies { get; set; }
        public List<string>? Experience { get; set; }
        public List<string>? Education { get; set; }
        public List<string>? Certifications { get; set; }
        public string? Summary { get; set; }
    }

    internal sealed class AiResumeSkillPayload
    {
        public string? Name { get; set; }
        public string? Title { get; set; }
        public string? Code { get; set; }
        public int? Level { get; set; }
        public int? Proficiency { get; set; }
        public string? EvidenceQuote { get; set; }
        public string? Quote { get; set; }
        public string? SourceSection { get; set; }
        public string? Section { get; set; }
        public string? EvidenceType { get; set; }
        public string? ReferencePathOrUrl { get; set; }
        public string? Reference { get; set; }
        public string? Confidence { get; set; }
        public string? ConfidenceLevel { get; set; }
        public int? ConfidenceScore { get; set; }
    }
}
