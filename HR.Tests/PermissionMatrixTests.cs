using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Assessments;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class PermissionMatrixTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private PermissionService _permissions = null!;
    private AccessManagementWorkspaceService _workspace = null!;
    private Guid _adminId;
    private Guid _specialistA;
    private Guid _specialistB;
    private Guid _employeeUserId;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _permissions = new PermissionService(_store.Factory());
        _workspace = new AccessManagementWorkspaceService(_store.Factory());
        await SeedUsersAsync();
        await _permissions.EnsureReadyAsync();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Catalog_CoversEveryModuleWithReadAndWriteKeys()
    {
        Assert.Contains(PermissionKeys.DashboardExecutive, PermissionKeys.All);
        Assert.Contains(PermissionKeys.DashboardSelf, PermissionKeys.All);
        Assert.Contains(PermissionKeys.EmployeesSensitiveData, PermissionKeys.All);
        Assert.Contains(PermissionKeys.ReportsExport, PermissionKeys.All);
        Assert.Contains(PermissionKeys.AiWorkspaceConfigure, PermissionKeys.All);
        Assert.Contains(PermissionKeys.UsersAndAccessManage, PermissionKeys.All);
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Admin }, PermissionKeys.UsersAndAccessManage));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Hr }, PermissionKeys.UsersAndAccessManage));
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Hr }, PermissionKeys.CompensationWrite));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Viewer }, PermissionKeys.EmployeesWrite));
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Viewer }, PermissionKeys.EmployeesRead));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Employee }, PermissionKeys.EmployeesRead));
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Employee }, PermissionKeys.DashboardSelf));
    }

    [Fact]
    public async Task Precedence_UserDenyBeatsRoleAllow_UserAllowBeatsRoleDeny_OtherwiseDefaultDeny()
    {
        SignIn(_specialistA, AppRoles.Hr, "specialist-a");
        await _permissions.LoadCurrentAsync();
        Assert.True(PermissionRuntime.Has(PermissionKeys.CompensationWrite));

        SignIn(_adminId, AppRoles.Admin, "admin");
        await _permissions.LoadCurrentAsync();
        await _permissions.SetUserOverrideAsync(_specialistA, PermissionKeys.CompensationWrite, PermissionOverrideEffects.Deny);
        await _permissions.SetUserOverrideAsync(_specialistB, PermissionKeys.JobProfilesWrite, PermissionOverrideEffects.Allow);

        var denied = await _permissions.ResolveUserAsync(_specialistA);
        Assert.False(denied.Single(item => item.PermissionKey == PermissionKeys.CompensationWrite).Allowed);
        Assert.Equal("استثنای دستی", denied.Single(item => item.PermissionKey == PermissionKeys.CompensationWrite).Source);

        var allowed = await _permissions.ResolveUserAsync(_specialistB);
        Assert.True(allowed.Single(item => item.PermissionKey == PermissionKeys.JobProfilesWrite).Allowed);

        var employee = await _permissions.ResolveUserAsync(_employeeUserId);
        Assert.False(employee.Single(item => item.PermissionKey == PermissionKeys.ProjectsWrite).Allowed);
        Assert.Equal("پیش‌فرض نقش", employee.Single(item => item.PermissionKey == PermissionKeys.DashboardSelf).Source);
    }

    [Fact]
    public async Task LastAdmin_CannotLoseUsersAndAccessManage()
    {
        SignIn(_adminId, AppRoles.Admin, "admin");
        await _permissions.LoadCurrentAsync();

        var roleLock = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _permissions.SetRoleGrantAsync(AppRoles.Admin, PermissionKeys.UsersAndAccessManage, false));
        Assert.Equal(PermissionService.AdminRoleManageLockedMessage, roleLock.Message);

        var userLock = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _permissions.SetUserOverrideAsync(_adminId, PermissionKeys.UsersAndAccessManage, PermissionOverrideEffects.Deny));
        Assert.Equal(PermissionService.LastAdminManageMessage, userLock.Message);

        var resolved = await _permissions.ResolveUserAsync(_adminId);
        Assert.True(resolved.Single(item => item.PermissionKey == PermissionKeys.UsersAndAccessManage).Allowed);
    }

    [Fact]
    public void PanelClassification_AndSidebar_FollowEffectivePermissions()
    {
        SignIn(_adminId, AppRoles.Admin, "admin");
        Assert.Equal(AppPanelKind.Manager, PermissionCatalog.ClassifyPanel(new[] { AppRoles.Admin }, PermissionRuntime.Has));
        Assert.Equal("پنل مدیریت", PermissionCatalog.PanelLabel(AppPanelKind.Manager));
        var adminSidebar = PermissionCatalog.SidebarFor(PermissionRuntime.Has);
        Assert.True(adminSidebar.AccessManagement);
        Assert.True(adminSidebar.Compensation);
        Assert.True(adminSidebar.Users);

        SignIn(_specialistA, AppRoles.Hr, "specialist-a");
        Assert.Equal(AppPanelKind.Specialist, PermissionCatalog.ClassifyPanel(new[] { AppRoles.Hr }, PermissionRuntime.Has));
        Assert.Equal("پنل کارشناس", AuthSession.Current!.PanelLabel);
        var hrSidebar = PermissionCatalog.SidebarFor(PermissionRuntime.Has);
        Assert.False(hrSidebar.AccessManagement);
        Assert.True(hrSidebar.JobProfiles);
        Assert.True(hrSidebar.Compensation);

        SignIn(_employeeUserId, AppRoles.Employee, "employee");
        Assert.Equal(AppPanelKind.Employee, PermissionCatalog.ClassifyPanel(new[] { AppRoles.Employee }, PermissionRuntime.Has));
        Assert.Equal("پنل کاربری", PermissionCatalog.PanelLabel(AppPanelKind.Employee));
        var selfSidebar = PermissionCatalog.SidebarFor(PermissionRuntime.Has);
        Assert.True(selfSidebar.Dashboard);
        Assert.True(selfSidebar.Compensation);
        Assert.False(selfSidebar.Users);
        Assert.False(selfSidebar.Reports);
        Assert.True(selfSidebar.Career);
        Assert.True(selfSidebar.Assessments);
    }

    [Fact]
    public async Task SpecialistOverride_AllowsJobProfilesWrite_WhilePeerWithoutOverrideIsDenied()
    {
        SignIn(_adminId, AppRoles.Admin, "admin");
        await _permissions.LoadCurrentAsync();
        await _permissions.SetRoleGrantAsync(AppRoles.Hr, PermissionKeys.JobProfilesWrite, false);
        await _permissions.SetUserOverrideAsync(_specialistA, PermissionKeys.JobProfilesWrite, PermissionOverrideEffects.Allow);

        SignIn(_specialistA, AppRoles.Hr, "specialist-a");
        await _permissions.LoadCurrentAsync();
        Assert.True(PermissionRuntime.Has(PermissionKeys.JobProfilesWrite));
        AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
        Assert.True(JobProfilesWorkspaceService.CanManage);

        SignIn(_specialistB, AppRoles.Hr, "specialist-b");
        await _permissions.LoadCurrentAsync();
        Assert.False(PermissionRuntime.Has(PermissionKeys.JobProfilesWrite));
        var denied = Assert.Throws<UnauthorizedAccessException>(() => AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite));
        Assert.Equal(PermissionService.DeniedMessage, denied.Message);
        Assert.Contains("عدم دسترسی", File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "AccessDeniedPage.xaml")));
        Assert.False(JobProfilesWorkspaceService.CanManage);
    }

    [Fact]
    public async Task AuditLog_RecordsChanges_AndResetRestoresRoleDefaults()
    {
        SignIn(_adminId, AppRoles.Admin, "admin");
        await _permissions.LoadCurrentAsync();
        await _permissions.SetUserOverrideAsync(_specialistA, PermissionKeys.CompensationRead, PermissionOverrideEffects.Allow);
        await _permissions.SetRoleGrantAsync(AppRoles.Viewer, PermissionKeys.ReportsExport, true);

        var audit = await _workspace.LoadAuditAsync();
        Assert.Contains(audit, item => item.PermissionTitle.Contains("حقوق") || item.ChangeLabel.Contains("Allow"));
        Assert.True(audit.Count >= 2);

        await _workspace.ResetUserOverridesAsync(_specialistA);
        var preview = await _workspace.PreviewUserAsync(_specialistA);
        Assert.All(preview.Permissions, item => Assert.Equal(PermissionOverrideEffects.Inherit, item.OverrideEffect));
        var after = await _workspace.LoadAuditAsync();
        Assert.Contains(after, item => item.PermissionTitle.Contains("بازنشانی") || item.ChangeLabel.Contains("Reset"));
    }

    [Fact]
    public void AccessManagementUi_IsReachableFromManagerSidebarAndKeepsTheme()
    {
        var root = FindRepoRoot();
        var page = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AccessManagementPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AccessManagementPage.xaml.cs"));
        var mainXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var mainCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var denied = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AccessDeniedPage.xaml"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Auth", "AccessManagementWorkspaceService.cs"));
        var script = File.ReadAllText(Path.Combine(root, "HR", "DB", "DbScript.sql"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", page);
        Assert.Contains("#0B1120", page);
        Assert.Contains("#0F172A", page);
        Assert.Contains("#1E293B", page);
        Assert.Contains("#3B82F6", page);
        Assert.Contains("B Nazanin", page);
        Assert.Contains("ماتریس نقش‌ها", page);
        Assert.Contains("دسترسی اختصاصی کاربران", page);
        Assert.Contains("تاریخچه تغییرات دسترسی", page);
        Assert.Contains("بازنشانی به پیش‌فرض نقش", page);
        Assert.Contains("Foreground=\"#EF4444\"", page);
        Assert.Contains("FontWeight=\"Bold\"", page);
        Assert.Contains("new AccessManagementWorkspaceService(", code);
        Assert.Contains("مدیریت دسترسی‌ها", mainXaml);
        Assert.Contains("پنل مدیریت", mainCode + File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Auth", "PermissionCatalog.cs")));
        Assert.Contains("عدم دسترسی", denied);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
        Assert.Contains("RolePermissionRule", script);
        Assert.Contains("UserPermissionOverride", script);
        Assert.Contains("PermissionAuditLog", script);
        Assert.Contains("AccessDeniedPage", mainCode);
        Assert.Contains("ApplySidebarPermissions", mainCode);
    }

    private async Task SeedUsersAsync()
    {
        await using var db = _store.Open();
        db.Roles.AddRange(
            new Role { RoleId = 1, Name = AppRoles.Admin },
            new Role { RoleId = 2, Name = AppRoles.Hr },
            new Role { RoleId = 3, Name = AppRoles.Viewer },
            new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
            new Role { RoleId = 5, Name = AppRoles.Employee });

        _adminId = Guid.NewGuid();
        _specialistA = Guid.NewGuid();
        _specialistB = Guid.NewGuid();
        _employeeUserId = Guid.NewGuid();
        db.AppUsers.AddRange(
            User(_adminId, "admin"),
            User(_specialistA, "specialist-a"),
            User(_specialistB, "specialist-b"),
            User(_employeeUserId, "employee"));
        db.UserRoles.AddRange(
            new UserRole { AppUserId = _adminId, RoleId = 1 },
            new UserRole { AppUserId = _specialistA, RoleId = 2 },
            new UserRole { AppUserId = _specialistB, RoleId = 2 },
            new UserRole { AppUserId = _employeeUserId, RoleId = 5 });
        await db.SaveChangesAsync();
    }

    private static AppUser User(Guid id, string username) => new()
    {
        AppUserId = id,
        Username = username,
        DisplayName = username,
        PasswordHash = new byte[32],
        PasswordSalt = new byte[16],
        Iterations = 1000,
        IsActive = true,
        CreatedAt = DateTime.UtcNow
    };

    private static void SignIn(Guid userId, string role, string username)
        => AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = username,
            DisplayName = username,
            Roles = new[] { role }
        });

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
