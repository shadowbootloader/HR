using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Job profile catalog, 4D KPI scoring, competency gates, assignment history, coverage, and authorization.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class JobProfileServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private JobProfileService _profiles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _profiles = new JobProfileService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task CreateUpdateGetListAndSetActive_RoundTrip()
    {
        var deptId = await SeedDepartmentAsync("فنی");
        var created = await _profiles.CreateJobProfileAsync(SampleProfile("  JP-ENG  ", "  مهندس نرم‌افزار  ", deptId));

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal("JP-ENG", created.Code);
        Assert.Equal("مهندس نرم‌افزار", created.Title);
        Assert.Equal(JobFamilies.Technical, created.JobFamily);
        Assert.Equal(CareerTracks.Specialist, created.CareerTrack);
        Assert.Equal(4, created.Level);
        Assert.Equal(deptId, created.DepartmentId);
        Assert.True(created.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(created.CreatedBy));

        var loaded = await _profiles.GetByCodeAsync("JP-ENG");
        Assert.NotNull(loaded);
        Assert.Equal(created.Id, loaded!.Id);

        var listed = Assert.Single(await _profiles.ListAsync());
        Assert.Equal(created.Id, listed.Id);

        var updated = await _profiles.UpdateJobProfileAsync(new JobProfileRecord
        {
            Id = created.Id,
            Code = "JP-ENG",
            Title = "مهندس ارشد",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Project,
            Level = 6,
            Purpose = "تحویل قابلیت",
            Responsibilities = "طراحی و پیاده‌سازی",
            AuthorityLimits = "بدون تعهد مالی",
            DepartmentId = deptId,
            IsActive = true
        });
        Assert.Equal("مهندس ارشد", updated.Title);
        Assert.Equal(CareerTracks.Project, updated.CareerTrack);
        Assert.Equal(6, updated.Level);
        Assert.NotNull(updated.UpdatedAt);

        var deactivated = await _profiles.SetActiveAsync(created.Id, false);
        Assert.False(deactivated.IsActive);
        Assert.Empty(await _profiles.ListAsync());
        Assert.Single(await _profiles.ListAsync(includeInactive: true));
    }

    [Fact]
    public async Task CreateAndUpdate_RejectDuplicateCode_AndInvalidFamilyTrackLevel()
    {
        await _profiles.CreateJobProfileAsync(SampleProfile("JP-A", "شغل الف"));
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.CreateJobProfileAsync(SampleProfile(" JP-A ", "تکراری")));
        Assert.Equal(JobProfileService.DuplicateCodeMessage, duplicate.Message);

        var second = await _profiles.CreateJobProfileAsync(SampleProfile("JP-B", "شغل ب"));
        var updateClash = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.UpdateJobProfileAsync(new JobProfileRecord
            {
                Id = second.Id,
                Code = "JP-A",
                Title = "شغل ب",
                JobFamily = JobFamilies.Technical,
                CareerTrack = CareerTracks.Specialist,
                Level = 3,
                IsActive = true
            }));
        Assert.Equal(JobProfileService.DuplicateCodeMessage, updateClash.Message);

        var emptyTitle = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.CreateJobProfileAsync(SampleProfile("JP-C", "   ")));
        Assert.Equal(JobProfileService.MissingTitleMessage, emptyTitle.Message);

        var badFamily = SampleProfile("JP-D", "خانواده بد");
        badFamily.JobFamily = "Unknown";
        Assert.Equal(JobProfileService.InvalidJobFamilyMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() => _profiles.CreateJobProfileAsync(badFamily))).Message);

        var badTrack = SampleProfile("JP-E", "مسیر بد");
        badTrack.CareerTrack = "Ops";
        Assert.Equal(JobProfileService.InvalidCareerTrackMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() => _profiles.CreateJobProfileAsync(badTrack))).Message);

        var badLevel = SampleProfile("JP-F", "سطح بد");
        badLevel.Level = 0;
        Assert.Equal(JobProfileService.InvalidLevelMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() => _profiles.CreateJobProfileAsync(badLevel))).Message);

        badLevel.Level = 11;
        Assert.Equal(JobProfileService.InvalidLevelMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() => _profiles.CreateJobProfileAsync(badLevel))).Message);

        var missingDept = SampleProfile("JP-G", "واحد ناموجود");
        missingDept.DepartmentId = 999;
        Assert.Equal(JobProfileService.MissingDepartmentMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() => _profiles.CreateJobProfileAsync(missingDept))).Message);
    }

    [Fact]
    public async Task SetKpisAsync_RequiresWeightSum100_AllowsEmpty_AndRejectsDuplicateOrInvalidDimension()
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-KPI", "شاخص"));

        var empty = await _profiles.SetKpisAsync(profile.Id, Array.Empty<JobProfileKpiRecord>());
        Assert.Empty(empty);

        var incomplete = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.SetKpisAsync(profile.Id, new[]
            {
                SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 40m),
                SampleKpi("QLT", JobProfileKpiDimensions.Quality, 40m)
            }));
        Assert.Equal(JobProfileService.WeightSumMessage, incomplete.Message);

        var negative = SampleKpi("QTY", JobProfileKpiDimensions.Quantity, -1m);
        Assert.Equal(JobProfileService.NegativeWeightMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _profiles.SetKpisAsync(profile.Id, new[] { negative }))).Message);

        var badDim = SampleKpi("QTY", "Speed", 100m);
        Assert.Equal(JobProfileService.InvalidDimensionMessage,
            (await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _profiles.SetKpisAsync(profile.Id, new[] { badDim }))).Message);

        var dup = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.SetKpisAsync(profile.Id, new[]
            {
                SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 50m),
                SampleKpi("qty", JobProfileKpiDimensions.Quality, 50m)
            }));
        Assert.Equal(JobProfileService.DuplicateKpiCodeMessage, dup.Message);

        var saved = await _profiles.SetKpisAsync(profile.Id, FourDimensionKpis());
        Assert.Equal(4, saved.Count);
        Assert.Equal(100m, saved.Sum(item => item.WeightPercent));

        var replaced = await _profiles.SetKpisAsync(profile.Id, new[]
        {
            SampleKpi("ONLY", JobProfileKpiDimensions.OrganizationalImpact, 100m)
        });
        Assert.Equal("ONLY", Assert.Single(replaced).Code);

        var loaded = await _profiles.GetByCodeAsync("JP-KPI");
        Assert.Equal("ONLY", Assert.Single(loaded!.Kpis).Code);
    }

    [Fact]
    public async Task SetKpisAsync_KeepsUnitWhenAnUnrelatedKpiFieldChanges()
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-UNIT", "واحد شاخص"));
        var kpi = SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 100m);
        kpi.Unit = "عدد";
        await _profiles.SetKpisAsync(profile.Id, new[] { kpi });

        var loaded = await _profiles.GetByCodeAsync("JP-UNIT");
        var current = Assert.Single(loaded!.Kpis);
        Assert.Equal("عدد", current.Unit);

        current.Title = "عنوان تازه";
        var saved = await _profiles.SetKpisAsync(profile.Id, new[] { current });
        Assert.Equal("عدد", Assert.Single(saved).Unit);

        var tooLong = SampleKpi("QLT", JobProfileKpiDimensions.Quality, 100m);
        tooLong.Unit = new string('و', JobProfileService.MaxUnitLength + 1);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.SetKpisAsync(profile.Id, new[] { tooLong }));
        Assert.Equal(JobProfileService.UnitTooLongMessage, error.Message);
    }

    [Fact]
    public void EvaluateKpiScore_NormalReverseMixedWeightsClampAndMissingPolicies()
    {
        var quantity = SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 40m);
        quantity.MinAcceptableValue = 50m;
        quantity.TargetValue = 80m;
        quantity.MaxScoreValue = 100m;

        var quality = SampleKpi("QLT", JobProfileKpiDimensions.Quality, 30m);
        quality.MinAcceptableValue = 60m;
        quality.TargetValue = 90m;
        quality.MaxScoreValue = 100m;

        var delay = SampleKpi("DLY", JobProfileKpiDimensions.Timeliness, 20m);
        delay.IsReverseScored = true;
        delay.MinAcceptableValue = 10m;
        delay.TargetValue = 2m;
        delay.MaxScoreValue = 0m;

        var impact = SampleKpi("IMP", JobProfileKpiDimensions.OrganizationalImpact, 10m);
        impact.MinAcceptableValue = 0m;
        impact.TargetValue = 5m;
        impact.MaxScoreValue = 10m;

        Assert.Equal(0m, JobProfileService.NormalizeKpiScore(quantity, 50m));
        Assert.Equal(0m, JobProfileService.NormalizeKpiScore(quantity, 40m));
        Assert.Equal(50m, JobProfileService.NormalizeKpiScore(quantity, 65m));
        Assert.Equal(100m, JobProfileService.NormalizeKpiScore(quantity, 80m));
        Assert.Equal(100m, JobProfileService.NormalizeKpiScore(quantity, 100m));
        Assert.Equal(100m, JobProfileService.NormalizeKpiScore(quantity, 140m));

        Assert.Equal(100m, JobProfileService.NormalizeKpiScore(delay, 0m));
        Assert.Equal(100m, JobProfileService.NormalizeKpiScore(delay, 2m));
        Assert.Equal(50m, JobProfileService.NormalizeKpiScore(delay, 6m));
        Assert.Equal(0m, JobProfileService.NormalizeKpiScore(delay, 10m));
        Assert.Equal(0m, JobProfileService.NormalizeKpiScore(delay, 20m));

        var collapsed = SampleKpi("STEP", JobProfileKpiDimensions.Quantity, 100m);
        collapsed.MinAcceptableValue = 10m;
        collapsed.TargetValue = 10m;
        collapsed.MaxScoreValue = 10m;
        Assert.Equal(0m, JobProfileService.NormalizeKpiScore(collapsed, 9m));
        Assert.Equal(100m, JobProfileService.NormalizeKpiScore(collapsed, 10m));

        var mixed = _profiles.EvaluateKpiScore(
            new[] { quantity, quality, delay, impact },
            new Dictionary<string, decimal>
            {
                ["QTY"] = 65m,
                ["QLT"] = 90m,
                ["DLY"] = 6m,
                ["IMP"] = 5m
            });
        // 0.40*50 + 0.30*100 + 0.20*50 + 0.10*100 = 20 + 30 + 10 + 10 = 70
        Assert.Equal(70m, mixed.WeightedScore);
        Assert.True(mixed.IsComplete);
        Assert.Empty(mixed.MissingKpiCodes);

        var qtyFull = SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 70m);
        qtyFull.MinAcceptableValue = 50m;
        qtyFull.TargetValue = 80m;
        qtyFull.MaxScoreValue = 100m;
        var qltFull = SampleKpi("QLT", JobProfileKpiDimensions.Quality, 30m);
        qltFull.MinAcceptableValue = 60m;
        qltFull.TargetValue = 90m;
        qltFull.MaxScoreValue = 100m;
        qltFull.MissingDataPolicy = JobProfileMissingDataPolicies.Zero;

        var zeroPolicy = _profiles.EvaluateKpiScore(
            new[] { qtyFull, qltFull },
            new Dictionary<string, decimal> { ["QTY"] = 80m });
        Assert.Equal(new[] { "QLT" }, zeroPolicy.MissingKpiCodes.ToArray());
        Assert.Equal(70m, zeroPolicy.WeightedScore);
        Assert.False(zeroPolicy.Items.Single(item => item.Code == "QLT").ActualValue.HasValue);

        qltFull.MissingDataPolicy = JobProfileMissingDataPolicies.Skip;
        var skipPolicy = _profiles.EvaluateKpiScore(
            new[] { qtyFull, qltFull },
            new Dictionary<string, decimal> { ["QTY"] = 80m });
        Assert.Equal(100m, skipPolicy.WeightedScore);
        Assert.False(skipPolicy.Items.Single(item => item.Code == "QLT").IncludedInTotal);

        qltFull.MissingDataPolicy = JobProfileMissingDataPolicies.Fail;
        var failPolicy = _profiles.EvaluateKpiScore(
            new[] { qtyFull, qltFull },
            new Dictionary<string, decimal> { ["QTY"] = 80m });
        Assert.Equal(0m, failPolicy.WeightedScore);
        Assert.False(failPolicy.IsComplete);
        Assert.Contains("QLT", failPolicy.MissingKpiCodes);
    }

    [Fact]
    public async Task SetCompetencyRequirementsAsync_ValidatesScaleExistenceDuplicatesAndPersistsCritical()
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-CMP", "شایستگی شغل"));
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var communication = await SeedCompetencyAsync("communication", "ارتباطات");

        var badLevel = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
            {
                new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 0, IsCritical = true }
            }));
        Assert.Equal(JobProfileService.InvalidRequiredLevelMessage, badLevel.Message);

        var tooHigh = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
            {
                new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 6 }
            }));
        Assert.Equal(JobProfileService.InvalidRequiredLevelMessage, tooHigh.Message);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
            {
                new JobProfileCompetencyRecord { CompetencyId = Guid.NewGuid(), RequiredLevel = 3 }
            }));
        Assert.Equal(JobProfileService.MissingCompetencyMessage, missing.Message);

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
            {
                new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 3 },
                new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 4 }
            }));
        Assert.Equal(JobProfileService.DuplicateCompetencyMessage, duplicate.Message);

        var saved = await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 4, IsCritical = true },
            new JobProfileCompetencyRecord { CompetencyId = communication, RequiredLevel = 3, IsCritical = false }
        });
        Assert.Equal(2, saved.Count);
        var lead = Assert.Single(saved, item => item.CompetencyId == leadership);
        Assert.Equal(4, lead.RequiredLevel);
        Assert.True(lead.IsCritical);
        Assert.Equal("leadership", lead.CompetencyCode);

        var loaded = await _profiles.GetByCodeAsync("JP-CMP");
        Assert.True(loaded!.CompetencyRequirements.Single(item => item.CompetencyId == leadership).IsCritical);
        Assert.False(loaded.CompetencyRequirements.Single(item => item.CompetencyId == communication).IsCritical);
    }

    [Fact]
    public async Task AssignEmployeeJobProfileAsync_ClosesPriorPrimary_AndGetActiveReturnsProfile()
    {
        var employeeId = await SeedEmployeeAsync("نیما", "کاظمی");
        var first = await _profiles.CreateJobProfileAsync(SampleProfile("JP-1", "نقش اول"));
        var second = await _profiles.CreateJobProfileAsync(SampleProfile("JP-2", "نقش دوم"));
        await _profiles.SetKpisAsync(second.Id, FourDimensionKpis());
        var competencyId = await SeedCompetencyAsync("planning", "برنامه‌ریزی");
        await _profiles.SetCompetencyRequirementsAsync(second.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyId, RequiredLevel = 3, IsCritical = true }
        });

        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var firstAssign = await _profiles.AssignEmployeeJobProfileAsync(employeeId, first.Id, start, isPrimary: true);
        Assert.True(firstAssign.IsPrimary);
        Assert.Null(firstAssign.EffectiveTo);

        var switchAt = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var secondAssign = await _profiles.AssignEmployeeJobProfileAsync(employeeId, second.Id, switchAt, isPrimary: true);
        Assert.Equal(second.Id, secondAssign.JobProfileId);

        await using (var db = _store.Open())
        {
            var prior = await db.EmployeeJobAssignments.SingleAsync(item => item.Id == firstAssign.Id);
            Assert.Equal(switchAt, prior.EffectiveTo);
            Assert.True(prior.IsPrimary);
        }

        var active = await _profiles.GetEmployeeActiveJobProfileAsync(employeeId, switchAt);
        Assert.NotNull(active);
        Assert.Equal(second.Id, active!.JobProfileId);
        Assert.Equal("JP-2", active.JobProfile!.Code);
        Assert.Equal(4, active.JobProfile.Kpis.Count);
        Assert.True(Assert.Single(active.JobProfile.CompetencyRequirements).IsCritical);

        var beforeSwitch = await _profiles.GetEmployeeActiveJobProfileAsync(employeeId, start.AddDays(10));
        Assert.Equal(first.Id, beforeSwitch!.JobProfileId);

        var inactive = await _profiles.CreateJobProfileAsync(SampleProfile("JP-OFF", "غیرفعال"));
        await _profiles.SetActiveAsync(inactive.Id, false);
        var inactiveAssign = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _profiles.AssignEmployeeJobProfileAsync(employeeId, inactive.Id, switchAt.AddDays(1), isPrimary: false));
        Assert.Equal(JobProfileService.InactiveProfileMessage, inactiveAssign.Message);
    }

    [Fact]
    public async Task GetJobProfileCoverageAsync_CountsActiveAssignedEmployeesOnly()
    {
        var assigned = await SeedEmployeeAsync("پوشش", "شده");
        var unassigned = await SeedEmployeeAsync("بدون", "نقش");
        var deleted = await SeedEmployeeAsync("حذف", "شده");
        var inactiveProfileEmployee = await SeedEmployeeAsync("نقش", "خاموش");

        var activeProfile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-COV", "پوشش"));
        var inactiveProfile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-OLD", "قدیمی"));
        var from = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await _profiles.AssignEmployeeJobProfileAsync(assigned, activeProfile.Id, from, isPrimary: true);
        await _profiles.AssignEmployeeJobProfileAsync(deleted, activeProfile.Id, from, isPrimary: true);
        await _profiles.AssignEmployeeJobProfileAsync(inactiveProfileEmployee, inactiveProfile.Id, from, isPrimary: true);
        await _profiles.SetActiveAsync(inactiveProfile.Id, false);
        await MarkDeletedAsync(deleted);

        var coverage = await _profiles.GetJobProfileCoverageAsync();
        Assert.Equal(3, coverage.ActiveEmployeeCount);
        Assert.Equal(1, coverage.CoveredEmployeeCount);
        Assert.Equal(2, coverage.UncoveredEmployeeCount);
        Assert.Equal(33.33m, coverage.CoveragePercent);
        Assert.NotEqual(Guid.Empty, unassigned);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task Writes_RequirePeopleManagement_AndReadsRejectSignedOut(string? role)
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-AUTH", "مجوز"));
        var employeeId = await SeedEmployeeAsync("مجوز", "خواندن");

        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _profiles.CreateJobProfileAsync(SampleProfile("JP-NO", "ممنوع")));
        var update = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _profiles.UpdateJobProfileAsync(profile));
        var setActive = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _profiles.SetActiveAsync(profile.Id, false));
        var setKpis = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _profiles.SetKpisAsync(profile.Id, FourDimensionKpis()));
        var setReqs = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _profiles.SetCompetencyRequirementsAsync(profile.Id, Array.Empty<JobProfileCompetencyRecord>()));
        var assign = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _profiles.AssignEmployeeJobProfileAsync(employeeId, profile.Id, DateTime.UtcNow, true));

        if (role == null)
        {
            Assert.Equal(SignInRequired, create.Message);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _profiles.ListAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _profiles.GetByCodeAsync("JP-AUTH"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _profiles.GetEmployeeActiveJobProfileAsync(employeeId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _profiles.GetJobProfileCoverageAsync());
        }
        else
        {
            Assert.Equal(PeopleDenied, create.Message);
            Assert.Equal(PeopleDenied, update.Message);
            Assert.Equal(PeopleDenied, setActive.Message);
            Assert.Equal(PeopleDenied, setKpis.Message);
            Assert.Equal(PeopleDenied, setReqs.Message);
            Assert.Equal(PeopleDenied, assign.Message);
            Assert.Single(await _profiles.ListAsync());
            Assert.NotNull(await _profiles.GetByCodeAsync("JP-AUTH"));
            Assert.Equal(1, (await _profiles.GetJobProfileCoverageAsync()).ActiveEmployeeCount);
        }
    }

    [Fact]
    public async Task GetEmployeeActiveJobProfileAsync_SelfScopedUserReadsOwnAssignmentOnly()
    {
        var ownId = await SeedEmployeeAsync("خود", "کاربر");
        var otherId = await SeedEmployeeAsync("دیگر", "کارمند");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-SELF", "نقش خود"));
        await _profiles.AssignEmployeeJobProfileAsync(ownId, profile.Id, DateTime.UtcNow.AddDays(-1), true);
        await _profiles.AssignEmployeeJobProfileAsync(otherId, profile.Id, DateTime.UtcNow.AddDays(-1), true);

        AuthSession.SignIn(new CurrentUser
        {
            Username = "self-user",
            DisplayName = "کاربر خود",
            EmployeeId = ownId,
            Roles = Array.Empty<string>()
        });

        var own = await _profiles.GetEmployeeActiveJobProfileAsync(ownId);
        Assert.Equal(profile.Id, own!.JobProfileId);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _profiles.GetEmployeeActiveJobProfileAsync(otherId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _profiles.GetJobProfileCoverageAsync());
    }

    private static JobProfileRecord SampleProfile(
        string code,
        string title,
        short? departmentId = null,
        Guid? id = null)
        => new()
        {
            Id = id ?? Guid.Empty,
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            Purpose = "هدف",
            DepartmentId = departmentId,
            IsActive = true
        };

    private static JobProfileKpiRecord SampleKpi(string code, string dimension, decimal weight)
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

    private static JobProfileKpiRecord[] FourDimensionKpis()
        =>
        [
            SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 40m),
            SampleKpi("QLT", JobProfileKpiDimensions.Quality, 30m),
            SampleKpi("TIM", JobProfileKpiDimensions.Timeliness, 20m),
            SampleKpi("IMP", JobProfileKpiDimensions.OrganizationalImpact, 10m)
        ];

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, bool isDeleted = false)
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
        var emp = SqlitePersonnelStore.NewEmployee($"310000{seq:D4}", $"jobprofile-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        emp.IsDeleted = isDeleted;
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task MarkDeletedAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var employee = await db.Employees.SingleAsync(item => item.EmployeeId == employeeId);
        employee.IsDeleted = true;
        await db.SaveChangesAsync();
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
            CreatedBy = "job-profile-test"
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
