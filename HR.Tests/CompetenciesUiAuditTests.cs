namespace HR.Tests;

public class CompetenciesUiAuditTests
{
    [Fact]
    public void MainWindow_ExposesCompetenciesFromSettingsAndAssessmentCenter()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var assessmentXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml"));
        var assessmentCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));

        Assert.Contains("x:Name=\"SettingsBtn\"", xaml);
        Assert.Contains("تنظیمات", xaml);
        Assert.Contains("new CompetenciesPage(_dbContextFactory)", code);
        Assert.Contains("CompetenciesPage => \"مدیریت شایستگی‌ها\"", code);
        Assert.Contains("ReferenceEquals(target, SettingsBtn)", code);
        Assert.Contains("ShowCompetencies()", code);
        Assert.Contains("case EmployeeAssessmentCenterPage assessment:", code);

        Assert.Contains("x:Name=\"BtnCompetencies\"", assessmentXaml);
        Assert.Contains("شایستگی‌ها", assessmentXaml);
        Assert.Contains("BtnCompetencies_Click", assessmentCode);
        Assert.Contains("new CompetenciesPage(_dbContextFactory)", assessmentCode);
        Assert.Contains("NavigationRequested", assessmentCode);
    }

    [Fact]
    public void CompetenciesPage_UsesFactoryWorkspaceAccessGuardAndPersianWorkflow()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CompetenciesPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CompetenciesPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "CompetenciesWorkspaceService.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("مدیریت شایستگی‌ها", xaml);
        Assert.Contains("شایستگی جدید", xaml);
        Assert.Contains("کل شایستگی‌ها", xaml);
        Assert.Contains("بایگانی / غیرفعال", xaml);
        Assert.Contains("دسته‌بندی‌ها", xaml);
        Assert.Contains("#0B1120", xaml);
        Assert.Contains("#0F172A", xaml);
        Assert.Contains("#3B82F6", xaml);
        Assert.Contains("DarkOutlinedTextBox", xaml);
        Assert.Contains("NeonScrollBar", xaml);
        Assert.Contains("شرح و شاخص‌های رفتاری", xaml);

        Assert.Contains("new CompetenciesWorkspaceService(", code);
        Assert.Contains("PermissionRuntime.Has(PermissionKeys.CompetenciesWrite)", code);
        Assert.Contains("SetActiveAsync", code);
        Assert.Contains("SeedDefaultsAsync", code);
        Assert.Contains("ValidateDraft", code);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite)", workspace);
        Assert.Contains("new CompetencyService(_factory)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
        Assert.DoesNotContain("new CompetencyService()", workspace);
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
