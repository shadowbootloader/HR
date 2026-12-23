namespace HR.Tests;

public class ProjectsUiAuditTests
{
    [Fact]
    public void MainWindow_ExposesProjectsNavigationWithFactory()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));

        Assert.Contains("x:Name=\"ProjectsBtn\"", xaml);
        Assert.Contains("پروژه‌ها", xaml);
        Assert.Contains("new ProjectsPage(_dbContextFactory)", code);
        Assert.Contains("ProjectsPage => \"لیست پروژه‌ها\"", code);
        Assert.Contains("ProjectDetailPage => \"جزئیات پروژه\"", code);
        Assert.Contains("case ProjectsPage projects:", code);
        Assert.Contains("case ProjectDetailPage detail:", code);
    }

    [Fact]
    public void ProjectsPages_UseFactoryWorkspaceAccessGuardAndPersianWorkflow()
    {
        var root = FindRepoRoot();
        var listXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ProjectsPage.xaml"));
        var listCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ProjectsPage.xaml.cs"));
        var detailXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ProjectDetailPage.xaml"));
        var detailCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ProjectDetailPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Projects", "ProjectsWorkspaceService.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", listXaml);
        Assert.Contains("لیست پروژه‌ها", listXaml);
        Assert.Contains("پروژه جدید", listXaml);
        Assert.Contains("new ProjectsWorkspaceService(_dbContextFactory)", listCode);
        Assert.Contains("PermissionRuntime.Has(PermissionKeys.ProjectsWrite) != true", listCode);
        Assert.Contains("ArchiveProjectAsync", listCode);

        Assert.Contains("اطلاعات کلی", detailXaml);
        Assert.Contains("اعضای تیم", detailXaml);
        Assert.Contains("نیازمندی‌های نقش و شایستگی", detailXaml);
        Assert.Contains("پیشنهاد هوشمند و پوشش تیم", detailXaml);
        Assert.Contains("ارزیابی‌های پروژه", detailXaml);
        Assert.Contains("پوشش شایستگی تیم", detailXaml);
        Assert.Contains("پیشنهاد افراد مناسب", detailXaml);
        Assert.Contains("new ProjectsWorkspaceService(_dbContextFactory)", detailCode);
        Assert.Contains("AssignCandidate_Click", detailCode);
        Assert.Contains("AssignProjectAssessmentAsync", detailCode);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite)", workspace);
        Assert.Contains("GetProjectCompetencyCoverageAsync", workspace);
        Assert.Contains("MatchCandidatesForProjectRoleAsync", workspace);
        Assert.Contains("GetProjectAssessmentsAsync", workspace);
        Assert.Contains("new CompetencyService(_factory)", workspace);
        Assert.Contains("new AssessmentAnalyticsService(factory)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
        Assert.DoesNotContain("new ProjectService()", workspace);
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
