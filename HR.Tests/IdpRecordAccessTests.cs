using HR.Data.Entities;
using HR.Services.Ai;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Record access for development plans and competency profiles.
/// Department-manager cases record current behaviour: Employees.Read still allows every unit.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class IdpRecordAccessTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private GovernanceAndIdpService _governance = null!;
    private AssessmentAnalyticsService _analytics = null!;
    private JobProfileService _profiles = null!;
    private CareerDevelopmentWorkspaceService _career = null!;
    private RecommendationsWorkspaceService _recommendations = null!;
    private RoleFitWorkspaceService _roleFit = null!;
    private string _aiRoot = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _governance = new GovernanceAndIdpService(factory);
        _analytics = new AssessmentAnalyticsService(factory);
        _profiles = new JobProfileService(factory);
        _career = new CareerDevelopmentWorkspaceService(factory);
        _recommendations = new RecommendationsWorkspaceService(factory);
        _aiRoot = Path.Combine(Path.GetTempPath(), "hr-idp-access-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_aiRoot);
        var local = new AiLocalStore(_aiRoot);
        local.SaveSettings(new AiConnectionSettings { Enabled = false });
        _roleFit = new RoleFitWorkspaceService(factory, new AiOrchestratorService(local), local);
        SignInRole(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
        try { Directory.Delete(_aiRoot, recursive: true); } catch (IOException) { }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task WriteMethods_HrAndAdmin_CanChangeAnyPlan(string role)
    {
        var seeded = await SeedPlanAsync("منبع", "انسانی");
        SignInRole(role);

        var created = await _governance.CreateIdpAsync(NewPlan(seeded.EmployeeId, "نقش " + role));
        Assert.Equal(seeded.EmployeeId, created.EmployeeId);

        var updated = await _governance.UpdateIdpAsync(UpdatePlan(seeded.PlanId, "نقش ویرایش " + role));
        Assert.Equal(seeded.EmployeeId, updated.EmployeeId);
        Assert.Equal("نقش ویرایش " + role, updated.TargetRoleTitle);

        var ready = await _governance.UpdateReadinessAsync(new UpdateReadinessRequest
        {
            PlanId = seeded.PlanId,
            ReadinessLevel = ReadinessLevels.ReadySoon
        });
        Assert.Equal(ReadinessLevels.ReadySoon, ready.ReadinessLevel);

        var added = await _governance.AddOrUpdateActionItemAsync(NewAction(seeded.PlanId, "اقدام " + role));
        var edited = await _governance.AddOrUpdateActionItemAsync(new IdpActionItemInput
        {
            Id = added.Id,
            PlanId = seeded.PlanId,
            CurrentLevel = 3,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = "اقدام ویرایش " + role
        });
        Assert.Equal(3, edited.CurrentLevel);

        var completed = await _governance.CompleteActionItemAsync(added.Id, "انجام شد");
        Assert.Equal(IdpActionStatuses.Completed, completed.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WriteMethods_DepartmentManager_InsideAndOutsideUnit_CurrentlyAllowed(bool insideUnit)
    {
        // Records current behaviour: DepartmentManager has Employees.Read, so RequireEmployeeRecord
        // allows every employee. A unit limit is a separate owner decision and is not applied here.
        var units = await SeedTwoUnitsAsync();
        var target = insideUnit ? units.Inside : units.Outside;
        SignInRole(AppRoles.DepartmentManager, units.ManagerId);

        var created = await _governance.CreateIdpAsync(NewPlan(target.EmployeeId, insideUnit ? "داخل واحد" : "خارج واحد"));
        Assert.Equal(target.EmployeeId, created.EmployeeId);

        var updated = await _governance.UpdateIdpAsync(UpdatePlan(target.PlanId, "ویرایش مدیر"));
        Assert.Equal(target.EmployeeId, updated.EmployeeId);

        var ready = await _governance.UpdateReadinessAsync(new UpdateReadinessRequest
        {
            PlanId = target.PlanId,
            ReadinessLevel = ReadinessLevels.ReadyNow
        });
        Assert.Equal(ReadinessLevels.ReadyNow, ready.ReadinessLevel);

        var added = await _governance.AddOrUpdateActionItemAsync(NewAction(target.PlanId, "اقدام مدیر"));
        var completed = await _governance.CompleteActionItemAsync(added.Id);
        Assert.Equal(IdpActionStatuses.Completed, completed.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WriteMethods_DefaultEmployee_RefusedOnOwnAndOthersPlans(bool ownRecord)
    {
        var self = await SeedPlanAsync("خود", "کارمند");
        var other = await SeedPlanAsync("دیگر", "کارمند");
        var target = ownRecord ? self : other;
        SignInRole(AppRoles.Employee, self.EmployeeId);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.CreateIdpAsync(NewPlan(target.EmployeeId, "نباید ساخته شود")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.UpdateIdpAsync(UpdatePlan(target.PlanId, "نباید ویرایش شود")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.UpdateReadinessAsync(new UpdateReadinessRequest
            {
                PlanId = target.PlanId,
                ReadinessLevel = ReadinessLevels.ReadySoon
            }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.AddOrUpdateActionItemAsync(NewAction(target.PlanId, "نباید ذخیره شود")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.CompleteActionItemAsync(target.ActionId));

        Assert.Equal(2, await CountPlansAsync());
        Assert.Equal(ReadinessLevels.Developing, await ReadReadinessAsync(target.PlanId));
        Assert.Equal(IdpActionStatuses.Planned, await ReadActionStatusAsync(target.ActionId));
        Assert.Equal("اقدام اولیه", await ReadActionDescriptionAsync(target.ActionId));
    }

    [Fact]
    public async Task WriteMethods_CareerWriteWithoutEmployeesRead_RefusedOnOthersPlans_AndNothingIsWritten()
    {
        var self = await SeedPlanAsync("خود", "نویسنده");
        var other = await SeedPlanAsync("دیگر", "نویسنده");
        SignInCustomWriter(self.EmployeeId);

        var deniedCreate = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.CreateIdpAsync(NewPlan(other.EmployeeId, "نباید ساخته شود")));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, deniedCreate.Message);

        var deniedUpdate = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.UpdateIdpAsync(UpdatePlan(other.PlanId, "نباید ویرایش شود")));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, deniedUpdate.Message);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.UpdateReadinessAsync(new UpdateReadinessRequest
            {
                PlanId = other.PlanId,
                ReadinessLevel = ReadinessLevels.ReadyNow
            }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.AddOrUpdateActionItemAsync(NewAction(other.PlanId, "نباید ذخیره شود")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.AddOrUpdateActionItemAsync(new IdpActionItemInput
            {
                Id = other.ActionId,
                PlanId = other.PlanId,
                CurrentLevel = 4,
                TargetLevel = 5,
                ActionType = IdpActionTypes.Training,
                Description = "نباید عوض شود"
            }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.CompleteActionItemAsync(other.ActionId, "نباید تکمیل شود"));

        Assert.Equal(2, await CountPlansAsync());
        Assert.Equal("نقش اولیه", await ReadPlanTitleAsync(other.PlanId));
        Assert.Equal(other.EmployeeId, await ReadPlanEmployeeAsync(other.PlanId));
        Assert.Equal(ReadinessLevels.Developing, await ReadReadinessAsync(other.PlanId));
        Assert.Equal(1, await CountActionsAsync(other.PlanId));
        Assert.Equal("اقدام اولیه", await ReadActionDescriptionAsync(other.ActionId));
        Assert.Equal(IdpActionStatuses.Planned, await ReadActionStatusAsync(other.ActionId));
    }

    [Fact]
    public async Task AddOrUpdateActionItemAsync_CannotReachItemThroughAnotherPlanId()
    {
        var first = await SeedPlanAsync("اول", "برنامه");
        var second = await SeedPlanAsync("دوم", "برنامه");

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _governance.AddOrUpdateActionItemAsync(new IdpActionItemInput
            {
                Id = first.ActionId,
                PlanId = second.PlanId,
                CurrentLevel = 4,
                TargetLevel = 5,
                ActionType = IdpActionTypes.Training,
                Description = "نباید از برنامه دیگر برسد"
            }));
        Assert.Equal("اقدام توسعه‌ای مورد نظر در این برنامه یافت نشد.", missing.Message);
        Assert.Equal("اقدام اولیه", await ReadActionDescriptionAsync(first.ActionId));
        Assert.Equal(first.PlanId, await ReadActionPlanAsync(first.ActionId));
    }

    [Fact]
    public async Task UpdateIdpAsync_LeavesPlanEmployeeUnchanged()
    {
        var first = await SeedPlanAsync("ثابت", "کارمند");
        var other = await SeedEmployeeAsync("دیگر", "کارمند", first.DepartmentId);

        var updated = await _governance.UpdateIdpAsync(UpdatePlan(first.PlanId, "نقش تازه"));
        Assert.Equal(first.EmployeeId, updated.EmployeeId);
        Assert.Equal(first.EmployeeId, await ReadPlanEmployeeAsync(first.PlanId));
        Assert.NotEqual(other, updated.EmployeeId);
        Assert.Null(typeof(UpdateIdpRequest).GetProperty("EmployeeId"));
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task ReadMethods_HrAndAdmin_CanReadAnyEmployee(string role)
    {
        var employee = await SeedPlanAsync("خوانا", "پرونده");
        SignInRole(role);

        var profile = await _analytics.GetEmployeeCompetencyProfileAsync(employee.EmployeeId);
        Assert.Equal(employee.EmployeeId, profile.EmployeeId);
        Assert.Empty(await _analytics.GetEmployeeScoreTrendAsync(employee.EmployeeId));

        var profiles = await _analytics.GetEmployeeCompetencyProfilesAsync(new[] { employee.EmployeeId });
        Assert.True(profiles.ContainsKey(employee.EmployeeId));
        var assignments = await _profiles.GetActiveJobProfilesAsync(new[] { employee.EmployeeId });
        Assert.NotNull(assignments);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadMethods_DepartmentManager_InsideAndOutsideUnit_CurrentlyAllowed(bool insideUnit)
    {
        // Records current behaviour: DepartmentManager has Employees.Read, so both units stay readable.
        var units = await SeedTwoUnitsAsync();
        var targetId = insideUnit ? units.Inside.EmployeeId : units.Outside.EmployeeId;
        SignInRole(AppRoles.DepartmentManager, units.ManagerId);

        var profile = await _analytics.GetEmployeeCompetencyProfileAsync(targetId);
        Assert.Equal(targetId, profile.EmployeeId);
        Assert.Empty(await _analytics.GetEmployeeScoreTrendAsync(targetId));
        Assert.True((await _analytics.GetEmployeeCompetencyProfilesAsync(new[] { targetId })).ContainsKey(targetId));
        Assert.NotNull(await _profiles.GetActiveJobProfilesAsync(new[] { targetId }));
    }

    [Fact]
    public async Task ReadMethods_DefaultEmployee_OwnRecordAllowed_OthersRefused()
    {
        var self = await SeedPlanAsync("خود", "خواندن");
        var other = await SeedPlanAsync("دیگر", "خواندن");
        SignInRole(AppRoles.Employee, self.EmployeeId);

        var own = await _analytics.GetEmployeeCompetencyProfileAsync(self.EmployeeId);
        Assert.Equal(self.EmployeeId, own.EmployeeId);
        Assert.Empty(await _analytics.GetEmployeeScoreTrendAsync(self.EmployeeId));

        var deniedProfile = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _analytics.GetEmployeeCompetencyProfileAsync(other.EmployeeId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, deniedProfile.Message);
        var deniedTrend = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _analytics.GetEmployeeScoreTrendAsync(other.EmployeeId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, deniedTrend.Message);
    }

    [Fact]
    public async Task BatchReads_MixedList_RefusesWholeCall_OwnIdAloneWorks_EmptyListUnchanged()
    {
        var self = await SeedPlanAsync("خود", "فهرست");
        var other = await SeedPlanAsync("دیگر", "فهرست");
        SignInRole(AppRoles.Employee, self.EmployeeId);

        Assert.Empty(await _analytics.GetEmployeeCompetencyProfilesAsync(Array.Empty<Guid>()));
        Assert.Empty(await _profiles.GetActiveJobProfilesAsync(Array.Empty<Guid>()));

        var ownProfiles = await _analytics.GetEmployeeCompetencyProfilesAsync(new[] { self.EmployeeId });
        Assert.Equal(self.EmployeeId, Assert.Single(ownProfiles).Key);
        var ownAssignments = await _profiles.GetActiveJobProfilesAsync(new[] { self.EmployeeId });
        Assert.NotNull(ownAssignments);

        var mixedProfiles = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _analytics.GetEmployeeCompetencyProfilesAsync(new[] { self.EmployeeId, other.EmployeeId }));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, mixedProfiles.Message);

        var mixedAssignments = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _profiles.GetActiveJobProfilesAsync(new[] { self.EmployeeId, other.EmployeeId }));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, mixedAssignments.Message);
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.DepartmentManager)]
    public async Task CareerPageServices_DefaultWriteRoles_StillManagePlans(string role)
    {
        var employee = await SeedPlanAsync("صفحه", "توسعه");
        SignInRole(role, employee.EmployeeId);

        var created = await _career.CreateIdpAsync(new IdpFormDraft
        {
            EmployeeId = employee.EmployeeId,
            TargetRoleTitle = "نقش صفحه",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing
        });
        var updated = await _career.UpdateIdpAsync(new IdpFormDraft
        {
            Id = created.Id,
            EmployeeId = employee.EmployeeId,
            TargetRoleTitle = "نقش صفحه ویرایش",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.ReadySoon,
            Status = IdpStatuses.Draft
        });
        Assert.Equal(employee.EmployeeId, updated.EmployeeId);

        var action = await _career.SaveActionItemAsync(NewAction(created.Id, "اقدام صفحه"));
        var activated = await _career.TransitionIdpStatusAsync(created.Id, IdpStatuses.Active);
        Assert.Equal(IdpStatuses.Active, activated.Status);
        var completed = await _career.CompleteActionItemAsync(action.Id, "صفحه");
        Assert.Equal(IdpActionStatuses.Completed, completed.Status);

        var gaps = await _career.LoadEmployeeCompetencyGapsAsync(employee.EmployeeId);
        Assert.NotNull(gaps);
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Viewer)]
    public async Task RecommendationsPage_DefaultRoles_StillLoadMatches(string role)
    {
        var deptId = await SeedDepartmentAsync("پیشنهاد");
        var employeeId = await SeedEmployeeAsync("نامزد", "تطبیق", deptId);
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-ACC-" + role, "نقش پیشنهاد", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 3, IsCritical = true }
        });
        SignInRole(role);

        var snapshot = await _recommendations.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            JobProfileId = profile.Id
        });
        Assert.Contains(snapshot.Matches, item => item.EmployeeId == employeeId);
        if (role is AppRoles.Hr or AppRoles.Admin or AppRoles.DepartmentManager)
            Assert.True(snapshot.CanViewTalent);
        else
            Assert.False(snapshot.CanViewTalent);
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task AiWorkspace_DefaultRoles_StillRankCandidates(string role)
    {
        var deptId = await SeedDepartmentAsync("هوش");
        var employeeId = await SeedEmployeeAsync("نامزد", "رتبه", deptId);
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-AI-" + role, "نقش رتبه", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 3, IsCritical = true }
        });
        SignInRole(role);

        var ranking = await _roleFit.RankCandidatesAsync(profile.Id, topN: 5, includeAiNarrative: false);
        Assert.Contains(ranking.Candidates, item => item.EmployeeId == employeeId);
    }

    private async Task<SeededPlan> SeedPlanAsync(string firstName, string lastName)
    {
        var deptId = await SeedDepartmentAsync(lastName);
        var employeeId = await SeedEmployeeAsync(firstName, lastName, deptId);
        return await CreatePlanForAsync(employeeId, deptId);
    }

    private async Task<(Guid ManagerId, SeededPlan Inside, SeededPlan Outside)> SeedTwoUnitsAsync()
    {
        var insideDept = await SeedDepartmentAsync("واحد خود");
        var outsideDept = await SeedDepartmentAsync("واحد دیگر");
        var managerId = await SeedEmployeeAsync("مدیر", "واحد", insideDept);
        var insideId = await SeedEmployeeAsync("داخل", "واحد", insideDept);
        var outsideId = await SeedEmployeeAsync("خارج", "واحد", outsideDept);
        return (managerId, await CreatePlanForAsync(insideId, insideDept), await CreatePlanForAsync(outsideId, outsideDept));
    }

    private async Task<SeededPlan> CreatePlanForAsync(Guid employeeId, short departmentId)
    {
        SignInRole(AppRoles.Hr);
        var plan = await _governance.CreateIdpAsync(NewPlan(employeeId, "نقش اولیه"));
        var action = await _governance.AddOrUpdateActionItemAsync(NewAction(plan.Id, "اقدام اولیه"));
        return new SeededPlan(employeeId, departmentId, plan.Id, action.Id);
    }

    private static CreateIdpRequest NewPlan(Guid employeeId, string title) => new()
    {
        EmployeeId = employeeId,
        TargetRoleTitle = title,
        TargetCareerTrack = CareerTracks.Specialist,
        ReadinessLevel = ReadinessLevels.Developing
    };

    private static UpdateIdpRequest UpdatePlan(int planId, string title) => new()
    {
        PlanId = planId,
        TargetRoleTitle = title,
        TargetCareerTrack = CareerTracks.Specialist,
        ReadinessLevel = ReadinessLevels.Developing
    };

    private static IdpActionItemInput NewAction(int planId, string description) => new()
    {
        PlanId = planId,
        CurrentLevel = 2,
        TargetLevel = 4,
        ActionType = IdpActionTypes.Training,
        Description = description
    };

    private static JobProfileRecord SampleProfile(string code, string title, short departmentId) => new()
    {
        Code = code,
        Title = title,
        JobFamily = JobFamilies.Technical,
        CareerTrack = CareerTracks.Specialist,
        Level = 4,
        Purpose = "هدف",
        DepartmentId = departmentId,
        IsActive = true
    };

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short departmentId)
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
        var emp = SqlitePersonnelStore.NewEmployee($"510000{seq:D4}", $"access-{seq}@example.com");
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
            Salary = 10000000m,
            PersonnelCode = $"A-{seq:D5}",
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var existing = await db.Competencies.FirstOrDefaultAsync(item => item.Code == code);
        if (existing != null)
            return existing.Id;

        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<int> CountPlansAsync()
    {
        await using var db = _store.Open();
        return await db.IndividualDevelopmentPlans.CountAsync();
    }

    private async Task<int> CountActionsAsync(int planId)
    {
        await using var db = _store.Open();
        return await db.IdpActionItems.CountAsync(item => item.PlanId == planId);
    }

    private async Task<string> ReadPlanTitleAsync(int planId)
    {
        await using var db = _store.Open();
        return await db.IndividualDevelopmentPlans.Where(item => item.Id == planId).Select(item => item.TargetRoleTitle).SingleAsync();
    }

    private async Task<Guid> ReadPlanEmployeeAsync(int planId)
    {
        await using var db = _store.Open();
        return await db.IndividualDevelopmentPlans.Where(item => item.Id == planId).Select(item => item.EmployeeId).SingleAsync();
    }

    private async Task<string> ReadReadinessAsync(int planId)
    {
        await using var db = _store.Open();
        return await db.IndividualDevelopmentPlans.Where(item => item.Id == planId).Select(item => item.ReadinessLevel).SingleAsync();
    }

    private async Task<string> ReadActionStatusAsync(int actionId)
    {
        await using var db = _store.Open();
        return await db.IdpActionItems.Where(item => item.Id == actionId).Select(item => item.Status).SingleAsync();
    }

    private async Task<string> ReadActionDescriptionAsync(int actionId)
    {
        await using var db = _store.Open();
        return await db.IdpActionItems.Where(item => item.Id == actionId).Select(item => item.Description).SingleAsync();
    }

    private async Task<int> ReadActionPlanAsync(int actionId)
    {
        await using var db = _store.Open();
        return await db.IdpActionItems.Where(item => item.Id == actionId).Select(item => item.PlanId).SingleAsync();
    }

    private static void SignInRole(string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
    }

    private static void SignInCustomWriter(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "scoped-writer",
            DisplayName = "نویسنده محدود",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.CareerDevelopmentWrite }, lastAdminSafety: false);
    }

    private sealed record SeededPlan(Guid EmployeeId, short DepartmentId, int PlanId, int ActionId);
}
