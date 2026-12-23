using System.Text.RegularExpressions;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

public class LeaveUiWiringTests
{
    [Fact]
    public void LeaveBtn_IsRestoredOnTheEmployeeRow_AndWiredToLeaveBtnClick()
    {
        var xaml = ReadRepoFile("HR", "Controls", "EmployeeRowControl.xaml");

        Assert.DoesNotContain("<!--<Button x:Name=\"LeaveBtn\"", xaml);
        Assert.Contains("x:Name=\"LeaveBtn\"", xaml);
        Assert.Contains("Click=\"LeaveBtn_Click\"", xaml);
        Assert.Contains("Content=\"مرخصی\"", xaml);
        Assert.Contains("ToolTip=\"ثبت یا پایان مرخصی\"", xaml);
        Assert.Contains("Background=\"#1E3A5F\"", xaml);
    }

    [Fact]
    public void LeaveBtnClick_OpensLeaveWindowWithSelectedEmployeeIdNameAndFactory()
    {
        var code = ReadRepoFile("HR", "Controls", "EmployeeRowControl.xaml.cs");
        var handler = ExtractMethod(code, "LeaveBtn_Click");

        Assert.Contains("Employee.Id", handler);
        Assert.Contains("Employee.FullName", handler);
        Assert.Contains("RequireFactory()", handler);
        Assert.Contains("new LeaveWindow(Employee.Id, Employee.FullName, RequireFactory())", handler);
        Assert.Contains("PermissionRuntime.Has(PermissionKeys.EmployeesWrite) != true", handler);
        Assert.Contains("Employee.IsDeleted", handler);
    }

    [Fact]
    public void LeaveWindow_StoresEmployeeIdAndFactoryFromTheConstructor()
    {
        var code = ReadRepoFile("HR", "Pages", "LeaveWindow.xaml.cs");

        Assert.Contains("public LeaveWindow(Guid employeeId, string fullName, IDbContextFactory<PersonnelDbContext> dbContextFactory)", code);
        Assert.Contains("_employeeId = employeeId;", code);
        Assert.Contains("NameText.Text = fullName;", code);
        Assert.Contains("_dbContextFactory = dbContextFactory", code);
        Assert.Contains("leaves.OpenAsync(_employeeId, DateTime.Today)", code);
        Assert.Contains("leaves.RegisterAsync(_employeeId,", code);
        Assert.Contains("public Guid EmployeeId => _employeeId;", code);
        Assert.Contains("public IDbContextFactory<PersonnelDbContext> DbContextFactory => _dbContextFactory;", code);
    }

    [Fact]
    public void HostPages_PassThePageFactoryIntoEmployeeRowControl()
    {
        var listXaml = ReadRepoFile("HR", "Pages", "EmployeeListPage.xaml");
        var listCode = ReadRepoFile("HR", "Pages", "EmployeeListPage.xaml.cs");
        var detailCode = ReadRepoFile("HR", "Pages", "DepartmentDetailPage.xaml.cs");

        Assert.Contains("DbContextFactory=\"{Binding DbContextFactory, RelativeSource={RelativeSource AncestorType={x:Type pages:EmployeeListPage}}}\"", listXaml);
        Assert.Contains("Id = e.EmployeeId,", listCode);
        Assert.Contains("new EmployeeRowControl { DbContextFactory = _dbContextFactory, DataContext = item }", detailCode);
        Assert.Contains("EmployeeListPage.MapToModel(employee)", detailCode);
    }

    [Fact]
    public void SuccessfulLeaveDialog_RequestsHostRefresh_AndHostsReloadLeaveState()
    {
        var rowCode = ReadRepoFile("HR", "Controls", "EmployeeRowControl.xaml.cs");
        var handler = ExtractMethod(rowCode, "LeaveBtn_Click");
        var listCode = ReadRepoFile("HR", "Pages", "EmployeeListPage.xaml.cs");
        var detailCode = ReadRepoFile("HR", "Pages", "DepartmentDetailPage.xaml.cs");
        var leaveWindow = ReadRepoFile("HR", "Pages", "LeaveWindow.xaml.cs");

        Assert.Contains("if (window.ShowDialog() == true)", handler);
        Assert.Contains("ListRefreshRequested?.Invoke();", handler);
        Assert.Contains("EmployeeRowControl.ListRefreshRequested += OnListRefreshRequested;", listCode);
        Assert.Contains("await LoadEmployeesAsync();", listCode);
        Assert.Contains("LeaveService.Covers(leave, DateTime.Today)", listCode);
        Assert.Contains("EmployeeRowControl.ListRefreshRequested += OnStaffListRefreshRequested;", detailCode);
        Assert.Contains("await ReloadStaffAsync();", detailCode);
        Assert.Contains("DialogResult = true;", ExtractMethod(leaveWindow, "Register_Click"));
        Assert.Contains("DialogResult = true;", ExtractMethod(leaveWindow, "End_Click"));
        Assert.Contains("await LoadCurrentAsync();", leaveWindow);
    }

