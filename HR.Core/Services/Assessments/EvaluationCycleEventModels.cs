using System.Globalization;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class EvaluationCycleEventLabels
    {
        public const string HistoryTitle = "سابقه وضعیت چرخه";
        public const string NoticesTitle = "تغییرات اخیر چرخه‌ها";
        public const string SelectCycle = "یک چرخه را از فهرست انتخاب کنید.";
        public const string NoHistoryRecorded = "برای این چرخه سابقه‌ای ثبت نشده است.";
        public const string NoRecentChanges = "تغییر اخیری برای نمایش ثبت نشده است.";
        public const string Unknown = "نامشخص";
        public const string NotRecorded = "ثبت نشده";
        public const string HistoryLoadFailed = "بارگذاری سابقه چرخه انجام نشد.";
        public const string NoticesLoadFailed = "بارگذاری تغییرات اخیر چرخه‌ها انجام نشد.";
        public const string CreatedSummary = "ثبت چرخه";
        public const string StatusChangedSummary = "تغییر وضعیت";

        public static string StatusOrUnknown(string? status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return Unknown;
            var value = status.Trim();
            if (EvaluationCycleStatuses.IsDefined(value))
                return EvaluationCycleUiLabels.Status(value);
            if (EvaluationCycleLifecycle.IsDefined(value))
                return EvaluationCycleLifecycle.Persian(value);
            return Unknown;
        }

        public static string ActorOrNotRecorded(string? actor)
            => string.IsNullOrWhiteSpace(actor) ? NotRecorded : actor.Trim();

        public static string ReasonOrNotRecorded(string? reason)
            => string.IsNullOrWhiteSpace(reason) ? NotRecorded : reason.Trim();

        public static string FormatOccurredAt(DateTime occurredAt)
        {
            var local = ToLocalTime(occurredAt);
            var calendar = new PersianCalendar();
            var text = $"{calendar.GetYear(local):0000}/{calendar.GetMonth(local):00}/{calendar.GetDayOfMonth(local):00} {local:HH:mm}";
            return EvaluationCycleUiLabels.ToPersianDigits(text);
        }

        public static DateTime ToLocalTime(DateTime value)
        {
            if (value.Kind == DateTimeKind.Local)
                return value;
            var utc = value.Kind == DateTimeKind.Utc
                ? value
                : DateTime.SpecifyKind(value, DateTimeKind.Utc);
            return utc.ToLocalTime();
        }

        public static string TransitionLabel(string? fromStatus, string? toStatus)
        {
            if (string.IsNullOrWhiteSpace(fromStatus))
                return CreatedSummary + " · " + StatusOrUnknown(toStatus);
            return StatusOrUnknown(fromStatus) + " ← " + StatusOrUnknown(toStatus);
        }
    }

    public sealed class EvaluationCycleEventRow
    {
        public Guid Id { get; init; }
        public Guid EvaluationCycleId { get; init; }
        public string CycleTitle { get; init; } = EvaluationCycleEventLabels.Unknown;
        public string? FromStatus { get; init; }
        public string ToStatus { get; init; } = string.Empty;
        public string? Reason { get; init; }
        public string? Actor { get; init; }
        public DateTime OccurredAt { get; init; }
        public string FromStatusLabel { get; init; } = EvaluationCycleEventLabels.Unknown;
        public string ToStatusLabel { get; init; } = EvaluationCycleEventLabels.Unknown;
        public string TransitionLabel { get; init; } = EvaluationCycleEventLabels.Unknown;
        public string ReasonLabel { get; init; } = EvaluationCycleEventLabels.NotRecorded;
        public string? ActorLabel { get; init; }
        public string OccurredAtLabel { get; init; } = EvaluationCycleEventLabels.Unknown;
        public bool ShowActor { get; init; }
    }

    public sealed class EvaluationCycleHistorySnapshot
    {
        public Guid CycleId { get; init; }
        public bool HistoryRecorded { get; init; }
        public string EmptyLabel { get; init; } = EvaluationCycleEventLabels.NoHistoryRecorded;
        public IReadOnlyList<EvaluationCycleEventRow> Events { get; init; } = Array.Empty<EvaluationCycleEventRow>();
    }

    public sealed class EvaluationCycleNoticeSnapshot
    {
        public IReadOnlyList<EvaluationCycleEventRow> Notices { get; init; } = Array.Empty<EvaluationCycleEventRow>();
        public string EmptyLabel { get; init; } = EvaluationCycleEventLabels.NoRecentChanges;
    }
}
