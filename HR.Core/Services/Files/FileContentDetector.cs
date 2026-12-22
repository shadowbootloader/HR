using System;
using System.IO;
using System.Text;

namespace HR.Services.Files
{
    /// <summary>
    /// تشخیص نوع فایل از پسوند و امضای بایت‌ها تا پیش‌نمایش تصویر هرگز PDF را به‌عنوان Bitmap باز نکند.
    /// </summary>
    public static class FileContentDetector
    {
        public const string PdfContentType = "application/pdf";
        public const string PdfMagic = "%PDF-";

        private static readonly byte[] PdfMagicBytes = Encoding.ASCII.GetBytes(PdfMagic);
        private static readonly byte[] PngMagic = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        private static readonly byte[] JpegMagic = { 0xFF, 0xD8, 0xFF };
        private static readonly byte[] GifMagic = Encoding.ASCII.GetBytes("GIF8");
        private static readonly byte[] BmpMagic = Encoding.ASCII.GetBytes("BM");
        private static readonly byte[] RiffMagic = Encoding.ASCII.GetBytes("RIFF");
        private static readonly byte[] WebpMagic = Encoding.ASCII.GetBytes("WEBP");

        public static bool HasPdfMagic(ReadOnlySpan<byte> header)
        {
            var offset = SkipBomAndWhitespace(header);
            if (header.Length - offset < PdfMagicBytes.Length)
                return false;

            return header.Slice(offset, PdfMagicBytes.Length).SequenceEqual(PdfMagicBytes);
        }

        public static bool IsPdf(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return HasPdfExtension(path);

            try
            {
                Span<byte> header = stackalloc byte[16];
                using var stream = File.OpenRead(path);
                var read = stream.Read(header);
                if (HasPdfMagic(header[..read]))
                    return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return HasPdfExtension(path);
            }

            return false;
        }

        public static bool HasPdfExtension(string? path)
            => Path.GetExtension(path ?? string.Empty).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

        public static bool IsRasterImage(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || IsPdf(path))
                return false;

            try
            {
                Span<byte> header = stackalloc byte[16];
                using var stream = File.OpenRead(path);
                var read = stream.Read(header);
                if (read > 0 && LooksLikeImage(header[..read]))
                    return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }

            return HasImageExtension(path);
        }

        public static bool HasImageExtension(string? path)
        {
            var extension = Path.GetExtension(path ?? string.Empty);
            return extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".gif", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".webp", StringComparison.OrdinalIgnoreCase);
        }

        public static string DetectContentType(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return FileStorageService.ContentTypeFor(Path.GetExtension(path ?? string.Empty));

            try
            {
                Span<byte> header = stackalloc byte[16];
                using var stream = File.OpenRead(path);
                var read = stream.Read(header);
                var slice = header[..read];
                if (HasPdfMagic(slice))
                    return PdfContentType;
                if (LooksLikeImage(slice))
                    return ImageContentType(slice, path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            return FileStorageService.ContentTypeFor(Path.GetExtension(path));
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024)
                return bytes + " بایت";
            if (bytes < 1024 * 1024)
                return (bytes / 1024d).ToString("0.#") + " کیلوبایت";
            return (bytes / (1024d * 1024d)).ToString("0.#") + " مگابایت";
        }

        public static string WriteTempPdf(byte[] bytes, string? fileName = null)
        {
            if (bytes == null || bytes.Length == 0)
                throw new ArgumentException("محتوای PDF خالی است.", nameof(bytes));
            if (!HasPdfMagic(bytes))
                throw new InvalidOperationException("محتوا امضای PDF ندارد.");

            var safeName = string.IsNullOrWhiteSpace(fileName) ? "document.pdf" : Path.GetFileName(fileName);
            if (!safeName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                safeName += ".pdf";

            var folder = Path.Combine(Path.GetTempPath(), "HRSuite", "pdf");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + safeName);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static bool LooksLikeImage(ReadOnlySpan<byte> header)
        {
            if (header.Length >= PngMagic.Length && header[..PngMagic.Length].SequenceEqual(PngMagic))
                return true;
            if (header.Length >= JpegMagic.Length && header[..JpegMagic.Length].SequenceEqual(JpegMagic))
                return true;
            if (header.Length >= GifMagic.Length && header[..GifMagic.Length].SequenceEqual(GifMagic))
                return true;
            if (header.Length >= BmpMagic.Length && header[..BmpMagic.Length].SequenceEqual(BmpMagic))
                return true;
            if (header.Length >= 12 &&
                header[..4].SequenceEqual(RiffMagic) &&
                header.Slice(8, 4).SequenceEqual(WebpMagic))
                return true;
            return false;
        }

        private static string ImageContentType(ReadOnlySpan<byte> header, string path)
        {
            if (header.Length >= PngMagic.Length && header[..PngMagic.Length].SequenceEqual(PngMagic))
                return "image/png";
            if (header.Length >= JpegMagic.Length && header[..JpegMagic.Length].SequenceEqual(JpegMagic))
                return "image/jpeg";
            if (header.Length >= GifMagic.Length && header[..GifMagic.Length].SequenceEqual(GifMagic))
                return "image/gif";
            if (header.Length >= BmpMagic.Length && header[..BmpMagic.Length].SequenceEqual(BmpMagic))
                return "image/bmp";
            if (header.Length >= 12 &&
                header[..4].SequenceEqual(RiffMagic) &&
                header.Slice(8, 4).SequenceEqual(WebpMagic))
                return "image/webp";
            return FileStorageService.ContentTypeFor(Path.GetExtension(path));
        }

        private static int SkipBomAndWhitespace(ReadOnlySpan<byte> header)
        {
            var offset = 0;
            if (header.Length >= 3 && header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF)
                offset = 3;

            while (offset < header.Length && header[offset] is 0x09 or 0x0A or 0x0D or 0x20)
                offset++;

            return offset;
        }
    }
}
