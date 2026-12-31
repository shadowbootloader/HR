using HR.Services.Auth;

namespace HR.Services.Data
{
    /// <summary>
    /// تشخیص قربانی deadlock اس‌کیوال (۱۲۰۵) هنگام ذخیره کارمند یا شناسنامه شغل.
    /// </summary>
    public static class EmployeeSaveDeadlock
    {
        public const string NothingSavedRetryMessage =
            "ذخیره انجام نشد و هیچ تغییری ثبت نشد. لطفاً دوباره تلاش کنید.";

        public static bool IsSqlDeadlock(Exception? exception)
            => AuthConcurrency.ExceptionIsSqlDeadlock(exception);
    }
}
