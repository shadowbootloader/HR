using HR.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Org
{
    /// <summary>
    /// نقطهٔ اتصال سرویس چارت مصوب و نویسندهٔ Visio.
    /// بخش A و بخش B هر دو وصل شده‌اند.
    /// </summary>
    public static class ApprovedChartComposition
    {
        public const string MissingServiceMessage = "سرویس چارت مصوب هنوز به برنامه وصل نشده است.";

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

            return new VisioOrgChartExporter();
        }

        public static bool IsServiceConnected => true;
        public static bool IsExporterConnected => true;

        public static void ResetOverrides()
        {
            ServiceOverride = null;
            ExporterOverride = null;
        }
    }
}
