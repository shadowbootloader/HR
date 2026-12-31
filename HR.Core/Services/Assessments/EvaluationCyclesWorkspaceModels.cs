using System.Globalization;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class EvaluationCycleUiLabels
    {
        public const string AllFilter = "همه";
        public const string PlannedFilter = "پیش‌نویس";
        public const string ActiveFilter = "فعال";
        public const string ClosedFilter = "بسته‌شده";
        public const string Unassigned = "—";
        public const string EmptyPreview = "بازه‌ای ثبت نشده است.";

        public static string Status(string? status) => status switch
        {
            EvaluationCycleStatuses.Planned => PlannedFilter,
            EvaluationCycleStatuses.Active => ActiveFilter,
            EvaluationCycleStatuses.Closed => ClosedFilter,
            _ => string.IsNullOrWhiteSpace(status) ? Unassigned : status
        };

        public static string? StatusValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter) ||
                string.Equals(filter.Trim(), AllFilter, StringComparison.Ordinal))
                return null;
            var value = filter.Trim();
            if (value is EvaluationCycleStatuses.Planned or PlannedFilter)
                return EvaluationCycleStatuses.Planned;
            if (value is EvaluationCycleStatuses.Active or ActiveFilter)
                return EvaluationCycleStatuses.Active;
            if (value is EvaluationCycleStatuses.Closed or ClosedFilter)
                return EvaluationCycleStatuses.Closed;
            return value;
        }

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

        public static string FormatDate(DateTime value)
        {
            var calendar = new PersianCalendar();
            var text = $"{calendar.GetYear(value):0000}/{calendar.GetMonth(value):00}/{calendar.GetDayOfMonth(value):00}";
            return ToPersianDigits(text);
        }

        public static int DurationDays(DateTime start, DateTime end)
            => Math.Max(1, (end.Date - start.Date).Days + 1);

        public static string PeriodKind(DateTime start, DateTime end)
        {
            var days = DurationDays(start, end);
            if (days <= 45)
                return "بازه کوتاه";
            if (days <= 120)
                return "فصلی";
            if (days <= 200)
                return "نیم‌سال";
            return "سالانه";
        }

        public static string DateRange(DateTime start, DateTime end)
            => FormatDate(start) + " تا " + FormatDate(end);

        public static string PeriodPreview(DateTime start, DateTime end, string? createdBy)
        {
            var days = DurationDays(start, end);
            var preview = PeriodKind(start, end) + " · " + ToPersianDigits(days) + " روز · " + DateRange(start, end);
            if (!string.IsNullOrWhiteSpace(createdBy))
                preview += " · ثبت: " + createdBy.Trim();
            return preview;
        }

        public static (string Foreground, string Background, string Border) StatusTone(string? status)
            => status switch
            {
                EvaluationCycleStatuses.Active => ("#00E5D4", "#0C2A33", "#00E5D4"),
                EvaluationCycleStatuses.Planned => ("#FDE68A", "#422006", "#FBBF24"),
                EvaluationCycleStatuses.Closed => ("#CBD5E1", "#1E293B", "#475569"),
                _ => ("#CBD5E1", "#1E293B", "#475569")
            };

        public static IReadOnlyList<string> AllowedNextStatuses(string current)
        {
            return current switch
            {
                EvaluationCycleStatuses.Planned => new[] { EvaluationCycleStatuses.Active, EvaluationCycleStatuses.Closed },
                EvaluationCycleStatuses.Active => new[] { EvaluationCycleStatuses.Planned, EvaluationCycleStatuses.Closed },
                _ => Array.Empty<string>()
            };
        }
    }

    public sealed class EvaluationCycleFormDraft
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public string Status { get; set; } = EvaluationCycleStatuses.Planned;
        public bool IsActive { get; set; } = true;
    }

    public sealed class EvaluationCycleListFilter
    {
        public string? SearchText { get; set; }
        public string? Status { get; set; }
    }

    public sealed class EvaluationCycleListMetrics
    {
        public int Total { get; init; }
        public int Active { get; init; }
        public int Planned { get; init; }
        public int Closed { get; init; }
        public string TotalLabel => EvaluationCycleUiLabels.ToPersianDigits(Total);
        public string ActiveLabel => EvaluationCycleUiLabels.ToPersianDigits(Active);
        public string PlannedLabel => EvaluationCycleUiLabels.ToPersianDigits(Planned);
        public string ClosedLabel => EvaluationCycleUiLabels.ToPersianDigits(Closed);
    }

    public sealed class EvaluationCycleListRow
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public DateTime StartDate { get; init; }
        public DateTime EndDate { get; init; }
        public string Status { get; init; } = EvaluationCycleStatuses.Planned;
        public string LifecycleStatus { get; init; } = EvaluationCycleLifecycleStatuses.Draft;
        public bool IsActive { get; init; }
        public string StatusLabel { get; init; } = EvaluationCycleUiLabels.PlannedFilter;
        public string LifecycleLabel { get; init; } = "پیش‌نویس";
        public string StatusForeground { get; init; } = "#FDE68A";
        public string StatusBackground { get; init; } = "#422006";
        public string StatusBorder { get; init; } = "#FBBF24";
        public string DateRangeLabel { get; init; } = EvaluationCycleUiLabels.Unassigned;
        public string PeriodKindLabel { get; init; } = EvaluationCycleUiLabels.Unassigned;
        public string PeriodPreview { get; init; } = EvaluationCycleUiLabels.EmptyPreview;
        public string DurationLabel { get; init; } = EvaluationCycleUiLabels.Unassigned;
        public bool CanManage { get; init; }
        public bool CanEdit { get; init; }
        public bool CanActivate { get; init; }
        public bool CanClose { get; init; }
        public string ActivateActionLabel { get; init; } = "فعال‌سازی";
    }

    public sealed class EvaluationCycleStatusOption
    {
        public string Value { get; init; } = EvaluationCycleStatuses.Planned;
        public string Label { get; init; } = EvaluationCycleUiLabels.PlannedFilter;
    }

    public sealed class EvaluationCyclesListSnapshot
    {
        public bool CanManage { get; init; }
        public bool CatalogIsEmpty { get; init; }
        public EvaluationCycleListMetrics Metrics { get; init; } = new();
        public IReadOnlyList<EvaluationCycleListRow> Cycles { get; init; } = Array.Empty<EvaluationCycleListRow>();
        public IReadOnlyList<EvaluationCycleStatusOption> FormStatuses { get; init; } = Array.Empty<EvaluationCycleStatusOption>();
    }
}
