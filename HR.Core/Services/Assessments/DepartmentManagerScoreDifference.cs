using System.Globalization;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Advisory comparison of manager-assessment averages between one department and everyone else in scope.
    /// Thresholds stay in this non-WPF type so the page, CSV, and tests share the same numbers.
    /// </summary>
    public static class DepartmentManagerScoreDifferenceRules
    {
        public const double MinimumDisplayedDifference = 20;
        public const int MinimumGroupSize = 8;

        /// <summary>
        /// Same numeric text the reports page shows for a score, without Persian digits.
        /// </summary>
        public static double AsDisplayedScore(double value)
            => double.Parse(value.ToString("0.##", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        public static DepartmentManagerScoreDifferenceResult Compare(
            IReadOnlyList<DepartmentManagerScoreDepartment> departments,
            IReadOnlyList<DepartmentManagerScorePerson> people)
        {
            ArgumentNullException.ThrowIfNull(departments);
            ArgumentNullException.ThrowIfNull(people);

            var warnings = new List<ReportsDepartmentScoreDifferenceWarning>();
            var insufficient = new List<string>();
            var compared = 0;

            foreach (var department in departments.OrderBy(item => item.DepartmentName, StringComparer.Ordinal))
            {
                var deptPeople = people.Where(item => item.DepartmentId == department.DepartmentId).ToList();
                var others = people.Where(item => item.DepartmentId != department.DepartmentId).ToList();
                if (deptPeople.Count < MinimumGroupSize || others.Count < MinimumGroupSize)
                {
                    insufficient.Add(department.DepartmentName);
                    continue;
                }

                compared++;
                var departmentAverage = deptPeople.Average(item => item.Score);
                var othersAverage = others.Average(item => item.Score);
                var shownDepartment = AsDisplayedScore(departmentAverage);
                var shownOthers = AsDisplayedScore(othersAverage);
                var shownDifference = AsDisplayedScore(Math.Abs(shownDepartment - shownOthers));
                if (shownDifference < MinimumDisplayedDifference)
                    continue;

                warnings.Add(new ReportsDepartmentScoreDifferenceWarning
                {
                    DepartmentId = department.DepartmentId,
                    DepartmentName = department.DepartmentName,
                    DepartmentAverage = shownDepartment,
                    DepartmentCount = deptPeople.Count,
                    OthersAverage = shownOthers,
                    OthersCount = others.Count,
                    Difference = shownDifference,
                    DepartmentAverageLabel = ReportsAnalyticsUiLabels.FormatScore(shownDepartment),
                    DepartmentCountLabel = ReportsAnalyticsUiLabels.ToPersianDigits(deptPeople.Count),
                    OthersAverageLabel = ReportsAnalyticsUiLabels.FormatScore(shownOthers),
                    OthersCountLabel = ReportsAnalyticsUiLabels.ToPersianDigits(others.Count),
                    DifferenceLabel = ReportsAnalyticsUiLabels.FormatScore(shownDifference),
                    Line = department.DepartmentName
                        + ": " + ReportsAnalyticsUiLabels.ManagerScoreAverageLabel + " "
                        + ReportsAnalyticsUiLabels.FormatScore(shownDepartment)
                        + " (" + ReportsAnalyticsUiLabels.ToPersianDigits(deptPeople.Count) + " نفر)"
                        + " · " + ReportsAnalyticsUiLabels.ManagerScoreAverageLabel + " بقیه "
                        + ReportsAnalyticsUiLabels.FormatScore(shownOthers)
                        + " (" + ReportsAnalyticsUiLabels.ToPersianDigits(others.Count) + " نفر)"
                        + " · فاصله " + ReportsAnalyticsUiLabels.FormatScore(shownDifference)
                        + ". " + ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint
                });
            }

            var insufficientNotice = insufficient.Count == 0
                ? string.Empty
                : ReportsAnalyticsUiLabels.ManagerScoreCompareInsufficientPrefix + string.Join("، ", insufficient);
            var neutralNotice = warnings.Count == 0 && insufficient.Count == 0 && compared > 0
                ? ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral
                : string.Empty;

            return new DepartmentManagerScoreDifferenceResult(warnings, insufficientNotice, neutralNotice);
        }
    }

    public sealed record DepartmentManagerScoreDepartment(short DepartmentId, string DepartmentName);

    public sealed record DepartmentManagerScorePerson(Guid EmployeeId, short? DepartmentId, double Score);

    public sealed record DepartmentManagerScoreDifferenceResult(
        IReadOnlyList<ReportsDepartmentScoreDifferenceWarning> Warnings,
        string InsufficientNotice,
        string NeutralNotice);
}
