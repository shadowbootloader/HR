using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// مقایسه پاسخ ورودی با پاسخ ذخیره‌شده، بدون نمره‌دهی و بدون تعریف زنده آزمون.
    /// </summary>
    public static class AssessmentAttemptAnswerComparison
    {
        public static bool SameAsStored(AssessmentAttempt stored, IReadOnlyList<AnswerSave>? incoming)
        {
            ArgumentNullException.ThrowIfNull(stored);

            var questions = (stored.Assessment?.Questions ?? Array.Empty<AssessmentQuestion>())
                .Where(item => !string.IsNullOrWhiteSpace(item.Code))
                .GroupBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            var storedByCode = new Dictionary<string, NormalizedAnswer>(StringComparer.OrdinalIgnoreCase);
            foreach (var answer in stored.Answers ?? Array.Empty<AssessmentAnswer>())
            {
                var code = answer.Question?.Code;
                if (string.IsNullOrWhiteSpace(code))
                    continue;
                storedByCode[code] = NormalizeStored(answer);
            }

            var incomingByCode = new Dictionary<string, AnswerSave>(StringComparer.OrdinalIgnoreCase);
            foreach (var answer in incoming ?? Array.Empty<AnswerSave>())
            {
                if (answer == null || string.IsNullOrWhiteSpace(answer.QuestionCode))
                    return false;
                if (!questions.ContainsKey(answer.QuestionCode))
                    return false;
                if (!incomingByCode.TryAdd(answer.QuestionCode, answer))
                    return false;
            }

            var codes = new HashSet<string>(storedByCode.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var code in incomingByCode.Keys)
                codes.Add(code);

            foreach (var code in codes)
            {
                storedByCode.TryGetValue(code, out var storedAnswer);
                incomingByCode.TryGetValue(code, out var incomingAnswer);
                questions.TryGetValue(code, out var question);
                var incomingNormalized = NormalizeIncoming(incomingAnswer, question);
                if (incomingAnswer != null
                    && !string.IsNullOrWhiteSpace(incomingAnswer.OptionCode)
                    && incomingNormalized.OptionCode == null)
                {
                    return false;
                }

                if (!SameAnswer(storedAnswer, incomingNormalized))
                    return false;
            }

            return true;
        }

        private static bool SameAnswer(NormalizedAnswer left, NormalizedAnswer right)
            => string.Equals(left.OptionCode, right.OptionCode, StringComparison.OrdinalIgnoreCase)
                && left.NumericValue == right.NumericValue
                && string.Equals(left.TextValue, right.TextValue, StringComparison.Ordinal);

        private static NormalizedAnswer NormalizeStored(AssessmentAnswer answer)
            => new(
                string.IsNullOrWhiteSpace(answer.Option?.Code) ? null : answer.Option!.Code,
                answer.NumericValue,
                NormalizeText(answer.TextValue));

        private static NormalizedAnswer NormalizeIncoming(AnswerSave? answer, AssessmentQuestion? question)
        {
            if (answer == null)
                return default;

            string? optionCode = null;
            if (!string.IsNullOrWhiteSpace(answer.OptionCode) && question != null)
            {
                var option = question.Options.FirstOrDefault(item =>
                    string.Equals(item.Code, answer.OptionCode, StringComparison.OrdinalIgnoreCase));
                optionCode = option?.Code;
            }

            return new NormalizedAnswer(optionCode, answer.NumericValue, NormalizeText(answer.TextValue));
        }

        private static string? NormalizeText(string? text)
            => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private readonly record struct NormalizedAnswer(string? OptionCode, double? NumericValue, string? TextValue);
    }
}