    [Fact]
    public void LeaveUi_KeepsRtlDarkLayout_AndDoesNotInventApprovalStates()
    {
        var leaveXaml = ReadRepoFile("HR", "Pages", "LeaveWindow.xaml");
        var leaveCode = ReadRepoFile("HR", "Pages", "LeaveWindow.xaml.cs");
        var entity = ReadRepoFile("HR.Core", "Data", "Entities", "LeaveRecord.cs");

        Assert.Contains("FlowDirection=\"RightToLeft\"", leaveXaml);
        Assert.Contains("Background=\"#0B1120\"", leaveXaml);
        Assert.Contains("Content=\"ثبت مرخصی\"", leaveXaml);
        Assert.Contains("Content=\"پایان مرخصی\"", leaveXaml);
        Assert.DoesNotContain("Pending", leaveXaml);
        Assert.DoesNotContain("Approved", leaveXaml);
        Assert.DoesNotContain("Rejected", leaveXaml);
        Assert.DoesNotContain("Pending", leaveCode);
        Assert.DoesNotContain("Approved", entity);
        Assert.DoesNotContain("Rejected", entity);
        Assert.Contains("public bool IsCancelled { get; set; }", entity);
    }

    private static string ReadRepoFile(params string[] relativeParts)
    {
        var path = Path.Combine(new[] { RepoRoot() }.Concat(relativeParts).ToArray());
        Assert.True(File.Exists(path), "Missing source file: " + path);
        return File.ReadAllText(path);
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HR.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("ریشه مخزن از مسیر آزمون پیدا نشد.");
    }

    private static string ExtractMethod(string source, string methodName)
    {
        var match = Regex.Match(
            source,
            @"(?:private|public|internal|protected)(?:\s+(?:static|async|override|sealed))*\s+\S+\s+" + Regex.Escape(methodName) + @"\s*\(",
            RegexOptions.Multiline);
        Assert.True(match.Success, "Method not found: " + methodName);

        var start = source.IndexOf('{', match.Index);
        Assert.True(start >= 0, "Method body not found: " + methodName);

        var depth = 0;
        for (var i = start; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source[start..(i + 1)];
            }
        }

        throw new InvalidOperationException("بدنه متد بسته نشده است: " + methodName);
    }
}

public class LeaveUiAffordanceTests
{
    [Fact]
    public void RowVisibility_HidesLeaveBtnForUnauthorizedAndDeletedEmployees()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "HR", "Controls", "EmployeeRowControl.xaml.cs"));
        var update = ExtractMethod(code, "UpdateActionButtons");

        Assert.Contains("if (PermissionRuntime.Has(PermissionKeys.EmployeesWrite) != true)", update);
        Assert.Contains("LeaveBtn.Visibility = Visibility.Collapsed;", update);
        Assert.Contains("LeaveBtn.Visibility = deleted ? Visibility.Collapsed : Visibility.Visible;", update);
        Assert.Contains("EditBtn.Visibility = Visibility.Collapsed;", update);
        Assert.Contains("DeleteBtn.Visibility = Visibility.Collapsed;", update);
    }

    [Fact]
    public void LeaveWindow_HidesWriteAffordancesWhenTheSessionCannotManagePeople()
    {
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "HR", "Pages", "LeaveWindow.xaml.cs"));
        var apply = ExtractMethod(code, "ApplyWriteAccess");
        var load = ExtractMethod(code, "LoadCurrentAsync");
        var register = ExtractMethod(code, "Register_Click");
        var end = ExtractMethod(code, "End_Click");

        Assert.Contains("PermissionRuntime.Has(PermissionKeys.EmployeesWrite)", code);
        Assert.Contains("RegisterButton.Visibility = canWrite ? Visibility.Visible : Visibility.Collapsed;", apply);
        Assert.Contains("EndButton.Visibility = CanWriteLeave ? Visibility.Visible : Visibility.Collapsed;", load);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);", register);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);", end);
    }

    [Fact]
    public void ViewerAndEmptyRoles_CannotManagePeople_WhileHrAndAdminCan()
    {
        Assert.False(AppRoles.CanManagePeople(null));
        Assert.False(AppRoles.CanManagePeople(Array.Empty<string>()));
        Assert.False(AppRoles.CanManagePeople(new[] { AppRoles.Viewer }));
        Assert.True(AppRoles.CanManagePeople(new[] { AppRoles.Hr }));
        Assert.True(AppRoles.CanManagePeople(new[] { AppRoles.Admin }));
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HR.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("ریشه مخزن از مسیر آزمون پیدا نشد.");
    }

    private static string ExtractMethod(string source, string methodName)
    {
        var match = Regex.Match(
            source,
            @"(?:private|public|internal|protected)(?:\s+(?:static|async|override|sealed))*\s+\S+\s+" + Regex.Escape(methodName) + @"\s*\(",
            RegexOptions.Multiline);
        Assert.True(match.Success, "Method not found: " + methodName);

        var start = source.IndexOf('{', match.Index);
        Assert.True(start >= 0, "Method body not found: " + methodName);

        var depth = 0;
        for (var i = start; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source[start..(i + 1)];
            }
        }

        throw new InvalidOperationException("بدنه متد بسته نشده است: " + methodName);
    }
}

