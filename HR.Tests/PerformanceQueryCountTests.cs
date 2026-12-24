using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Bounded SQL command counts for the post-login hot paths.
/// SQLite stands in for SQL Server; the live session is still re-read on every guarded call.
/// </summary>
[Collection("AuthSession")]
public class PerformanceQueryCountTests
{
    [Fact]
    public async Task PermissionSchema_SecondEnsure_DoesNotReseedExistingRules()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var recorder = new RecordingInterceptor();
        var factory = store.Factory(recorder);

        await using (var db = factory.CreateDbContext())
            await PermissionSchema.EnsureAsync(db);

        recorder.CommandTexts.Clear();
        await using (var db = factory.CreateDbContext())
            await PermissionSchema.EnsureAsync(db);

        Assert.InRange(recorder.CommandTexts.Count, 1, 2);
        Assert.DoesNotContain(recorder.CommandTexts, sql => sql.Contains("INSERT", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PermissionSchema_SqlServerEnsure_IsSkippedAfterTheFirstSuccess()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Auth", "PermissionSchema.cs"));
        Assert.Contains("if (Ready.ContainsKey(key))", source, StringComparison.Ordinal);
        Assert.Contains("Ready[key] = 0;", source, StringComparison.Ordinal);
        Assert.Contains("SqlServerEnsureSql", source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LiveSessionReads_StayBounded_AndStillRejectADowngrade()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var adminId = await SeedAdminAndEmployeeAsync(store);
        var recorder = new RecordingInterceptor();
        var factory = store.Factory(recorder);

        AuthSession.ResetForTests();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = adminId,
            Username = "admin",
            DisplayName = "مدیر",
            Roles = new[] { AppRoles.Admin }
        });
        AuthSession.EnableStoreRefresh();

        try
        {
            await new PermissionService(factory).LoadCurrentAsync();

            recorder.CommandTexts.Clear();
            using (var employees = new EmployeeService(factory))
                await employees.GetAllAsync();
            Assert.InRange(recorder.CommandTexts.Count, 1, 8);

            recorder.CommandTexts.Clear();
            await new DashboardWorkspaceService(factory).LoadWorkspaceAsync();
            Assert.InRange(recorder.CommandTexts.Count, 1, 48);

            recorder.CommandTexts.Clear();
            using (var org = new OrgChartService(factory))
                await org.LoadAsync();
            Assert.InRange(recorder.CommandTexts.Count, 1, 20);

            await using (var db = store.Open())
            {
                var admin = await db.AppUsers.Include(user => user.Roles).SingleAsync(user => user.AppUserId == adminId);
                db.UserRoles.RemoveRange(admin.Roles);
                db.UserRoles.Add(new UserRole { AppUserId = adminId, RoleId = 3 });
                await db.SaveChangesAsync();
            }

            using (var employees = new EmployeeService(factory))
            {
                var listed = await employees.GetAllAsync();
                Assert.All(listed, employee => Assert.Equal(string.Empty, employee.NationalCode));
            }

            Assert.False(EmployeeReadAccess.CanReadFullEmployeeFile);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Fact]
    public async Task CatalogBootstrap_SecondRun_StaysBounded()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "admin",
            DisplayName = "مدیر آزمون",
            Roles = new[] { AppRoles.Admin }
        });

        try
        {
            await AssessmentCatalogBootstrap.RunAsync(store.Factory());

            var recorder = new RecordingInterceptor();
            await AssessmentCatalogBootstrap.RunAsync(store.Factory(recorder));
            Assert.InRange(recorder.CommandTexts.Count, 1, 12);

            await using var db = store.Open();
            Assert.Equal(DefaultAssessmentsCatalog.ExpectedTotalSeededCount, await db.Assessments.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ProfileCompleteness_ReadOne_DoesNotScanTheWholeRoster()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var adminId = await SeedAdminAndEmployeeAsync(store);
        var recorder = new RecordingInterceptor();
        var factory = store.Factory(recorder);

        AuthSession.ResetForTests();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = adminId,
            Username = "admin",
            DisplayName = "مدیر",
            Roles = new[] { AppRoles.Admin }
        });
        AuthSession.EnableStoreRefresh();

        try
        {
            await new PermissionService(factory).LoadCurrentAsync();
            Guid employeeId;
            await using (var db = store.Open())
                employeeId = await db.Employees.Select(item => item.EmployeeId).SingleAsync();

            recorder.CommandTexts.Clear();
            await using (var db = factory.CreateDbContext())
            using (var reader = new ProfileCompletenessReader(db))
            {
                var report = await reader.ReadAsync(employeeId);
                Assert.NotNull(report);
            }

            Assert.Contains(recorder.CommandTexts, sql => sql.Contains("EmployeeId", StringComparison.OrdinalIgnoreCase)
                || sql.Contains("@employeeId", StringComparison.OrdinalIgnoreCase)
                || sql.Contains("WHERE", StringComparison.OrdinalIgnoreCase));
            Assert.InRange(recorder.CommandTexts.Count, 1, 6);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Fact]
    public void EmployeeListHeartbeat_IsFullyDrawnWithoutDashGap()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "EmployeeListPage.xaml"));
        var start = xaml.IndexOf("Title=\"فعال\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var slice = xaml.Substring(start, Math.Min(900, xaml.Length - start));
        Assert.Contains("M0,30 L20,30 L28,10 L40,50 L52,20 L60,30 L100,30", slice, StringComparison.Ordinal);
        Assert.DoesNotContain("StrokeDashArray", slice, StringComparison.Ordinal);
        Assert.DoesNotContain("StrokeDashOffset", slice, StringComparison.Ordinal);
        Assert.DoesNotContain("Path.Triggers", slice, StringComparison.Ordinal);
    }

    [Fact]
    public void ShiningStars_AreVisibleWithoutTheStoppedScaleAnimation()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Controls", "ShiningStarsControl.xaml"));
        Assert.DoesNotContain("ScaleX=\"0\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ScaleY=\"0\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ScaleX=\"1\" ScaleY=\"1\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void EmployeeAndAssessmentPages_ReloadOnReturnAndIgnoreStaleLoads()
    {
        foreach (var page in new[] { "EmployeeListPage.xaml.cs", "EmployeeAssessmentCenterPage.xaml.cs", "DepartmentsPage.xaml.cs" })
        {
            var code = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", page));
            Assert.DoesNotContain("_reloadOnReturn", code, StringComparison.Ordinal);
        }

        var employees = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "EmployeeListPage.xaml.cs"));
        Assert.Contains("_reloadVersion", employees, StringComparison.Ordinal);
        var departments = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "DepartmentsPage.xaml.cs"));
        Assert.Contains("_reloadVersion", departments, StringComparison.Ordinal);
        var assessments = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));
        Assert.Contains("_peopleLoadVersion", assessments, StringComparison.Ordinal);
        Assert.Contains("AssessmentCenterPersonLoad.ShouldApply", assessments, StringComparison.Ordinal);
        Assert.Contains("ClearSelectedPersonRows", assessments, StringComparison.Ordinal);
    }

    [Fact]
    public void DebouncedReloads_IgnoreStaleResultsOnProjectsAndEvidenceExecution()
    {
        foreach (var page in new[] { "ProjectsPage.xaml.cs", "AssessmentEvidenceExecutionPage.xaml.cs" })
        {
            var code = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", page));
            Assert.Contains("_reloadVersion", code, StringComparison.Ordinal);
            Assert.Contains("if (version != _reloadVersion)", code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CatalogBootstrap_SkipsWorkWhenTheSeedIsAlreadyComplete()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "admin",
            DisplayName = "مدیر آزمون",
            Roles = new[] { AppRoles.Admin }
        });
        try
        {
            await AssessmentCatalogBootstrap.RunAsync(store.Factory());
            await using (var db = store.Open())
                Assert.True(await AssessmentService.IsSeededCatalogCompleteAsync(db));

            var recorder = new RecordingInterceptor();
            await AssessmentCatalogBootstrap.RunAsync(store.Factory(recorder));
            Assert.InRange(recorder.CommandTexts.Count, 1, 12);
            Assert.DoesNotContain(recorder.CommandTexts, sql => sql.Contains("INSERT", StringComparison.OrdinalIgnoreCase));

            await using (var db = store.Open())
            {
                var victim = await db.Assessments.FirstAsync(item => item.Code == "manager-eval");
                db.Assessments.Remove(victim);
                await db.SaveChangesAsync();
                Assert.False(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }

            await AssessmentCatalogBootstrap.RunAsync(store.Factory());
            await using (var db = store.Open())
            {
                Assert.True(await AssessmentService.IsSeededCatalogCompleteAsync(db));
                Assert.Equal(DefaultAssessmentsCatalog.ExpectedTotalSeededCount, await db.Assessments.CountAsync());
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task RosterProjection_KeepsTheSameVisibleListFields()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var adminId = await SeedAdminAndEmployeeAsync(store);
        AuthSession.ResetForTests();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = adminId,
            Username = "admin",
            DisplayName = "مدیر",
            Roles = new[] { AppRoles.Admin }
        });
        try
        {
            using var service = new EmployeeService(store.Factory());
            var full = await service.GetAllAsync(includeDeleted: true);
            var roster = await service.GetRosterAsync(includeDeleted: true);
            Assert.Equal(full.Select(item => item.EmployeeId), roster.Select(item => item.EmployeeId));
            foreach (var expected in full)
            {
                var actual = Assert.Single(roster, item => item.EmployeeId == expected.EmployeeId);
                Assert.Equal(expected.FirstName, actual.FirstName);
                Assert.Equal(expected.LastName, actual.LastName);
                Assert.Equal(expected.Email, actual.Email);
                Assert.Equal(expected.NationalCode, actual.NationalCode);
                Assert.Equal(expected.IsDeleted, actual.IsDeleted);
                Assert.Equal(expected.Gender?.Title, actual.Gender?.Title);
                Assert.Equal(expected.Supplement?.PersonnelCode, actual.Supplement?.PersonnelCode);
                Assert.Equal(expected.Supplement?.PositionTitle, actual.Supplement?.PositionTitle);
                Assert.Equal(expected.Supplement?.Department?.Title, actual.Supplement?.Department?.Title);
                Assert.Equal(
                    expected.Leaves.Any(leave => LeaveService.Covers(leave, DateTime.Today)),
                    actual.Leaves.Any(leave => LeaveService.Covers(leave, DateTime.Today)));
                Assert.Equal(EmployeePhotos.PortraitPath(expected.PersonFiles), EmployeePhotos.PortraitPath(actual.PersonFiles));
            }
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Fact]
    public void StartupTimingMarks_ArePresentWithoutPersonalData()
    {
        var app = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "App.xaml.cs"));
        var login = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "LoginWindow.xaml.cs"));
        var timing = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "StartupTiming.cs"));
        Assert.Contains("StartupTiming.Mark(\"process-start\")", app, StringComparison.Ordinal);
        Assert.Contains("StartupTiming.Mark(\"services-ready\")", app, StringComparison.Ordinal);
        Assert.Contains("StartupTiming.Mark(\"login-shown\")", app, StringComparison.Ordinal);
        Assert.Contains("StartupTiming.Mark(\"main-window-shown\")", app, StringComparison.Ordinal);
        Assert.Contains("StartupTiming.Mark(\"login-usable\")", login, StringComparison.Ordinal);
        Assert.Contains("elapsedMs", timing, StringComparison.Ordinal);
        Assert.DoesNotContain("Username", timing, StringComparison.Ordinal);
    }

    [Fact]
    public void NavigationPages_DoNotReloadAgainFromIsVisibleChanged()
    {
        var pages = new[]
        {
            "OrgChartPage.xaml.cs",
            "ProjectsPage.xaml.cs",
            "CompetenciesPage.xaml.cs",
            "ReportsAnalyticsPage.xaml.cs",
            "CareerDevelopmentPage.xaml.cs",
            "EvaluationCyclesPage.xaml.cs",
            "JobProfilesPage.xaml.cs",
            "RecommendationsPage.xaml.cs"
        };

        foreach (var page in pages)
        {
            var code = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", page));
            Assert.DoesNotContain("IsVisibleChanged", code, StringComparison.Ordinal);
            Assert.Contains("Loaded +=", code, StringComparison.Ordinal);
        }
    }

    private static async Task<Guid> SeedAdminAndEmployeeAsync(SqlitePersonnelStore store)
    {
        await using var db = store.Open();
        db.Roles.AddRange(
            new Role { RoleId = 1, Name = AppRoles.Admin },
            new Role { RoleId = 2, Name = AppRoles.Hr },
            new Role { RoleId = 3, Name = AppRoles.Viewer },
            new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
            new Role { RoleId = 5, Name = AppRoles.Employee });

        var adminId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = adminId,
            Username = "admin",
            DisplayName = "مدیر",
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16],
            Iterations = 1000,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.UserRoles.Add(new UserRole { AppUserId = adminId, RoleId = 1 });
        await db.SaveChangesAsync();
        await store.SeedEmployeeAndManagerEvalAsync();
        return adminId;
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
