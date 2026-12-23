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
        /// چهار سطح قرارداد را روی همین تعریف می‌نشاند. ردیف هم‌برچسب به‌روز می‌شود و تکرارش حذف می‌شود.
        /// تلاش‌های ذخیره‌شده دست نمی‌خورند؛ <c>AssessmentAttempt</c> به <c>AssessmentLevel</c> کلید خارجی ندارد.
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
                var matches = assessment.Levels.Where(item => item.Label == level.Label).ToList();
                if (matches.Count == 0)
                {
                    // کلید را خالی می‌گذاریم تا EF ردیف تازه را Added ببیند. Guid ازپیش‌ساخته روی والد ردیابی‌شده
                    // با قرارداد ValueGeneratedOnAdd به‌صورت Modified علامت می‌خورد و UPDATE صفرردیفی می‌سازد.
                    assessment.Levels.Add(new AssessmentLevel
                    {
                        MinScore = level.MinScore,
                        MaxScore = level.MaxScore,
                        MinInclusive = level.MinInclusive,
                        MaxInclusive = level.MaxInclusive,
                        Label = level.Label,
                        ColorHex = level.ColorHex
                    });
                    changed = true;
                    continue;
                }

                var keeper = matches[0];
                if (keeper.MinScore != level.MinScore
                    || keeper.MaxScore != level.MaxScore
                    || keeper.MinInclusive != level.MinInclusive
                    || keeper.MaxInclusive != level.MaxInclusive
                    || keeper.ColorHex != level.ColorHex)
                {
                    keeper.MinScore = level.MinScore;
                    keeper.MaxScore = level.MaxScore;
                    keeper.MinInclusive = level.MinInclusive;
                    keeper.MaxInclusive = level.MaxInclusive;
                    keeper.ColorHex = level.ColorHex;
                    changed = true;
                }

                foreach (var extra in matches.Skip(1))
                {
                    assessment.Levels.Remove(extra);
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>
        /// ترتیب نمایش، صعودی بر <c>MinScore</c> است. <c>AssessmentLevel</c> ستون ترتیب ندارد.
        /// </summary>
        public static IEnumerable<LevelRecord> LevelBands()
        {
            yield return Band(0, true, 25, false, "نیازمند بهبود فوری", "#EF4444");
            yield return Band(25, true, 50, false, "نیاز به توسعه", "#FB7185");
            yield return Band(50, true, 75, false, "قابل قبول", "#FBBF24");
            yield return Band(75, true, 100, true, "قوی", "#34D399");
        }

        /// <summary>
        /// برچسب DTO از همان بازه‌های بذر، روی میانگین گردنشده.
        /// </summary>
        public static string LabelFor(double average)
        {
            foreach (var level in LevelBands())
            {
                var minOk = level.MinInclusive ? average >= level.MinScore : average > level.MinScore;
                var maxOk = level.MaxInclusive ? average <= level.MaxScore : average < level.MaxScore;
                if (minOk && maxOk)
                    return level.Label;
            }

            var bands = LevelBands().ToList();
            if (average < bands[0].MinScore)
                return bands[0].Label;
            return bands[^1].Label;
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
                LevelLabel = LabelFor(average),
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
