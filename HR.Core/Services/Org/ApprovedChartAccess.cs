using HR.Services.Auth;

namespace HR.Services.Org
{
    /// <summary>
    /// مجوز مشاهده، پیش‌نویس و تصویب چارت مصوب.
    /// پیش‌نویس از Departments.Write پیروی می‌کند. تصویب از Departments.ApproveChart پیروی می‌کند.
    /// محدودهٔ مدیر واحد در <see cref="ApprovedChartApprovalScope"/> است.
    /// </summary>
    public static class ApprovedChartAccess
    {
        public const string ApprovalPermissionKey = PermissionKeys.DepartmentsApproveChart;

        public const string DraftDeniedMessage = "برای ویرایش پیش‌نویس چارت مصوب مجوز ویرایش دپارتمان لازم است.";
        public const string ApproveDeniedMessage = "برای تصویب چارت مصوب مجوز تصویب لازم است.";

        public static bool CanView()
            => PermissionRuntime.Has(PermissionKeys.DepartmentsRead);

        public static bool CanDraft()
            => PermissionRuntime.Has(PermissionKeys.DepartmentsWrite);

        public static bool CanApprove()
            => PermissionRuntime.Has(PermissionKeys.DepartmentsApproveChart);

        public static bool CanExport()
            => CanView();
    }
}
