using HR.Services.Auth;

namespace HR.Services.Assessments
{
    /// <summary>
    /// نقش‌های مدیر و منابع انسانی می‌توانند آزمون بسازند، شروع کنند و نتیجه را ذخیره کنند.
    /// بیننده فقط فهرست و نتایج موجود را می‌بیند.
    /// </summary>
    public static class AssessmentAccess
    {
        public const string TakeDeniedMessage = "شروع آزمون فقط برای مدیر و منابع انسانی است.";
        public const string EditDeniedMessage = "ساخت آزمون فقط برای مدیر و منابع انسانی است.";

        public static bool CanManageAssessments
            => AuthSession.Current?.CanManagePeople == true;

        public static bool CanStartAttempt => CanManageAssessments;

        public static bool CanOpenEditor => CanManageAssessments;
    }
}
