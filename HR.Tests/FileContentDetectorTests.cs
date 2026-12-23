using System.Text;
using HR.Services.Files;

namespace HR.Tests;

public class FileContentDetectorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hr-detect-" + Guid.NewGuid().ToString("N"));

    public FileContentDetectorTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void PdfMagic_IsDetected_FromHeaderBytes()
    {
        Assert.True(FileContentDetector.HasPdfMagic("%PDF-1.7\n"u8));
        Assert.True(FileContentDetector.HasPdfMagic(new byte[] { 0xEF, 0xBB, 0xBF }.Concat("%PDF-1.4"u8.ToArray()).ToArray()));
        Assert.False(FileContentDetector.HasPdfMagic("not-a-pdf"u8));
        Assert.False(FileContentDetector.HasPdfMagic(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void DetectContentType_PrefersPdfMagic_OverAMisleadingExtension()
    {
        var disguised = Write("scan.jpg", Encoding.ASCII.GetBytes("%PDF-1.4\n%EOF"));
        Assert.True(FileContentDetector.IsPdf(disguised));
        Assert.False(FileContentDetector.IsRasterImage(disguised));
        Assert.Equal(FileContentDetector.PdfContentType, FileContentDetector.DetectContentType(disguised));
    }

    [Fact]
    public void DetectContentType_RecognizesPdfExtension_AndPngMagic()
    {
        var pdf = Write("resume.pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n"));
        var png = Write("photo.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 });

        Assert.True(FileContentDetector.IsPdf(pdf));
        Assert.Equal("application/pdf", FileContentDetector.DetectContentType(pdf));
        Assert.True(FileContentDetector.IsRasterImage(png));
        Assert.Equal("image/png", FileContentDetector.DetectContentType(png));
        Assert.False(FileContentDetector.IsPdf(png));
    }

    [Fact]
    public void WriteTempPdf_WritesBytes_AndRejectsNonPdfPayload()
    {
        var path = FileContentDetector.WriteTempPdf("%PDF-1.4 test"u8.ToArray(), "card.pdf");
        try
        {
            Assert.True(File.Exists(path));
            Assert.EndsWith(".pdf", path, StringComparison.OrdinalIgnoreCase);
            Assert.True(FileContentDetector.IsPdf(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }

        Assert.Throws<InvalidOperationException>(() => FileContentDetector.WriteTempPdf("hello"u8.ToArray(), "x.pdf"));
    }

    [Fact]
    public void FormatSize_UsesPersianUnits()
    {
        Assert.Equal("12 بایت", FileContentDetector.FormatSize(12));
        Assert.Contains("کیلوبایت", FileContentDetector.FormatSize(2048));
        Assert.Contains("مگابایت", FileContentDetector.FormatSize(3 * 1024 * 1024));
    }

    [Fact]
    public void StorageDescribe_UsesMagicHeader_WhenStagingAPdf()
    {
        var storage = new FileStorageService(_root);
        var source = Write("resume.pdf", Encoding.ASCII.GetBytes("%PDF-1.4\nbody"));
        var stored = storage.Stage(source, FileKind.Document);
        Assert.Equal("application/pdf", stored.ContentType);
        Assert.Equal("resume.pdf", stored.OriginalFileName);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
