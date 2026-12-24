namespace HR.Services.Assessments
{
    /// <summary>
    /// متن وضعیت صفحه اجرای شواهد پس از بارگذاری.
    /// بارگذاری عادی پیام قبلی را پاک می‌کند. بارگذاری پس از ذخیره موفق همان پیام را نگه می‌دارد،
    /// حتی اگر خود بارگذاری شکست بخورد. اگر بارگذاری تازه‌تری شروع شده باشد، نتیجه کهنه اعمال نمی‌شود.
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

            var success = string.IsNullOrEmpty(successMessage) ? null : successMessage;
            var error = string.IsNullOrEmpty(loadError) ? null : loadError;

            if (success != null && error != null)
                return success + " " + error;
            if (error != null)
                return error;
            if (success != null)
                return success;
            return string.Empty;
        }
    }
}
