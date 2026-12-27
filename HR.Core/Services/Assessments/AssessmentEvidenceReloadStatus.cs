namespace HR.Services.Assessments
{
    /// <summary>
    /// متن وضعیت صفحه اجرای شواهد پس از بارگذاری.
    /// بارگذاری عادی پیام قبلی را پاک می‌کند. بارگذاری پس از ذخیره موفق همان پیام را نگه می‌دارد،
    /// حتی اگر خود بارگذاری شکست بخورد. اگر بارگذاری تازه‌تری شروع شده باشد، نتیجه کهنه اعمال نمی‌شود.
    /// شکست بارگذاری تاریخچه همان ترکیب را نشان می‌دهد: پیام موفقیت اگر هنوز روی صفحه باشد، سپس فقط خطای تازه.
    /// </summary>
    public static class AssessmentEvidenceReloadStatus
    {
        public static string AtStart(string? successMessage)
            => string.IsNullOrEmpty(successMessage) ? string.Empty : successMessage;

        public static string? AfterLoad(
            int requestedVersion,
            int currentVersion,
            string? successMessage,
            string? loadError)
        {
            if (requestedVersion != currentVersion)
                return null;

            return Combine(successMessage, loadError);
        }

        /// <summary>
        /// خطای بارگذاری تاریخچه. پیام موفقیت فقط وقتی نگه داشته می‌شود که هنوز روی صفحه باشد.
        /// خطای قبلی جایگزین می‌شود تا چند شکست پشت سر هم پیام را انباشته نکنند.
        /// </summary>
        public static string AfterHistoryError(
            string? currentStatus,
            string? successMessage,
            string? historyError)
            => Combine(VisibleSuccess(currentStatus, successMessage), historyError);

        public static string Combine(string? successMessage, string? error)
        {
            var success = string.IsNullOrEmpty(successMessage) ? null : successMessage;
            var failure = string.IsNullOrEmpty(error) ? null : error;

            if (success != null && failure != null)
                return success + " " + failure;
            if (failure != null)
                return failure;
            if (success != null)
                return success;
            return string.Empty;
        }

        private static string? VisibleSuccess(string? currentStatus, string? successMessage)
        {
            if (string.IsNullOrEmpty(successMessage) || string.IsNullOrEmpty(currentStatus))
                return null;
            if (string.Equals(currentStatus, successMessage, StringComparison.Ordinal))
                return successMessage;
            if (currentStatus.StartsWith(successMessage + " ", StringComparison.Ordinal))
                return successMessage;
            return null;
        }
    }
}
