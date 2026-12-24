using System.Linq.Expressions;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// نتیجه تکمیل‌شده فقط ردیفی است که <see cref="AssessmentAttempt.ResponseDisposition"/> آن خالی است.
    /// این شرط در پرس‌وجوی EF ترجمه می‌شود و ردیف ناقص با وضعیت غیرخالی را هم کنار می‌گذارد.
    /// </summary>
    public static class AssessmentAttemptResults
    {
        public static readonly Expression<Func<AssessmentAttempt, bool>> IsCompletedResult =
            item => item.ResponseDisposition == null;

        public static IQueryable<AssessmentAttempt> WhereCompletedResult(this IQueryable<AssessmentAttempt> source)
            => source.Where(IsCompletedResult);

        public static bool IsCompletedResultRow(AssessmentAttempt attempt)
        {
            ArgumentNullException.ThrowIfNull(attempt);
            return attempt.ResponseDisposition == null;
        }
    }
}
