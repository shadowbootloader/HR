using HR.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// A stored dimension score counts only when the attempt has a scored answer
    /// for that dimension. Attempts with no stored answers keep the stored figure.
    /// </summary>
    internal static class StoredDimensionAnswerRule
    {
        internal readonly record struct StoredAnswer(
            Guid AttemptId,
            string? DimensionKey,
            bool CountsTowardTotal,
            double Weight,
            string? QuestionType);

        internal readonly record struct IndexResult(
            HashSet<Guid> AttemptsWithAnswers,
            HashSet<(Guid AttemptId, string DimensionKey)> AnsweredDimensions);

        internal static async Task<List<StoredAnswer>> LoadAsync(
            PersonnelDbContext db,
            IReadOnlyList<Guid> attemptIds)
        {
            if (attemptIds.Count == 0)
                return new List<StoredAnswer>();

            return await db.AssessmentAnswers.AsNoTracking()
                .Where(item => attemptIds.Contains(item.AttemptId))
                .Select(item => new StoredAnswer(
                    item.AttemptId,
                    item.Question.DimensionKey,
                    item.Question.CountsTowardTotal,
                    item.Question.Weight,
                    item.Question.QuestionType))
                .ToListAsync();
        }

        internal static IndexResult Index(IEnumerable<StoredAnswer> answers)
        {
            var attemptsWithAnswers = new HashSet<Guid>();
            var answeredDimensions = new HashSet<(Guid AttemptId, string DimensionKey)>();
            foreach (var answer in answers)
            {
                attemptsWithAnswers.Add(answer.AttemptId);
                if (!IsScoredAnswer(answer))
                    continue;

                var dimKey = answer.DimensionKey?.Trim() ?? string.Empty;
                if (dimKey.Length == 0)
                    continue;

                answeredDimensions.Add((answer.AttemptId, dimKey.ToUpperInvariant()));
            }

            return new IndexResult(attemptsWithAnswers, answeredDimensions);
        }

        internal static bool LeaveOutDimension(
            Guid attemptId,
            string? dimensionKey,
            HashSet<Guid> attemptsWithAnswers,
            HashSet<(Guid AttemptId, string DimensionKey)> answeredDimensions)
        {
            if (!attemptsWithAnswers.Contains(attemptId))
                return false;

            var dimKey = dimensionKey?.Trim() ?? string.Empty;
            return dimKey.Length == 0
                || !answeredDimensions.Contains((attemptId, dimKey.ToUpperInvariant()));
        }

        internal static bool IsScoredAnswer(StoredAnswer answer)
        {
            if (!answer.CountsTowardTotal || answer.Weight <= 0)
                return false;

            var type = answer.QuestionType?.Trim() ?? string.Empty;
            return !type.Equals("TextShort", StringComparison.OrdinalIgnoreCase)
                && !type.Equals("TextLong", StringComparison.OrdinalIgnoreCase);
        }
    }
}
