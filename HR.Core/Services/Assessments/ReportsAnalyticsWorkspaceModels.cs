using System.Globalization;

namespace HR.Services.Assessments
{
    public static class ReportsAnalyticsUiLabels
    {
        public const string AllFilter = "همه";
        public const string Unassigned = "—";
        public const string PageTitle = "گزارش‌ها و تحلیل‌های سرمایه انسانی";
        public const string EmptyGaps = "شکاف شایستگی در محدوده فعلی ثبت نشده است.";
        public const string EmptyCoverage = "پوشش شایستگی برای این فیلتر موجود نیست.";
        public const string EmptyDistribution = "توزیعی از نتایج ارزیابی برای این فیلتر موجود نیست.";
        public const string NineBoxHidden = "خلاصه شبکه نه‌خانه‌ای فقط برای مدیر و منابع انسانی نمایش داده می‌شود.";
        public const string AccessDenied = "برای مشاهده گزارش‌های سرمایه انسانی باید وارد سامانه شوید.";
        public const string DefaultTargetHint = "هدف پیش‌فرض شایستگی ۷۰ است؛ در صورت وجود پروفایل شغلی، سطح الزامی همان شغل استفاده می‌شود.";
        public const string CompetencyAccessNotice = "برخی کارکنان به‌خاطر دسترسی این حساب در بخش شایستگی نیامده‌اند.";
        public const string SnapshotNoJobProfileNoticeSuffix = " نفر شناسنامه شغلی در این دوره ندارد.";
        public const string SnapshotNoJobProfileRowSuffix = " نفر شناسنامه شغلی در این دوره ندارد";
        public const string SnapshotNoLevelRowSuffix = " نفر شناسنامه دارد اما برای این شایستگی سطح تعیین نشده است";
        public const string SnapshotLeftOutOfTargetSuffix = " نفر در هدف و شکاف این ردیف نیامده‌اند";
        public const string SnapshotLateJoinerNoticeSuffix = " نفر خارج از اسنپ‌شات دوره، بر اساس شغل فعلی.";
        public const string SnapshotLateJoinerRowSuffix = " نفر خارج از اسنپ‌شات دوره، بر اساس شغل فعلی";
        public const string GapCaption = "شکاف";
        public const string TargetedGapCaption = "شکاف افراد دارای هدف";
        public const string MixedGapNotice = "در ردیف‌هایی که همه افراد هدف ندارند، شکاف فقط افراد دارای هدف را پوشش می‌دهد.";
        public const string CriticalGapsUnavailableHint = "هیچ‌کس در این انتخاب برای شایستگی ارزیابی‌شده هدف واقعی ندارد.";
        public const string CriticalGapsLeftOutHintSuffix = " نفر در شمارش شکاف بحرانی نیامده‌اند.";
        public const string ManagerScoreCompareOnlyManagers = "در این بخش فقط ارزیابی مدیران مقایسه می‌شود.";
        public const string ManagerScoreCompareSelectCycle = "برای مقایسه دپارتمان‌ها یک چرخه ارزیابی را انتخاب کنید.";
        public const string ManagerScoreCompareInsufficientPrefix = "داده کافی برای مقایسه نیست: ";
        public const string ManagerScoreCompareNeutral = "فاصله میانگین ارزیابی مدیران به حد هشدار نرسید.";
        public const string ManagerScoreAverageLabel = "میانگین ارزیابی مدیران";
        public const string ManagerScoreCompareReviewHint = "میانگین ارزیابی مدیران در این دپارتمان با بقیه فاصله زیادی دارد و بهتر است بررسی شود.";

        public const string ViewExecutive = "نمای اجرایی";
        public const string ViewHumanResources = "نمای منابع انسانی";
        public const string ViewDepartmentManager = "نمای مدیر دپارتمان";
        public const string ViewViewer = "نمای بیننده";
        public const string ViewSelf = "نمای فردی";

        public const string SeverityCritical = "بحرانی";
        public const string SeverityHigh = "بالا";
        public const string SeverityMedium = "متوسط";
        public const string SeverityLow = "کم";
        public const string SeverityCovered = "پوشش‌شده";
        public const string SeverityNoTarget = "بدون هدف";

        public const string BandLow = "نیازمند بهبود";
        public const string BandMid = "در حال توسعه";
        public const string BandHigh = "عملکرد بالا";

        public static string ToPersianDigits(int value)
            => ToPersianDigits(value.ToString(CultureInfo.InvariantCulture));

        public static string ToPersianDigits(double value, string format = "0.##")
            => ToPersianDigits(value.ToString(format, CultureInfo.InvariantCulture));

