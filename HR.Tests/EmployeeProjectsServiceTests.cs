using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class EmployeeProjectsServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private ProjectService _projects = null!;
    private EmployeeProjectsService _employeeProjects = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _projects = new ProjectService(_store.Factory());
        _employeeProjects = new EmployeeProjectsService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Compose_MemberOnly_UsesProjectStatusLabelAndProgress()
    {
        var employee = Guid.NewGuid();
        var project = Project(1, "P-1", "حضور", ProjectStatuses.Active, 40);
        var rows = EmployeeProjectList.Compose(employee, new[]
        {
            Member(10, employee, project, "تحلیل‌گر", 50, active: true)
        }, Array.Empty<Project>());

        var row = Assert.Single(rows);
        Assert.Equal(project.Id, row.ProjectId);
        Assert.Equal("فعال", row.StatusLabel);
        Assert.Equal(ProjectUiLabels.Status(ProjectStatuses.Active), row.StatusLabel);
        Assert.Equal(40, row.ProgressPercent);
        Assert.Equal("تحلیل‌گر", row.RoleTitle);
        Assert.Equal(50, row.AllocationPercent);
        Assert.Equal(EmployeeProjectList.CurrentMemberLabel, row.MembershipLabel);
        Assert.False(row.IsManager);
    }

    [Fact]
    public void Compose_ManagerOnly_MarksManagerWithoutMembership()
    {
        var employee = Guid.NewGuid();
        var project = Project(2, "P-2", "انبار", ProjectStatuses.OnHold, 15, managerId: employee);
        var rows = EmployeeProjectList.Compose(employee, Array.Empty<EmployeeProjectMembershipInput>(), new[] { project });

        var row = Assert.Single(rows);
        Assert.True(row.IsManager);
        Assert.Equal(EmployeeProjectList.ManagerOnlyLabel, row.MembershipLabel);
        Assert.Equal(EmployeeProjectList.ManagerRoleTitle, row.RoleTitle);
        Assert.Null(row.AllocationPercent);
        Assert.Equal("متوقف", row.StatusLabel);
        Assert.Equal(15, row.ProgressPercent);
    }

    [Fact]
    public void Compose_ManagerAndMember_AppearsOnce()
    {
        var employee = Guid.NewGuid();
        var project = Project(3, "P-3", "حقوق", ProjectStatuses.Planned, 0, managerId: employee);
        var rows = EmployeeProjectList.Compose(
            employee,
            new[] { Member(11, employee, project, "راهبر", 80, active: true) },
            new[] { project });

        var row = Assert.Single(rows);
        Assert.True(row.IsManager);
        Assert.Equal(EmployeeProjectList.ManagerAndMemberLabel, row.MembershipLabel);
        Assert.Contains(EmployeeProjectList.ManagerRoleTitle, row.RoleTitle);
        Assert.Equal(80, row.AllocationPercent);
        Assert.Equal("برنامه‌ریزی‌شده", row.StatusLabel);
    }

    [Fact]
    public void Compose_FormerMember_KeepsPastMembership()
    {
        var employee = Guid.NewGuid();
        var project = Project(4, "P-4", "بایگانی کار", ProjectStatuses.Completed, 100);
        var rows = EmployeeProjectList.Compose(employee, new[]
        {
            Member(12, employee, project, "عضو", 30, active: false, leftAt: new DateTime(2026, 3, 1))
        }, Array.Empty<Project>());

        var row = Assert.Single(rows);
        Assert.True(row.IsFormerMember);
        Assert.False(row.IsActiveMembership);
        Assert.Equal(EmployeeProjectList.FormerMemberLabel, row.MembershipLabel);
        Assert.Equal("تکمیل‌شده", row.StatusLabel);
        Assert.Equal(ProjectUiLabels.FormatDate(new DateTime(2026, 3, 1)), row.LeftLabel);
    }

    [Fact]
    public void Compose_CurrentManagerFormerMember_SortsWithCurrentProjectsAndKeepsLabel()
    {
        var employee = Guid.NewGuid();
        var formerOnly = Project(6, "AAA-FORMER", "فقط سابق", ProjectStatuses.Completed, 100);
        var managerFormer = Project(7, "ZZZ-MGR", "مدیر سابق", ProjectStatuses.Active, 55, managerId: employee);

        var rows = EmployeeProjectList.Compose(
            employee,
            new[]
            {
                Member(14, employee, formerOnly, "عضو", 20, active: false, leftAt: new DateTime(2026, 2, 1)),
                Member(15, employee, managerFormer, "راهبر", 40, active: false, leftAt: new DateTime(2026, 3, 1))
            },
            new[] { managerFormer });

        Assert.Equal(2, rows.Count);
        Assert.Equal("ZZZ-MGR", rows[0].Code);
        Assert.True(rows[0].IsManager);
        Assert.True(rows[0].IsFormerMember);
        Assert.Equal(EmployeeProjectList.ManagerRoleTitle + " · " + EmployeeProjectList.FormerMemberLabel, rows[0].MembershipLabel);
        Assert.Equal("مدیر پروژه · عضو سابق", rows[0].MembershipLabel);
        Assert.Equal("AAA-FORMER", rows[1].Code);
        Assert.False(rows[1].IsManager);
        Assert.True(rows[1].IsFormerMember);
        Assert.Equal(EmployeeProjectList.FormerMemberLabel, rows[1].MembershipLabel);
    }

    [Fact]
    public void Compose_CancelledProject_FollowsProjectsPageArchiveLabel()
    {
        var employee = Guid.NewGuid();
        var project = Project(5, "P-5", "لغو", ProjectStatuses.Cancelled, 10);
        var rows = EmployeeProjectList.Compose(employee, new[]
        {
            Member(13, employee, project, "عضو", 20, active: true)
        }, Array.Empty<Project>());

        var row = Assert.Single(rows);
        Assert.Equal(ProjectStatuses.Cancelled, row.Status);
        Assert.Equal("بایگانی‌شده", row.StatusLabel);
        Assert.Equal(ProjectUiLabels.Status(ProjectStatuses.Cancelled), row.StatusLabel);
    }

    [Fact]
    public void Compose_NoProjects_ReturnsEmpty()
    {
        var rows = EmployeeProjectList.Compose(Guid.NewGuid(), Array.Empty<EmployeeProjectMembershipInput>(), Array.Empty<Project>());
        Assert.Empty(rows);
    }

    [Fact]
    public void Compose_SkipsMembershipWithoutProject()
    {
        var employee = Guid.NewGuid();
        var rows = EmployeeProjectList.Compose(employee, new[]
        {
            new EmployeeProjectMembershipInput
            {
                MembershipId = 1,
                ProjectId = 99,
                RoleTitle = "عضو",
                AllocationPercent = 10,
                JoinedAt = DateTime.UtcNow,
                IsActive = true,
                Project = null
            }
        }, Array.Empty<Project>());
        Assert.Empty(rows);
    }

    [Fact]
    public async Task LoadAsync_IncludesMemberManagerBothFormerAndCancelled()
    {
        var employee = await SeedEmployeeAsync("2000000001", "member@example.com");
        var other = await SeedEmployeeAsync("2000000002", "other@example.com");

        var memberOnly = await _projects.CreateProjectAsync(NewProject("EMP-M", "فقط عضو"));
        await _projects.AssignMemberAsync(memberOnly.Id, employee, "تحلیل‌گر", 40);

        var managerOnly = await _projects.CreateProjectAsync(new Project
        {
            Code = "EMP-G",
            Title = "فقط مدیر",
            Status = ProjectStatuses.Active,
            ProgressPercent = 22,
            ManagerEmployeeId = employee
        });

        var both = await _projects.CreateProjectAsync(new Project
        {
            Code = "EMP-B",
            Title = "مدیر و عضو",
            Status = ProjectStatuses.OnHold,
            ProgressPercent = 33,
            ManagerEmployeeId = employee
        });
        await _projects.AssignMemberAsync(both.Id, employee, "راهبر", 70);

        var former = await _projects.CreateProjectAsync(NewProject("EMP-F", "سابق"));
        var assigned = await _projects.AssignMemberAsync(former.Id, employee, "عضو", 25);
        await _projects.RemoveMemberAsync(assigned.Id);

        var cancelled = await _projects.CreateProjectAsync(NewProject("EMP-C", "بایگانی"));
        await _projects.AssignMemberAsync(cancelled.Id, employee, "عضو", 10);
        await _projects.ChangeStatusAsync(cancelled.Id, ProjectStatuses.Cancelled);

        await _projects.CreateProjectAsync(new Project
        {
            Code = "EMP-X",
            Title = "دیگری",
            ManagerEmployeeId = other
        });

        var snapshot = await _employeeProjects.LoadAsync(employee);
        Assert.Equal(5, snapshot.Projects.Count);
        Assert.Contains(snapshot.Projects, item => item.Code == "EMP-M" && !item.IsManager && item.IsActiveMembership);
        Assert.Contains(snapshot.Projects, item => item.Code == "EMP-G" && item.IsManager && item.MembershipLabel == EmployeeProjectList.ManagerOnlyLabel);
        Assert.Single(snapshot.Projects, item => item.Code == "EMP-B" && item.IsManager && item.IsActiveMembership);
        Assert.Contains(snapshot.Projects, item => item.Code == "EMP-F" && item.IsFormerMember);
        Assert.Contains(snapshot.Projects, item => item.Code == "EMP-C" && item.StatusLabel == "بایگانی‌شده");
        Assert.DoesNotContain(snapshot.Projects, item => item.Code == "EMP-X");

        Assert.Equal(3, (await _projects.GetEmployeeProjectsAsync(employee)).Count);
        Assert.Equal(4, (await _projects.GetEmployeeProjectsAsync(employee, includeInactive: true)).Count);
    }

    [Fact]
    public async Task LoadAsync_NoProjects_ReturnsEmptyList()
    {
        var employee = await SeedEmployeeAsync("2000000003", "empty@example.com");
        var snapshot = await _employeeProjects.LoadAsync(employee);
        Assert.Empty(snapshot.Projects);
    }

    [Fact]
    public async Task LoadAsync_SignedOut_ThrowsBeforeReading()
    {
        AuthSession.SignOut();
        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _employeeProjects.LoadAsync(Guid.NewGuid()));
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, error.Message);
    }

    [Fact]
    public async Task LoadAsync_WithoutProjectsRead_IsDenied()
    {
        var employee = await SeedEmployeeAsync("2000000004", "noproj@example.com");
        SignInHr();
        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.EmployeesRead, PermissionKeys.EmployeesSensitiveData }, lastAdminSafety: false);

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _employeeProjects.LoadAsync(employee));
        Assert.Equal(EmployeeProjectsService.ProjectsDeniedMessage, error.Message);
    }

    [Fact]
    public async Task LoadAsync_WithoutEmployeeRead_IsDeniedForAnotherPerson()
    {
        var self = await SeedEmployeeAsync("2000000005", "self@example.com");
        var other = await SeedEmployeeAsync("2000000006", "peer@example.com");
        AuthSession.SignIn(new CurrentUser
        {
            Username = "self",
            DisplayName = "کارمند",
            EmployeeId = self,
            Roles = new[] { AppRoles.Employee }
        });
        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.ProjectsRead, PermissionKeys.DashboardSelf }, lastAdminSafety: false);

        var own = await _employeeProjects.LoadAsync(self);
        Assert.Empty(own.Projects);

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _employeeProjects.LoadAsync(other));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, error.Message);
    }

    [Fact]
    public async Task GetEmployeeProjectsAsync_StillAllowsViewerWithoutTheNewChecks()
    {
        var employee = await SeedEmployeeAsync("2000000007", "legacy@example.com");
        var project = await _projects.CreateProjectAsync(NewProject("EMP-L", "قدیمی"));
        await _projects.AssignMemberAsync(project.Id, employee, "عضو", 15);

        AuthSession.SignIn(new CurrentUser
        {
            Username = "viewer",
            DisplayName = "بیننده",
            Roles = new[] { AppRoles.Viewer }
        });

        Assert.NotEmpty(await _projects.GetEmployeeProjectsAsync(employee));
        Assert.NotEmpty((await _employeeProjects.LoadAsync(employee)).Projects);
    }

    private static Project Project(int id, string code, string title, string status, int progress, Guid? managerId = null)
        => new()
        {
            Id = id,
            Code = code,
            Title = title,
            Status = status,
            ProgressPercent = progress,
            ManagerEmployeeId = managerId,
            StartDate = new DateTime(2026, 1, 10),
            PlannedEndDate = new DateTime(2026, 6, 1)
        };

    private static EmployeeProjectMembershipInput Member(
        int id,
        Guid employeeId,
        Project project,
        string role,
        int allocation,
        bool active,
        DateTime? leftAt = null)
        => new()
        {
            MembershipId = id,
            ProjectId = project.Id,
            RoleTitle = role,
            AllocationPercent = allocation,
            JoinedAt = new DateTime(2026, 1, 12),
            LeftAt = leftAt,
            IsActive = active,
            Project = project
        };

    private Project NewProject(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            Status = ProjectStatuses.Planned
        };

    private async Task<Guid> SeedEmployeeAsync(string nationalCode, string email)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var employee = SqlitePersonnelStore.NewEmployee(nationalCode, email);
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "employee-projects-hr",
            DisplayName = "پروژه کارمند",
            Roles = new[] { AppRoles.Hr }
        });
    }
}
