using HR.Composition;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Org;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class DashboardWorkspaceServiceTests : IAsyncLifetime
{
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private DashboardWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new DashboardWorkspaceService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Constructor_RejectsNullFactory_AndCompositionRegistersService()
    {
        Assert.Throws<ArgumentNullException>(() => new DashboardWorkspaceService(null!));
        using var provider = AppComposition.Build();
        var workspace = provider.GetRequiredService<DashboardWorkspaceService>();
        var again = provider.GetRequiredService<DashboardWorkspaceService>();
        Assert.NotNull(workspace);
        Assert.NotSame(workspace, again);
        Assert.Equal("۱۲", DashboardUiLabels.ToPersianDigits(12));
        Assert.Equal("فعال", DashboardUiLabels.ProjectStatus(ProjectStatuses.Active));
        Assert.Equal("پیش‌رو", DashboardUiLabels.CycleStatus(EvaluationCycleStatuses.Planned));
    }

    [Fact]
    public async Task EmptyWorkspace_ReportsZerosAndEmptyStatesWithoutInventingRows()
    {
        var snapshot = await _workspace.LoadWorkspaceAsync(new DateTime(2026, 12, 22));

        Assert.Equal(0, snapshot.ActiveEmployeeCount);
        Assert.Equal(0, snapshot.DepartmentCount);
        Assert.Equal(0, snapshot.OrgPositionCount);
        Assert.Equal(0, snapshot.VacantSeatCount);
        Assert.Equal(0, snapshot.ActiveProjectCount);
        Assert.Equal(0, snapshot.ActiveEvaluationCycleCount);
        Assert.Equal(0, snapshot.CompetencyCatalogCount);
        Assert.True(snapshot.ProjectsAreEmpty);
        Assert.True(snapshot.CyclesAreEmpty);
        Assert.True(snapshot.DepartmentsAreEmpty);
        Assert.Empty(snapshot.ActiveProjects);
        Assert.Empty(snapshot.EvaluationCycles);
        Assert.Empty(snapshot.DepartmentDistribution);
        Assert.Equal(DashboardUiLabels.NoActiveCycle, snapshot.CycleBadge);
        Assert.True(snapshot.CanViewGovernance);
        Assert.Equal(0, snapshot.PendingAppealCount);
        Assert.Equal(0, snapshot.ActiveIdpCount);
        Assert.Contains("منابع انسانی", snapshot.RoleLabel);
    }

    [Fact]
    public async Task LoadWorkspace_AggregatesLiveEmployeesOrgProjectsCyclesAndGovernance()
    {
        var today = new DateTime(2026, 12, 22);
        var dept = await SeedDepartmentAsync("فناوری");
        var active = await SeedEmployeeAsync("آوا", "فعال", dept, endDate: null);
        await SeedEmployeeAsync("بابک", "پایان", dept, endDate: today.AddDays(-2));
        var vacant = await new OrgPositionService(_store.Factory()).CreateAsync(new OrgPositionRecord
        {
            DepartmentId = dept,
            Title = "کارشناس خالی"
        });
        await new OrgPositionService(_store.Factory()).CreateAsync(new OrgPositionRecord
        {
            DepartmentId = dept,
            Title = "کارشناس پر",
            OccupantEmployeeId = active
        });
        await new ProjectService(_store.Factory()).CreateProjectAsync(new Project
        {
            Code = "PRJ-DASH",
            Title = "سامانه حضور",
            DepartmentId = dept,
            Status = ProjectStatuses.Active,
            ProgressPercent = 40
        });
        await new ProjectService(_store.Factory()).CreateProjectAsync(new Project
        {
            Code = "PRJ-HOLD",
            Title = "پروژه متوقف",
            DepartmentId = dept,
            Status = ProjectStatuses.OnHold,
            ProgressPercent = 10
        });
        await new EvaluationCycleService(_store.Factory()).CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-ACT",
            Title = "دوره زمستان",
            StartDate = new DateTime(2026, 12, 1),
            EndDate = new DateTime(2027, 2, 28),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });
        await new EvaluationCycleService(_store.Factory()).CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-PLAN",
            Title = "دوره بهار",
            StartDate = new DateTime(2027, 3, 21),
            EndDate = new DateTime(2027, 6, 21),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        using (var competencies = new CompetencyService(_store.Factory()))
        {
            await competencies.CreateAsync(new CompetencyRecord
            {
                Code = "dash-skill",
                Title = "مهارت داشبورد",
                Category = "عمومی",
                IsActive = true
            });
        }

        var governance = new GovernanceAndIdpService(_store.Factory());
        await governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = active,
            TargetRoleTitle = "سرپرست",
            Status = IdpStatuses.Active
        });
        var assessmentId = await SeedAssessmentAsync();
        var attemptId = await SeedSubmittedAttemptAsync(assessmentId, active);
        await governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = active,
            AttemptId = attemptId,
            Reason = "اعتراض داشبورد"
        });

        var snapshot = await _workspace.LoadWorkspaceAsync(today);

        Assert.Equal(1, snapshot.ActiveEmployeeCount);
        Assert.Equal(1, snapshot.DepartmentCount);
        Assert.Equal(2, snapshot.OrgPositionCount);
        Assert.Equal(1, snapshot.VacantSeatCount);
        Assert.Equal(1, snapshot.ActiveProjectCount);
        Assert.Equal(1, snapshot.ActiveEvaluationCycleCount);
        Assert.Equal(1, snapshot.CompetencyCatalogCount);
        Assert.False(snapshot.ProjectsAreEmpty);
        Assert.False(snapshot.CyclesAreEmpty);
        Assert.False(snapshot.DepartmentsAreEmpty);
        Assert.Equal("سامانه حضور", Assert.Single(snapshot.ActiveProjects).Title);
        Assert.Equal(2, snapshot.EvaluationCycles.Count);
        Assert.Equal("دوره زمستان", snapshot.CycleBadge);
        Assert.Equal(1, snapshot.PendingAppealCount);
        Assert.Equal(1, snapshot.ActiveIdpCount);
        Assert.Contains("اعتراض باز", snapshot.GovernanceSummary);
        var department = Assert.Single(snapshot.DepartmentDistribution);
        Assert.Equal(1, department.EmployeeCount);
        Assert.Equal(1, department.VacantCount);
        Assert.True(vacant.IsVacant);
    }

    [Fact]
    public async Task AccessGuard_RequiresSignInAndScopesSelfServiceGovernance()
    {
        var selfId = await SeedEmployeeAsync("خود", "کاربر", departmentId: null, endDate: null);
        var otherId = await SeedEmployeeAsync("دیگر", "کاربر", departmentId: null, endDate: null);
        var governance = new GovernanceAndIdpService(_store.Factory());
        await governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = selfId,
            TargetRoleTitle = "نقش خود",
            Status = IdpStatuses.Active
        });
        await governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = otherId,
            TargetRoleTitle = "نقش دیگر",
            Status = IdpStatuses.Active
        });
        var assessmentId = await SeedAssessmentAsync();
        var selfAttempt = await SeedSubmittedAttemptAsync(assessmentId, selfId);
        var otherAttempt = await SeedSubmittedAttemptAsync(assessmentId, otherId);
        await governance.SubmitAppealAsync(new SubmitAppealRequest { EmployeeId = selfId, AttemptId = selfAttempt, Reason = "اعتراض خود" });
        await governance.SubmitAppealAsync(new SubmitAppealRequest { EmployeeId = otherId, AttemptId = otherAttempt, Reason = "اعتراض دیگر" });

        AuthSession.SignOut();
        var signedOut = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadWorkspaceAsync());
        Assert.Equal(SignInRequired, signedOut.Message);

        SignIn(AppRoles.Viewer);
        var viewer = await _workspace.LoadWorkspaceAsync();
        Assert.Equal(2, viewer.ActiveEmployeeCount);
        Assert.Equal(2, viewer.PendingAppealCount);
        Assert.Equal(2, viewer.ActiveIdpCount);
        Assert.Contains("بیننده", viewer.RoleLabel);

        AuthSession.SignIn(new CurrentUser
        {
            Username = "self-user",
            DisplayName = "کاربر خود",
            EmployeeId = selfId,
            Roles = Array.Empty<string>()
        });
        var scoped = await _workspace.LoadWorkspaceAsync();
        Assert.Equal(1, scoped.ActiveEmployeeCount);
        Assert.Equal(1, scoped.PendingAppealCount);
        Assert.Equal(1, scoped.ActiveIdpCount);
        Assert.True(scoped.CanViewGovernance);
    }

    [Fact]
    public async Task LoadWorkspace_WithoutCareerDevelopmentRead_HidesGovernanceInsteadOfFailing()
    {
        var employeeId = await SeedEmployeeAsync("مجوز", "داشبورد", departmentId: null, endDate: null);
        var assessmentId = await SeedAssessmentAsync();
        var attemptId = await SeedSubmittedAttemptAsync(assessmentId, employeeId);
        var governance = new GovernanceAndIdpService(_store.Factory());
        await governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض داشبورد مجوز"
        });

        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "dash-employees-read",
            DisplayName = "فقط مشاهده کارکنان",
            Roles = new[] { AppRoles.Viewer }
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.EmployeesRead }, lastAdminSafety: false);

        var snapshot = await _workspace.LoadWorkspaceAsync();
        Assert.False(snapshot.CanViewGovernance);
        Assert.Equal(DashboardUiLabels.GovernanceHidden, snapshot.GovernanceSummary);
        Assert.Equal(0, snapshot.PendingAppealCount);
        Assert.Equal(1, snapshot.ActiveEmployeeCount);
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short? departmentId, DateTime? endDate)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var emp = SqlitePersonnelStore.NewEmployee($"510000{seq:D4}", $"dashboard-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = emp.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            EndDate = endDate,
            Salary = 10000000m,
            PersonnelCode = $"D-{seq:D5}",
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync()
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = $"dash-{++_seq}",
            Title = "آزمون داشبورد",
            Category = "عمومی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<Guid> SeedSubmittedAttemptAsync(Guid assessmentId, Guid employeeId)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = 70,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
