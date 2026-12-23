namespace HR.Tests;

public class CareerDevelopmentUiAuditTests
{
    [Fact]
    public void MainWindow_ExposesCareerDevelopmentFromSidebar()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));

        Assert.Contains("x:Name=\"CareerBtn\"", xaml);
        Assert.Contains("توسعه شغلی", xaml);
        Assert.Contains("new CareerDevelopmentPage(_dbContextFactory)", code);
        Assert.Contains("CareerDevelopmentPage => \"توسعه شغلی\"", code);
        Assert.Contains("ReferenceEquals(target, CareerBtn)", code);
        Assert.Contains("new EvaluationCyclesPage(_dbContextFactory)", code);
        Assert.Contains("new CompetenciesPage(_dbContextFactory)", code);
    }

    [Fact]
    public void CareerDevelopmentPage_UsesFactoryWorkspaceAccessGuardAndPersianWorkflow()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CareerDevelopmentPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CareerDevelopmentPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "CareerDevelopmentWorkspaceService.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("توسعه شغلی", xaml);
        Assert.Contains("ماتریس ۹ خانه‌ای استعداد", xaml);
        Assert.Contains("برنامه توسعه فردی", xaml);
        Assert.Contains("اعتراضات و کالیبراسیون", xaml);
        Assert.Contains("اطلاعات ناکافی / InsufficientData", xaml);
        Assert.Contains("خانه ۹ به‌معنای ارتقای خودکار نیست", xaml);
        Assert.Contains("خانه ۱ به‌معنای خاتمه همکاری خودکار نیست", xaml);
        Assert.Contains("عملکرد / Performance", xaml);
        Assert.Contains("استعداد / Potential", xaml);
        Assert.Contains("بحرانیت / Criticality", xaml);
        Assert.Contains("مبنای نتیجه", xaml);
        Assert.Contains("BasisLabel", xaml);
        Assert.Contains("ReadinessBasisLabel", xaml);
        Assert.Contains("#0B1120", xaml);
        Assert.Contains("#0F172A", xaml);
        Assert.Contains("#3B82F6", xaml);
        Assert.Contains("DarkOutlinedTextBox", xaml);
        Assert.Contains("DarkOutlinedDatePicker", xaml);
        Assert.Contains("NeonScrollBar", xaml);
        Assert.Contains("B Nazanin", xaml);

        Assert.Contains("new CareerDevelopmentWorkspaceService(", code);
        Assert.Contains("PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite)", code);
        Assert.Contains("LoadNineBoxAsync", code);
        Assert.Contains("GetThreeViewsAsync", code);
        Assert.Contains("CreateIdpAsync", code);
        Assert.Contains("UpdateIdpAsync", code);
        Assert.Contains("LoadEmployeeCompetencyGapsAsync", code);
        Assert.Contains("SaveActionItemFromGapAsync", code);
        Assert.Contains("CompetencyId = _gapForm.SelectedCompetencyId", code);
        Assert.Contains("EmployeeId = _gapForm.EmployeeIdForGapSave()", code);
        Assert.Contains("x:Name=\"IdpGapCombo\"", xaml);
        Assert.Contains("بارگذاری شکاف‌های این کارمند", xaml);
        Assert.Contains("SubmitAppealAsync", code);
        Assert.Contains("ResolveAppealAsync", code);
        Assert.Contains("RecordCalibrationAsync", code);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite)", workspace);
        Assert.Contains("new NineBoxTalentService(_factory)", workspace);
        Assert.Contains("new GovernanceAndIdpService(_factory)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
        Assert.DoesNotContain("new NineBoxTalentService()", workspace);
        Assert.DoesNotContain("new GovernanceAndIdpService()", workspace);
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
