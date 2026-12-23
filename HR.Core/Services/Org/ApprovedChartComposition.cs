using HR.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Org
{
    /// <summary>
    /// نقطهٔ اتصال سرویس چارت مصوب و نویسندهٔ Visio.
    /// بخش A وصل شده است. بخش B هنوز وصل نشده و خروجی پیام فارسی می‌دهد.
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

            return new ApprovedOrgChartService(factory);
        }

        public static IVisioOrgChartExporter CreateExporter()
        {
            if (ExporterOverride != null)
                return ExporterOverride;

            // CONNECT_VISIO_ORG_CHART_EXPORTER:
            // return new VisioOrgChartExporter();
            throw new InvalidOperationException(MissingExporterMessage);
        }

        public static bool IsServiceConnected => true;

        public static void ResetOverrides()
        {
            ServiceOverride = null;
            ExporterOverride = null;
        }
    }
}
