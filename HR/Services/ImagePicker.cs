using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using HR.Controls;
using HR.Services.Files;

namespace HR.Services
{
    /// <summary>
    /// انتخاب فایل از دیسک و مرحله‌سازی آن در ریشه ذخیره قابل تنظیم.
    /// مسیر نسبی برمی‌گردد تا بعد از ذخیره به پوشه کارمند یا دپارتمان منتقل شود.
    /// </summary>
    public static class ImagePicker
    {
        public static string? Pick() => Choose(FileKind.Image,
            "تصاویر (*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp)|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp");

        public static string? PickDocument() => Choose(FileKind.Document,
            "مدارک (*.jpg;*.jpeg;*.png;*.bmp;*.pdf)|*.jpg;*.jpeg;*.png;*.bmp;*.pdf");

        public static void Preview(Image target, string? storedName)
        {
            if (target == null) return;
            target.Source = Load(storedName);
        }

        public static void Preview(DocumentPreviewControl target, string? storedName)
        {
            target?.Bind(storedName);
        }

        /// <summary>BitmapImage از مسیر نسبی ذخیره‌شده. فایل نامعتبر تصویر خالی برمی‌گرداند تا فهرست نشکند.</summary>
        public static BitmapImage? Load(string? storedName)
        {
            var fullPath = FileStorageService.Load().FullPath(storedName);
            if (fullPath.Length == 0 || !File.Exists(fullPath))
                return null;
            if (FileContentDetector.IsPdf(fullPath) || FileContentDetector.HasPdfExtension(fullPath))
                return null;
            if (!FileContentDetector.IsRasterImage(fullPath) && !FileContentDetector.HasImageExtension(fullPath))
                return null;

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(fullPath, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static void OpenStoredDocument(string? storedName)
        {
            if (string.IsNullOrWhiteSpace(storedName))
                throw new InvalidOperationException("فایلی برای باز کردن انتخاب نشده است.");

            var storage = FileStorageService.Load();
            var fullPath = storage.FullPath(storedName);
            if (fullPath.Length == 0 || !File.Exists(fullPath))
                throw new FileNotFoundException("فایل ذخیره‌شده پیدا نشد.", storedName);

            var openPath = fullPath;
            if (FileContentDetector.IsPdf(fullPath) && !FileContentDetector.HasPdfExtension(fullPath))
            {
                var bytes = File.ReadAllBytes(fullPath);
                openPath = FileContentDetector.WriteTempPdf(bytes, storage.TryOriginalFileName(storedName));
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = openPath,
                UseShellExecute = true
            });
        }

        private static string? Choose(FileKind kind, string filter)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "انتخاب فایل",
                Filter = filter,
                CheckFileExists = true
            };

            if (dialog.ShowDialog() != true) return null;
            return FileStorageService.Load().Stage(dialog.FileName, kind).RelativePath;
        }
    }
}
