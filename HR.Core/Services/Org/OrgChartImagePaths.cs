using HR.Services.Files;

namespace HR.Services.Org
{
    public enum OrgChartImageResolveStatus
    {
        Missing,
        NotFound,
        Rejected,
        Ready
    }

    public sealed class OrgChartImageResolveResult
    {
        public OrgChartImageResolveStatus Status { get; init; }
        public string? FullPath { get; init; }
        public bool CanLoad => Status == OrgChartImageResolveStatus.Ready && !string.IsNullOrWhiteSpace(FullPath);
    }

    /// <summary>
    /// مسیر ذخیره‌شده عکس یا لوگو را به فایل قابل خواندن تبدیل می‌کند.
    /// فایل قفل نمی‌شود؛ فقط وجود و نوع بررسی می‌شود.
    /// </summary>
    public static class OrgChartImagePaths
    {
        public static OrgChartImageResolveResult Resolve(string? storedPath, FileStorageService? storage = null)
        {
            if (string.IsNullOrWhiteSpace(storedPath) || storedPath.Trim() == "—")
                return new OrgChartImageResolveResult { Status = OrgChartImageResolveStatus.Missing };

            try
            {
                storage ??= FileStorageService.Load();
                var fullPath = storage.FullPath(storedPath.Trim());
                if (fullPath.Length == 0 || !File.Exists(fullPath))
                    return new OrgChartImageResolveResult { Status = OrgChartImageResolveStatus.NotFound };

                if (FileContentDetector.IsPdf(fullPath) || FileContentDetector.HasPdfExtension(fullPath))
                    return new OrgChartImageResolveResult { Status = OrgChartImageResolveStatus.Rejected, FullPath = fullPath };

                if (!FileContentDetector.IsRasterImage(fullPath) && !FileContentDetector.HasImageExtension(fullPath))
                    return new OrgChartImageResolveResult { Status = OrgChartImageResolveStatus.Rejected, FullPath = fullPath };

                return new OrgChartImageResolveResult
                {
                    Status = OrgChartImageResolveStatus.Ready,
                    FullPath = fullPath
                };
            }
            catch (Exception)
            {
                return new OrgChartImageResolveResult { Status = OrgChartImageResolveStatus.Rejected };
            }
        }
    }
}
