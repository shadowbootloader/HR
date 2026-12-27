namespace HR.Tests;

public class EvaluationAggregationUiAuditTests
{
    [Fact]
    public void EvaluationAggregationPage_UsesFactoryWorkspaceRtlAndIsWiredFromCycles()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationAggregationPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationAggregationPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "EvaluationAggregationWorkspaceService.cs"));
        var cyclesXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml"));
        var cyclesCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml.cs"));
        var main = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var careerXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CareerDevelopmentPage.xaml"));
        var careerCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CareerDevelopmentPage.xaml.cs"));

        Assert.True(File.Exists(Path.Combine(root, "HR", "Pages", "EvaluationAggregationPage.xaml")));
        Assert.True(File.Exists(Path.Combine(root, "HR", "Pages", "EvaluationAggregationPage.xaml.cs")));
        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("تجمیع نتایج ارزیابی", xaml);
        Assert.Contains("سیاست‌های تجمیع", xaml);
        Assert.Contains("اتصال سیاست به چرخه", xaml);
        Assert.Contains("محاسبه و انتشار نتایج چرخه", xaml);
        Assert.Contains("بارگذاری پیش‌نویس ۲۰/۵۰/۳۰", xaml);
        Assert.Contains("محاسبه پیش‌نویس", xaml);
        Assert.Contains("انتشار نتیجه", xaml);
        Assert.Contains("#0B1120", xaml);
        Assert.Contains("#0F172A", xaml);
        Assert.Contains("#3B82F6", xaml);
        Assert.Contains("DarkOutlinedTextBox", xaml);
        Assert.Contains("DarkOutlinedComboBox", xaml);
        Assert.Contains("NeonScrollBar", xaml);
        Assert.Contains("B Nazanin", xaml);

        Assert.Contains("IDbContextFactory<PersonnelDbContext> dbContextFactory", code);
        Assert.Contains("new EvaluationAggregationWorkspaceService(dbContextFactory)", code);
        Assert.Contains("_dbContextFactory", code);
        Assert.Contains("Loaded +=", code);
        Assert.DoesNotContain("new PersonnelDbContext(", code);
        Assert.DoesNotContain("IsVisibleChanged", code);
        Assert.Contains("PublishPolicyVersionAsync", code);
        Assert.Contains("AttachPolicyToCycleAsync", code);
        Assert.Contains("ComputeAggregateAsync", code);
        Assert.Contains("PublishAggregateAsync", code);
        Assert.Contains("CreateStartingDraft", code);
        Assert.Contains("_writeBusy", code);
        Assert.Contains("RunWriteAsync", code);
        Assert.Contains("ApplyWriteButtonState", code);
        Assert.Contains("if (_writeBusy)", code);
        Assert.Contains("PublishPolicyButton.IsEnabled", code);
        Assert.Contains("AttachPolicyButton.IsEnabled", code);
        Assert.Contains("ChangePolicyButton.IsEnabled", code);
        Assert.Contains("RemovePolicyButton.IsEnabled", code);
        Assert.Contains("ComputeButton.IsEnabled", code);
        Assert.Contains("PublishAggregateButton.IsEnabled", code);
        Assert.Contains("_cycleLoadSeq", code);
        Assert.Contains("_detailLoadSeq", code);
        Assert.Contains("++_cycleLoadSeq", code);
        Assert.Contains("++_detailLoadSeq", code);
        Assert.Contains("IsCurrentCycleLoad", code);
        Assert.Contains("IsCurrentDetailLoad", code);
        Assert.Contains("LoadEmployeeDetailAsync", code);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("EmployeeReadAccess.EnsureLiveSessionAsync", workspace);
        Assert.Contains("new AggregationPolicyService(_factory)", workspace);
        Assert.Contains("new EvaluationCycleAggregationPolicyService(_factory)", workspace);
        Assert.Contains("new EvaluationAggregationService(_factory)", workspace);
        Assert.Contains("GetReadinessAsync", workspace);
        Assert.Contains("PermissionKeys.EvaluationCyclesWrite", workspace);
        Assert.Contains("PermissionKeys.CareerDevelopmentWrite", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
        Assert.DoesNotContain("BreakdownJson", File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "EvaluationAggregationWorkspaceModels.cs")));

        Assert.Contains("تجمیع نتایج ارزیابی", cyclesXaml);
        Assert.Contains("new EvaluationAggregationPage(_dbContextFactory)", cyclesCode);
        Assert.Contains("EvaluationAggregationPage => \"تجمیع نتایج ارزیابی\"", main);
        Assert.Contains("EvaluationAggregationPage => EvaluationAggregationWorkspaceService.CanOpenScreen", main);
        Assert.Contains("new EvaluationAggregationPage(_dbContextFactory)", cyclesCode);
        Assert.DoesNotContain("EvaluationAggregationPage", careerXaml);
        Assert.DoesNotContain("EvaluationAggregationPage", careerCode);
        Assert.DoesNotContain("EvaluationAggregationWorkspaceService", careerCode);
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