        public static string ToPersianDigits(string value)
        {
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '0' and <= '9')
                    chars[i] = (char)('۰' + (chars[i] - '0'));
            }

            return new string(chars);
        }

        public static string FormatScore(double? score)
            => score.HasValue ? ToPersianDigits(score.Value) : Unassigned;

        public static string FormatPercent(double? value)
            => value.HasValue ? ToPersianDigits(value.Value) + "٪" : Unassigned;

        public static (string Foreground, string Background, string Border) SeverityTone(string? severity)
            => severity switch
            {
                SeverityCritical => ("#FECACA", "#7F1D1D", "#F87171"),
                SeverityHigh => ("#FDE68A", "#422006", "#FBBF24"),
                SeverityMedium => ("#93C5FD", "#1E3A8A", "#3B82F6"),
                SeverityLow => ("#67E8F9", "#0C2A33", "#22D3EE"),
                _ => ("#6EE7B7", "#064E3B", "#34D399")
            };

        public static string ClassifySeverity(double gap, double averageScore, bool isCriticalRequirement)
        {
            if (gap <= 0)
                return SeverityCovered;
            if (isCriticalRequirement || gap >= 20 || averageScore < 50)
                return SeverityCritical;
            if (gap >= 10)
                return SeverityHigh;
            if (gap >= 5)
                return SeverityMedium;
            return SeverityLow;
        }

        public static string ScoreBand(double score)
        {
            if (score < 60)
                return BandLow;
            if (score < 80)
                return BandMid;
            return BandHigh;
        }
    }

    public sealed class ReportsAnalyticsFilter
    {
        public Guid? EvaluationCycleId { get; set; }
        public short? DepartmentId { get; set; }
    }

    public sealed class ReportsCycleOption
    {
        public Guid? Id { get; init; }
        public string Label { get; init; } = ReportsAnalyticsUiLabels.AllFilter;
        public string DisplayLabel => Label;
    }

    public sealed class ReportsDepartmentOption
    {
        public short? Id { get; init; }
        public string Label { get; init; } = ReportsAnalyticsUiLabels.AllFilter;
        public string DisplayLabel => Label;
    }

    public sealed class ReportsKpiCard
    {
        public string Title { get; init; } = string.Empty;
        public string ValueLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string Hint { get; init; } = string.Empty;
        public string Accent { get; init; } = "#3B82F6";
        public string ValueForeground { get; init; } = "White";
    }

    public sealed class ReportsCompetencyGapRow
    {
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public short? DepartmentId { get; init; }
        public string DepartmentName { get; init; } = ReportsAnalyticsUiLabels.AllFilter;
        public int AssessedCount { get; init; }
        public int? BelowTargetCount { get; init; }
        public double AverageScore { get; init; }
        public double? TargetScore { get; init; }
        public double? Gap { get; init; }
        public bool IsCriticalRequirement { get; init; }
        public string Severity { get; init; } = ReportsAnalyticsUiLabels.SeverityCovered;
        public string AverageScoreLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string TargetScoreLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string GapLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string GapCaption { get; init; } = ReportsAnalyticsUiLabels.GapCaption;
        public string AssessedCountLabel { get; init; } = "۰";
        public string BelowTargetCountLabel { get; init; } = "۰";
        public string SnapshotBasisLabel { get; init; } = string.Empty;
        public bool HasSnapshotBasisLabel { get; init; }
        public string TargetCsv { get; init; } = string.Empty;
        public string GapCsv { get; init; } = string.Empty;
        public string BelowTargetCsv { get; init; } = string.Empty;
        public string SeverityForeground { get; init; } = "#6EE7B7";
        public string SeverityBackground { get; init; } = "#064E3B";
        public string SeverityBorder { get; init; } = "#34D399";
    }

    public sealed class ReportsCoverageRow
    {
        public short DepartmentId { get; init; }
        public string DepartmentName { get; init; } = string.Empty;
        public int Headcount { get; init; }
        public int AssessedCount { get; init; }
        public double CoveragePercent { get; init; }
        public double? AverageScore { get; init; }
        public int ActiveProjectCount { get; init; }
        public double? AverageProjectProgress { get; init; }
        public int PendingAssignmentCount { get; init; }
        public int OverdueAssignmentCount { get; init; }
        public string HeadcountLabel { get; init; } = "۰";
        public string AssessedCountLabel { get; init; } = "۰";
        public string CoverageLabel { get; init; } = "۰٪";
        public string AverageScoreLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string ActiveProjectCountLabel { get; init; } = "۰";
        public string AverageProjectProgressLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string PendingLabel { get; init; } = "۰";
        public string OverdueLabel { get; init; } = "۰";
        public string CoverageFillStar { get; init; } = "0*";
        public string CoverageRestStar { get; init; } = "100*";
    }

    public sealed class ReportsScoreBandRow
    {
        public string Band { get; init; } = string.Empty;
        public int Count { get; init; }
        public double Percent { get; init; }
        public string CountLabel { get; init; } = "۰";
        public string PercentLabel { get; init; } = "۰٪";
        public string FillStar { get; init; } = "0*";
        public string RestStar { get; init; } = "100*";
        public string Accent { get; init; } = "#3B82F6";
    }

    public sealed class ReportsNineBoxCell
    {
        public int BoxNumber { get; init; }
        public string Label { get; init; } = string.Empty;
        public int Count { get; init; }
        public string CountLabel { get; init; } = "۰";
        public string Accent { get; init; } = "#334155";
    }

    public sealed class ReportsAnalyticsSnapshot
    {
        public bool CanViewOrganization { get; init; }
        public bool CanViewNineBox { get; init; }
        public bool CanExport { get; init; }
        public string ViewKind { get; init; } = ReportsAnalyticsUiLabels.ViewSelf;
        public string RoleBadge { get; init; } = string.Empty;
        public string ScopeHint { get; init; } = string.Empty;
        public Guid? SelectedCycleId { get; init; }
        public short? SelectedDepartmentId { get; init; }
        public string SelectedCycleLabel { get; init; } = ReportsAnalyticsUiLabels.AllFilter;
        public string SelectedDepartmentLabel { get; init; } = ReportsAnalyticsUiLabels.AllFilter;
        public IReadOnlyList<ReportsCycleOption> Cycles { get; init; } = Array.Empty<ReportsCycleOption>();
        public IReadOnlyList<ReportsDepartmentOption> Departments { get; init; } = Array.Empty<ReportsDepartmentOption>();
        public IReadOnlyList<ReportsKpiCard> Kpis { get; init; } = Array.Empty<ReportsKpiCard>();
        public IReadOnlyList<ReportsCompetencyGapRow> Gaps { get; init; } = Array.Empty<ReportsCompetencyGapRow>();
        public IReadOnlyList<ReportsCoverageRow> Coverage { get; init; } = Array.Empty<ReportsCoverageRow>();
        public IReadOnlyList<ReportsScoreBandRow> Distribution { get; init; } = Array.Empty<ReportsScoreBandRow>();
        public IReadOnlyList<ReportsNineBoxCell> NineBox { get; init; } = Array.Empty<ReportsNineBoxCell>();
        public string NineBoxHint { get; init; } = string.Empty;
        public int Headcount { get; init; }
        public int EvaluatedCount { get; init; }
        public double CompletionRate { get; init; }
        public double? AverageCompetencyScore { get; init; }
        public int? CriticalGapCount { get; init; }
        public int? HighPotentialCount { get; init; }
        public int ActiveProjectCount { get; init; }
        public string CompetencyAccessNotice { get; init; } = string.Empty;
        public string GapSnapshotNotice { get; init; } = string.Empty;
        public string GapSnapshotNoProfileNotice { get; init; } = string.Empty;
        public string GapSnapshotLateJoinerNotice { get; init; } = string.Empty;
        public string GapSnapshotMixedNotice { get; init; } = string.Empty;
        public string CriticalGapHint { get; init; } = ReportsAnalyticsUiLabels.DefaultTargetHint;
        public string ManagerScoreCompareNotice { get; init; } = string.Empty;
        public IReadOnlyList<ReportsDepartmentScoreDifferenceWarning> ManagerScoreWarnings { get; init; }
            = Array.Empty<ReportsDepartmentScoreDifferenceWarning>();
        public string ManagerScoreInsufficientNotice { get; init; } = string.Empty;
        public string ManagerScoreNeutralNotice { get; init; } = string.Empty;
        public bool IsEmpty { get; init; }
        public string EmptyTitle { get; init; } = string.Empty;
        public string EmptyHint { get; init; } = string.Empty;
        public string TextSummary { get; init; } = string.Empty;
    }

    public sealed class ReportsDepartmentScoreDifferenceWarning
    {
        public short DepartmentId { get; init; }
        public string DepartmentName { get; init; } = string.Empty;
        public double DepartmentAverage { get; init; }
        public int DepartmentCount { get; init; }
        public double OthersAverage { get; init; }
        public int OthersCount { get; init; }
        public double Difference { get; init; }
        public string DepartmentAverageLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string DepartmentCountLabel { get; init; } = "۰";
        public string OthersAverageLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string OthersCountLabel { get; init; } = "۰";
        public string DifferenceLabel { get; init; } = ReportsAnalyticsUiLabels.Unassigned;
        public string Line { get; init; } = string.Empty;
    }
}
