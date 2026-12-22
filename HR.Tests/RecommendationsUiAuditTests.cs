namespace HR.Tests;

public class RecommendationsUiAuditTests
{
    [Fact]
    public void MainWindow_ExposesRecommendationsFromSidebarPlaceholder()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));

        Assert.Contains("x:Name=\"RecommendedBtn\"", xaml);
        Assert.Contains("پیشنهادها", xaml);
        Assert.Contains("new RecommendationsPage(_dbContextFactory)", code);
        Assert.Contains("RecommendationsPage => \"پیشنهادها و تطبیق استعداد\"", code);
        Assert.Contains("ReferenceEquals(target, RecommendedBtn)", code);
        Assert.Contains("x:Name=\"CareerBtn\"", xaml);
        Assert.Contains("x:Name=\"ReportsBtn\"", xaml);
        Assert.DoesNotContain("new CareerPage(", code);
        Assert.DoesNotContain("new ReportsPage(", code);
    }

    [Fact]
    public void RecommendationsPage_UsesFactoryWorkspaceAccessGuardAndPersianWorkflow()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "RecommendationsPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "RecommendationsPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "RecommendationsWorkspaceService.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("پیشنهادها و تطبیق استعداد", xaml);
        Assert.Contains("بازخوانی", xaml);
        Assert.Contains("پیشنهادهای تطبیق نقش/پروژه", xaml);
        Assert.Contains("استعداد کلیدی در معرض ریسک ماندگاری", xaml);
        Assert.Contains("شکاف‌های شایستگی اولویت‌دار", xaml);
        Assert.Contains("فرصت‌های ارتقا / جانشین‌پروری", xaml);
        Assert.Contains("تطبیق فرد با نقش / پروژه", xaml);
        Assert.Contains("پیشنهادهای نگهداری و توسعه استعدادهای کلیدی", xaml);
        Assert.Contains("#0B1120", xaml);
        Assert.Contains("#0F172A", xaml);
        Assert.Contains("#3B82F6", xaml);
        Assert.Contains("#00E5D4", xaml);
        Assert.Contains("B Nazanin", xaml);
        Assert.Contains("DarkOutlinedComboBox", xaml);
        Assert.Contains("NeonScrollBar", xaml);
        Assert.Contains("گام‌های بعدی مشورتی", xaml);

        Assert.Contains("new RecommendationsWorkspaceService(", code);
        Assert.Contains("LoadWorkspaceAsync", code);
        Assert.Contains("Refresh_Click", code);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("new AssessmentAnalyticsService(_factory)", workspace);
        Assert.Contains("new NineBoxTalentService(_factory)", workspace);
        Assert.Contains("new JobProfileService(_factory)", workspace);
        Assert.Contains("new ProjectService(_factory)", workspace);
        Assert.Contains("MatchCandidatesForProjectRoleAsync", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
        Assert.DoesNotContain("new AssessmentAnalyticsService()", workspace);
        Assert.DoesNotContain("AutomaticPromotion = true", workspace);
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