[Collection("AuthSession")]
public class LeaveUiAuthorizationAndRefreshTests
{
    private const string AccessDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";

    [Fact]
    public void SignedOutViewerHrAndAdminSessions_ReportLeaveWritePermissionCorrectly()
    {
        AuthSession.SignOut();
        Assert.Null(AuthSession.Current);
        Assert.False(PermissionRuntime.Has(PermissionKeys.EmployeesWrite));

        AuthSession.SignIn(new CurrentUser { Username = "viewer", DisplayName = "بیننده", Roles = new[] { AppRoles.Viewer } });
        Assert.False(AuthSession.Current!.CanManagePeople);

        AuthSession.SignIn(new CurrentUser { Username = "hr", DisplayName = "منابع", Roles = new[] { AppRoles.Hr } });
        Assert.True(AuthSession.Current!.CanManagePeople);

        AuthSession.SignIn(new CurrentUser { Username = "admin", DisplayName = "مدیر", Roles = new[] { AppRoles.Admin } });
        Assert.True(AuthSession.Current!.CanManagePeople);

        AuthSession.SignOut();
    }

    [Fact]
    public async Task SignedOut_CannotRegisterEndOrUpdateLeave()
    {
        AuthSession.SignOut();
        await using var db = CreateDb();
        var employeeId = await SeedEmployeeAsync(db, "2000000001");
        var leaves = new LeaveService(db);
        var today = DateTime.Today;

        var register = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            leaves.RegisterAsync(employeeId, "استحقاقی", today, today));
        var end = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            leaves.EndAsync(Guid.NewGuid(), today));
        var update = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            leaves.UpdateAsync(Guid.NewGuid(), "استحقاقی", today, today));

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, register.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, end.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, update.Message);
        Assert.Equal(0, await db.LeaveRecords.CountAsync());
    }

    [Fact]
    public async Task Viewer_CannotRegisterEndOrUpdateLeave()
    {
        SignIn(AppRoles.Hr);
        Guid leaveId;
        Guid employeeId;
        await using var db = CreateDb();
        try
        {
            employeeId = await SeedEmployeeAsync(db, "2000000002");
            var created = await new LeaveService(db).RegisterAsync(employeeId, "استحقاقی", DateTime.Today, DateTime.Today.AddDays(2));
            leaveId = created.LeaveId;

            SignIn(AppRoles.Viewer);
            var leaves = new LeaveService(db);
            var today = DateTime.Today;

            var register = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.RegisterAsync(employeeId, "استعلاجی", today.AddDays(10), today.AddDays(11)));
            var end = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.EndAsync(leaveId, today));
            var update = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.UpdateAsync(leaveId, "بدون حقوق", today, today.AddDays(1)));

            Assert.Equal(AccessDenied, register.Message);
            Assert.Equal(AccessDenied, end.Message);
            Assert.Equal(AccessDenied, update.Message);

            var stored = await db.LeaveRecords.SingleAsync(item => item.LeaveId == leaveId);
            Assert.False(stored.IsCancelled);
            Assert.Equal("استحقاقی", stored.LeaveType);
            Assert.Equal(1, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task UnknownRole_CannotRegisterLeave()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "guest",
            DisplayName = "مهمان",
            Roles = new[] { "Guest" }
        });

        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "2000000003");
            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                new LeaveService(db).RegisterAsync(employeeId, "استحقاقی", DateTime.Today, DateTime.Today));
            Assert.Equal(AccessDenied, error.Message);
            Assert.Equal(0, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_CanRegisterAndEndLeave_AndOpenStateRefreshes(string role)
    {
        SignIn(role);
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, role == AppRoles.Hr ? "2000000004" : "2000000005");
            var otherEmployeeId = await SeedEmployeeAsync(db, role == AppRoles.Hr ? "2000000006" : "2000000007");
            var leaves = new LeaveService(db);
            var today = DateTime.Today;

            Assert.Null(await leaves.OpenAsync(employeeId, today));

            var created = await leaves.RegisterAsync(employeeId, "استحقاقی", today, today.AddDays(3));
            Assert.Equal(employeeId, created.EmployeeId);

            var open = await leaves.OpenAsync(employeeId, today);
            Assert.NotNull(open);
            Assert.Equal(created.LeaveId, open!.LeaveId);
            Assert.True(LeaveService.Covers(open, today));
            Assert.Null(await leaves.OpenAsync(otherEmployeeId, today));

            await leaves.EndAsync(created.LeaveId, today);
            var afterEnd = await db.LeaveRecords.SingleAsync(item => item.LeaveId == created.LeaveId);
            Assert.False(LeaveService.Covers(afterEnd, today));
            Assert.Null(await leaves.OpenAsync(employeeId, today));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task FactoryPathUsedByLeaveWindow_RegistersAgainstThePassedEmployeeId_AndRefreshesOpenState()
    {
        SignIn(AppRoles.Hr);
        try
        {
            var database = "leave-ui-" + Guid.NewGuid().ToString("N");
            Guid employeeId;
            await using (var seed = CreateDb(database))
            {
                employeeId = await SeedEmployeeAsync(seed, "2000000008");
            }

            var factory = new OfflineLeaveFactory(database);
            var leaves = new LeaveService(factory);
            var today = DateTime.Today;

            var created = await leaves.RegisterAsync(employeeId, "استعلاجی", today, today.AddDays(1));
            Assert.Equal(employeeId, created.EmployeeId);

            var open = await leaves.OpenAsync(employeeId, today);
            Assert.NotNull(open);
            Assert.Equal(created.LeaveId, open!.LeaveId);

            await leaves.EndAsync(created.LeaveId, today);
            Assert.Null(await leaves.OpenAsync(employeeId, today));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_CanStillReadOpenLeave_ButCannotWrite()
    {
        SignIn(AppRoles.Hr);
        Guid employeeId;
        var database = "leave-ui-read-" + Guid.NewGuid().ToString("N");
        await using (var seed = CreateDb(database))
        {
            employeeId = await SeedEmployeeAsync(seed, "2000000009");
            await new LeaveService(seed).RegisterAsync(employeeId, "استحقاقی", DateTime.Today, DateTime.Today.AddDays(2));
        }

        try
        {
            SignIn(AppRoles.Viewer);
            var leaves = new LeaveService(new OfflineLeaveFactory(database));
            var open = await leaves.OpenAsync(employeeId, DateTime.Today);
            Assert.NotNull(open);

            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                leaves.EndAsync(open!.LeaveId, DateTime.Today));
            Assert.Equal(AccessDenied, error.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "leave-ui-" + role,
            DisplayName = "مرخصی",
            Roles = new[] { role }
        });
    }

    private static OfflinePersonnelDbContext CreateDb(string? name = null)
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseInMemoryDatabase(name ?? "leave-ui-" + Guid.NewGuid().ToString("N"))
            .Options;
        return new OfflinePersonnelDbContext(options);
    }

    private static async Task<Guid> SeedEmployeeAsync(PersonnelDbContext db, string nationalCode)
    {
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        }

        var employeeId = Guid.NewGuid();
        db.Employees.Add(new Employee
        {
            EmployeeId = employeeId,
            FirstName = "آزمون",
            LastName = "رابط",
            FatherName = "رضا",
            NationalCode = nationalCode,
            BirthCertificateNumber = "1",
            BirthDate = new DateTime(1990, 1, 1),
            IssueDate = new DateTime(1990, 1, 2),
            Email = nationalCode + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 1,
            MaritalStatusId = 1
        });
        await db.SaveChangesAsync();
        return employeeId;
    }
}
