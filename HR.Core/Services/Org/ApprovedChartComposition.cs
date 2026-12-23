using HR.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Org
{
    /// <summary>
    /// تنها نقطهٔ اتصال کلاس‌های واقعی بخش A و B.
    /// تا ادغام آن شاخه‌ها این کارخانه پیام فارسی می‌دهد و پیاده‌سازی جعلی نمی‌سازد.
    /// </summary>
    public static class ApprovedChartComposition
    {
        public const string MissingServiceMessage = "سرویس چارت مصوب هنوز به برنامه وصل نشده است.";
        public const string MissingExporterMessage = "خروجی Visio هنوز به برنامه وصل نشده است.";

        /// <summary>برای آزمون؛ در اجرای عادی خالی می‌ماند.</summary>
        public static IApprovedOrgChartService? ServiceOverride { get; set; }

        /// <summary>برای آزمون؛ در اجرای عادی خالی می‌ماند.</summary>
        public static IVisioOrgChartExporter? ExporterOverride { get; set; }

        public static IApprovedOrgChartService CreateService(IDbContextFactory<PersonnelDbContext> factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            if (ServiceOverride != null)
                return ServiceOverride;

            // CONNECT_APPROVED_ORG_CHART_SERVICE:
            // return new ApprovedOrgChartService(factory);
            _ = factory;
            throw new InvalidOperationException(MissingServiceMessage);
        }

        public static IVisioOrgChartExporter CreateExporter()
        {
            if (ExporterOverride != null)
                return ExporterOverride;

            // CONNECT_VISIO_ORG_CHART_EXPORTER:
            // return new VisioOrgChartExporter();
            throw new InvalidOperationException(MissingExporterMessage);
        }

        public static bool IsServiceConnected
            => ServiceOverride != null;
        // پس از اتصال بخش A این ویژگی باید وجود سازندهٔ واقعی را هم نشان دهد.

        public static void ResetOverrides()
        {
            ServiceOverride = null;
            ExporterOverride = null;
        }
    }
}
