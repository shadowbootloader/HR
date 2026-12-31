namespace HR.Tests;

public class KpiObservationUiAuditTests
{
    [Fact]
    public void ProvenancePage_IsRtlFactoryWiredAndDoesNotOpenSql()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "KpiObservationProvenancePage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "KpiObservationProvenancePage.xaml.cs"));
        var main = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var profiles = File.ReadAllText(Path.Combine(root, "HR", "Pages", "JobProfilesPage.xaml.cs"));
        var profilesXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "JobProfilesPage.xaml"));
        var dashboard = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DashboardPage.xaml.cs"));
        var dashboardXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DashboardPage.xaml"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("ردپای مشاهده شاخص", xaml);
        Assert.Contains("IDbContextFactory<PersonnelDbContext> dbContextFactory", code);
        Assert.Contains("new KpiObservationService(dbContextFactory)", code);
        Assert.Contains(".AsNoTracking()", code);
        Assert.DoesNotContain("new PersonnelDbContext(", code);
        Assert.Contains("KpiObservationProvenancePage => KpiObservationService.CanOpenScreen", main);
        Assert.Contains("new KpiObservationProvenancePage(_dbContextFactory)", profiles);
        Assert.Contains("Binding Unit", profilesXaml);
        Assert.Contains("editor.Unit = row.Unit", profiles);
        Assert.Contains("new DashboardPage(_dbContextFactory)", code);
        Assert.Contains("PermissionKeys.JobProfilesRead", code);
        Assert.Contains("kpi-provenance", dashboard);
        Assert.Contains("LaunchKpiProvenance", dashboardXaml);
        Assert.Contains("KpiObservationService.CanOpenScreen", dashboard);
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

        throw new InvalidOperationException("ریشه مخزن پیدا نشد.");
    }
}
