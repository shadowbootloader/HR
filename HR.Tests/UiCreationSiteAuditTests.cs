using System.Text.RegularExpressions;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class UiCreationSiteAuditTests
{
    private static readonly string[] UiRoots =
    {
        Path.Combine("HR", "Pages"),
        Path.Combine("HR", "Controls"),
        Path.Combine("HR", "App.xaml.cs"),
        Path.Combine("HR", "Composition")
    };

    [Fact]
    public void UiCode_DoesNotConstructServicesWithParameterlessOrOwnedContexts()
    {
        var forbidden = new[]
        {
            @"new\s+DepartmentService\s*\(\s*\)",
            @"new\s+InterviewService\s*\(\s*\)",
            @"new\s+AssessmentService\s*\(\s*\)",
            @"new\s+EmployeeService\s*\(\s*\)",
            @"new\s+AuthService\s*\(\s*\)",
            @"new\s+DashboardService\s*\(\s*\)",
            @"new\s+OrgChartService\s*\(\s*\)",
            @"new\s+GeoService\s*\(\s*\)",
            @"new\s+LeaveService\s*\(\s*\)",
            @"new\s+LookupService\s*\(",
            @"new\s+ProfileCompletenessReader\s*\(\s*\)",
            @"new\s+InterviewInfo\s*\(\s*\)",
            @"new\s+AssessmentEditorPage\s*\(\s*\)",
            @"new\s+EmployeOverview\s*\(\s*\)",
            @"new\s+EmployeeAssessmentCenterPage\s*\(\s*\)",
            @"new\s+Supplementary\s*\(\s*\)"
        };

        var hits = ScanUi(forbidden);
        Assert.True(hits.Count == 0, "UI creation sites still bypass the factory:\n" + string.Join("\n", hits));
    }

    [Fact]
    public void UiCode_DoesNotConstructPersonnelDbContextDirectly()
    {
        var hits = ScanUi(new[] { @"new\s+PersonnelDbContext\s*\(" });
        Assert.True(hits.Count == 0, "UI constructs PersonnelDbContext directly:\n" + string.Join("\n", hits));
    }

    [Fact]
    public void ProductionCode_DoesNotResolveServicesFromTheRootProvider()
    {
        var root = FindRepoRoot();
        var hits = new List<string>();
        foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}HR.Tests{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;

            var text = File.ReadAllText(file);
            if (text.Contains("GetRequiredService<PersonnelDbContext>", StringComparison.Ordinal) ||
                text.Contains("GetService<PersonnelDbContext>", StringComparison.Ordinal))
            {
                hits.Add(Relative(root, file) + ": resolves PersonnelDbContext from a provider");
            }

            if (!file.EndsWith(Path.Combine("HR", "App.xaml.cs"), StringComparison.Ordinal) &&
                (text.Contains("GetRequiredService<", StringComparison.Ordinal) ||
                 text.Contains("GetService<", StringComparison.Ordinal)))
            {
                hits.Add(Relative(root, file) + ": uses a service locator outside App startup");
            }
        }

        Assert.True(hits.Count == 0, string.Join("\n", hits));
    }

    [Fact]
    public void DepartmentInterviewAssessmentAndCompletenessCallSites_UseTheInjectedFactory()
    {
        var root = FindRepoRoot();
        Assert.Contains("new DepartmentService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "DepartmentsPage.xaml.cs")));
        Assert.Contains("new DepartmentService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "AddDepartmentPage.xaml.cs")));
        Assert.Contains("new DepartmentService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "DepartmentDetailPage.xaml.cs")));
        Assert.Contains("new InterviewService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "InterviewInfo.xaml.cs")));
        Assert.Contains("new InterviewInfo(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "AddEmployeePage.xaml.cs")));
        Assert.Contains("new AssessmentService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentEditorPage.xaml.cs")));
        Assert.Contains("new AssessmentEditorPage(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs")));
        Assert.Contains("dbContextFactory.CreateDbContext()", File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeListPage.xaml.cs")));
        Assert.Contains("new ProfileCompletenessReader(completenessDb)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeListPage.xaml.cs")));
        Assert.Contains("new EmployeeService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeOverview.xaml.cs")));
        Assert.Contains("new AssessmentService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeOverview.xaml.cs")));
        Assert.Contains("InterviewService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeOverview.xaml.cs")));
        Assert.Contains("new DashboardWorkspaceService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "DashboardPage.xaml.cs")));
        Assert.Contains("new OrgChartService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "OrgChartPage.xaml.cs")));
        Assert.Contains("new OrgChartService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "DepartmentDetailPage.xaml.cs")));
        Assert.Contains("new Supplementary(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "AddEmployeePage.xaml.cs")));
        Assert.Contains("new EmployeeAssessmentCenterPage(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs")));
        Assert.Contains("new DashboardPage(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs")));
        Assert.Contains("new ProjectsPage(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs")));
        Assert.Contains("new ProjectsWorkspaceService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "ProjectsPage.xaml.cs")));
        Assert.Contains("new ProjectsWorkspaceService(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "ProjectDetailPage.xaml.cs")));
        Assert.Contains("new CompetenciesPage(_dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs")));
        Assert.Contains("new CompetenciesWorkspaceService(dbContextFactory)", File.ReadAllText(Path.Combine(root, "HR", "Pages", "CompetenciesPage.xaml.cs")));
        Assert.Contains("RequireFactory()", File.ReadAllText(Path.Combine(root, "HR", "Controls", "EmployeeRowControl.xaml.cs")));
    }

    [Fact]
    public void ProfileCompletenessBorrowedContext_StaysAlive_AfterReaderDispose()
    {
        var db = new TrackingContext();
        try
        {
            var reader = new ProfileCompletenessReader(db);
            reader.Dispose();
            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
        }

        Assert.Equal(1, db.DisposeCalls);
    }

    [Fact]
    public async Task ProfileCompletenessOwnedContext_IsDisposedWithTheReader()
    {
        var reader = new ProfileCompletenessReader();
        reader.Dispose();
        DiLifetimeSupport.SignInHr();
        try
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => reader.ReadAllAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static List<string> ScanUi(IEnumerable<string> patterns)
    {
        var root = FindRepoRoot();
        var hits = new List<string>();
        foreach (var relative in UiRoots)
        {
            var path = Path.Combine(root, relative);
            IEnumerable<string> files = File.Exists(path)
                ? new[] { path }
                : Directory.GetFiles(path, "*.cs", SearchOption.AllDirectories);

            foreach (var file in files)
            {
                var text = File.ReadAllText(file);
                foreach (var pattern in patterns)
                {
                    foreach (Match match in Regex.Matches(text, pattern))
                    {
                        hits.Add(Relative(root, file) + ": " + match.Value);
                    }
                }
            }
        }

        return hits;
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

    private static string Relative(string root, string file)
        => Path.GetRelativePath(root, file);

    private sealed class TrackingContext : PersonnelDbContext
    {
        public int DisposeCalls { get; private set; }

        public TrackingContext()
            : base(new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer("Server=127.0.0.1,1;Database=unused;Connect Timeout=1;Pooling=false;TrustServerCertificate=True")
                .Options)
        {
        }

        public override void Dispose()
        {
            DisposeCalls++;
            base.Dispose();
        }
    }
}
