using HR.Data.Entities;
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
        public const string RecordSelfOnlyMessage = "فقط خودارزیابی خودتان قابل ثبت است.";
        public const string RecordTypeDeniedMessage = "ثبت این نوع ارزیابی برای شما مجاز نیست.";

        public static bool CanManageAssessments
            => PermissionRuntime.Has(PermissionKeys.AssessmentsWrite);

        public static bool CanStartAttempt => CanManageAssessments;

        public static bool CanOpenEditor => CanManageAssessments;

        /// <summary>
        /// ثبت نتیجه همچنان به <see cref="PermissionKeys.AssessmentsWrite"/> نیاز دارد.
        /// نقش‌هایی که امروز این مجوز را دارند برای هر کارمند و هر نوع ارزیاب مجاز می‌مانند.
        /// حساب خودمحدود، اگر مجوز نوشتن بگیرد، فقط خودارزیابی خودش را ثبت می‌کند.
        /// </summary>
        public static void RequireRecordAttempt(Guid employeeId, string? evaluationType)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (!EmployeeReadAccess.IsSelfScoped)
                return;

            var selfId = AuthSession.Current?.EmployeeId;
            if (selfId != employeeId)
                throw new UnauthorizedAccessException(RecordSelfOnlyMessage);

            var type = EvaluationTypes.Normalize(evaluationType);
            if (!string.Equals(type, EvaluationTypes.Self, StringComparison.Ordinal))
                throw new UnauthorizedAccessException(RecordTypeDeniedMessage);
        }
    }
}
