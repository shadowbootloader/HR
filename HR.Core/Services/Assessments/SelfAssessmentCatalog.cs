using HR.Data.Entities;
using HR.Services.Data;

namespace HR.Services.Assessments
{
    /// <summary>خودارزیابی اسلایدری. متن سؤال‌ها همان برچسب‌های فرم است.</summary>
    public static class SelfAssessmentCatalog
    {
        public const string Code = "self-sliders";

        public static AssessmentRecord Create()
        {
            var record = new AssessmentRecord
            {
                Code = Code,
                Title = "خودارزیابی",
                Category = "خودارزیابی",
                Description = "امتیاز هر مورد از ۰ تا ۱۰۰",
                ScoringMode = "weightedSum",
                NormalizeTo100 = true,
                EstimatedMinutes = 5,
                QuestionsPerPage = 2,
                LevelComparisonBasis = LevelComparisonBasis.UnroundedScore,
                Levels = LevelBands().ToList()
            };

            var order = 1;
            foreach (var dimension in ProfileInsights.Dimensions)
            {
                record.Questions.Add(new QuestionRecord
                {
                    Code = "s" + order,
                    SortOrder = order,
                    QuestionType = "Scale",
                    Text = dimension.Label,
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = 0,
                    MaxValue = 100,
                    MinLabel = "۰",
                    MaxLabel = "۱۰۰"
                });
                order++;
            }

            return record;
        }

        /// <summary>
        /// سطح‌های ذخیره‌شده را فقط اضافه می‌کند. ردیف سطح موجود و تلاش‌های قبلی بازنویسی نمی‌شوند.
        /// </summary>
        public static bool ApplyStoredLevels(Assessment assessment)
        {
            if (assessment == null) throw new ArgumentNullException(nameof(assessment));
            var changed = false;
            if (assessment.LevelComparisonBasis != LevelComparisonBasis.UnroundedScore)
            {
                assessment.LevelComparisonBasis = LevelComparisonBasis.UnroundedScore;
                changed = true;
            }

            foreach (var level in LevelBands())
            {
                if (assessment.Levels.Any(item => item.Label == level.Label))
                    continue;

                assessment.Levels.Add(new AssessmentLevel
                {
                    LevelId = Guid.NewGuid(),
                    MinScore = level.MinScore,
                    MaxScore = level.MaxScore,
                    MinInclusive = level.MinInclusive,
                    MaxInclusive = level.MaxInclusive,
                    Label = level.Label,
                    ColorHex = level.ColorHex
                });
                changed = true;
            }

            return changed;
        }

        /// <summary>
        /// همان برچسب‌های <see cref="ToAttempt"/>. رنگ‌ها همان جفت‌های موجود این برچسب‌ها در ارزیابی مدیر است.
        /// </summary>
        public static IEnumerable<LevelRecord> LevelBands()
        {
            yield return Band(0, true, 50, false, "نیاز به توسعه", "#FB7185");
            yield return Band(50, true, 75, false, "قابل قبول", "#FBBF24");
            yield return Band(75, true, 100, true, "قوی", "#34D399");
        }

        private static LevelRecord Band(double min, bool minInclusive, double max, bool maxInclusive, string label, string color)
            => new()
            {
                MinScore = min,
                MinInclusive = minInclusive,
                MaxScore = max,
                MaxInclusive = maxInclusive,
                Label = label,
                ColorHex = color
            };

        public static AttemptSave ToAttempt(Guid employeeId, SelfAssessmentScores scores, DateTime when)
        {
            var values = ProfileInsights.Dimensions.Select(item => (double)item.Value(scores)).ToList();
            var average = values.Count == 0 ? 0 : values.Average();
            return new AttemptSave
            {
                AssessmentCode = Code,
                EmployeeId = employeeId,
                StartedAt = when,
                SubmittedAt = when,
                TotalScore = Math.Round(average, 2),
                LevelLabel = average >= 75 ? "قوی" : average >= 50 ? "قابل قبول" : "نیاز به توسعه",
                Summary = "میانگین خودارزیابی",
                Answers = values.Select((value, index) => new AnswerSave
                {
                    QuestionCode = "s" + (index + 1),
                    NumericValue = value,
                    Score = value
                }).ToList()
            };
        }
    }
}
