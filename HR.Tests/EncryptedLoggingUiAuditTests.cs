namespace HR.Tests;

public class EncryptedLoggingUiAuditTests
{
    [Fact]
    public void SettingsPage_KeepsThemeAndRejectsPrivateKeyInUiCopy()
    {
        var root = FindRepoRoot();
        var pageXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EncryptedLoggingSettingsPage.xaml"));
        var pageCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EncryptedLoggingSettingsPage.xaml.cs"));
        var mainCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var docs = File.ReadAllText(Path.Combine(root, "docs", "encrypted-logging.md"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", pageXaml);
        Assert.Contains("#0B1120", pageXaml);
        Assert.Contains("#0F172A", pageXaml);
        Assert.Contains("#1E293B", pageXaml);
        Assert.Contains("#3B82F6", pageXaml);
        Assert.Contains("#00E5D4", pageXaml);
        Assert.Contains("#EF4444", pageXaml);
        Assert.Contains("B Nazanin", pageXaml);
        Assert.Contains("لاگ رمزنگاری‌شده: کلید عمومی تنظیم نشده — غیرفعال", pageXaml);
        Assert.Contains("PRIVATE KEY", pageXaml);
        Assert.Contains("ImportPublicKey", pageCode);
        Assert.Contains("EncryptedLoggingSettingsPage", mainCode);
        Assert.Contains("HR.LogDecryptor", docs);
        Assert.Contains("RSA-OAEP-SHA256", docs);
        Assert.Contains("AES-256-GCM", docs);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }
}
