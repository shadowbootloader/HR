namespace HR.Tests;

public class EvaluationCyclesUiAuditTests
{
    [Fact]
    public void MainWindow_ExposesEvaluationCyclesFromSidebarAndAssessmentCenter()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var assessmentXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml"));
        var assessmentCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));

        Assert.Contains("x:Name=\"EvaluationCyclesBtn\"", xaml);
        Assert.Contains("چرخه‌های ارزیابی", xaml);
        Assert.Contains("new EvaluationCyclesPage(_dbContextFactory)", code);
        Assert.Contains("case EvaluationCycleWaiverPage waiver:", code);
        Assert.Contains("waiver.NavigationRequested += OnChildNavigation;", code);
        Assert.Contains("EvaluationCyclesPage => \"مدیریت چرخه‌های ارزیابی\"", code);
        Assert.Contains("ReferenceEquals(target, EvaluationCyclesBtn)", code);
        Assert.Contains("x:Name=\"SettingsBtn\"", xaml);
        Assert.Contains("new CompetenciesPage(_dbContextFactory)", code);
        Assert.Contains("ShowCompetencies()", code);

        Assert.Contains("x:Name=\"BtnEvaluationCycles\"", assessmentXaml);
        Assert.Contains("چرخه‌های ارزیابی", assessmentXaml);
        Assert.Contains("BtnEvaluationCycles_Click", assessmentCode);
        Assert.Contains("new EvaluationCyclesPage(_dbContextFactory)", assessmentCode);
        Assert.Contains("x:Name=\"BtnCompetencies\"", assessmentXaml);
        Assert.Contains("new CompetenciesPage(_dbContextFactory)", assessmentCode);
    }

    [Fact]
    public void EvaluationCyclesPage_UsesFactoryWorkspaceAccessGuardAndPersianWorkflow()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "EvaluationCyclesWorkspaceService.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("مدیریت چرخه‌های ارزیابی", xaml);
        Assert.Contains("چرخه جدید", xaml);
        Assert.Contains("کل چرخه‌ها", xaml);
        Assert.Contains("چرخه‌های فعال", xaml);
        Assert.Contains("پیش‌نویس", xaml);
        Assert.Contains("بسته‌شده", xaml);
        Assert.Contains("#0B1120", xaml);
        Assert.Contains("#0F172A", xaml);
        Assert.Contains("#3B82F6", xaml);
        Assert.Contains("DarkOutlinedTextBox", xaml);
        Assert.Contains("DarkOutlinedDatePicker", xaml);
        Assert.Contains("NeonScrollBar", xaml);
        Assert.Contains("B Nazanin", xaml);

        Assert.Contains("new EvaluationCyclesWorkspaceService(", code);
        Assert.Contains("PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite)", code);
        Assert.Contains("ActivateAsync", code);
        Assert.Contains("CloseAsync", code);
        Assert.Contains("ValidateDraft", code);
        Assert.Contains("PreviewMissingJobProfilesForActivationAsync", code);
        Assert.Contains("FormatMissingJobProfileWarning", code);
        Assert.Contains("شناسنامه شغلی ناقص", code);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite)", workspace);
        Assert.Contains("new EvaluationCycleService(_factory)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
        Assert.DoesNotContain("new EvaluationCycleService()", workspace);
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
