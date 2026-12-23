namespace HR.Tests;

public class DashboardUiAuditTests
{
    [Fact]
    public void DashboardPage_UsesLiveWorkspaceThemeAndLaunchpad()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DashboardPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DashboardPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Data", "DashboardWorkspaceService.cs"));
        var main = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var composition = File.ReadAllText(Path.Combine(root, "HR", "Composition", "AppComposition.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("B Nazanin", xaml);
        Assert.Contains("#0B1120", xaml);
        Assert.Contains("#0F172A", xaml);
        Assert.Contains("#1E293B", xaml);
        Assert.Contains("#3B82F6", xaml);
        Assert.Contains("#00E5D4", xaml);
        Assert.Contains("#22D3EE", xaml);
        Assert.Contains("داشبورد منابع انسانی", xaml);
        Assert.Contains("بازخوانی", xaml);
        Assert.Contains("دسترسی سریع", xaml);
        Assert.Contains("پرسنل", xaml);
        Assert.Contains("دپارتمان‌ها و چارت", xaml);
        Assert.Contains("پروژه‌ها", xaml);
        Assert.Contains("مرکز آزمون", xaml);
        Assert.Contains("چرخه‌های ارزیابی", xaml);
        Assert.Contains("توسعه شغلی", xaml);
        Assert.Contains("گزارش‌ها", xaml);
        Assert.Contains("پیشنهادها", xaml);
        Assert.Contains("مدیریت شایستگی‌ها", xaml);
        Assert.Contains("پروژه‌های فعال", xaml);
        Assert.Contains("چرخه‌های ارزیابی و وضعیت سازمان", xaml);
        Assert.DoesNotContain("LiveCharts", xaml);

        Assert.Contains("new DashboardWorkspaceService(_dbContextFactory)", code);
        Assert.Contains("LoadWorkspaceAsync", code);
        Assert.Contains("Refresh_Click", code);
        Assert.Contains("new EmployeeListPage(_dbContextFactory)", code);
        Assert.Contains("new CareerDevelopmentPage(_dbContextFactory)", code);
        Assert.Contains("new ReportsAnalyticsPage(_dbContextFactory)", code);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("new EmployeeService(_factory)", workspace);
        Assert.Contains("new DepartmentService(_factory)", workspace);
        Assert.Contains("new OrgPositionService(_factory)", workspace);
        Assert.Contains("new ProjectService(_factory)", workspace);
        Assert.Contains("new EvaluationCycleService(_factory)", workspace);
        Assert.Contains("new CompetencyService(_factory)", workspace);
        Assert.Contains("new GovernanceAndIdpService(_factory)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);

        Assert.Contains("new DashboardPage(_dbContextFactory)", main);
        Assert.Contains("AddTransient<DashboardWorkspaceService>()", composition);
        Assert.Contains("new CareerDevelopmentPage(_dbContextFactory)", main);
        Assert.Contains("new ReportsAnalyticsPage(_dbContextFactory)", main);
        Assert.Contains("new RecommendationsPage(_dbContextFactory)", main);
        Assert.Contains("new EvaluationCyclesPage(_dbContextFactory)", main);
        Assert.Contains("new CompetenciesPage(_dbContextFactory)", main);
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
