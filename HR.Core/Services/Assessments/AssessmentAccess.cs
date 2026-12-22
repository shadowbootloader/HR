using HR.Services.Auth;

namespace HR.Services.Assessments
{
    /// <summary>
    /// نقش‌های مدیر و منابع انسانی می‌توانند آزمون بسازند، شروع کنند و نتیجه را ذخیره کنند.
    /// بیننده فقط فهرست و نتایج موجود را می‌بیند. بذر کاتالوگ فقط برای مدیر یا راه‌اندازی برنامه است.
    /// خواندن آزمون به نشست واردشده نیاز دارد و هیچ نوشتنی انجام نمی‌دهد.
    /// </summary>
    public static class AssessmentAccess
    {
        public const string TakeDeniedMessage = "شروع آزمون فقط برای مدیر و منابع انسانی است.";
        public const string EditDeniedMessage = "ساخت آزمون فقط برای مدیر و منابع انسانی است.";

        public static bool CanManageAssessments
            => PermissionRuntime.Has(PermissionKeys.AssessmentsWrite);

        public static bool CanStartAttempt => CanManageAssessments;

        public static bool CanOpenEditor => CanManageAssessments;
    }
}
