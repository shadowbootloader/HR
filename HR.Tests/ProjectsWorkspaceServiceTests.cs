using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ProjectsWorkspaceServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private ProjectsWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new ProjectsWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void ValidateDrafts_RejectMissingFieldsInvalidRangesAndDuplicateCompetencies()
    {
        Assert.Equal(ProjectService.MissingCodeMessage, ProjectsWorkspaceService.ValidateProjectDraft(new ProjectFormDraft { Title = "الف" }));
        Assert.Equal(ProjectService.MissingTitleMessage, ProjectsWorkspaceService.ValidateProjectDraft(new ProjectFormDraft { Code = "P-1" }));
        Assert.Equal(ProjectService.InvalidProgressMessage, ProjectsWorkspaceService.ValidateProjectDraft(new ProjectFormDraft
        {
            Code = "P-1",
            Title = "الف",
            ProgressPercent = 140
        }));
        Assert.Equal(ProjectService.InvalidDateRangeMessage, ProjectsWorkspaceService.ValidateProjectDraft(new ProjectFormDraft
        {
            Code = "P-1",
            Title = "الف",
            StartDate = new DateTime(2026, 6, 1),
            PlannedEndDate = new DateTime(2026, 5, 1)
        }));
        Assert.Null(ProjectsWorkspaceService.ValidateProjectDraft(new ProjectFormDraft { Code = "P-1", Title = "الف" }));

        Assert.Equal(ProjectsWorkspaceService.MissingEmployeeSelectionMessage, ProjectsWorkspaceService.ValidateMemberDraft(new ProjectMemberDraft
        {
            RoleTitle = "تحلیل‌گر",
            AllocationPercent = 50
        }, requireEmployee: true));
        Assert.Equal(ProjectService.InvalidAllocationMessage, ProjectsWorkspaceService.ValidateMemberDraft(new ProjectMemberDraft
        {
            EmployeeId = Guid.NewGuid(),
            RoleTitle = "تحلیل‌گر",
            AllocationPercent = 0
        }, requireEmployee: true));

        Assert.Equal(ProjectService.MissingRoleTitleMessage, ProjectsWorkspaceService.ValidateRoleRequirements("  ", new[]
        {
            new ProjectRequirementDraft { CompetencyCode = "leadership", MinimumScore = 70, Weight = 1 }
        }));
        Assert.Equal(ProjectsWorkspaceService.EmptyRoleRequirementsMessage, ProjectsWorkspaceService.ValidateRoleRequirements("راهبر", Array.Empty<ProjectRequirementDraft>()));
        Assert.Equal(ProjectsWorkspaceService.DuplicateDraftCompetencyMessage, ProjectsWorkspaceService.ValidateRoleRequirements("راهبر", new[]
        {
            new ProjectRequirementDraft { CompetencyCode = "leadership", MinimumScore = 70, Weight = 1 },
            new ProjectRequirementDraft { CompetencyCode = "Leadership", MinimumScore = 80, Weight = 1 }
        }));

        Assert.True(ProjectsWorkspaceService.TryParseProgress("۷۵", out var progress));
        Assert.Equal(75, progress);
        Assert.False(ProjectsWorkspaceService.TryParseAllocation("0", out _));
        Assert.True(ProjectsWorkspaceService.TryParseWeight("1.5", out var weight));
        Assert.Equal(1.5m, weight);
        Assert.Equal("فعال", ProjectUiLabels.Status(ProjectStatuses.Active));
        Assert.Equal("بایگانی‌شده", ProjectUiLabels.Status(ProjectStatuses.Cancelled));
        Assert.Contains(ProjectStatuses.Cancelled, ProjectUiLabels.AllowedNextStatuses(ProjectStatuses.Active));
        Assert.Empty(ProjectUiLabels.AllowedNextStatuses(ProjectStatuses.Completed));
    }

    [Fact]
    public async Task LoadList_AppliesFiltersAndComputesMetrics()
    {
        var departmentA = await SeedDepartmentAsync("فناوری");
        var departmentB = await SeedDepartmentAsync("مالی");
        var managerA = await SeedEmployeeAsync("مدیر", "یک");
        var managerB = await SeedEmployeeAsync("مدیر", "دو");
        var member = await SeedEmployeeAsync("عضو", "تیم");

        var active = await _workspace.CreateProjectAsync(new ProjectFormDraft
        {
            Code = "PRJ-A",
            Title = "سامانه حضور",
            Description = "حضور و غیاب",
            DepartmentId = departmentA,
            ManagerEmployeeId = managerA,
            Status = ProjectStatuses.Active,
            ProgressPercent = 40
        });
        await _workspace.CreateProjectAsync(new ProjectFormDraft
        {
            Code = "PRJ-B",
            Title = "انبار داده",
            DepartmentId = departmentB,
            ManagerEmployeeId = managerB,
            Status = ProjectStatuses.OnHold,
            ProgressPercent = 10
        });
        await _workspace.AssignMemberAsync(active.Id, new ProjectMemberDraft
        {
            EmployeeId = member,
            RoleTitle = "توسعه‌دهنده",
            AllocationPercent = 80
        });
        await SeedCompetencyAsync("leadership", "رهبری");
        await _workspace.SaveRoleRequirementsAsync(active.Id, "توسعه‌دهنده", new[]
        {
            new ProjectRequirementDraft { CompetencyCode = "leadership", MinimumScore = 70, Weight = 1, IsMandatory = true }
        });

        var all = await _workspace.LoadListAsync();
        Assert.True(all.CanManage);
        Assert.Equal(2, all.Metrics.TotalProjects);
        Assert.Equal(1, all.Metrics.ActiveProjects);
        Assert.Equal(1, all.Metrics.OnHoldProjects);
        Assert.Equal(1, all.Metrics.AssignedMembers);
        Assert.Equal(1, all.Metrics.OpenRoleRequirements);
        Assert.Equal(1, all.Metrics.OpenRoles);
        Assert.Equal(40, all.Metrics.AverageActiveProgress);
        Assert.Equal(2, all.Projects.Count);

        var filtered = await _workspace.LoadListAsync(new ProjectListFilter
        {
            Status = ProjectStatuses.Active,
            DepartmentId = departmentA,
            ManagerEmployeeId = managerA,
            SearchText = "حضور"
        });
        var row = Assert.Single(filtered.Projects);
        Assert.Equal(active.Id, row.Id);
        Assert.Equal("فعال", row.StatusLabel);
        Assert.Equal(1, row.ActiveMemberCount);
        Assert.Contains(filtered.Departments, item => item.DepartmentId == departmentA);
        Assert.Contains(filtered.Managers, item => item.EmployeeId == managerA);
    }

    [Fact]
    public async Task CreateUpdateStatusArchiveAndDetail_RoundTripWorkspace()
    {
        var department = await SeedDepartmentAsync("عملیات");
        var manager = await SeedEmployeeAsync("سارا", "مدیری");
        var created = await _workspace.CreateProjectAsync(new ProjectFormDraft
        {
            Code = "  ops-10  ",
            Title = "  نوسازی  ",
            Description = "شرح",
            DepartmentId = department,
            ManagerEmployeeId = manager,
            Status = ProjectStatuses.Planned,
            ProgressPercent = 0,
            StartDate = new DateTime(2026, 2, 1),
            PlannedEndDate = new DateTime(2026, 8, 1)
        });

        var updated = await _workspace.UpdateProjectAsync(new ProjectFormDraft
        {
            Id = created.Id,
            Code = "OPS-10",
            Title = "نوسازی مرکز",
            Description = "شرح تازه",
            DepartmentId = department,
            ManagerEmployeeId = manager,
            Status = ProjectStatuses.Active,
            ProgressPercent = 20,
            StartDate = new DateTime(2026, 2, 1),
            PlannedEndDate = new DateTime(2026, 9, 1)
        });
        Assert.Equal("نوسازی مرکز", updated.Title);

        await _workspace.UpdateProgressAsync(created.Id, 35);
        await _workspace.ChangeStatusAsync(created.Id, ProjectStatuses.OnHold);

        var detail = await _workspace.LoadDetailAsync(created.Id);
        Assert.Equal("OPS-10", detail.Code);
        Assert.Equal(ProjectStatuses.OnHold, detail.Status);
        Assert.Equal("متوقف", detail.StatusLabel);
        Assert.Equal(35, detail.ProgressPercent);
        Assert.Contains(ProjectStatuses.Active, detail.AllowedNextStatuses);
        Assert.False(detail.IsTerminal);

        await _workspace.ArchiveProjectAsync(created.Id);
        var archived = await _workspace.LoadDetailAsync(created.Id);
        Assert.Equal(ProjectStatuses.Cancelled, archived.Status);
        Assert.Equal("بایگانی‌شده", archived.StatusLabel);
        Assert.True(archived.IsTerminal);
        Assert.Empty(archived.AllowedNextStatuses);
    }

    [Fact]
    public async Task MembersRequirementsCoverageCandidatesAndAssessments_AreWiredThroughWorkspace()
    {
        var department = await SeedDepartmentAsync("محصول");
        var manager = await SeedEmployeeAsync("مدیر", "محصول");
        var strong = await SeedEmployeeAsync("نیروی", "قوی");
        var weak = await SeedEmployeeAsync("نیروی", "ضعیف");
        await SeedCompetencyAsync("technical-execution", "اجرای فنی");
        await SeedCompetencyAsync("leadership", "رهبری");
        var assessmentId = await SeedScaleAssessmentAsync("project-ui-eval", "technical-execution");
        await SeedAttemptAsync(assessmentId, strong, 9);
        await SeedAttemptAsync(assessmentId, weak, 3);

        var project = await _workspace.CreateProjectAsync(new ProjectFormDraft
        {
            Code = "PRJ-MATCH",
            Title = "تطبیق نقش",
            DepartmentId = department,
            ManagerEmployeeId = manager,
            Status = ProjectStatuses.Active,
            ProgressPercent = 15
        });

        var member = await _workspace.AssignMemberAsync(project.Id, new ProjectMemberDraft
        {
            EmployeeId = strong,
            RoleTitle = "توسعه‌دهنده",
            AllocationPercent = 70,
            Notes = "هسته تیم"
        });
        await _workspace.UpdateMemberAsync(new ProjectMemberDraft
        {
            MemberId = member.Id,
            RoleTitle = "توسعه‌دهنده ارشد",
            AllocationPercent = 90,
            Notes = "به‌روز"
        });
        await _workspace.SaveRoleRequirementsAsync(project.Id, "توسعه‌دهنده ارشد", new[]
        {
            new ProjectRequirementDraft { CompetencyCode = "technical-execution", MinimumScore = 80, Weight = 2, IsMandatory = true },
            new ProjectRequirementDraft { CompetencyCode = "leadership", MinimumScore = 60, Weight = 1, IsMandatory = false }
        });

        var detail = await _workspace.LoadDetailAsync(project.Id);
        var memberRow = Assert.Single(detail.Members);
        Assert.Equal("توسعه‌دهنده ارشد", memberRow.RoleTitle);
        Assert.Equal(90, memberRow.AllocationPercent);
        Assert.Contains("نیروی قوی", memberRow.EmployeeName);

        var role = Assert.Single(detail.RoleGroups);
        Assert.Equal(2, role.RequirementCount);
        Assert.Contains(detail.Coverage, item => item.CompetencyCode == "technical-execution");
        Assert.True(detail.CoveredRequirements + detail.UncoveredRequirements >= 2);
        var matchGroup = Assert.Single(detail.CandidateMatches);
        Assert.Equal("توسعه‌دهنده ارشد", matchGroup.RoleTitle);
        Assert.Contains(matchGroup.Candidates, item => item.EmployeeId == strong && item.IsAlreadyActiveProjectMember);
        Assert.Contains(matchGroup.Candidates, item => item.EmployeeId == weak);

        var assigned = await _workspace.AssignProjectAssessmentAsync(
            project.Id,
            "project-ui-eval",
            DateTime.Today.AddDays(10),
            EvaluationTypes.Self);
        Assert.Single(assigned);
        Assert.Equal(project.Id, assigned[0].ProjectId);

        var afterAssign = await _workspace.LoadDetailAsync(project.Id);
        var assignment = Assert.Single(afterAssign.Assignments);
        Assert.True(assignment.CanCancel);
        Assert.Contains(afterAssign.Assessments, item => item.Code == "project-ui-eval");

        await _workspace.CancelAssignmentAsync(assignment.AssignmentId);
        var cancelled = await _workspace.LoadDetailAsync(project.Id);
        Assert.Equal(AssignmentStatuses.Cancelled, Assert.Single(cancelled.Assignments).Status);

        await _workspace.RemoveMemberAsync(member.Id);
        var afterRemove = await _workspace.LoadDetailAsync(project.Id, includeInactiveMembers: true);
        Assert.Contains(afterRemove.Members, item => item.Id == member.Id && !item.IsActive);

        await _workspace.ClearRoleRequirementsAsync(project.Id, "توسعه‌دهنده ارشد");
        var cleared = await _workspace.LoadDetailAsync(project.Id);
        Assert.Empty(cleared.RoleGroups);
    }

    [Fact]
    public async Task Viewer_CanReadButCannotMutate_AndAnonymousIsRejected()
    {
        var project = await _workspace.CreateProjectAsync(new ProjectFormDraft
        {
            Code = "PRJ-AUTH",
            Title = "دسترسی",
            Status = ProjectStatuses.Planned
        });

        SignInViewer();
        var list = await _workspace.LoadListAsync();
        Assert.False(list.CanManage);
        Assert.Contains(list.Projects, item => item.Id == project.Id);
        var detail = await _workspace.LoadDetailAsync(project.Id);
        Assert.False(detail.CanManage);

        var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.CreateProjectAsync(new ProjectFormDraft { Code = "X", Title = "Y" }));
        Assert.Equal(PeopleDenied, create.Message);
        var archive = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.ArchiveProjectAsync(project.Id));
        Assert.Equal(PeopleDenied, archive.Message);
        var member = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.AssignMemberAsync(project.Id, new ProjectMemberDraft
            {
                EmployeeId = Guid.NewGuid(),
                RoleTitle = "نقش",
                AllocationPercent = 50
            }));
        Assert.Equal(PeopleDenied, member.Message);

        AuthSession.SignOut();
        var anonymous = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadListAsync());
        Assert.Equal(SignInRequired, anonymous.Message);
    }

    [Fact]
    public async Task SeedCompetencyCatalog_IsAvailableToManagers()
    {
        await _workspace.SeedCompetencyCatalogAsync();
        var project = await _workspace.CreateProjectAsync(new ProjectFormDraft
        {
            Code = "PRJ-SEED",
            Title = "کاتالوگ",
            Status = ProjectStatuses.Planned
        });
        var detail = await _workspace.LoadDetailAsync(project.Id);
        Assert.Contains(detail.Competencies, item => item.Code == "leadership");
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var department = new Department { Title = title + "-" + (++_seq), IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var employee = SqlitePersonnelStore.NewEmployee("2" + (++_seq).ToString("000000000"), $"emp{_seq}@example.com");
        employee.FirstName = firstName;
        employee.LastName = lastName;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        db.Competencies.Add(new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "workspace-test"
        });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedScaleAssessmentAsync(string code, string competencyCode)
    {
        await using var db = _store.Open();
        var competency = await db.Competencies.SingleAsync(item => item.Code == competencyCode);
        var assessment = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "ارزیابی پروژه",
            Category = "شایستگی",
            ScoringMode = "dimensionWeighted",
            NormalizeTo100 = true,
            Dimensions =
            {
                new DimensionRecord { Key = "skill", Title = "مهارت", Weight = 1, CompetencyId = competency.Id }
            },
            Levels =
            {
                new LevelRecord { MinScore = 0, MaxScore = 49.99, Label = "نیاز به توسعه" },
                new LevelRecord { MinScore = 50, MaxScore = 100, Label = "قوی" }
            },
            Questions =
            {
                new QuestionRecord
                {
                    Code = "q1",
                    SortOrder = 1,
                    QuestionType = "Scale",
                    Text = "نمره مقیاس",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    DimensionKey = "skill",
                    MinValue = 0,
                    MaxValue = 10
                }
            }
        }, "seed");
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.AssessmentId;
    }

    private async Task SeedAttemptAsync(Guid assessmentId, Guid employeeId, double scaleValue)
    {
        var execution = new AssessmentExecutionService(_store.Factory());
        await using var db = _store.Open();
        var assessment = await db.Assessments.SingleAsync(item => item.AssessmentId == assessmentId);
        await execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            Attempt = new AttemptSave
            {
                EmployeeId = employeeId,
                AssessmentCode = assessment.Code,
                SubmittedAt = DateTime.UtcNow,
                Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = scaleValue } }
            }
        });
    }

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "projects-hr",
            DisplayName = "پروژه‌ها",
            Roles = new[] { AppRoles.Hr }
        });

    private static void SignInViewer()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "projects-viewer",
            DisplayName = "بیننده",
            Roles = new[] { AppRoles.Viewer }
        });
}
