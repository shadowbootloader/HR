using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class JobProfilesWorkspaceServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private JobProfilesWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new JobProfilesWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void ValidateDraftAndLabels_RejectInvalidProfileKpiAndCompetencyInput()
    {
        Assert.Equal(JobProfilesWorkspaceService.MissingCodeMessage, JobProfilesWorkspaceService.ValidateDraft(null));
        Assert.Equal(JobProfilesWorkspaceService.MissingCodeMessage, JobProfilesWorkspaceService.ValidateDraft(Draft("", "عنوان")));
        Assert.Equal(JobProfilesWorkspaceService.CodeTooLongMessage, JobProfilesWorkspaceService.ValidateDraft(Draft(
            new string('a', JobProfilesWorkspaceService.MaxCodeLength + 1), "عنوان")));
        Assert.Equal(JobProfilesWorkspaceService.MissingTitleMessage, JobProfilesWorkspaceService.ValidateDraft(Draft("JP-1", "  ")));
        Assert.Equal(JobProfilesWorkspaceService.InvalidJobFamilyMessage, JobProfilesWorkspaceService.ValidateDraft(new JobProfileFormDraft
        {
            Code = "JP-1",
            Title = "عنوان",
            JobFamily = "Unknown",
            CareerTrack = CareerTracks.Specialist,
            Level = 3
        }));
        Assert.Equal(JobProfilesWorkspaceService.InvalidCareerTrackMessage, JobProfilesWorkspaceService.ValidateDraft(new JobProfileFormDraft
        {
            Code = "JP-1",
            Title = "عنوان",
            JobFamily = JobFamilies.Technical,
            CareerTrack = "Unknown",
            Level = 3
        }));
        Assert.Equal(JobProfilesWorkspaceService.InvalidLevelMessage, JobProfilesWorkspaceService.ValidateDraft(new JobProfileFormDraft
        {
            Code = "JP-1",
            Title = "عنوان",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 11
        }));
        Assert.Null(JobProfilesWorkspaceService.ValidateDraft(Draft("JP-1", "مهندس")));

        Assert.Equal(JobProfilesWorkspaceService.WeightSumMessage, JobProfilesWorkspaceService.ValidateKpis(
        [
            Kpi("QTY", JobProfileKpiDimensions.Quantity, 40m),
            Kpi("QLT", JobProfileKpiDimensions.Quality, 40m)
        ]));
        Assert.Equal(JobProfilesWorkspaceService.DuplicateKpiCodeMessage, JobProfilesWorkspaceService.ValidateKpis(
        [
            Kpi("QTY", JobProfileKpiDimensions.Quantity, 50m),
            Kpi("qty", JobProfileKpiDimensions.Quality, 50m)
        ]));
        Assert.Equal(JobProfilesWorkspaceService.InvalidDimensionMessage, JobProfilesWorkspaceService.ValidateKpis(
        [
            Kpi("BAD", "Speed", 100m)
        ]));
        Assert.Null(JobProfilesWorkspaceService.ValidateKpis(Array.Empty<JobProfileKpiDraft>()));
        Assert.Null(JobProfilesWorkspaceService.ValidateKpis(
        [
            Kpi("QTY", "کمیت", 40m),
            Kpi("QLT", JobProfileKpiDimensions.Quality, 30m),
            Kpi("TIM", JobProfileKpiDimensions.Timeliness, 20m),
            Kpi("IMP", JobProfileKpiDimensions.OrganizationalImpact, 10m)
        ]));

        Assert.Equal(JobProfilesWorkspaceService.InvalidRequiredLevelMessage, JobProfilesWorkspaceService.ValidateCompetencies(
        [
            new JobProfileCompetencyDraft { CompetencyId = Guid.NewGuid(), RequiredLevel = 0 }
        ]));
        Assert.Equal(JobProfilesWorkspaceService.InvalidRequiredLevelMessage, JobProfilesWorkspaceService.ValidateCompetencies(
        [
            new JobProfileCompetencyDraft { CompetencyId = Guid.NewGuid(), RequiredLevel = 6 }
        ]));
        Assert.Null(JobProfilesWorkspaceService.ValidateCompetencies(
        [
            new JobProfileCompetencyDraft { CompetencyId = Guid.NewGuid(), RequiredLevel = 4, IsCritical = true }
        ]));

        Assert.Equal("فنی", JobProfileUiLabels.JobFamily(JobFamilies.Technical));
        Assert.Equal("تخصصی", JobProfileUiLabels.CareerTrack(CareerTracks.Specialist));
        Assert.Equal("کمیت", JobProfileUiLabels.Dimension(JobProfileKpiDimensions.Quantity));
        Assert.Equal("کیفیت", JobProfileUiLabels.Dimension(JobProfileKpiDimensions.Quality));
        Assert.Equal("زمان‌بندی", JobProfileUiLabels.Dimension(JobProfileKpiDimensions.Timeliness));
        Assert.Equal("اثر سازمانی", JobProfileUiLabels.Dimension(JobProfileKpiDimensions.OrganizationalImpact));
        Assert.Equal("فعال", JobProfileUiLabels.Status(true));
        Assert.Equal("غیرفعال", JobProfileUiLabels.Status(false));
        Assert.Equal("۱۲", JobProfileUiLabels.ToPersianDigits(12));
        Assert.Equal("۳۳٫۳۳٪".Replace('٫', '.'), JobProfileUiLabels.PercentLabel(33.33m).Replace('٫', '.'));
        Assert.Equal(JobFamilies.Technical, JobProfileUiLabels.JobFamilyValue("فنی"));
        Assert.Equal(JobProfileKpiDimensions.Quantity, JobProfileUiLabels.DimensionValue("کمیت"));
    }

    [Fact]
    public async Task LoadList_ComputesSummaryFiltersAndCoverage()
    {
        var tech = await SeedDepartmentAsync("فنی");
        var hr = await SeedDepartmentAsync("منابع انسانی");
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");

        var engineer = await _workspace.CreateAsync(Draft("JP-ENG", "مهندس نرم‌افزار", JobFamilies.Technical, tech, "طراحی سامانه"));
        var officer = await _workspace.CreateAsync(Draft("JP-HR", "کارشناس جذب", JobFamilies.Administrative, hr, "جذب نیرو"));
        var archived = await _workspace.CreateAsync(Draft("JP-OLD", "نقش قدیمی", JobFamilies.Operational, tech, "بایگانی"));
        await _workspace.SetActiveAsync(archived.Id, false);

        await _workspace.SetKpisAsync(engineer.Id,
        [
            Kpi("QTY", JobProfileKpiDimensions.Quantity, 40m),
            Kpi("QLT", JobProfileKpiDimensions.Quality, 30m),
            Kpi("TIM", JobProfileKpiDimensions.Timeliness, 20m),
            Kpi("IMP", JobProfileKpiDimensions.OrganizationalImpact, 10m)
        ]);
        await _workspace.SetCompetencyRequirementsAsync(engineer.Id,
        [
            new JobProfileCompetencyDraft { CompetencyId = leadership, RequiredLevel = 4, IsCritical = true }
        ]);

        var assigned = await SeedEmployeeAsync("پوشش", "شده");
        await SeedEmployeeAsync("بدون", "نقش");
        var profiles = new JobProfileService(_store.Factory());
        await profiles.AssignEmployeeJobProfileAsync(assigned, engineer.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);

        var all = await _workspace.LoadListAsync();
        Assert.True(all.CanManage);
        Assert.False(all.CatalogIsEmpty);
        Assert.Equal(3, all.Metrics.Total);
        Assert.Equal(2, all.Metrics.Active);
        Assert.Equal(50m, all.Metrics.CoveragePercent);
        Assert.Equal(4, all.Metrics.ConfiguredKpiCount);
        Assert.Equal(1, all.Metrics.CriticalCompetencyCount);
        Assert.Equal("۳", all.Metrics.TotalLabel);
        Assert.Equal("۵۰٪", all.Metrics.CoverageLabel);
        Assert.Equal(3, all.Profiles.Count);
        Assert.Contains(all.Departments, item => item.Title == JobProfileUiLabels.AllFilter);
        Assert.Contains(all.JobFamilies, item => item.Value == JobFamilies.Technical && item.Count == 1);
        Assert.Contains(all.Competencies, item => item.Code == "leadership");

        var engineerRow = all.Profiles.Single(item => item.Code == "JP-ENG");
        Assert.Equal("فنی", engineerRow.JobFamilyLabel);
        Assert.Equal("تخصصی", engineerRow.CareerTrackLabel);
        Assert.Equal(4, engineerRow.KpiCount);
        Assert.Equal(1, engineerRow.CriticalCompetencyCount);
        Assert.Equal("فعال", engineerRow.StatusLabel);

        var byDepartment = await _workspace.LoadListAsync(new JobProfileListFilter { DepartmentId = hr });
        Assert.Equal("JP-HR", Assert.Single(byDepartment.Profiles).Code);

        var byFamily = await _workspace.LoadListAsync(new JobProfileListFilter { JobFamily = "فنی" });
        Assert.Equal("JP-ENG", Assert.Single(byFamily.Profiles).Code);

        var inactive = await _workspace.LoadListAsync(new JobProfileListFilter { Status = JobProfileUiLabels.InactiveFilter });
        var archivedRow = Assert.Single(inactive.Profiles);
        Assert.Equal("JP-OLD", archivedRow.Code);
        Assert.Equal("غیرفعال", archivedRow.StatusLabel);
        Assert.Equal("فعال‌سازی", archivedRow.ToggleActionLabel);

        var search = await _workspace.LoadListAsync(new JobProfileListFilter { SearchText = "جذب نیرو" });
        Assert.Equal("کارشناس جذب", Assert.Single(search.Profiles).Title);

        var detail = await _workspace.LoadDetailAsync(engineer.Id);
        Assert.Equal("JP-ENG", detail.Profile.Code);
        Assert.Equal(4, detail.Kpis.Count);
        Assert.Equal(100m, detail.KpiWeightTotal);
        Assert.Equal("مجموع وزن: ۱۰۰٪", detail.KpiWeightTotalLabel);
        Assert.True(Assert.Single(detail.Competencies).IsCritical);
        Assert.Equal(1, detail.ActiveAssignmentCount);
        Assert.Contains("فنی", detail.DepartmentLabel);
    }

    [Fact]
    public async Task CreateUpdateToggleKpisAndCompetencies_RoundTripWorkspace()
    {
        var deptId = await SeedDepartmentAsync("عملیات");
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var communication = await SeedCompetencyAsync("communication", "ارتباطات");

        var created = await _workspace.CreateAsync(new JobProfileFormDraft
        {
            Code = "  JP-OPS  ",
            Title = "  سرپرست عملیات  ",
            JobFamily = "عملیاتی",
            CareerTrack = "مدیریتی",
            Level = 6,
            Purpose = " پایداری خط ",
            Responsibilities = "هماهنگی شیفت",
            AuthorityLimits = "توقف خط",
            DepartmentId = deptId,
            IsActive = true
        });
        Assert.Equal("JP-OPS", created.Code);
        Assert.Equal("سرپرست عملیات", created.Title);
        Assert.Equal(JobFamilies.Operational, created.JobFamily);
        Assert.Equal(CareerTracks.Management, created.CareerTrack);

        var updated = await _workspace.UpdateAsync(new JobProfileFormDraft
        {
            Id = created.Id,
            Code = "JP-OPS",
            Title = "سرپرست عملیات ارشد",
            JobFamily = JobFamilies.Operational,
            CareerTrack = CareerTracks.Management,
            Level = 7,
            Purpose = "هدف تازه",
            DepartmentId = deptId,
            IsActive = true
        });
        Assert.Equal("سرپرست عملیات ارشد", updated.Title);
        Assert.Equal(7, updated.Level);

        var reverse = Kpi("DLY", JobProfileKpiDimensions.Timeliness, 100m);
        reverse.IsReverseScored = true;
        reverse.MinAcceptableValue = 10m;
        reverse.TargetValue = 4m;
        reverse.MaxScoreValue = 0m;
        var savedKpis = await _workspace.SetKpisAsync(created.Id, [reverse]);
        var saved = Assert.Single(savedKpis);
        Assert.True(saved.IsReverseScored);
        Assert.Equal(JobProfileKpiDimensions.Timeliness, saved.Dimension);

        reverse.Unit = "روز";
        await _workspace.SetKpisAsync(created.Id, [reverse]);
        var unitDetail = await _workspace.LoadDetailAsync(created.Id);
        var loaded = Assert.Single(unitDetail.Kpis);
        Assert.Equal("روز", loaded.Unit);
        var edited = Kpi(loaded.Code, loaded.Dimension, loaded.WeightPercent);
        edited.Id = loaded.Id;
        edited.Title = "تأخیر تازه";
        edited.Unit = loaded.Unit;
        edited.IsReverseScored = loaded.IsReverseScored;
        edited.MinAcceptableValue = loaded.MinAcceptableValue;
        edited.TargetValue = loaded.TargetValue;
        edited.MaxScoreValue = loaded.MaxScoreValue;
        var kept = Assert.Single(await _workspace.SetKpisAsync(created.Id, [edited]));
        Assert.Equal("تأخیر تازه", kept.Title);
        Assert.Equal("روز", kept.Unit);

        var incomplete = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.SetKpisAsync(created.Id,
            [
                Kpi("QTY", JobProfileKpiDimensions.Quantity, 40m),
                Kpi("QLT", JobProfileKpiDimensions.Quality, 40m)
            ]));
        Assert.Equal(JobProfileService.WeightSumMessage, incomplete.Message);

        var savedReqs = await _workspace.SetCompetencyRequirementsAsync(created.Id,
        [
            new JobProfileCompetencyDraft { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true },
            new JobProfileCompetencyDraft { CompetencyId = communication, RequiredLevel = 3, IsCritical = false }
        ]);
        Assert.Equal(2, savedReqs.Count);
        Assert.Contains(savedReqs, item => item.CompetencyId == leadership && item.RequiredLevel == 5 && item.IsCritical);
        Assert.Contains(savedReqs, item => item.CompetencyId == communication && item.RequiredLevel == 3 && !item.IsCritical);

        var outOfRange = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.SetCompetencyRequirementsAsync(created.Id,
            [
                new JobProfileCompetencyDraft { CompetencyId = leadership, RequiredLevel = 6, IsCritical = true }
            ]));
        Assert.Equal(JobProfileService.InvalidRequiredLevelMessage, outOfRange.Message);

        var deactivated = await _workspace.SetActiveAsync(created.Id, false);
        Assert.False(deactivated.IsActive);
        var snapshot = await _workspace.LoadListAsync(new JobProfileListFilter { Status = JobProfileUiLabels.InactiveFilter });
        Assert.Equal("سرپرست عملیات ارشد", Assert.Single(snapshot.Profiles).Title);

        var detail = await _workspace.LoadDetailAsync(created.Id);
        Assert.True(Assert.Single(detail.Kpis).IsReverseScored);
        Assert.Equal("معکوس — کمتر بهتر است", detail.Kpis[0].ScoringLabel);
        Assert.Equal(2, detail.Competencies.Count);
        Assert.Contains(detail.Competencies, item => item.IsCritical && item.RequiredLevel == 5);
    }

    [Fact]
    public async Task EmptyCatalog_ReportsEmptySnapshot()
    {
        var snapshot = await _workspace.LoadListAsync();
        Assert.True(snapshot.CatalogIsEmpty);
        Assert.Equal(0, snapshot.Metrics.Total);
        Assert.Equal(0m, snapshot.Metrics.CoveragePercent);
        Assert.Empty(snapshot.Profiles);
        Assert.Contains(snapshot.Departments, item => item.IsAll);
        Assert.Equal(JobFamilies.All.Length + 1, snapshot.JobFamilies.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task Writes_RequirePeopleManagement_AndReadsRejectSignedOut(string? role)
    {
        var created = await _workspace.CreateAsync(Draft("JP-AUTH", "مجوز"));

        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.CreateAsync(Draft("JP-NO", "ممنوع")));
        var update = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.UpdateAsync(Draft("JP-AUTH", "مجوز", id: created.Id)));
        var toggle = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.SetActiveAsync(created.Id, false));
        var kpis = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.SetKpisAsync(created.Id, [Kpi("ONLY", JobProfileKpiDimensions.Quantity, 100m)]));
        var reqs = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.SetCompetencyRequirementsAsync(created.Id, Array.Empty<JobProfileCompetencyDraft>()));

        if (role == null)
        {
            Assert.Equal(SignInRequired, create.Message);
            Assert.Equal(SignInRequired, update.Message);
            Assert.Equal(SignInRequired, toggle.Message);
            Assert.Equal(SignInRequired, kpis.Message);
            Assert.Equal(SignInRequired, reqs.Message);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadListAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadDetailAsync(created.Id));
        }
        else
        {
            Assert.Equal(PeopleDenied, create.Message);
            Assert.Equal(PeopleDenied, update.Message);
            Assert.Equal(PeopleDenied, toggle.Message);
            Assert.Equal(PeopleDenied, kpis.Message);
            Assert.Equal(PeopleDenied, reqs.Message);
            var snapshot = await _workspace.LoadListAsync();
            Assert.False(snapshot.CanManage);
            Assert.Equal("مجوز", Assert.Single(snapshot.Profiles).Title);
            Assert.False(snapshot.Profiles[0].CanManage);
            var detail = await _workspace.LoadDetailAsync(created.Id);
            Assert.False(detail.CanManage);
        }
    }

    [Fact]
    public async Task Admin_CanManageJobProfiles()
    {
        SignIn(AppRoles.Admin);
        var created = await _workspace.CreateAsync(Draft("JP-ADM", "نقش مدیر"));
        var snapshot = await _workspace.LoadListAsync();
        Assert.True(snapshot.CanManage);
        Assert.Equal("JP-ADM", Assert.Single(snapshot.Profiles).Code);
        Assert.True((await _workspace.LoadDetailAsync(created.Id)).CanManage);
    }

    [Fact]
    public void Constructor_RejectsNullFactory()
        => Assert.Throws<ArgumentNullException>(() => new JobProfilesWorkspaceService(null!));

    private static JobProfileFormDraft Draft(
        string code,
        string title,
        string family = JobFamilies.Technical,
        short? departmentId = null,
        string? purpose = "هدف",
        Guid? id = null)
        => new()
        {
            Id = id ?? Guid.Empty,
            Code = code,
            Title = title,
            JobFamily = family,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            Purpose = purpose,
            DepartmentId = departmentId,
            IsActive = true
        };

    private static JobProfileKpiDraft Kpi(string code, string dimension, decimal weight)
        => new()
        {
            Code = code,
            Title = code,
            Dimension = dimension,
            WeightPercent = weight,
            TargetValue = 80m,
            MinAcceptableValue = 50m,
            MaxScoreValue = 100m,
            MissingDataPolicy = JobProfileMissingDataPolicies.Zero,
            DataSource = "سامانه"
        };

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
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
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "job-profile-ui-test"
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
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

        var seq = ++_seq;
        var emp = SqlitePersonnelStore.NewEmployee($"410000{seq:D4}", $"jobprofile-ui-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
