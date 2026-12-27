using System.Globalization;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class AssessmentQualityLabels
    {
        public const string Unassigned = "—";
        public const string EmptyCycleSummary =
            "برای این چرخه هنوز نتیجه تجمیع یا سیاست متصل وجود ندارد.";
        public const string NoCoverageWarning = "هشدار پوشش ثبت نشده است.";
        public const string NoDisagreementWarning = "هشدار اختلاف منابع ثبت نشده است.";
        public const string CoverageWarningBadge = "پوشش ناکافی";
        public const string DisagreementWarningBadge = "اختلاف منابع";
        public const string LowPeerCoverageNotice =
            "تعداد پاسخ همتا کمتر از حداقل سیاست است؛ نمره همتا نمایش داده نمی‌شود.";
        public const string MissingSourceNotice = "منبع ارزیابی ناقص است.";
        public const string ZeroValidResponsesNotice = "هیچ پاسخ معتبری برای این منبع ثبت نشده است.";
        public const string IncompleteResponsesNotice = "تعداد پاسخ معتبر کمتر از تعداد مورد انتظار است.";
        public const string BelowMinCoverageNotice = "پوشش منبع کمتر از حداقل سیاست است.";
        public const string BelowMinPeerNotice = "تعداد ارزیاب همتا کمتر از حداقل است.";

        public static string Count(int value)
            => EvaluationCycleUiLabels.ToPersianDigits(value);

        public static string Percent(decimal value)
            => EvaluationCycleUiLabels.ToPersianDigits(
                value.ToString("0.##", CultureInfo.InvariantCulture)) + "٪";

        public static string Score(decimal? value)
            => value is decimal score
                ? EvaluationCycleUiLabels.ToPersianDigits(score.ToString("0.##", CultureInfo.InvariantCulture))
                : Unassigned;

        public static string CoverageRatio(int valid, int expected, decimal coverage)
            => Count(valid) + " پاسخ معتبر / " + Count(expected) + " مورد انتظار (" + Percent(coverage) + ")";

        public static string CycleSummary(
            int coverageWarningEmployees,
            int disagreementWarningEmployees,
            decimal averageCoveragePercent)
            => "هشدار پوشش: "
                + Count(coverageWarningEmployees)
                + " کارمند · هشدار اختلاف منابع: "
                + Count(disagreementWarningEmployees)
                + " کارمند · میانگین پوشش: "
                + Percent(averageCoveragePercent);

        public static string SourceCoverage(
            string evaluationType,
            int valid,
            int expected,
            decimal coverage)
            => AssessmentNonResponseUi.EvaluationTypeLabel(evaluationType)
                + ": "
                + CoverageRatio(valid, expected, coverage);

        public static string DisagreementPair(
            string sourceA,
            decimal scoreA,
            string sourceB,
            decimal scoreB,
            decimal spread,
            decimal threshold)
            => "اختلاف نمره "
                + AssessmentNonResponseUi.EvaluationTypeLabel(sourceA)
                + " ("
                + Score(scoreA)
                + ") و "
                + AssessmentNonResponseUi.EvaluationTypeLabel(sourceB)
                + " ("
                + Score(scoreB)
                + ") برابر "
                + Score(spread)
                + " است و از آستانه "
                + Score(threshold)
                + " بیشتر است.";

        public static string DisagreementSpread(
            string highestSource,
            decimal highestScore,
            string lowestSource,
            decimal lowestScore,
            decimal spread,
            decimal threshold)
            => "بیشترین نمره "
                + AssessmentNonResponseUi.EvaluationTypeLabel(highestSource)
                + " ("
                + Score(highestScore)
                + ") و کمترین نمره "
                + AssessmentNonResponseUi.EvaluationTypeLabel(lowestSource)
                + " ("
                + Score(lowestScore)
                + ")؛ دامنه اختلاف "
                + Score(spread)
                + " از آستانه "
                + Score(threshold)
                + " بیشتر است.";
    }

    public sealed class EmployeeQualityInput
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string EmployeeCode { get; init; } = AssessmentQualityLabels.Unassigned;
        public Guid? AggregateId { get; init; }
        public string AggregateStatus { get; init; } = string.Empty;
        public int MinPeerCount { get; init; }
        public decimal MinCoveragePercent { get; init; }
        public decimal? DisagreementThreshold { get; init; }
        public bool RedactLowPeerScore { get; init; }
        public IReadOnlyList<string> ExpectedSourceTypes { get; init; } = Array.Empty<string>();
        public IReadOnlyList<EmployeeQualitySourceInput> Sources { get; init; }
            = Array.Empty<EmployeeQualitySourceInput>();
    }

    public sealed class EmployeeQualitySourceInput
    {
        public string EvaluationType { get; init; } = string.Empty;
        public decimal? Score { get; init; }
        public int ValidResponseCount { get; init; }
        public int ExpectedResponseCount { get; init; }
        public decimal? CoveragePercent { get; init; }
        public bool MissingFlag { get; init; }
    }

    public sealed class CycleQualitySummary
    {
        public Guid CycleId { get; init; }
        public string CycleTitle { get; init; } = string.Empty;
        public Guid? PolicyVersionId { get; init; }
        public bool HasPolicy { get; init; }
        public bool HasAggregates { get; init; }
        public int EmployeeCount { get; init; }
        public int EmployeesWithCoverageWarningCount { get; init; }
        public int EmployeesWithDisagreementWarningCount { get; init; }
        public decimal AverageOverallCoveragePercent { get; init; }
        public string SummaryLabel { get; init; } = AssessmentQualityLabels.EmptyCycleSummary;
        public IReadOnlyList<EmployeeQualityAssessment> Employees { get; init; }
            = Array.Empty<EmployeeQualityAssessment>();
    }

    public sealed class EmployeeQualityAssessment
    {
        public Guid CycleId { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string EmployeeCode { get; init; } = AssessmentQualityLabels.Unassigned;
        public Guid? AggregateId { get; init; }
        public string AggregateStatus { get; init; } = string.Empty;
        public int TotalValidResponses { get; init; }
        public int TotalExpectedResponses { get; init; }
        public decimal OverallCoveragePercent { get; init; }
        public string OverallCoverageLabel { get; init; } = AssessmentQualityLabels.Unassigned;
        public int PresentSourceCount { get; init; }
        public int TotalSourceCount { get; init; }
        public bool HasCoverageWarning { get; init; }
        public bool HasDisagreementWarning { get; init; }
        public decimal? DisagreementSpread { get; init; }
        public decimal? DisagreementThreshold { get; init; }
        public string? HighestSourceType { get; init; }
        public decimal? HighestSourceScore { get; init; }
        public string? LowestSourceType { get; init; }
        public decimal? LowestSourceScore { get; init; }
        public string? LowPeerCoverageNotice { get; init; }
        public string BadgeLabel { get; init; } = AssessmentQualityLabels.Unassigned;
        public string DetailLabel { get; init; } = string.Empty;
        public IReadOnlyList<SourceQualityAssessment> Sources { get; init; }
            = Array.Empty<SourceQualityAssessment>();
        public IReadOnlyList<SourceDisagreementPair> DisagreementPairs { get; init; }
            = Array.Empty<SourceDisagreementPair>();
        public IReadOnlyList<string> WarningLabels { get; init; } = Array.Empty<string>();
    }

    public sealed class SourceQualityAssessment
    {
        public string EvaluationType { get; init; } = string.Empty;
        public string EvaluationTypeLabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public decimal? Score { get; init; }
        public string ScoreLabel { get; init; } = AssessmentQualityLabels.Unassigned;
        public int ValidResponseCount { get; init; }
        public int ExpectedResponseCount { get; init; }
        public decimal CoveragePercent { get; init; }
        public string CoverageLabel { get; init; } = AssessmentQualityLabels.Unassigned;
        public bool MissingFlag { get; init; }
        public bool ScoreRedacted { get; init; }
        public bool HasCoverageWarning { get; init; }
        public IReadOnlyList<string> WarningLabels { get; init; } = Array.Empty<string>();
        public string DetailLabel { get; init; } = string.Empty;
    }

    public sealed class SourceDisagreementPair
    {
        public string SourceA { get; init; } = string.Empty;
        public string SourceALabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public decimal ScoreA { get; init; }
        public string SourceB { get; init; } = string.Empty;
        public string SourceBLabel { get; init; } = AssessmentNonResponseUi.UnknownEvaluationTypeLabel;
        public decimal ScoreB { get; init; }
        public decimal Spread { get; init; }
        public decimal Threshold { get; init; }
        public string Label { get; init; } = string.Empty;
    }

    internal static class AssessmentQualitySourceTypes
    {
        public static readonly string[] Canonical =
        {
            EvaluationTypes.Self,
            EvaluationTypes.Manager,
            EvaluationTypes.Peer,
            EvaluationTypes.ThreeSixty
        };

        public static bool IsQualitySource(string? evaluationType)
        {
            if (!AggregationPolicyRules.TryCanonicalSourceType(evaluationType, out var canonical))
                return false;
            return canonical is EvaluationTypes.Self
                or EvaluationTypes.Manager
                or EvaluationTypes.Peer
                or EvaluationTypes.ThreeSixty;
        }

        public static int Order(string? evaluationType)
        {
            if (string.IsNullOrEmpty(evaluationType))
                return Canonical.Length + 1;
            for (var i = 0; i < Canonical.Length; i++)
            {
                if (string.Equals(Canonical[i], evaluationType, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return Canonical.Length;
        }
    }
}
