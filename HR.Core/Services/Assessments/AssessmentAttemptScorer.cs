using System.Globalization;
using System.Text;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// همان قواعد قطعی <c>HR.Models.AssessmentScoringEngine</c>، بدون وابستگی به WPF.
    /// نمره ذخیره‌شده از تعریف آزمون و پاسخ‌های معتبر ساخته می‌شود، نه از نمره ارسالی کلاینت.
    /// </summary>
    public static class AssessmentAttemptScorer
    {
        public sealed class ScoredAttempt
        {
            public double TotalScore { get; init; }
            public string LevelLabel { get; init; } = "—";
            public string Summary { get; init; } = string.Empty;
            public IReadOnlyList<ScoredAnswer> Answers { get; init; } = Array.Empty<ScoredAnswer>();
            public IReadOnlyList<ScoredDimension> Dimensions { get; init; } = Array.Empty<ScoredDimension>();
        }

        public sealed class ScoredDimension
        {
            public string DimensionKey { get; init; } = string.Empty;
            public Guid? CompetencyId { get; init; }
            public double RawScore { get; init; }
            public double MaxScore { get; init; }
            public double NormalizedScore { get; init; }
        }

        public sealed class ScoredAnswer
        {
            public AssessmentQuestion Question { get; init; } = null!;
            public AssessmentOption? Option { get; init; }
            public double? NumericValue { get; init; }
            public string? TextValue { get; init; }
            public double Score { get; init; }
        }

        public static ScoredAttempt Score(Assessment assessment, IReadOnlyList<AnswerSave>? answers)
        {
            if (assessment == null) throw new ArgumentNullException(nameof(assessment));
            var incoming = answers ?? throw new InvalidOperationException("فهرست پاسخ‌ها نیامده است.");

            var questions = assessment.Questions.OrderBy(item => item.SortOrder).ThenBy(item => item.Code).ToList();
            var byCode = new Dictionary<string, AssessmentQuestion>(StringComparer.OrdinalIgnoreCase);
            foreach (var question in questions)
            {
                if (string.IsNullOrWhiteSpace(question.Code))
                    throw new InvalidOperationException("تعریف آزمون سؤال بدون شناسه دارد.");
                if (!byCode.TryAdd(question.Code, question))
                    throw new InvalidOperationException($"شناسه سؤال «{question.Code}» در تعریف آزمون تکراری است.");
            }

            var chosen = new Dictionary<string, AnswerSave>(StringComparer.OrdinalIgnoreCase);
            foreach (var answer in incoming)
            {
                if (answer == null || string.IsNullOrWhiteSpace(answer.QuestionCode))
                    throw new InvalidOperationException("یکی از پاسخ‌ها شناسه سؤال ندارد.");
                if (!byCode.TryGetValue(answer.QuestionCode, out var question))
                    throw new InvalidOperationException($"سؤال «{answer.QuestionCode}» جزو این آزمون نیست.");
                if (!chosen.TryAdd(question.Code, answer))
                    throw new InvalidOperationException($"پاسخ سؤال «{question.Code}» تکراری است.");
                if (!string.IsNullOrWhiteSpace(answer.OptionCode))
                {
                    var option = question.Options.FirstOrDefault(item =>
                        string.Equals(item.Code, answer.OptionCode, StringComparison.OrdinalIgnoreCase));
                    if (option == null)
                        throw new InvalidOperationException($"گزینه «{answer.OptionCode}» متعلق به سؤال «{question.Code}» نیست.");
                }
            }

            foreach (var question in questions.Where(item => item.IsRequired))
            {
                if (!chosen.TryGetValue(question.Code, out var answer) || !HasRequiredPayload(question, answer))
                    throw new InvalidOperationException($"پاسخ سؤال الزامی «{question.Code}» نیامده است.");
            }

            var normalize = assessment.NormalizeTo100;
            var questionScores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var unrounded = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var dimensionRaw = new Dictionary<string, List<(double Value, double Weight)>>(StringComparer.OrdinalIgnoreCase);
            var dimensionRawValues = new Dictionary<string, List<(double Raw, double Max, double Weight)>>(StringComparer.OrdinalIgnoreCase);
            var stored = new List<ScoredAnswer>();

            foreach (var question in questions)
            {
                chosen.TryGetValue(question.Code, out var answer);
                var type = ParseType(question);
                var option = ResolveOption(question, answer);
                var scored = IsScored(question, type);
                double persistedScore = 0;

                if (scored)
                {
                    var raw = ExtractRaw(question, type, answer, option);
                    if (raw != null)
                    {
                        var normalized = Normalize(question, type, raw.Value, normalize);
                        persistedScore = Math.Round(normalized, 2);
                        questionScores[question.Code] = persistedScore;
                        unrounded[question.Code] = normalized;
                        var weight = question.Weight;
                        if (!string.IsNullOrWhiteSpace(question.DimensionKey))
                        {
                            var key = question.DimensionKey.Trim();
                            if (!dimensionRaw.TryGetValue(key, out var list))
                            {
                                list = new List<(double, double)>();
                                dimensionRaw[key] = list;
                            }

                            list.Add((normalized, weight));

                            if (!dimensionRawValues.TryGetValue(key, out var rawList))
                            {
                                rawList = new List<(double, double, double)>();
                                dimensionRawValues[key] = rawList;
                            }

                            rawList.Add((raw.Value, QuestionMax(question, type), weight));
                        }
                    }
                }

                if (answer != null)
                {
                    stored.Add(new ScoredAnswer
                    {
                        Question = question,
                        Option = option,
                        NumericValue = answer.NumericValue,
                        TextValue = answer.TextValue,
                        Score = persistedScore
                    });
                }
            }

            var dimensions = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in dimensionRaw)
            {
                var weightSum = pair.Value.Sum(item => item.Weight);
                var average = weightSum > 0 ? pair.Value.Sum(item => item.Value * item.Weight) / weightSum : 0;
                dimensions[pair.Key] = Math.Round(average, 1);
            }

            double weightedSum = 0;
            double weightTotal = 0;
            foreach (var question in questions)
            {
                if (!unrounded.TryGetValue(question.Code, out var value)) continue;
                weightedSum += value * question.Weight;
                weightTotal += question.Weight;
            }

            double total;
            if (IsSum(assessment.ScoringMode))
            {
                total = questionScores.Count > 0 ? questionScores.Values.Sum() / questionScores.Count : 0;
            }
            else
            {
                total = weightTotal > 0 ? weightedSum / weightTotal : 0;
            }

            if (IsDimensionWeighted(assessment.ScoringMode) && dimensions.Count > 0 && assessment.Dimensions.Count > 0)
            {
                double weighted = 0;
                double weights = 0;
                foreach (var dimension in assessment.Dimensions)
                {
                    if (dimension == null || string.IsNullOrWhiteSpace(dimension.Key)) continue;
                    if (!dimensions.TryGetValue(dimension.Key.Trim(), out var value)) continue;
                    var weight = dimension.Weight <= 0 ? 1 : dimension.Weight;
                    weighted += value * weight;
                    weights += weight;
                }

                if (weights > 0) total = weighted / weights;
            }

            if (normalize) total = Math.Clamp(total, 0, 100);
            var storedTotal = Math.Round(total, 1);
            var compared = LevelComparisonBasisRules.ForScoring(assessment.LevelComparisonBasis) == LevelComparisonBasis.UnroundedScore
                ? total
                : storedTotal;
            var level = ResolveLevel(assessment.Levels, compared);

            return new ScoredAttempt
            {
                TotalScore = storedTotal,
                LevelLabel = level ?? "—",
                Summary = BuildSummary(assessment, storedTotal, level, dimensions),
                Answers = stored,
                Dimensions = BuildDimensionScores(assessment, dimensions, dimensionRawValues, normalize)
            };
        }

        private static IReadOnlyList<ScoredDimension> BuildDimensionScores(
            Assessment assessment,
            Dictionary<string, double> normalizedAverages,
            Dictionary<string, List<(double Raw, double Max, double Weight)>> rawValues,
            bool normalize)
        {
            var keys = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dimension in assessment.Dimensions)
            {
                if (dimension == null || string.IsNullOrWhiteSpace(dimension.Key))
                    continue;
                var key = dimension.Key.Trim();
                if (seen.Add(key))
                    keys.Add(key);
            }

            foreach (var key in rawValues.Keys)
            {
                if (seen.Add(key))
                    keys.Add(key);
            }

            var rows = new List<ScoredDimension>(keys.Count);
            foreach (var key in keys)
            {
                rawValues.TryGetValue(key, out var values);
                values ??= new List<(double Raw, double Max, double Weight)>();
                var weightSum = values.Sum(item => item.Weight);
                var rawScore = weightSum > 0 ? values.Sum(item => item.Raw * item.Weight) / weightSum : 0;
                var maxScore = weightSum > 0 ? values.Sum(item => item.Max * item.Weight) / weightSum : 0;
                double normalizedScore;
                if (normalize && normalizedAverages.TryGetValue(key, out var averaged))
                    normalizedScore = averaged;
                else if (maxScore > 0)
                    normalizedScore = rawScore / maxScore * 100.0;
                else
                    normalizedScore = 0;

                normalizedScore = Math.Clamp(Math.Round(normalizedScore, 1), 0, 100);
                var competencyId = assessment.Dimensions
                    .FirstOrDefault(item => item != null && string.Equals(item.Key?.Trim(), key, StringComparison.OrdinalIgnoreCase))
                    ?.CompetencyId;

                rows.Add(new ScoredDimension
                {
                    DimensionKey = key,
                    CompetencyId = competencyId,
                    RawScore = Math.Round(rawScore, 2),
                    MaxScore = Math.Round(maxScore, 2),
                    NormalizedScore = normalizedScore
                });
            }

            return rows;
        }

        private static double QuestionMax(AssessmentQuestion question, string type)
        {
            if (IsChoice(type) && question.Options.Count > 0)
                return question.Options.Max(item => item.Score);
            if (question.MaxValue != null)
                return question.MaxValue.Value;
            return DefaultMax(type);
        }

        private static bool HasRequiredPayload(AssessmentQuestion question, AnswerSave answer)
        {
            var type = ParseType(question);
            if (IsText(type)) return !string.IsNullOrWhiteSpace(answer.TextValue);
            if (IsChoice(type)) return !string.IsNullOrWhiteSpace(answer.OptionCode);
            if (IsNumeric(type) || IsRankOrMatrix(type)) return answer.NumericValue != null;
            return false;
        }

        private static string ParseType(AssessmentQuestion question)
        {
            var type = question.QuestionType?.Trim() ?? string.Empty;
            if (IsText(type) || IsChoice(type) || IsNumeric(type) || IsRankOrMatrix(type)) return type;
            throw new InvalidOperationException($"نوع سؤال «{question.Code}» برای محاسبه پشتیبانی نمی‌شود.");
        }

        private static AssessmentOption? ResolveOption(AssessmentQuestion question, AnswerSave? answer)
        {
            if (answer == null || string.IsNullOrWhiteSpace(answer.OptionCode)) return null;
            return question.Options.First(item =>
                string.Equals(item.Code, answer.OptionCode, StringComparison.OrdinalIgnoreCase));
        }

        private static double? ExtractRaw(AssessmentQuestion question, string type, AnswerSave? answer, AssessmentOption? option)
        {
            if (answer == null) return null;
            if (IsChoice(type))
            {
                if (option == null) return null;
                return option.Score;
            }

            if (IsNumeric(type) || IsRankOrMatrix(type)) return answer.NumericValue;
            return null;
        }

        private static double Normalize(AssessmentQuestion question, string type, double raw, bool to100)
        {
            if (!to100) return raw;
            double min = question.MinValue ?? DefaultMin(type);
            double max = question.MaxValue ?? DefaultMax(type);
            if (IsChoice(type) && question.Options.Count > 0)
            {
                min = question.Options.Min(item => item.Score);
                max = question.Options.Max(item => item.Score);
            }

            if (max <= min) return raw <= min ? 0 : 100;
            return Math.Clamp((raw - min) / (max - min) * 100, 0, 100);
        }

        private static string? ResolveLevel(IEnumerable<AssessmentLevel> levels, double total)
        {
            var list = levels?.Where(item => item != null).ToList() ?? new List<AssessmentLevel>();
            if (list.Count == 0) return null;
            var exact = list.FirstOrDefault(item => Contains(item, total));
            if (exact != null) return exact.Label;
            return list
                .OrderBy(item => OutsideDistance(item, total))
                .First()
                .Label;
        }

        private static bool Contains(AssessmentLevel level, double total)
        {
            var minOk = level.MinInclusive ? total >= level.MinScore : total > level.MinScore;
            var maxOk = level.MaxInclusive ? total <= level.MaxScore : total < level.MaxScore;
            return minOk && maxOk;
        }

        private static double OutsideDistance(AssessmentLevel level, double total)
        {
            var below = level.MinInclusive ? total < level.MinScore : total <= level.MinScore;
            var above = level.MaxInclusive ? total > level.MaxScore : total >= level.MaxScore;
            if (below)
            {
                var distance = level.MinScore - total;
                return distance > 0 ? distance : double.Epsilon;
            }

            if (above)
            {
                var distance = total - level.MaxScore;
                return distance > 0 ? distance : double.Epsilon;
            }

            return 0;
        }

        private static string BuildSummary(Assessment assessment, double total, string? level, Dictionary<string, double> dimensions)
        {
            var text = new StringBuilder();
            text.Append(string.Create(CultureInfo.CurrentCulture, $"آزمون «{assessment.Title}» با امتیاز {total:0.#} در سطح «{level ?? "—"}» قرار گرفت."));
            if (dimensions.Count > 0)
            {
                text.Append(" ابعاد: ");
                text.Append(string.Join("، ", dimensions.Select(pair =>
                {
                    var title = assessment.Dimensions.FirstOrDefault(item =>
                        string.Equals(item.Key, pair.Key, StringComparison.OrdinalIgnoreCase))?.Title ?? pair.Key;
                    return string.Create(CultureInfo.CurrentCulture, $"{title} {pair.Value:0.#}");
                })));
                text.Append('.');
            }

            return text.ToString();
        }

        private static bool IsScored(AssessmentQuestion question, string type) =>
            question.CountsTowardTotal && question.Weight > 0 && !IsText(type);

        private static bool IsSum(string? mode) => string.Equals(mode, "sum", StringComparison.OrdinalIgnoreCase);

        private static bool IsDimensionWeighted(string? mode) =>
            string.Equals(mode, "dimensionWeighted", StringComparison.OrdinalIgnoreCase);

        private static bool IsChoice(string type) =>
            type.Equals("SingleChoice", StringComparison.OrdinalIgnoreCase) ||
            type.Equals("MultiChoice", StringComparison.OrdinalIgnoreCase);

        private static bool IsNumeric(string type) =>
            type.Equals("Likert", StringComparison.OrdinalIgnoreCase) ||
            type.Equals("Scale", StringComparison.OrdinalIgnoreCase);

        private static bool IsRankOrMatrix(string type) =>
            type.Equals("Ranking", StringComparison.OrdinalIgnoreCase) ||
            type.Equals("Matrix", StringComparison.OrdinalIgnoreCase);

        private static bool IsText(string type) =>
            type.Equals("TextShort", StringComparison.OrdinalIgnoreCase) ||
            type.Equals("TextLong", StringComparison.OrdinalIgnoreCase);

        private static int DefaultMin(string type) => IsNumeric(type) && type.Equals("Likert", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        private static int DefaultMax(string type)
        {
            if (type.Equals("Likert", StringComparison.OrdinalIgnoreCase)) return 5;
            if (type.Equals("Scale", StringComparison.OrdinalIgnoreCase)) return 10;
            return 0;
        }
    }
}
