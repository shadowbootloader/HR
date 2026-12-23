namespace HR.Tests;

public class AiUiAuditTests
{
    [Fact]
    public void AiWorkspace_IsReachableFromSettingsRecommendationsAndJobProfiles()
    {
        var root = FindRepoRoot();
        var pageXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AiWorkspacePage.xaml"));
        var pageCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AiWorkspacePage.xaml.cs"));
        var mainXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var mainCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var competencies = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CompetenciesPage.xaml"));
        var recommendations = File.ReadAllText(Path.Combine(root, "HR", "Pages", "RecommendationsPage.xaml"));
        var jobs = File.ReadAllText(Path.Combine(root, "HR", "Pages", "JobProfilesPage.xaml"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Ai", "AiWorkspaceService.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", pageXaml);
        Assert.Contains("هوش مصنوعی منابع انسانی", pageXaml);
        Assert.Contains("تست اتصال", pageXaml);
        Assert.Contains("تایید و ثبت در پرونده", pageXaml);
        Assert.Contains("شایسته‌ترین افراد", pageXaml);
        Assert.Contains("#0B1120", pageXaml);
        Assert.Contains("#0F172A", pageXaml);
        Assert.Contains("#3B82F6", pageXaml);
        Assert.Contains("#00E5D4", pageXaml);
        Assert.Contains("B Nazanin", pageXaml);
        Assert.Contains("هوش مصنوعی: حالت آفلاین / بدون مدل (منطق داخلی فعال)", pageXaml);

        Assert.Contains("new AiWorkspaceService(", pageCode);
        Assert.Contains("ExtractResumeAsync", pageCode);
        Assert.Contains("ApplyResumeSkillsAsync", pageCode);
        Assert.Contains("RankCandidatesAsync", pageCode);

        Assert.Contains("AiStatusPillText", mainXaml);
        Assert.Contains("AiWorkspacePage => \"هوش مصنوعی منابع انسانی\"", mainCode);
        Assert.Contains("هوش مصنوعی و تحلیل رزومه", competencies);
        Assert.Contains("تطبیق هوشمند نقش", recommendations);
        Assert.Contains("استنتاج شایستگی نقش", jobs);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.AiWorkspaceConfigure)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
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
