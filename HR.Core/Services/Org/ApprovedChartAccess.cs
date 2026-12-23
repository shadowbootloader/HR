using HR.Services.Auth;

namespace HR.Services.Org
{
    /// <summary>
    /// مجوز مشاهده، پیش‌نویس و تصویب چارت مصوب.
    /// پیش‌نویس از Departments.Write پیروی می‌کند.
    /// بخش A کلید جدا برای تصویب می‌افزاید؛ تا آن زمان <see cref="ApprovalPermissionKey"/> خالی است
    /// و <see cref="CanApprove"/> همان Departments.Write را می‌سنجد.
    /// پس از اتصال بخش A مقدار ApprovalPermissionKey را عوض کنید و شاخهٔ fallback را بردارید.
    /// </summary>
    public static class ApprovedChartAccess
    {
        /// <summary>
        /// CONNECT_APPROVAL_PERMISSION: کلید تصویب بخش A را اینجا بگذارید، مثلاً مقدار ثابتی که Part A در PermissionKeys اضافه می‌کند.
        /// خالی یعنی هنوز وصل نشده و تصویب با Departments.Write کنترل می‌شود.
        /// </summary>
        public const string ApprovalPermissionKey = "";

        public const string DraftDeniedMessage = "برای ویرایش پیش‌نویس چارت مصوب مجوز ویرایش دپارتمان لازم است.";
        public const string ApproveDeniedMessage = "برای تصویب چارت مصوب مجوز تصویب لازم است.";

        public static bool CanView()
            => PermissionRuntime.Has(PermissionKeys.DepartmentsRead);

        public static bool CanDraft()
            => PermissionRuntime.Has(PermissionKeys.DepartmentsWrite);

        public static bool CanApprove()
        {
            if (!string.IsNullOrWhiteSpace(ApprovalPermissionKey))
                return PermissionRuntime.Has(ApprovalPermissionKey);

            // CONNECT_APPROVAL_PERMISSION
            return PermissionRuntime.Has(PermissionKeys.DepartmentsWrite);
        }

        public static bool CanExport()
            => CanView();
    }
}
