using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class ProjectServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private ProjectService _projects = null!;
    private int _codeSeq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _projects = new ProjectService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task CreateUpdateGetAndList_CoverFiltersAndPersistNormalizedFields()
    {
        var departmentA = await SeedDepartmentAsync("پروژه-الف");
        var departmentB = await SeedDepartmentAsync("پروژه-ب");
        var managerA = await SeedEmployeeAsync("1000000001", "mgr-a@example.com");
        var managerB = await SeedEmployeeAsync("1000000002", "mgr-b@example.com");

        var created = await _projects.CreateProjectAsync(new Project
        {
            Code = "  prj-100  ",
            Title = "  سامانه حضور  ",
            Description = "  شرح اولیه  ",
            DepartmentId = departmentA,
            ManagerEmployeeId = managerA,
            Status = ProjectStatuses.Active,
            ProgressPercent = 15,
            StartDate = new DateTime(2026, 1, 10, 8, 0, 0),
            PlannedEndDate = new DateTime(2026, 6, 1, 18, 0, 0)
        });

        Assert.True(created.Id > 0);
        Assert.Equal("prj-100", created.Code);
        Assert.Equal("سامانه حضور", created.Title);
        Assert.Equal("شرح اولیه", created.Description);
        Assert.Equal(new DateTime(2026, 1, 10), created.StartDate);
        Assert.Equal(DateTimeKind.Utc, created.CreatedAt.Kind);
        Assert.False(string.IsNullOrWhiteSpace(created.CreatedBy));
        Assert.NotNull(created.UpdatedAt);

        var byId = await _projects.GetByIdAsync(created.Id);
        Assert.NotNull(byId);
        Assert.Equal(created.Id, byId!.Id);
        Assert.Equal(departmentA, byId.DepartmentId);
        Assert.NotNull(byId.Department);

        var byCode = await _projects.GetByCodeAsync("PRJ-100");
        Assert.NotNull(byCode);
        Assert.Equal(created.Id, byCode!.Id);

        var second = await _projects.CreateProjectAsync(new Project
        {
            Code = "PRJ-200",
            Title = "انبار داده",
            Description = "گزارش مدیریتی",
            DepartmentId = departmentB,
            ManagerEmployeeId = managerB,
            Status = ProjectStatuses.OnHold,
            ProgressPercent = 40
        });

        var updated = await _projects.UpdateProjectAsync(new Project
        {
            Id = created.Id,
            Code = "PRJ-100",
            Title = "سامانه حضور و غیاب",
            Description = "شرح به‌روز",
            DepartmentId = departmentA,
            ManagerEmployeeId = managerA,
            Status = ProjectStatuses.Active,
            ProgressPercent = 25,
            StartDate = new DateTime(2026, 1, 10),
            PlannedEndDate = new DateTime(2026, 7, 1)
        });
        Assert.Equal("سامانه حضور و غیاب", updated.Title);
        Assert.Equal(25, updated.ProgressPercent);
        Assert.Equal("شرح به‌روز", (await _projects.GetByIdAsync(created.Id))!.Description);

        var all = await _projects.ListAsync();
        Assert.Equal(new[] { "PRJ-100", "PRJ-200" }, all.Select(item => item.Code).ToArray());

        Assert.Single(await _projects.ListAsync(status: ProjectStatuses.OnHold));
        Assert.Equal(second.Id, (await _projects.ListAsync(status: ProjectStatuses.OnHold))[0].Id);
        Assert.Equal(created.Id, Assert.Single(await _projects.ListAsync(departmentId: departmentA)).Id);
        Assert.Equal(second.Id, Assert.Single(await _projects.ListAsync(managerEmployeeId: managerB)).Id);
        Assert.Equal(created.Id, Assert.Single(await _projects.ListAsync(searchText: "حضور")).Id);
        Assert.Equal(second.Id, Assert.Single(await _projects.ListAsync(searchText: "PRJ-200")).Id);
        Assert.Equal(second.Id, Assert.Single(await _projects.ListAsync(searchText: "مدیریتی")).Id);
        Assert.Equal(
            created.Id,
            Assert.Single(await _projects.ListAsync(
                status: ProjectStatuses.Active,
                departmentId: departmentA,
                managerEmployeeId: managerA,
                searchText: "prj-100")).Id);
        Assert.Empty(await _projects.ListAsync(status: ProjectStatuses.Completed, searchText: "حضور"));
    }

    [Fact]
    public async Task UniqueCode_IsRejectedOnCreateAndUpdate()
    {
        await _projects.CreateProjectAsync(NewProject("CODE-1", "اول"));
        var other = await _projects.CreateProjectAsync(NewProject("CODE-2", "دوم"));

        var createConflict = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.CreateProjectAsync(NewProject(" code-1 ", "تکراری")));
        Assert.Equal(ProjectService.DuplicateCodeMessage, createConflict.Message);

        var updateConflict = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.UpdateProjectAsync(new Project
            {
                Id = other.Id,
                Code = "CODE-1",
                Title = "دوم",
                Status = ProjectStatuses.Planned
            }));
        Assert.Equal(ProjectService.DuplicateCodeMessage, updateConflict.Message);
    }

    [Fact]
    public async Task CreateAndUpdate_ValidateDatesAndForeignKeys()
    {
        var missingDepartment = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.CreateProjectAsync(new Project
            {
                Code = "FK-DEPT",
                Title = "بدون دپارتمان",
                DepartmentId = 99
            }));
        Assert.Equal(ProjectService.MissingDepartmentMessage, missingDepartment.Message);

        var missingManager = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.CreateProjectAsync(new Project
            {
                Code = "FK-MGR",
                Title = "بدون مدیر",
                ManagerEmployeeId = Guid.NewGuid()
            }));
        Assert.Equal(ProjectService.MissingEmployeeMessage, missingManager.Message);

        var deleted = await SeedEmployeeAsync("1000000003", "deleted@example.com", isDeleted: true);
        var deletedManager = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.CreateProjectAsync(new Project
            {
                Code = "FK-DEL",
                Title = "مدیر حذف‌شده",
                ManagerEmployeeId = deleted
            }));
        Assert.Equal(ProjectService.MissingEmployeeMessage, deletedManager.Message);

        var badPlanned = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.CreateProjectAsync(new Project
            {
                Code = "DATE-1",
                Title = "بازه نامعتبر",
                StartDate = new DateTime(2026, 5, 10),
                PlannedEndDate = new DateTime(2026, 5, 1)
            }));
        Assert.Equal(ProjectService.InvalidDateRangeMessage, badPlanned.Message);

        var badActual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.CreateProjectAsync(new Project
            {
                Code = "DATE-2",
                Title = "پایان واقعی نامعتبر",
                StartDate = new DateTime(2026, 5, 10),
                ActualEndDate = new DateTime(2026, 5, 1)
            }));
        Assert.Equal(ProjectService.InvalidDateRangeMessage, badActual.Message);

        var created = await _projects.CreateProjectAsync(new Project
        {
            Code = "DATE-OK",
            Title = "بازه معتبر",
            StartDate = new DateTime(2026, 5, 10),
            PlannedEndDate = new DateTime(2026, 5, 10)
        });

        var updateDates = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.UpdateProjectAsync(new Project
            {
                Id = created.Id,
                Code = created.Code,
                Title = created.Title,
                Status = created.Status,
                StartDate = new DateTime(2026, 5, 10),
                PlannedEndDate = new DateTime(2026, 5, 9)
            }));
        Assert.Equal(ProjectService.InvalidDateRangeMessage, updateDates.Message);
    }

    [Fact]
    public async Task ChangeStatus_AllowsLifecycleMoves_AndStampsActualEndDate()
    {
        var project = await _projects.CreateProjectAsync(new Project
        {
            Code = "LIFE-1",
            Title = "چرخه",
            StartDate = new DateTime(2026, 2, 1)
        });

        var active = await _projects.ChangeStatusAsync(project.Id, ProjectStatuses.Active);
        Assert.Equal(ProjectStatuses.Active, active.Status);

        var hold = await _projects.ChangeStatusAsync(project.Id, ProjectStatuses.OnHold);
        Assert.Equal(ProjectStatuses.OnHold, hold.Status);

        var resumed = await _projects.ChangeStatusAsync(project.Id, ProjectStatuses.Active);
        Assert.Equal(ProjectStatuses.Active, resumed.Status);

        var completed = await _projects.ChangeStatusAsync(project.Id, ProjectStatuses.Completed);
        Assert.Equal(ProjectStatuses.Completed, completed.Status);
        Assert.NotNull(completed.ActualEndDate);
        Assert.True(completed.ActualEndDate >= completed.StartDate);

        var invalid = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.ChangeStatusAsync(project.Id, ProjectStatuses.Active));
        Assert.Equal(ProjectService.InvalidTransitionMessage, invalid.Message);

        var cancelled = await _projects.CreateProjectAsync(NewProject("LIFE-2", "لغو"));
        await _projects.ChangeStatusAsync(cancelled.Id, ProjectStatuses.Cancelled);
        var reopen = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.ChangeStatusAsync(cancelled.Id, ProjectStatuses.Planned));
        Assert.Equal(ProjectService.InvalidTransitionMessage, reopen.Message);

        var completedOnCreate = await _projects.CreateProjectAsync(new Project
        {
            Code = "LIFE-3",
            Title = "تکمیل هنگام ایجاد",
            Status = ProjectStatuses.Completed,
            StartDate = new DateTime(2026, 3, 1)
        });
        Assert.NotNull(completedOnCreate.ActualEndDate);
    }

    [Fact]
    public async Task UpdateProgress_AcceptsBounds_AndRejectsOutOfRange()
    {
        var project = await _projects.CreateProjectAsync(NewProject("PROG-1", "پیشرفت"));
        var updated = await _projects.UpdateProgressAsync(project.Id, 0);
        Assert.Equal(0, updated.ProgressPercent);
        updated = await _projects.UpdateProgressAsync(project.Id, 100);
        Assert.Equal(100, updated.ProgressPercent);

        var low = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.UpdateProgressAsync(project.Id, -1));
        Assert.Equal(ProjectService.InvalidProgressMessage, low.Message);
        var high = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.UpdateProgressAsync(project.Id, 101));
        Assert.Equal(ProjectService.InvalidProgressMessage, high.Message);

        var cancelled = await _projects.CreateProjectAsync(NewProject("PROG-2", "لغو پیشرفت"));
        await _projects.ChangeStatusAsync(cancelled.Id, ProjectStatuses.Cancelled);
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.UpdateProgressAsync(cancelled.Id, 10));
        Assert.Equal(ProjectService.CancelledProgressMessage, blocked.Message);
    }

    [Fact]
    public async Task Members_AssignUpdateRemoveListAndReassign()
    {
        var project = await _projects.CreateProjectAsync(new Project
        {
            Code = "MEM-1",
            Title = "اعضا",
            Status = ProjectStatuses.Active
        });
        var employee = await SeedEmployeeAsync("1000000004", "member@example.com");

        var assigned = await _projects.AssignMemberAsync(project.Id, employee, "  تحلیل‌گر  ", 50, "  یادداشت  ");
        Assert.True(assigned.IsActive);
        Assert.Equal("تحلیل‌گر", assigned.RoleTitle);
        Assert.Equal(50, assigned.AllocationPercent);
        Assert.Equal("یادداشت", assigned.Notes);
        Assert.Null(assigned.LeftAt);

        var zero = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.AssignMemberAsync(project.Id, employee, "ناظر", 0));
        Assert.Equal(ProjectService.InvalidAllocationMessage, zero.Message);
        var over = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.AssignMemberAsync(project.Id, employee, "ناظر", 101));
        Assert.Equal(ProjectService.InvalidAllocationMessage, over.Message);

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.AssignMemberAsync(project.Id, employee, "تحلیل‌گر", 20));
        Assert.Equal(ProjectService.DuplicateMemberMessage, duplicate.Message);
        var duplicateCase = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.AssignMemberAsync(project.Id, employee, " تحلیل‌گر ", 20));
        Assert.Equal(ProjectService.DuplicateMemberMessage, duplicateCase.Message);

        var updated = await _projects.UpdateMemberAsync(assigned.Id, "راهبر", 80, "نقش جدید");
        Assert.Equal("راهبر", updated.RoleTitle);
        Assert.Equal(80, updated.AllocationPercent);
        Assert.Equal("نقش جدید", updated.Notes);

        await _projects.RemoveMemberAsync(assigned.Id);
        await using (var db = _store.Open())
        {
            var stored = await db.ProjectMembers.SingleAsync(item => item.Id == assigned.Id);
            Assert.False(stored.IsActive);
            Assert.NotNull(stored.LeftAt);
        }

        Assert.Empty(await _projects.ListMembersAsync(project.Id));
        Assert.Single(await _projects.ListMembersAsync(project.Id, includeInactive: true));

        var reassigned = await _projects.AssignMemberAsync(project.Id, employee, "راهبر", 40);
        Assert.True(reassigned.IsActive);
        Assert.NotEqual(assigned.Id, reassigned.Id);

        var listed = await _projects.ListMembersAsync(project.Id);
        Assert.Single(listed);
        var history = await _projects.GetEmployeeProjectsAsync(employee, includeInactive: true);
        Assert.Equal(2, history.Count);
        Assert.Single(await _projects.GetEmployeeProjectsAsync(employee));
    }

    [Fact]
    public async Task RoleRequirements_CreateReplaceAndValidate()
    {
        var project = await _projects.CreateProjectAsync(NewProject("REQ-1", "شایستگی"));

        await _projects.SetRoleRequirementsAsync(project.Id, "معمار", new[]
        {
            new ProjectRoleRequirement { CompetencyCode = "ARCH", MinimumScore = 70, Weight = 2, IsMandatory = true },
            new ProjectRoleRequirement { CompetencyCode = "COMM", MinimumScore = 50, Weight = 1, IsMandatory = false }
        });

        var listed = await _projects.ListRoleRequirementsAsync(project.Id, "معمار");
        Assert.Equal(2, listed.Count);
        Assert.Equal("ARCH", listed[0].CompetencyCode);

        await _projects.SetRoleRequirementsAsync(project.Id, "معمار", new[]
        {
            new ProjectRoleRequirement { CompetencyCode = "ARCH", MinimumScore = 80, Weight = 3, IsMandatory = true }
        });
        listed = await _projects.ListRoleRequirementsAsync(project.Id);
        Assert.Single(listed);
        Assert.Equal(80, listed[0].MinimumScore);

        var score = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.SetRoleRequirementsAsync(project.Id, "معمار", new[]
            {
                new ProjectRoleRequirement { CompetencyCode = "ARCH", MinimumScore = 101, Weight = 1 }
            }));
        Assert.Equal(ProjectService.InvalidMinimumScoreMessage, score.Message);

        var weight = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.SetRoleRequirementsAsync(project.Id, "معمار", new[]
            {
                new ProjectRoleRequirement { CompetencyCode = "ARCH", MinimumScore = 10, Weight = 0 }
            }));
        Assert.Equal(ProjectService.InvalidWeightMessage, weight.Message);

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _projects.SetRoleRequirementsAsync(project.Id, "معمار", new[]
            {
                new ProjectRoleRequirement { CompetencyCode = "ARCH", MinimumScore = 10, Weight = 1 },
                new ProjectRoleRequirement { CompetencyCode = "arch", MinimumScore = 20, Weight = 1 }
            }));
        Assert.Equal(ProjectService.DuplicateCompetencyMessage, duplicate.Message);
    }

    [Fact]
    public async Task Mutations_RequireCanManagePeople_AndReadsAllowViewer()
    {
        var project = await _projects.CreateProjectAsync(NewProject("AUTH-1", "مجوز"));
        var employee = await SeedEmployeeAsync("1000000005", "auth@example.com");
        var member = await _projects.AssignMemberAsync(project.Id, employee, "عضو", 10);

        SignInViewer();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.CreateProjectAsync(NewProject("AUTH-2", "رد")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.UpdateProjectAsync(project));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.ChangeStatusAsync(project.Id, ProjectStatuses.Active));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.UpdateProgressAsync(project.Id, 10));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.AssignMemberAsync(project.Id, employee, "دیگر", 10));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.UpdateMemberAsync(member.Id, "عضو", 20));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _projects.RemoveMemberAsync(member.Id));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _projects.SetRoleRequirementsAsync(project.Id, "عضو", Array.Empty<ProjectRoleRequirement>()));

        Assert.NotNull(await _projects.GetByIdAsync(project.Id));
        Assert.NotNull(await _projects.GetByCodeAsync(project.Code));
        Assert.NotEmpty(await _projects.ListAsync());
        Assert.NotEmpty(await _projects.ListMembersAsync(project.Id));
        Assert.NotEmpty(await _projects.GetEmployeeProjectsAsync(employee));
        Assert.Empty(await _projects.ListRoleRequirementsAsync(project.Id));
        Assert.NotEmpty(await _projects.GetDepartmentProjectSummaryAsync());

        SignInHr();
        var created = await _projects.CreateProjectAsync(NewProject("AUTH-3", "مجاز"));
        Assert.True(created.Id > 0);
    }

    [Fact]
    public async Task DepartmentSummary_CountsStatusesAndAverageProgress()
    {
        var departmentA = await SeedDepartmentAsync("خلاصه-الف");
        var departmentB = await SeedDepartmentAsync("خلاصه-ب");

        await _projects.CreateProjectAsync(new Project
        {
            Code = "SUM-A1",
            Title = "الف یک",
            DepartmentId = departmentA,
            Status = ProjectStatuses.Planned,
            ProgressPercent = 10
        });
        await _projects.CreateProjectAsync(new Project
        {
            Code = "SUM-A2",
            Title = "الف دو",
            DepartmentId = departmentA,
            Status = ProjectStatuses.Active,
            ProgressPercent = 30
        });
        await _projects.CreateProjectAsync(new Project
        {
            Code = "SUM-B1",
            Title = "ب یک",
            DepartmentId = departmentB,
            Status = ProjectStatuses.OnHold,
            ProgressPercent = 50
        });
        await _projects.CreateProjectAsync(new Project
        {
            Code = "SUM-B2",
            Title = "ب دو",
            DepartmentId = departmentB,
            Status = ProjectStatuses.Completed,
            ProgressPercent = 100
        });
        await _projects.CreateProjectAsync(new Project
        {
            Code = "SUM-U1",
            Title = "بدون دپارتمان",
            Status = ProjectStatuses.Cancelled,
            ProgressPercent = 0
        });

        var all = await _projects.GetDepartmentProjectSummaryAsync();
        Assert.Equal(3, all.Count);

        var summaryA = Assert.Single(all, item => item.DepartmentId == departmentA);
        Assert.Equal(1, summaryA.Planned);
        Assert.Equal(1, summaryA.Active);
        Assert.Equal(0, summaryA.OnHold);
        Assert.Equal(0, summaryA.Completed);
        Assert.Equal(0, summaryA.Cancelled);
        Assert.Equal(2, summaryA.Total);
        Assert.Equal(20, summaryA.AverageProgress);

        var summaryB = Assert.Single(all, item => item.DepartmentId == departmentB);
        Assert.Equal(1, summaryB.OnHold);
        Assert.Equal(1, summaryB.Completed);
        Assert.Equal(2, summaryB.Total);
        Assert.Equal(75, summaryB.AverageProgress);

        var unassigned = Assert.Single(all, item => item.DepartmentId == null);
        Assert.Equal(1, unassigned.Cancelled);
        Assert.Equal(1, unassigned.Total);

        var filtered = await _projects.GetDepartmentProjectSummaryAsync(departmentA);
        Assert.Equal(departmentA, Assert.Single(filtered).DepartmentId);
    }

    [Fact]
    public void DbScript_ContainsIdempotentProjectTables()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        foreach (var table in new[] { "Project", "ProjectMember", "ProjectRoleRequirement" })
        {
            Assert.Contains("OBJECT_ID(N'dbo." + table + "'", script, StringComparison.Ordinal);
            Assert.Contains("CREATE TABLE [dbo].[" + table + "]", script, StringComparison.Ordinal);
        }

        Assert.Contains("IF OBJECT_ID(N'dbo.Project', N'U') IS NULL", script, StringComparison.Ordinal);
        Assert.Contains("IF OBJECT_ID(N'dbo.ProjectMember', N'U') IS NULL", script, StringComparison.Ordinal);
        Assert.Contains("IF OBJECT_ID(N'dbo.ProjectRoleRequirement', N'U') IS NULL", script, StringComparison.Ordinal);
        Assert.Contains("CK_Project_Status", script, StringComparison.Ordinal);
        Assert.Contains("CK_Project_ProgressPercent", script, StringComparison.Ordinal);
        Assert.Contains("CK_ProjectMember_AllocationPercent", script, StringComparison.Ordinal);
        Assert.Contains("CK_ProjectRoleRequirement_MinimumScore", script, StringComparison.Ordinal);
        Assert.Contains("CK_ProjectRoleRequirement_Weight", script, StringComparison.Ordinal);
        Assert.Contains("UX_Project_Code", script, StringComparison.Ordinal);
        Assert.Contains("UX_ProjectMember_Active", script, StringComparison.Ordinal);
        Assert.Contains("[IsActive] = 1", script, StringComparison.Ordinal);
        Assert.Contains("UX_ProjectRoleRequirement_RoleCompetency", script, StringComparison.Ordinal);
        Assert.Contains("FK_Project_Department_DepartmentId", script, StringComparison.Ordinal);
        Assert.Contains("FK_Project_Employee_ManagerEmployeeId", script, StringComparison.Ordinal);
        Assert.Contains("ON DELETE SET NULL", script, StringComparison.Ordinal);

        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        foreach (var batch in SqlFixtureSafety.SplitSqlBatches(script))
        {
            if (SqlFixtureSafety.ShouldSkipSchemaBatch(batch))
                continue;
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, owned, SqlFixtureSafety.LegacyDatabasePrefix);
        }
    }

    private Project NewProject(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            Status = ProjectStatuses.Planned
        };

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var department = new Department { Title = title + "-" + (++_codeSeq), IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string nationalCode, string email, bool isDeleted = false)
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
        employee.IsDeleted = isDeleted;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "project-hr",
            DisplayName = "پروژه",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInViewer()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "project-viewer",
            DisplayName = "بیننده",
            Roles = new[] { AppRoles.Viewer }
        });
    }
}
