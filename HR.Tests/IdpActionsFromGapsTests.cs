using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class IdpActionsFromGapsTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private CareerDevelopmentWorkspaceService _workspace = null!;
    private GovernanceAndIdpService _governance = null!;
    private RecommendationsWorkspaceService _recommendations = null!;
    private JobProfileService _profiles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _workspace = new CareerDevelopmentWorkspaceService(factory);
        _governance = new GovernanceAndIdpService(factory);
        _recommendations = new RecommendationsWorkspaceService(factory);
        _profiles = new JobProfileService(factory);
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task Prefill_UsesAssessedGapScoresAndLeavesLevelsUnset()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3, includeUnassessed: true);

        var gaps = await _workspace.LoadEmployeeCompetencyGapsAsync(seeded.EmployeeId);
        var gap = Assert.Single(gaps);
        Assert.Equal(seeded.LeadershipId, gap.CompetencyId);
        Assert.Equal("leadership", gap.CompetencyCode);
        Assert.Equal(50, gap.ActualScore);
        Assert.Equal(80, gap.RequiredScore);
        Assert.Equal(30, gap.Gap);

        var prefill = CareerDevelopmentWorkspaceService.PrefillActionFromGap(seeded.PlanId, seeded.EmployeeId, gap);
        Assert.Equal(seeded.LeadershipId, prefill.CompetencyId);
        Assert.Equal(0, prefill.CurrentLevel);
        Assert.Equal(0, prefill.TargetLevel);
        Assert.Contains("رهبری", prefill.Description, StringComparison.Ordinal);
        Assert.Contains(RecommendationUiLabels.FormatScore(50), prefill.Description, StringComparison.Ordinal);
        Assert.Contains(RecommendationUiLabels.FormatScore(80), prefill.Description, StringComparison.Ordinal);
        Assert.Contains(RecommendationUiLabels.FormatScore(30), prefill.Description, StringComparison.Ordinal);
        Assert.DoesNotContain(gaps, item => item.CompetencyId == seeded.CommunicationId);
        Assert.DoesNotContain(gaps, item => item.CompetencyId == seeded.UnassessedId);
    }

    [Fact]
    public async Task SaveFromGap_PersistsEditedDescriptionAndCompetencyId()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        var gap = Assert.Single(await _workspace.LoadEmployeeCompetencyGapsAsync(seeded.EmployeeId));
        var prefill = CareerDevelopmentWorkspaceService.PrefillActionFromGap(seeded.PlanId, seeded.EmployeeId, gap);
        prefill.CurrentLevel = 2;
        prefill.TargetLevel = 4;
        prefill.Description = "شرح ویرایش‌شده توسط کاربر";

        var saved = await _workspace.SaveActionItemFromGapAsync(prefill);
        Assert.False(saved.DuplicateWarning);
        Assert.NotNull(saved.Saved);
        Assert.Equal(seeded.LeadershipId, saved.Saved!.CompetencyId);
        Assert.Equal("شرح ویرایش‌شده توسط کاربر", saved.Saved.Description);
        Assert.NotEqual(CareerDevelopmentWorkspaceService.BuildGapActionDescription(gap), saved.Saved.Description);

        await using var db = _store.Open();
        var row = await db.IdpActionItems.SingleAsync(item => item.Id == saved.Saved.Id);
        Assert.Equal(seeded.LeadershipId, row.CompetencyId);
        Assert.Equal("شرح ویرایش‌شده توسط کاربر", row.Description);
        Assert.Equal(2, row.CurrentLevel);
        Assert.Equal(4, row.TargetLevel);
    }

    [Fact]
    public async Task UnassessedCompetency_IsNotOfferedAsGapFromZero()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3, includeUnassessed: true);
        var gaps = await _recommendations.LoadEmployeeCompetencyGapsAsync(seeded.EmployeeId);

        Assert.DoesNotContain(gaps, item => item.CompetencyId == seeded.UnassessedId);
        Assert.DoesNotContain(gaps, item => item.ActualScore == 0 && item.CompetencyCode == "unassessed-skill");
        Assert.All(gaps, item => Assert.True(item.ActualScore > 0 || item.Gap < item.RequiredScore));
        var leadership = Assert.Single(gaps);
        Assert.Equal(50, leadership.ActualScore);
        Assert.NotEqual(leadership.RequiredScore, leadership.Gap);
    }

    [Fact]
    public async Task DuplicateOpenAction_SamePlan_WarnsAndWritesNothingUntilConfirmed()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        var first = await SaveGapActionAsync(seeded, "اقدام اول رهبری");
        var before = await CountActionsAsync();

        var warning = await SaveGapActionResultAsync(seeded, "اقدام دوم رهبری", confirm: false);
        Assert.True(warning.DuplicateWarning);
        Assert.Null(warning.Saved);
        Assert.Contains("اقدام اول رهبری", warning.DuplicateWarningMessage, StringComparison.Ordinal);
        Assert.Equal(first.Id, warning.ExistingAction!.Id);
        Assert.Equal(before, await CountActionsAsync());

        var confirmed = await SaveGapActionResultAsync(seeded, "اقدام دوم رهبری", confirm: true);
        Assert.False(confirmed.DuplicateWarning);
        Assert.NotNull(confirmed.Saved);
        Assert.Equal(before + 1, await CountActionsAsync());
    }

    [Fact]
    public async Task DuplicateOpenAction_OtherOpenPlan_WarnsAndWritesNothingUntilConfirmed()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        await SaveGapActionAsync(seeded, "اقدام برنامه اول");
        var otherPlan = await _governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = seeded.EmployeeId,
            TargetRoleTitle = "نقش دوم",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing,
            Status = IdpStatuses.Active
        });
        var before = await CountActionsAsync();

        var warning = await _workspace.SaveActionItemFromGapAsync(new IdpActionItemInput
        {
            PlanId = otherPlan.Id,
            EmployeeId = seeded.EmployeeId,
            CompetencyId = seeded.LeadershipId,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = "اقدام برنامه دوم",
            FromCompetencyGap = true
        });
        Assert.True(warning.DuplicateWarning);
        Assert.Contains("اقدام برنامه اول", warning.DuplicateWarningMessage, StringComparison.Ordinal);
        Assert.Equal(before, await CountActionsAsync());

        var confirmed = await _workspace.SaveActionItemFromGapAsync(new IdpActionItemInput
        {
            PlanId = otherPlan.Id,
            EmployeeId = seeded.EmployeeId,
            CompetencyId = seeded.LeadershipId,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = "اقدام برنامه دوم",
            FromCompetencyGap = true,
            ConfirmDuplicate = true
        });
        Assert.NotNull(confirmed.Saved);
        Assert.Equal(otherPlan.Id, confirmed.Saved!.PlanId);
        Assert.Equal(before + 1, await CountActionsAsync());
    }

    [Fact]
    public async Task CompletedOrCancelledAction_DoesNotWarn()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        var completed = await SaveGapActionAsync(seeded, "اقدام تکمیل‌شده");
        await _governance.CompleteActionItemAsync(completed.Id, "انجام شد");

        var afterComplete = await SaveGapActionResultAsync(seeded, "اقدام پس از تکمیل");
        Assert.False(afterComplete.DuplicateWarning);
        Assert.NotNull(afterComplete.Saved);

        await _governance.AddOrUpdateActionItemAsync(new IdpActionItemInput
        {
            Id = afterComplete.Saved!.Id,
            PlanId = seeded.PlanId,
            CompetencyId = seeded.LeadershipId,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = "اقدام پس از تکمیل",
            Status = IdpActionStatuses.Cancelled
        });

        var afterCancel = await SaveGapActionResultAsync(seeded, "اقدام پس از لغو");
        Assert.False(afterCancel.DuplicateWarning);
        Assert.NotNull(afterCancel.Saved);
    }

    [Fact]
    public async Task EditExistingGapAction_DoesNotWarnAboutItself()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        var saved = await SaveGapActionAsync(seeded, "اقدام قابل ویرایش");

        var edited = await _workspace.SaveActionItemFromGapAsync(new IdpActionItemInput
        {
            Id = saved.Id,
            PlanId = seeded.PlanId,
            EmployeeId = seeded.EmployeeId,
            CompetencyId = seeded.LeadershipId,
            CurrentLevel = 3,
            TargetLevel = 5,
            ActionType = IdpActionTypes.Coaching,
            Description = "شرح ویرایش‌شده اقدام موجود",
            FromCompetencyGap = true
        });
        Assert.False(edited.DuplicateWarning);
        Assert.Equal(saved.Id, edited.Saved!.Id);
        Assert.Equal("شرح ویرایش‌شده اقدام موجود", edited.Saved.Description);
        Assert.Equal(3, edited.Saved.CurrentLevel);
    }

    [Fact]
    public async Task WithoutWritePermission_GapReadAndSaveAreRefused()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        SignIn(AppRoles.Viewer);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.LoadEmployeeCompetencyGapsAsync(seeded.EmployeeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _recommendations.LoadEmployeeCompetencyGapsAsync(seeded.EmployeeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.SaveActionItemFromGapAsync(new IdpActionItemInput
            {
                PlanId = seeded.PlanId,
                EmployeeId = seeded.EmployeeId,
                CompetencyId = seeded.LeadershipId,
                CurrentLevel = 2,
                TargetLevel = 4,
                ActionType = IdpActionTypes.Training,
                Description = "نباید ذخیره شود",
                FromCompetencyGap = true
            }));
        Assert.Equal(0, await CountActionsAsync());
    }

    [Fact]
    public async Task OutsideRecordAccess_GapReadAndSaveAreRefused()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        var otherId = await SeedEmployeeAsync("دیگر", "کاربر");
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "scoped-writer",
            DisplayName = "نویسنده محدود",
            EmployeeId = otherId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.CareerDevelopmentWrite }, lastAdminSafety: false);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.LoadEmployeeCompetencyGapsAsync(seeded.EmployeeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.SaveActionItemFromGapAsync(new IdpActionItemInput
            {
                PlanId = seeded.PlanId,
                EmployeeId = seeded.EmployeeId,
                CompetencyId = seeded.LeadershipId,
                CurrentLevel = 2,
                TargetLevel = 4,
                ActionType = IdpActionTypes.Training,
                Description = "خارج از دسترسی",
                FromCompetencyGap = true
            }));
        Assert.Equal(0, await CountActionsAsync());
    }

    [Fact]
    public async Task PlanBelongingToAnotherEmployee_IsRejected()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        var otherId = await SeedEmployeeAsync("دیگر", "برنامه");
        var otherPlan = await _governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = otherId,
            TargetRoleTitle = "نقش دیگر",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.SaveActionItemFromGapAsync(new IdpActionItemInput
            {
                PlanId = otherPlan.Id,
                EmployeeId = seeded.EmployeeId,
                CompetencyId = seeded.LeadershipId,
                CurrentLevel = 2,
                TargetLevel = 4,
                ActionType = IdpActionTypes.Training,
                Description = "برنامه متعلق به دیگری",
                FromCompetencyGap = true
            }));
        Assert.Equal(GovernanceAndIdpService.PlanEmployeeMismatchMessage, error.Message);
        Assert.Equal(0, await CountActionsAsync());
    }

    [Fact]
    public async Task ExistingAddAndEditPath_StaysUnchangedWithoutDuplicateGate()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        var first = await _workspace.SaveActionItemAsync(new IdpActionItemInput
        {
            PlanId = seeded.PlanId,
            CompetencyId = seeded.LeadershipId,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = "اقدام دستی اول"
        });
        var second = await _workspace.SaveActionItemAsync(new IdpActionItemInput
        {
            PlanId = seeded.PlanId,
            CompetencyId = seeded.LeadershipId,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Project,
            Description = "اقدام دستی دوم بدون تأیید شکاف"
        });
        Assert.NotEqual(first.Id, second.Id);

        var edited = await _workspace.SaveActionItemAsync(new IdpActionItemInput
        {
            Id = first.Id,
            PlanId = seeded.PlanId,
            CompetencyId = seeded.LeadershipId,
            CurrentLevel = 3,
            TargetLevel = 5,
            ActionType = IdpActionTypes.Mentoring,
            Description = "اقدام دستی ویرایش‌شده"
        });
        Assert.Equal(first.Id, edited.Id);
        Assert.Equal("اقدام دستی ویرایش‌شده", edited.Description);
        Assert.Equal(3, edited.CurrentLevel);
        Assert.Equal(2, await CountActionsAsync());
    }

    [Fact]
    public async Task CreatingActionFromGap_LeavesAttemptsScoresCriticalityAndReadinessUnchanged()
    {
        var seeded = await SeedEmployeeWithGapAsync(actualLead: 50, requiredLeadLevel: 4, actualComm: 90, requiredCommLevel: 3);
        await new NineBoxTalentService(_store.Factory()).RecordCriticalityAsync(new CriticalityAssessmentDraft
        {
            EmployeeId = seeded.EmployeeId,
            RoleCriticalityLevel = 4,
            KnowledgeScarcityLevel = 3,
            ReplacementRiskLevel = 2,
            Notes = "قبل از اقدام"
        });

        var before = await SnapshotScoresAsync(seeded.EmployeeId, seeded.PlanId);
        var gap = Assert.Single(await _workspace.LoadEmployeeCompetencyGapsAsync(seeded.EmployeeId));
        var prefill = CareerDevelopmentWorkspaceService.PrefillActionFromGap(seeded.PlanId, seeded.EmployeeId, gap);
        prefill.CurrentLevel = 2;
        prefill.TargetLevel = 4;
        var saved = await _workspace.SaveActionItemFromGapAsync(prefill);
        Assert.NotNull(saved.Saved);

        var after = await SnapshotScoresAsync(seeded.EmployeeId, seeded.PlanId);
        Assert.Equal(before.AttemptScores, after.AttemptScores);
        Assert.Equal(before.AnswerScores, after.AnswerScores);
        Assert.Equal(before.DimensionScores, after.DimensionScores);
        Assert.Equal(before.CriticalitySummary, after.CriticalitySummary);
        Assert.Equal(before.ReadinessLevel, after.ReadinessLevel);
        Assert.Equal(before.PlanStatus, after.PlanStatus);
    }

    private async Task<IdpActionItemDto> SaveGapActionAsync(SeededGap seeded, string description)
    {
        var result = await SaveGapActionResultAsync(seeded, description);
        Assert.False(result.DuplicateWarning);
        Assert.NotNull(result.Saved);
        return result.Saved!;
    }

    private Task<IdpActionFromGapResult> SaveGapActionResultAsync(SeededGap seeded, string description, bool confirm = false)
        => _workspace.SaveActionItemFromGapAsync(new IdpActionItemInput
        {
            PlanId = seeded.PlanId,
            EmployeeId = seeded.EmployeeId,
            CompetencyId = seeded.LeadershipId,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = description,
            FromCompetencyGap = true,
            ConfirmDuplicate = confirm
        });

    private async Task<int> CountActionsAsync()
    {
        await using var db = _store.Open();
        return await db.IdpActionItems.CountAsync();
    }

    private async Task<ScoreSnapshot> SnapshotScoresAsync(Guid employeeId, int planId)
    {
        await using var db = _store.Open();
        var attempts = await db.AssessmentAttempts.AsNoTracking()
            .Where(item => item.EmployeeId == employeeId)
            .OrderBy(item => item.AttemptId)
            .Select(item => item.AttemptId.ToString("N") + ":" + item.TotalScore + ":" + item.Status)
            .ToListAsync();
        var answers = await db.AssessmentAnswers.AsNoTracking()
            .Where(item => item.Attempt.EmployeeId == employeeId)
            .OrderBy(item => item.AnswerId)
            .Select(item => item.AnswerId.ToString("N") + ":" + item.Score)
            .ToListAsync();
        var dimensions = await db.AttemptDimensionScores.AsNoTracking()
            .Where(item => item.Attempt.EmployeeId == employeeId)
            .OrderBy(item => item.Id)
            .Select(item => item.Id.ToString("N") + ":" + item.NormalizedScore)
            .ToListAsync();
        var criticality = await db.EmployeeCriticalityAssessments.AsNoTracking()
            .Where(item => item.EmployeeId == employeeId)
            .OrderByDescending(item => item.AssessedAt)
            .Select(item => (decimal?)item.SummaryScore)
            .FirstOrDefaultAsync();
        var plan = await db.IndividualDevelopmentPlans.AsNoTracking().SingleAsync(item => item.Id == planId);
        return new ScoreSnapshot(attempts, answers, dimensions, criticality, plan.ReadinessLevel, plan.Status);
    }

    private async Task<SeededGap> SeedEmployeeWithGapAsync(
        double actualLead,
        int requiredLeadLevel,
        double actualComm,
        int requiredCommLevel,
        bool includeUnassessed = false)
    {
        var deptId = await SeedDepartmentAsync("توسعه");
        var employeeId = await SeedEmployeeAsync("نرگس", "موسوی", deptId);
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var communication = await SeedCompetencyAsync("communication", "ارتباطات");
        var unassessed = includeUnassessed
            ? await SeedCompetencyAsync("unassessed-skill", "مهارت ارزیابی‌نشده")
            : Guid.Empty;

        var assessment = await SeedTwoCompetencyAssessmentAsync("gap-eval-" + (++_seq), leadership, communication);
        await SeedAttemptAsync(assessment.AssessmentId, employeeId, 70, (assessment.Q1, actualLead), (assessment.Q2, actualComm));
        await SeedDimensionScoreAsync(employeeId, leadership, actualLead);
        await SeedDimensionScoreAsync(employeeId, communication, actualComm);

        var profile = await _profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-GAP-" + _seq,
            Title = "نقش توسعه",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            Purpose = "هدف",
            DepartmentId = deptId,
            IsActive = true
        });
        var requirements = new List<JobProfileCompetencyRecord>
        {
            new() { CompetencyId = leadership, RequiredLevel = requiredLeadLevel, IsCritical = true },
            new() { CompetencyId = communication, RequiredLevel = requiredCommLevel, IsCritical = false }
        };
        if (includeUnassessed)
            requirements.Add(new JobProfileCompetencyRecord { CompetencyId = unassessed, RequiredLevel = 4, IsCritical = false });
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, requirements);
        await _profiles.AssignEmployeeJobProfileAsync(employeeId, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);

        var plan = await _governance.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = employeeId,
            TargetRoleTitle = "سرپرست",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing,
            Status = IdpStatuses.Draft
        });

        return new SeededGap(employeeId, plan.Id, leadership, communication, unassessed);
    }

    private async Task SeedDimensionScoreAsync(Guid employeeId, Guid competencyId, double score)
    {
        await using var db = _store.Open();
        var attemptId = await db.AssessmentAttempts
            .Where(item => item.EmployeeId == employeeId)
            .OrderByDescending(item => item.SubmittedAt)
            .Select(item => item.AttemptId)
            .FirstAsync();
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = competencyId.ToString("N")[..8],
            CompetencyId = competencyId,
            RawScore = score,
            MaxScore = 100,
            NormalizedScore = score
        });
        await db.SaveChangesAsync();
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short? departmentId = null)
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
        var emp = SqlitePersonnelStore.NewEmployee($"510000{seq:D4}", $"gap-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        if (departmentId.HasValue)
        {
            db.EmployeeSupplements.Add(new EmployeeSupplement
            {
                EmployeeSupplementId = Guid.NewGuid(),
                EmployeeId = emp.EmployeeId,
                PositionTitle = "کارشناس",
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2024, 1, 1),
                Salary = 10000000m,
                PersonnelCode = $"G-{seq:D5}",
                DepartmentId = departmentId
            });
        }

        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "توسعه فردی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<(Guid AssessmentId, Guid Q1, Guid Q2)> SeedTwoCompetencyAssessmentAsync(
        string code,
        Guid firstCompetencyId,
        Guid secondCompetencyId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var q1 = Guid.NewGuid();
        var q2 = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = code,
            Category = "تخصصی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = new List<AssessmentDimension>
            {
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = firstCompetencyId, Key = "c1", Title = "یک", Weight = 1 },
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = secondCompetencyId, Key = "c2", Title = "دو", Weight = 1 }
            },
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = q1, AssessmentId = assessmentId, Code = "Q1", SortOrder = 1, QuestionType = "slider", Text = "یک", CountsTowardTotal = true, Weight = 1, DimensionKey = "c1" },
                new() { QuestionId = q2, AssessmentId = assessmentId, Code = "Q2", SortOrder = 2, QuestionType = "slider", Text = "دو", CountsTowardTotal = true, Weight = 1, DimensionKey = "c2" }
            }
        });
        await db.SaveChangesAsync();
        return (assessmentId, q1, q2);
    }

    private async Task SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        double totalScore,
        params (Guid QuestionId, double Score)[] answers)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        var attempt = new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-15),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = totalScore
        };
        foreach (var (questionId, score) in answers)
        {
            attempt.Answers.Add(new AssessmentAnswer
            {
                AnswerId = Guid.NewGuid(),
                AttemptId = attemptId,
                QuestionId = questionId,
                Score = score
            });
        }

        db.AssessmentAttempts.Add(attempt);
        await db.SaveChangesAsync();
    }

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private sealed record SeededGap(Guid EmployeeId, int PlanId, Guid LeadershipId, Guid CommunicationId, Guid UnassessedId);

    private sealed record ScoreSnapshot(
        IReadOnlyList<string> AttemptScores,
        IReadOnlyList<string> AnswerScores,
        IReadOnlyList<string> DimensionScores,
        decimal? CriticalitySummary,
        string ReadinessLevel,
        string PlanStatus);
}
