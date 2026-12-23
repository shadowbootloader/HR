using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media.Imaging;
using HR.Services.Files;
using HR.Services.Org;

namespace HR.Services
{
    /// <summary>
    /// تصویر کوچک چارت با کش. فایل بعد از خواندن بسته می‌شود و قفل نمی‌ماند.
    /// مسیر نامعتبر، فایل خراب یا ناخوانا null برمی‌گرداند تا گره به حروف اول برگردد.
    /// </summary>
    public static class ChartImageCache
    {
        public const int DefaultDecodePixelWidth = 96;

        private static readonly ConcurrentDictionary<string, BitmapImage?> Cache = new(StringComparer.OrdinalIgnoreCase);

        public static BitmapImage? Load(string? storedPath, int decodePixelWidth = DefaultDecodePixelWidth)
        {
            var resolved = OrgChartImagePaths.Resolve(storedPath);
            if (!resolved.CanLoad || resolved.FullPath == null)
                return null;

            var width = decodePixelWidth <= 0 ? DefaultDecodePixelWidth : decodePixelWidth;
            var key = resolved.FullPath + "|" + width;
            return Cache.GetOrAdd(key, _ => Decode(resolved.FullPath, width));
        }

        public static void Clear() => Cache.Clear();

        private static BitmapImage? Decode(string fullPath, int decodePixelWidth)
        {
            try
            {
                byte[] bytes;
                using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length <= 0 || stream.Length > FileStorageService.DefaultMaxImageBytes)
                        return null;
                    bytes = new byte[stream.Length];
                    var read = 0;
                    while (read < bytes.Length)
                    {
                        var n = stream.Read(bytes, read, bytes.Length - read);
                        if (n == 0)
                            break;
                        read += n;
                    }

                    if (read != bytes.Length)
                        return null;
                }

                using var memory = new MemoryStream(bytes, writable: false);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bitmap.DecodePixelWidth = decodePixelWidth;
                bitmap.StreamSource = memory;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
