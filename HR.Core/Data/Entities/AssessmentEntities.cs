using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace HR.Data.Entities
{
    /// <summary>
    /// مبنای مقایسه سطح. مقدار ناشناخته هنگام نمره‌دهی مثل <see cref="RoundedScore"/> است.
    /// </summary>
    public enum LevelComparisonBasis
    {
        RoundedScore = 0,
        UnroundedScore = 1
    }

    public static class LevelComparisonBasisRules
    {
        public static LevelComparisonBasis ForScoring(LevelComparisonBasis value)
            => value == LevelComparisonBasis.UnroundedScore
                ? LevelComparisonBasis.UnroundedScore
                : LevelComparisonBasis.RoundedScore;

        public static LevelComparisonBasis ForScoring(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return LevelComparisonBasis.RoundedScore;
            return Enum.TryParse(stored, ignoreCase: false, out LevelComparisonBasis value)
                ? ForScoring(value)
                : LevelComparisonBasis.RoundedScore;
        }

        public static void RequireDefined(LevelComparisonBasis value)
        {
            if (!Enum.IsDefined(value))
                throw new InvalidOperationException("مبنای مقایسه سطح آزمون نامعتبر است.");
        }
    }

    public class Assessment
    {
        public Guid AssessmentId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Category { get; set; } = string.Empty;
        public string ScoringMode { get; set; } = "weightedSum";
        public bool NormalizeTo100 { get; set; } = true;
        public int EstimatedMinutes { get; set; }
        public int QuestionsPerPage { get; set; } = 2;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public LevelComparisonBasis LevelComparisonBasis { get; set; } = LevelComparisonBasis.RoundedScore;
        public int Version { get; set; } = 1;
        public string Status { get; set; } = AssessmentStatuses.Published;
        public Guid? ParentAssessmentId { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
        public DateTime? PublishedAt { get; set; }
        public DateTime? RetiredAt { get; set; }
        public int? ValidityDays { get; set; }
        public int? MaxAttempts { get; set; }
        public int? RetakeCooldownDays { get; set; }
        public string EvaluationAxis { get; set; } = EvaluationAxes.General;

        public Assessment? ParentAssessment { get; set; }
        public ICollection<AssessmentDimension> Dimensions { get; set; } = new List<AssessmentDimension>();
        public ICollection<AssessmentLevel> Levels { get; set; } = new List<AssessmentLevel>();
        public ICollection<AssessmentQuestion> Questions { get; set; } = new List<AssessmentQuestion>();
        public ICollection<AssessmentAttempt> Attempts { get; set; } = new List<AssessmentAttempt>();
    }

    public static class AssessmentStatuses
    {
        public const string Draft = "Draft";
        public const string Published = "Published";
        public const string Retired = "Retired";

        public static string Normalize(string? stored)
        {
            if (string.Equals(stored, Draft, StringComparison.OrdinalIgnoreCase)) return Draft;
            if (string.Equals(stored, Retired, StringComparison.OrdinalIgnoreCase)) return Retired;
            return Published;
        }

        public static bool IsDraft(string? stored) => Normalize(stored) == Draft;
        public static bool IsPublished(string? stored) => Normalize(stored) == Published;
        public static bool IsRetired(string? stored) => Normalize(stored) == Retired;

        public static void RequireDefined(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return;
            if (stored is Draft or Published or Retired) return;
            throw new InvalidOperationException("وضعیت چرخه عمر آزمون نامعتبر است.");
        }
    }

    public static class EvaluationAxes
    {
        public const string General = "General";
        public const string Performance = "Performance";
        public const string Potential = "Potential";
        public const string Criticality = "Criticality";

        public static readonly string[] All = { General, Performance, Potential, Criticality };

        public static string Normalize(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return General;
            var trimmed = stored.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return General;
        }

        public static bool IsDefined(string? stored)
            => stored is General or Performance or Potential or Criticality;

        public static void RequireDefined(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return;
            if (IsDefined(stored.Trim()))
                return;
            throw new InvalidOperationException("محور ارزیابی آزمون نامعتبر است.");
        }
    }

    public class EmployeeCriticalityAssessment
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public int RoleCriticalityLevel { get; set; }
        public int KnowledgeScarcityLevel { get; set; }
        public int ReplacementRiskLevel { get; set; }
        public decimal SummaryScore { get; set; }
        public string? Notes { get; set; }
        public DateTime AssessedAt { get; set; }
        public string? AssessedBy { get; set; }
        public DateTime? ValidUntil { get; set; }

        public Employee Employee { get; set; } = null!;
    }

    public class Competency
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string? Description { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        public ICollection<AssessmentDimension> Dimensions { get; set; } = new List<AssessmentDimension>();
    }

    public class AssessmentDimension
    {
        public Guid DimensionId { get; set; }
        public Guid AssessmentId { get; set; }
        public Guid? CompetencyId { get; set; }
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public double Weight { get; set; }
        public Assessment Assessment { get; set; } = null!;
        public Competency? Competency { get; set; }
    }

    public class AssessmentLevel
    {
        public Guid LevelId { get; set; }
        public Guid AssessmentId { get; set; }
        public double MinScore { get; set; }
        public double MaxScore { get; set; }
        public bool MinInclusive { get; set; } = true;
        public bool MaxInclusive { get; set; } = true;
        public string Label { get; set; } = string.Empty;
        public string ColorHex { get; set; } = "#94A3B8";
        public Assessment Assessment { get; set; } = null!;
    }

    public class AssessmentQuestion
    {
        public Guid QuestionId { get; set; }
        public Guid AssessmentId { get; set; }
        public string Code { get; set; } = string.Empty;
        public int SortOrder { get; set; }
        public string QuestionType { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public string? HelpText { get; set; }
        public bool IsRequired { get; set; } = true;
        public bool CountsTowardTotal { get; set; } = true;
        public double Weight { get; set; } = 1;
        public string? DimensionKey { get; set; }
        public int? MinValue { get; set; }
        public int? MaxValue { get; set; }
        public string? MinLabel { get; set; }
        public string? MaxLabel { get; set; }
        public Assessment Assessment { get; set; } = null!;
        public ICollection<AssessmentOption> Options { get; set; } = new List<AssessmentOption>();
    }

    public class AssessmentOption
    {
        public Guid OptionId { get; set; }
        public Guid QuestionId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public double Score { get; set; }
        public int SortOrder { get; set; }
        public AssessmentQuestion Question { get; set; } = null!;
    }

    public class AssessmentAttempt
    {
        public Guid AttemptId { get; set; }
        public Guid AssessmentId { get; set; }
        public Guid EmployeeId { get; set; }
        public string Status { get; set; } = "Completed";
        public DateTime StartedAt { get; set; }
        public DateTime? SubmittedAt { get; set; }
        public double? TotalScore { get; set; }
        public string? LevelLabel { get; set; }
        public string? Summary { get; set; }
        public int? AssessmentVersion { get; set; }
        public string? AssessmentTitleSnapshot { get; set; }
        public string? AssessmentCategorySnapshot { get; set; }
        public int? ProjectId { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public string EvaluationType { get; set; } = EvaluationTypes.Self;
        public Guid? EvaluationCycleId { get; set; }
        public int AttemptNumber { get; set; } = 1;
        public DateTime? ValidUntil { get; set; }
        public string? ResponseDisposition { get; set; }
        /// <summary>
        /// حسابی که این تلاش را ذخیره کرده است. در خواندن، خروجی و گزارش نشان داده نمی‌شود.
        /// </summary>
        [JsonIgnore]
        public Guid? RecordedByUserId { get; set; }
        public Assessment Assessment { get; set; } = null!;
        public Employee Employee { get; set; } = null!;
        public Project? Project { get; set; }
        public Employee? EvaluatorEmployee { get; set; }
        public EvaluationCycle? EvaluationCycle { get; set; }
        public ICollection<AssessmentAnswer> Answers { get; set; } = new List<AssessmentAnswer>();
        public ICollection<AttemptDimensionScore> DimensionScores { get; set; } = new List<AttemptDimensionScore>();

        /// <summary>فقط برای پاسخ سرویس. در پایگاه ذخیره نمی‌شود.</summary>
        [NotMapped]
        public bool AssessorIdentityConfidential { get; set; }

        /// <summary>فقط برای پاسخ سرویس. در پایگاه ذخیره نمی‌شود.</summary>
        [NotMapped]
        public string AssessorIdentityLabel { get; set; } = string.Empty;
    }

    public class AssessmentAnswer
    {
        public Guid AnswerId { get; set; }
        public Guid AttemptId { get; set; }
        public Guid QuestionId { get; set; }
        public Guid? OptionId { get; set; }
        public double? NumericValue { get; set; }
        public string? TextValue { get; set; }
        public double Score { get; set; }
        public AssessmentAttempt Attempt { get; set; } = null!;
        public AssessmentQuestion Question { get; set; } = null!;
        public AssessmentOption? Option { get; set; }
    }
}
