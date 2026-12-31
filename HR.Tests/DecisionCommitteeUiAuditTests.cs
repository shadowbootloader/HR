namespace HR.Tests;

public class DecisionCommitteeUiAuditTests
{
    [Fact]
    public void CommitteePage_IsRtlFactoryWiredAndDoesNotOpenSql()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DecisionCommitteePage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DecisionCommitteePage.xaml.cs"));
        var service = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "DecisionCommitteeService.cs"));
        var main = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var dashboard = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DashboardPage.xaml.cs"));
        var dashboardXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DashboardPage.xaml"));
        var cycles = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml.cs"));
        var cyclesXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("کمیته تصمیم", xaml);
        Assert.Contains("IDbContextFactory<PersonnelDbContext> dbContextFactory", code);
        Assert.Contains("new DecisionCommitteeService(dbContextFactory)", code);
        Assert.DoesNotContain("new PersonnelDbContext(", code);
        Assert.Contains(".AsNoTracking()", service);
        Assert.Contains("DecisionCommitteePage => DecisionCommitteeService.CanOpenScreen", main);
        Assert.Contains("new DecisionCommitteePage(_dbContextFactory)", dashboard);
        Assert.Contains("DecisionCommitteeService.CanOpenScreen", dashboard);
        Assert.Contains("LaunchCommittee", dashboardXaml);
        Assert.Contains("new DecisionCommitteePage(_dbContextFactory)", cycles);
        Assert.Contains("CommitteeButton", cyclesXaml);
        Assert.Contains("ReturnAsync", code);
        Assert.Contains("بازگرداندن پرونده", xaml);
        Assert.Contains("CaseCycleBox", xaml);
        Assert.Contains("EvaluationCycleId = cycleId", code);
        Assert.Contains("ListWritableCyclesAsync", code);
        Assert.Contains("UPDLOCK, HOLDLOCK, ROWLOCK", File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "DecisionCaseCoordinator.cs")));
        Assert.DoesNotContain("CompensationPolicyService", service);
        Assert.DoesNotContain("CompensationAutoRecalc", service);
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
