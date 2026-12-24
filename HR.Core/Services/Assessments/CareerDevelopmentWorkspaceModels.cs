using System.Globalization;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class CareerDevelopmentUiLabels
    {
        public const string AllFilter = "همه";
        public const string InsufficientData = "اطلاعات ناکافی";
        public const string Unassigned = "—";
        public const string ConfidentialTalentMessage = "ماتریس استعداد محرمانه است و فقط برای نقش منابع انسانی یا مدیر نمایش داده می‌شود.";
        public const string NoCriticality = "ریسک نگهداشت ثبت نشده";
        public const string EmptyScore = "—";

        public static string ToPersianDigits(int value) => ToPersianDigits(value.ToString(CultureInfo.InvariantCulture));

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

        public static string FormatDate(DateTime? value)
        {
            if (value == null)
                return Unassigned;
            var calendar = new PersianCalendar();
            var date = value.Value;
            var text = $"{calendar.GetYear(date):0000}/{calendar.GetMonth(date):00}/{calendar.GetDayOfMonth(date):00}";
            return ToPersianDigits(text);
        }

        public static string FormatScore(double? score)
            => score.HasValue
                ? ToPersianDigits(score.Value.ToString("0.##", CultureInfo.InvariantCulture))
                : EmptyScore;

        public static string FormatScore(decimal? score)
            => score.HasValue
                ? ToPersianDigits(score.Value.ToString("0.##", CultureInfo.InvariantCulture))
                : EmptyScore;

        public static string Band(TalentBand? band) => band switch
        {
            TalentBand.Low => "پایین",
            TalentBand.Medium => "متوسط",
            TalentBand.High => "بالا",
            _ => Unassigned
        };

        public static string IdpStatus(string? status) => IdpStatuses.Normalize(status) switch
        {
            IdpStatuses.Draft => "پیش‌نویس",
            IdpStatuses.Active => "فعال",
            IdpStatuses.Completed => "تکمیل‌شده",
            IdpStatuses.Reviewed => "بازبینی‌شده",
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string? IdpStatusValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter) ||
                string.Equals(filter.Trim(), AllFilter, StringComparison.Ordinal))
                return null;
            var value = filter.Trim();
            if (value is IdpStatuses.Draft or "پیش‌نویس")
                return IdpStatuses.Draft;
            if (value is IdpStatuses.Active or "فعال")
                return IdpStatuses.Active;
            if (value is IdpStatuses.Completed or "تکمیل‌شده")
                return IdpStatuses.Completed;
            if (value is IdpStatuses.Reviewed or "بازبینی‌شده")
                return IdpStatuses.Reviewed;
            return value;
        }

        public static string CareerTrack(string? track) => track switch
        {
            CareerTracks.Specialist => "تخصصی",
            CareerTracks.Management => "مدیریتی",
            CareerTracks.Project => "پروژه‌ای",
            _ => string.IsNullOrWhiteSpace(track) ? Unassigned : track
        };

        public static string Readiness(string? level) => ReadinessLevels.Normalize(level) switch
        {
            ReadinessLevels.ReadyNow => "آماده اکنون",
            ReadinessLevels.ReadySoon => "آماده به‌زودی",
            ReadinessLevels.Developing => "در حال توسعه",
            ReadinessLevels.NotYetAssessed => "ارزیابی‌نشده",
            _ => string.IsNullOrWhiteSpace(level) ? Unassigned : level
        };

        public static string ActionType(string? type) => IdpActionTypes.Normalize(type) switch
        {
            IdpActionTypes.Training => "آموزش",
            IdpActionTypes.Project => "پروژه",
            IdpActionTypes.Coaching => "کوچینگ",
            IdpActionTypes.Mentoring => "منتورینگ",
            IdpActionTypes.JobRotation => "چرخش شغلی",
            _ => string.IsNullOrWhiteSpace(type) ? Unassigned : type
        };

        public static string ActionStatus(string? status) => IdpActionStatuses.Normalize(status) switch
        {
            IdpActionStatuses.Planned => "برنامه‌ریزی‌شده",
            IdpActionStatuses.InProgress => "در حال اجرا",
            IdpActionStatuses.Completed => "تکمیل‌شده",
            IdpActionStatuses.Cancelled => "لغوشده",
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string AppealStatus(string? status) => AppealStatuses.Normalize(status) switch
        {
            AppealStatuses.Submitted => "ثبت‌شده",
            AppealStatuses.UnderReview => "در حال بررسی",
            AppealStatuses.Upheld => "تأیید نمره اولیه",
            AppealStatuses.Adjusted => "تعدیل‌شده",
            AppealStatuses.Rejected => "ردشده",
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string? AppealStatusValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter) ||
                string.Equals(filter.Trim(), AllFilter, StringComparison.Ordinal))
                return null;
            var value = filter.Trim();
            if (value is AppealStatuses.Submitted or "ثبت‌شده")
                return AppealStatuses.Submitted;
            if (value is AppealStatuses.UnderReview or "در حال بررسی")
                return AppealStatuses.UnderReview;
            if (value is AppealStatuses.Upheld or "تأیید نمره اولیه")
                return AppealStatuses.Upheld;
            if (value is AppealStatuses.Adjusted or "تعدیل‌شده")
                return AppealStatuses.Adjusted;
            if (value is AppealStatuses.Rejected or "ردشده")
                return AppealStatuses.Rejected;
            return value;
        }

        public static string RetentionRisk(CriticalityView? view)
        {
            if (view == null || !view.HasEvidence)
                return NoCriticality;
            var risk = view.ReplacementRiskLevel ?? 0;
            if (risk >= 4)
                return "ریسک نگهداشت بالا";
            if (risk == 3)
                return "ریسک نگهداشت متوسط";
            return "ریسک نگهداشت پایین";
        }

        public static (string Foreground, string Background, string Border) IdpStatusTone(string? status)
            => IdpStatuses.Normalize(status) switch
            {
                IdpStatuses.Active => ("#00E5D4", "#0C2A33", "#00E5D4"),
                IdpStatuses.Draft => ("#FDE68A", "#422006", "#FBBF24"),
                IdpStatuses.Reviewed => ("#C4B5FD", "#2E1065", "#A78BFA"),
                IdpStatuses.Completed => ("#CBD5E1", "#1E293B", "#475569"),
                _ => ("#CBD5E1", "#1E293B", "#475569")
            };

        public static (string Foreground, string Background, string Border) AppealStatusTone(string? status)
            => AppealStatuses.Normalize(status) switch
            {
                AppealStatuses.Submitted => ("#FDE68A", "#422006", "#FBBF24"),
                AppealStatuses.UnderReview => ("#67E8F9", "#0C2A33", "#22D3EE"),
                AppealStatuses.Upheld => ("#93C5FD", "#1E3A8A", "#3B82F6"),
                AppealStatuses.Adjusted => ("#00E5D4", "#0C2A33", "#00E5D4"),
                AppealStatuses.Rejected => ("#FCA5A5", "#7F1D1D", "#F87171"),
                _ => ("#CBD5E1", "#1E293B", "#475569")
            };

        public static (string Foreground, string Background, string Border) RetentionTone(CriticalityView? view)
        {
            if (view == null || !view.HasEvidence)
                return ("#CBD5E1", "#1E293B", "#475569");
            var risk = view.ReplacementRiskLevel ?? 0;
            if (risk >= 4)
                return ("#FCA5A5", "#7F1D1D", "#F87171");
            if (risk == 3)
                return ("#FDE68A", "#422006", "#FBBF24");
            return ("#00E5D4", "#0C2A33", "#00E5D4");
        }

        public static (string Foreground, string Background, string Border) BoxTone(int? boxNumber)
            => boxNumber switch
            {
                9 => ("#00E5D4", "#0C2A33", "#00E5D4"),
                8 or 6 => ("#67E8F9", "#152033", "#22D3EE"),
                7 or 3 => ("#C4B5FD", "#2E1065", "#A78BFA"),
                5 => ("#93C5FD", "#1E3A8A", "#3B82F6"),
                4 or 2 => ("#FDE68A", "#422006", "#FBBF24"),
                1 => ("#FCA5A5", "#7F1D1D", "#F87171"),
                _ => ("#CBD5E1", "#1E293B", "#475569")
            };

        public static string Preview(string? text, int maxLength = 96)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Unassigned;
            var trimmed = text.Trim();
            if (trimmed.Length <= maxLength)
                return trimmed;
            return trimmed[..(maxLength - 1)].TrimEnd() + "…";
        }
    }

    public sealed class CareerLookupOption
    {
        public Guid? Id { get; init; }
        public short? DepartmentId { get; init; }
        public string Label { get; init; } = CareerDevelopmentUiLabels.AllFilter;
        public string DisplayLabel => Label;
    }

    public sealed class CareerEmployeeOption
    {
        public Guid EmployeeId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string DisplayLabel => Name;
    }

    public sealed class CareerAttemptOption
    {
        public Guid AttemptId { get; init; }
        public Guid EmployeeId { get; init; }
        public string Label { get; init; } = string.Empty;
        public string DisplayLabel => Label;
        public DateTime? AppealLastAllowedDay { get; init; }
        public bool AppealWindowPassed { get; init; }
        public string AppealWindowLabel { get; init; } = string.Empty;
    }

    public sealed class CareerValueOption
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }

    public sealed class NineBoxGridFilter
    {
        public Guid? EvaluationCycleId { get; set; }
        public short? DepartmentId { get; set; }
        public string? SearchText { get; set; }
    }

    public sealed class IdpListFilter
    {
        public string? SearchText { get; set; }
        public string? Status { get; set; }
        public Guid? EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
    }

    public sealed class AppealListFilter
    {
        public string? SearchText { get; set; }
        public string? Status { get; set; }
        public Guid? EmployeeId { get; set; }
    }

    public sealed class CareerDevelopmentMetrics
    {
        public int EmployeeCount { get; init; }
        public int PlacedCount { get; init; }
        public int InsufficientDataCount { get; init; }
        public int HighRetentionRiskCount { get; init; }
        public int IdpCount { get; init; }
        public int ActiveIdpCount { get; init; }
        public int OpenAppealCount { get; init; }
        public int CalibrationCount { get; init; }
        public string EmployeeCountLabel => CareerDevelopmentUiLabels.ToPersianDigits(EmployeeCount);
        public string PlacedCountLabel => CareerDevelopmentUiLabels.ToPersianDigits(PlacedCount);
        public string InsufficientDataCountLabel => CareerDevelopmentUiLabels.ToPersianDigits(InsufficientDataCount);
        public string HighRetentionRiskCountLabel => CareerDevelopmentUiLabels.ToPersianDigits(HighRetentionRiskCount);
        public string IdpCountLabel => CareerDevelopmentUiLabels.ToPersianDigits(IdpCount);
        public string ActiveIdpCountLabel => CareerDevelopmentUiLabels.ToPersianDigits(ActiveIdpCount);
        public string OpenAppealCountLabel => CareerDevelopmentUiLabels.ToPersianDigits(OpenAppealCount);
        public string CalibrationCountLabel => CareerDevelopmentUiLabels.ToPersianDigits(CalibrationCount);
    }

    public sealed class NineBoxEmployeeCard
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public short? DepartmentId { get; init; }
        public string DepartmentLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public PlacementStatus PlacementStatus { get; init; }
        public int? BoxNumber { get; init; }
        public string BoxLabelFa { get; init; } = CareerDevelopmentUiLabels.InsufficientData;
        public string? InsufficientReason { get; init; }
        public string PerformanceLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public string PotentialLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public string CriticalityLabel { get; init; } = CareerDevelopmentUiLabels.NoCriticality;
        public string RetentionRiskLabel { get; init; } = CareerDevelopmentUiLabels.NoCriticality;
        public string RetentionForeground { get; init; } = "#CBD5E1";
        public string RetentionBackground { get; init; } = "#1E293B";
        public string RetentionBorder { get; init; } = "#475569";
        public string BoxForeground { get; init; } = "#CBD5E1";
        public string BoxBackground { get; init; } = "#1E293B";
        public string BoxBorder { get; init; } = "#475569";
        public string GuidanceFa { get; init; } = string.Empty;
        public bool AutomaticPromotion { get; init; }
        public bool AutomaticTermination { get; init; }
        public PerformanceView PerformanceView { get; init; } = new();
        public PotentialView PotentialView { get; init; } = new();
        public CriticalityView CriticalityView { get; init; } = new();
        public string BasisLabel { get; init; } = string.Empty;
        public string? UncountedAttemptsNotice { get; init; }
        public string? SelfManagerDifferenceWarning { get; init; }
        public TalentResultBasisSnapshot Basis { get; init; } = new();
    }

    public sealed class NineBoxCellSnapshot
    {
        public int BoxNumber { get; init; }
        public string LabelFa { get; init; } = string.Empty;
        public string GuidanceFa { get; init; } = string.Empty;
        public int Count { get; init; }
        public string CountLabel => CareerDevelopmentUiLabels.ToPersianDigits(Count);
        public string BoxForeground { get; init; } = "#CBD5E1";
        public string BoxBackground { get; init; } = "#111827";
        public string BoxBorder { get; init; } = "#1E293B";
        public IReadOnlyList<NineBoxEmployeeCard> Employees { get; init; } = Array.Empty<NineBoxEmployeeCard>();
    }

    public sealed class NineBoxGridSnapshot
    {
        public bool CanViewTalent { get; init; }
        public bool CanManage { get; init; }
        public string? AccessMessage { get; init; }
        public string GovernanceDisclaimerFa { get; init; } = NineBoxCatalog.GovernanceDisclaimerFa;
        public CareerDevelopmentMetrics Metrics { get; init; } = new();
        public IReadOnlyList<NineBoxCellSnapshot> Boxes { get; init; } = Array.Empty<NineBoxCellSnapshot>();
        public IReadOnlyList<NineBoxEmployeeCard> InsufficientData { get; init; } = Array.Empty<NineBoxEmployeeCard>();
        public IReadOnlyList<CareerLookupOption> Cycles { get; init; } = Array.Empty<CareerLookupOption>();
        public IReadOnlyList<CareerLookupOption> Departments { get; init; } = Array.Empty<CareerLookupOption>();
        public IReadOnlyList<CareerEmployeeOption> Employees { get; init; } = Array.Empty<CareerEmployeeOption>();
    }

    public sealed class TalentThreeViewSnapshot
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string PerformanceScoreLabel { get; init; } = CareerDevelopmentUiLabels.EmptyScore;
        public string PerformanceBandLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public string PerformanceDetail { get; init; } = string.Empty;
        public string PotentialScoreLabel { get; init; } = CareerDevelopmentUiLabels.EmptyScore;
        public string PotentialBandLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public string PotentialDetail { get; init; } = string.Empty;
        public string CriticalityScoreLabel { get; init; } = CareerDevelopmentUiLabels.EmptyScore;
        public string CriticalityDetail { get; init; } = string.Empty;
        public string RetentionRiskLabel { get; init; } = CareerDevelopmentUiLabels.NoCriticality;
        public string GuidanceFa { get; init; } = string.Empty;
        public string GovernanceDisclaimerFa { get; init; } = NineBoxCatalog.GovernanceDisclaimerFa;
        public bool AutomaticPromotion { get; init; }
        public bool AutomaticTermination { get; init; }
        public EmployeeThreeViewsResult Views { get; init; } = new();
        public NineBoxPlacement? Placement { get; init; }
        public string ResultBasisLabel { get; init; } = string.Empty;
        public string? UncountedAttemptsNotice { get; init; }
        public string? SelfManagerDifferenceWarning { get; init; }
    }

    public sealed class IdpListRow
    {
        public int Id { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public Guid? EvaluationCycleId { get; init; }
        public string CycleLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public string TargetRoleTitle { get; init; } = string.Empty;
        public string TargetCareerTrack { get; init; } = CareerTracks.Specialist;
        public string CareerTrackLabel { get; init; } = string.Empty;
        public string ReadinessLevel { get; init; } = ReadinessLevels.NotYetAssessed;
        public string ReadinessLabel { get; init; } = string.Empty;
        public string Status { get; init; } = IdpStatuses.Draft;
        public string StatusLabel { get; init; } = string.Empty;
        public string StatusForeground { get; init; } = "#FDE68A";
        public string StatusBackground { get; init; } = "#422006";
        public string StatusBorder { get; init; } = "#FBBF24";
        public string NextReviewLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public DateTime? NextReviewDate { get; init; }
        public string ActionSummary { get; init; } = string.Empty;
        public int ActionItemCount { get; init; }
        public bool CanManage { get; init; }
        public IReadOnlyList<IdpActionItemDto> ActionItems { get; init; } = Array.Empty<IdpActionItemDto>();
        public string ReadinessBasisLabel { get; init; } = string.Empty;
        public string? UncountedAttemptsNotice { get; init; }
        public string? SelfManagerDifferenceWarning { get; init; }
        public TalentResultBasisSnapshot ReadinessBasis { get; init; } = new();
    }

    public sealed class IdpListSnapshot
    {
        public bool CanManage { get; init; }
        public bool CatalogIsEmpty { get; init; }
        public CareerDevelopmentMetrics Metrics { get; init; } = new();
        public IReadOnlyList<IdpListRow> Plans { get; init; } = Array.Empty<IdpListRow>();
        public IReadOnlyList<CareerEmployeeOption> Employees { get; init; } = Array.Empty<CareerEmployeeOption>();
        public IReadOnlyList<CareerLookupOption> Cycles { get; init; } = Array.Empty<CareerLookupOption>();
        public IReadOnlyList<CareerValueOption> Statuses { get; init; } = Array.Empty<CareerValueOption>();
        public IReadOnlyList<CareerValueOption> CareerTracks { get; init; } = Array.Empty<CareerValueOption>();
        public IReadOnlyList<CareerValueOption> ReadinessLevels { get; init; } = Array.Empty<CareerValueOption>();
        public IReadOnlyList<CareerValueOption> ActionTypes { get; init; } = Array.Empty<CareerValueOption>();
        public IReadOnlyList<CareerValueOption> ActionStatuses { get; init; } = Array.Empty<CareerValueOption>();
    }

    public sealed class AppealListRow
    {
        public int Id { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public Guid AttemptId { get; init; }
        public string ScoreLabel { get; init; } = CareerDevelopmentUiLabels.EmptyScore;
        public string Reason { get; init; } = string.Empty;
        public string ReasonPreview { get; init; } = string.Empty;
        public string? EvidenceSummary { get; init; }
        public string Status { get; init; } = AppealStatuses.Submitted;
        public string StatusLabel { get; init; } = string.Empty;
        public string StatusForeground { get; init; } = "#FDE68A";
        public string StatusBackground { get; init; } = "#422006";
        public string StatusBorder { get; init; } = "#FBBF24";
        public string SubmittedLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public Guid? ReviewerEmployeeId { get; init; }
        public string ReviewerLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public string ScorerStatusLabel { get; init; } = string.Empty;
        public bool HasScorerStatus => !string.IsNullOrWhiteSpace(ScorerStatusLabel);
        public bool AssessorIdentityConfidential { get; init; }
        public string AssessorIdentityLabel { get; init; } = string.Empty;
        public string ReviewBlockedReason { get; init; } = string.Empty;
        public string SelfReviewHint { get; init; } = string.Empty;
        public string? ReviewNotes { get; init; }
        public string? ResolutionDecision { get; init; }
        public string ResolvedLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public bool CanManage { get; init; }
        public bool CanAssignReviewer { get; init; }
        public bool CanResolve { get; init; }
        public IReadOnlyList<ScoreAdjustmentAuditDto> History { get; init; } = Array.Empty<ScoreAdjustmentAuditDto>();
    }

    public sealed class CalibrationHistoryRow
    {
        public int Id { get; init; }
        public Guid AttemptId { get; init; }
        public string AttemptLabel { get; init; } = string.Empty;
        public string ScoreChangeLabel { get; init; } = string.Empty;
        public string Reason { get; init; } = string.Empty;
        public string ChangedBy { get; init; } = string.Empty;
        public string ApprovedBy { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public string ChangedAtLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public bool IsCalibrationAdjustment { get; init; }
        public string KindLabel { get; init; } = string.Empty;
    }

    public sealed class AppealsCalibrationSnapshot
    {
        public bool CanManage { get; init; }
        public bool CanSubmitAppeal { get; init; }
        public bool CatalogIsEmpty { get; init; }
        public CareerDevelopmentMetrics Metrics { get; init; } = new();
        public IReadOnlyList<AppealListRow> Appeals { get; init; } = Array.Empty<AppealListRow>();
        public IReadOnlyList<CalibrationHistoryRow> History { get; init; } = Array.Empty<CalibrationHistoryRow>();
        public IReadOnlyList<CareerEmployeeOption> Employees { get; init; } = Array.Empty<CareerEmployeeOption>();
        public IReadOnlyList<CareerAttemptOption> Attempts { get; init; } = Array.Empty<CareerAttemptOption>();
        public IReadOnlyList<CareerValueOption> ResolutionStatuses { get; init; } = Array.Empty<CareerValueOption>();
    }

    public sealed class IdpFormDraft
    {
        public int Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string TargetRoleTitle { get; set; } = string.Empty;
        public string TargetCareerTrack { get; set; } = CareerTracks.Specialist;
        public string ReadinessLevel { get; set; } = ReadinessLevels.NotYetAssessed;
        public string Status { get; set; } = IdpStatuses.Draft;
        public DateTime? NextReviewDate { get; set; }
    }
}
