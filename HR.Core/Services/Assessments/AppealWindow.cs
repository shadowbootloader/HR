using System;

namespace HR.Services.Assessments
{
    /// <summary>
    /// مهلت ثبت اعتراض: تاریخ پایان دوره به‌صورت تقویمی ذخیره می‌شود و «امروز» همان <see cref="DateTime.Today"/> است.
    /// آخرین روز مجاز، تاریخ پایان به‌علاوهٔ <see cref="AppealWindowDays"/> است و تمام همان روز مجاز می‌ماند.
    /// </summary>
    public static class AppealWindow
    {
        public const int AppealWindowDays = 14;

        public static bool HasLimit(DateTime? cycleEndDate)
            => cycleEndDate.HasValue && cycleEndDate.Value != default;

        public static DateTime? LastAllowedDay(DateTime? cycleEndDate)
        {
            if (!HasLimit(cycleEndDate))
                return null;
            return cycleEndDate!.Value.Date.AddDays(AppealWindowDays);
        }

        public static bool IsOpen(DateTime? cycleEndDate, DateTime? today = null)
        {
            var lastAllowed = LastAllowedDay(cycleEndDate);
            if (lastAllowed == null)
                return true;
            return (today ?? DateTime.Today).Date <= lastAllowed.Value;
        }

        public static bool HasPassed(DateTime? cycleEndDate, DateTime? today = null)
            => HasLimit(cycleEndDate) && !IsOpen(cycleEndDate, today);

        public static string FormatLastAllowedDay(DateTime lastAllowedDay)
            => CareerDevelopmentUiLabels.FormatDate(lastAllowedDay);

        public static string ClosedMessage(DateTime lastAllowedDay)
            => "مهلت ثبت اعتراض در تاریخ " + FormatLastAllowedDay(lastAllowedDay) + " به پایان رسیده است.";

        public static string FormLabel(DateTime? cycleEndDate, DateTime? today = null)
        {
            var lastAllowed = LastAllowedDay(cycleEndDate);
            if (lastAllowed == null)
                return string.Empty;

            var formatted = FormatLastAllowedDay(lastAllowed.Value);
            if (HasPassed(cycleEndDate, today))
                return "مهلت ثبت اعتراض گذشته است. آخرین روز مجاز: " + formatted;
            return "آخرین روز ثبت اعتراض: " + formatted;
        }

        public static void EnsureOpen(DateTime? cycleEndDate, DateTime? today = null)
        {
            var lastAllowed = LastAllowedDay(cycleEndDate);
            if (lastAllowed == null)
                return;
            if (!IsOpen(cycleEndDate, today))
                throw new InvalidOperationException(ClosedMessage(lastAllowed.Value));
        }
    }
}
