using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class RecommendationsWorkspaceServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private RecommendationsWorkspaceService _workspace = null!;
    private JobProfileService _profiles = null!;
    private NineBoxTalentService _talent = null!;
    private EvaluationCycleService _cycles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _workspace = new RecommendationsWorkspaceService(factory);
        _profiles = new JobProfileService(factory);
        _talent = new NineBoxTalentService(factory);
        _cycles = new EvaluationCycleService(factory);
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Labels_MapRequiredLevelScoreToneAndPersianDigits()
    {
        Assert.Equal(80.0, RecommendationUiLabels.RequiredScoreFromLevel(4));
        Assert.Equal(20.0, RecommendationUiLabels.RequiredScoreFromLevel(1));
        Assert.Equal("۱۲", RecommendationUiLabels.ToPersianDigits(12));
        Assert.Contains("۸۳", RecommendationUiLabels.FormatScore(83.33));
        Assert.EndsWith("٪", RecommendationUiLabels.FormatScore(83.33));
        Assert.Equal("تطبیق کامل با الزامات", RecommendationUiLabels.MatchRationale(true, 90, 0));
        Assert.Equal("شکاف شایستگی اولویت‌دار", RecommendationUiLabels.MatchRationale(false, 40, 2));
        Assert.Equal("#00E5D4", RecommendationUiLabels.MatchTone(true, 90).Foreground);
        Assert.Equal(RecommendationUiLabels.RetentionKind, RecommendationUiLabels.RetentionKind);
        Assert.Throws<ArgumentNullException>(() => new RecommendationsWorkspaceService(null!));
    }

    [Fact]
    public async Task EmptyWorkspace_ReportsEmptyTargetsWithoutInventingMatches()
    {
        var snapshot = await _workspace.LoadWorkspaceAsync();
        Assert.True(snapshot.TargetsAreEmpty);
        Assert.True(snapshot.MatchesAreEmpty);
        Assert.Empty(snapshot.Matches);
        Assert.Empty(snapshot.JobProfiles);
        Assert.Empty(snapshot.Projects);
        Assert.Equal(0, snapshot.Metrics.MatchSuggestions);
        Assert.Contains("نقش یا پروژه", snapshot.MatchEmptyTitle);
        Assert.True(snapshot.CanViewTalent);
        Assert.Contains("پیشنهاد نگهداری", snapshot.TalentEmptyTitle);
        Assert.Equal(RecommendationUiLabels.AdvisoryDisclaimer, snapshot.GovernanceDisclaimer);
    }

    [Fact]
    public async Task JobProfileMatching_RanksCriticalCoverageThenScoreAndHonorsFilters()
    {
        var deptA = await SeedDepartmentAsync("مهندسی");
        var deptB = await SeedDepartmentAsync("مالی");
        var strong = await SeedEmployeeAsync("آوا", "قوی", deptA);
        var gap = await SeedEmployeeAsync("بابک", "شکاف", deptA);
        var otherDept = await SeedEmployeeAsync("سیما", "مالی", deptB);
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var communication = await SeedCompetencyAsync("communication", "ارتباطات");
        var (assessmentId, qLead, qComm) = await SeedTwoCompetencyAssessmentAsync("job-fit-eval", leadership, communication);
        var now = new DateTime(2026, 4, 1, 9, 0, 0, DateTimeKind.Utc);
        await SeedAttemptAsync(assessmentId, strong, now, 88, (qLead, 90), (qComm, 85));
        await SeedAttemptAsync(assessmentId, gap, now, 70, (qLead, 50), (qComm, 90));
        await SeedAttemptAsync(assessmentId, otherDept, now, 92, (qLead, 95), (qComm, 90));

        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-LEAD", "سرپرست فنی", deptA));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 4, IsCritical = true },
            new JobProfileCompetencyRecord { CompetencyId = communication, RequiredLevel = 3, IsCritical = false }
        });
        await _profiles.AssignEmployeeJobProfileAsync(strong, profile.Id, now, isPrimary: true);

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            TargetKind = RecommendationUiLabels.JobProfileTarget,
            JobProfileId = profile.Id
        });

        Assert.False(snapshot.TargetsAreEmpty);
        Assert.Equal(profile.Id, snapshot.SelectedJobProfileId);
        Assert.Equal(3, snapshot.Matches.Count);
        Assert.Equal(new[] { otherDept, strong, gap }, snapshot.Matches.Select(item => item.EmployeeId).ToArray());

        var assigned = snapshot.Matches.Single(item => item.EmployeeId == strong);
        Assert.True(assigned.MeetsAllMandatory);
        Assert.True(assigned.IsAlreadyAssigned);
        Assert.Equal(88.33, assigned.MatchScore);
        var first = assigned;
        Assert.Contains("رهبری", first.MatchedCompetencies);
        Assert.Empty(first.GapCompetencies);
        Assert.Contains("تطبیق کامل", first.RationaleLabel);
        Assert.Contains(first.NextSteps, step => step.Contains("تصمیم", StringComparison.Ordinal));

        var weak = snapshot.Matches.Single(item => item.EmployeeId == gap);
        Assert.False(weak.MeetsAllMandatory);
        Assert.Contains("رهبری", weak.GapCompetencies);
        var leadGap = Assert.Single(weak.Breakdowns, item => item.CompetencyCode == "leadership");
        Assert.Equal(80.0, leadGap.RequiredScore);
        Assert.Equal(50.0, leadGap.ActualScore);
        Assert.False(leadGap.IsMet);

        var department = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            TargetKind = RecommendationUiLabels.JobProfileTarget,
            JobProfileId = profile.Id,
            DepartmentId = deptB
        });
        Assert.Equal(otherDept, Assert.Single(department.Matches).EmployeeId);

        var search = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            TargetKind = RecommendationUiLabels.JobProfileTarget,
            JobProfileId = profile.Id,
            SearchText = "شکاف"
        });
        Assert.Equal(gap, Assert.Single(search.Matches).EmployeeId);

        var detail = await _workspace.LoadCandidateDetailAsync(strong, new RecommendationsWorkspaceFilter
        {
            JobProfileId = profile.Id
        });
        Assert.NotNull(detail);
        Assert.Equal(2, detail!.Breakdowns.Count);
        Assert.True(snapshot.Metrics.MatchSuggestions >= 2);
        Assert.True(snapshot.Metrics.PriorityCompetencyGaps >= 1);
    }

    [Fact]
    public async Task ProjectRoleMatching_UsesAnalyticsRankingAndEmptyRoleState()
    {
        var deptId = await SeedDepartmentAsync("پروژه");
        var member = await SeedEmployeeAsync("عضو", "فعال", deptId);
        var candidate = await SeedEmployeeAsync("نامزد", "برتر", deptId);
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var technical = await SeedCompetencyAsync("technical-execution", "اجرای فنی");
        var (assessmentId, qLead, qTech) = await SeedTwoCompetencyAssessmentAsync("prj-fit-eval", leadership, technical);
        var now = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc);
        await SeedAttemptAsync(assessmentId, member, now, 80, (qLead, 80), (qTech, 82));
        await SeedAttemptAsync(assessmentId, candidate, now, 90, (qLead, 88), (qTech, 91));

        var projectId = await SeedProjectAsync("PRJ-REC", "پروژه پیشنهاد", deptId);
        await SeedProjectMemberAsync(projectId, member, "Lead");
        await SeedRoleRequirementsAsync(projectId, "Lead",
            ("technical-execution", 75, 2m, true),
            ("leadership", 60, 1m, true));

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            TargetKind = RecommendationUiLabels.ProjectRoleTarget,
            ProjectId = projectId,
            ProjectRoleTitle = "Lead"
        });

        Assert.Equal(RecommendationUiLabels.ProjectRoleTarget, snapshot.TargetKind);
        Assert.Equal(projectId, snapshot.SelectedProjectId);
        Assert.Equal("Lead", snapshot.SelectedRoleTitle);
        Assert.Equal(new[] { candidate, member }, snapshot.Matches.Select(item => item.EmployeeId).ToArray());
        Assert.True(snapshot.Matches[0].MeetsAllMandatory);
        Assert.False(snapshot.Matches[0].IsAlreadyAssigned);
        Assert.True(snapshot.Matches[1].IsAlreadyAssigned);
        Assert.Contains("Lead", snapshot.ProjectRoles);

        var emptyProject = await SeedProjectAsync("PRJ-EMPTY", "بدون نقش", deptId);
        var empty = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            TargetKind = RecommendationUiLabels.ProjectRoleTarget,
            ProjectId = emptyProject
        });
        Assert.True(empty.MatchesAreEmpty);
        Assert.Contains("نقش", empty.MatchEmptyTitle);
    }

    [Fact]
    public async Task TalentRecommendations_UseNineBoxCriticalityRetentionAndSkillGaps()
    {
        var deptId = await SeedDepartmentAsync("استعداد");
        var star = await SeedEmployeeAsync("ستاره", "کلیدی", deptId);
        var core = await SeedEmployeeAsync("اصلی", "پایدار", deptId);
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-STAR", "نقش کلیدی", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(star, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);

        await SeedReadyAxesAsync(star, 90, 90);
        await SeedReadyAxesAsync(core, 70, 70);
        await _talent.RecordCriticalityAsync(new CriticalityAssessmentDraft
        {
            EmployeeId = star,
            RoleCriticalityLevel = 5,
            KnowledgeScarcityLevel = 5,
            ReplacementRiskLevel = 5,
            Notes = "نقش کلیدی"
        });

        var (retentionId, qRetention) = await SeedRetentionAssessmentAsync();
        await SeedAttemptAsync(retentionId, star, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), 42, (qRetention, 42));
        await SeedAttemptAsync(retentionId, core, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), 88, (qRetention, 88));

        var cycle = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CY-2026",
            Title = "چرخه بهار",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });

        var snapshot = await _workspace.LoadWorkspaceAsync();
        Assert.True(snapshot.CanViewTalent);
        Assert.Contains(snapshot.TalentRecommendations, item => item.EmployeeId == star);
        var starRow = snapshot.TalentRecommendations.Single(item => item.EmployeeId == star);
        Assert.Equal(RecommendationUiLabels.RetentionKind, starRow.Kind);
        Assert.True(starRow.IsKeyTalent);
        Assert.True(starRow.HasRetentionRisk);
        Assert.True(starRow.HasSuccessionOpportunity);
        Assert.Contains("۹", starRow.NineBoxLabel);
        Assert.Contains("ماندگاری", starRow.RetentionLabel);
        Assert.Contains(starRow.Breakdowns, item => item.CompetencyCode == "leadership" && !item.IsMet);
        Assert.Contains(starRow.NextSteps, step => step.Contains("خودکار", StringComparison.Ordinal) || step.Contains("بازبین", StringComparison.Ordinal));
        Assert.True(snapshot.Metrics.KeyTalentRetentionRisk >= 1);
        Assert.True(snapshot.Metrics.SuccessionOpportunities >= 1);

        var search = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { SearchText = "ستاره" });
        Assert.Equal(star, Assert.Single(search.TalentRecommendations).EmployeeId);

        var kind = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            TalentKind = RecommendationUiLabels.RetentionKind
        });
        Assert.All(kind.TalentRecommendations, item => Assert.Equal(RecommendationUiLabels.RetentionKind, item.Kind));

        var cycleFiltered = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            EvaluationCycleId = cycle.Id
        });
        Assert.Contains(cycleFiltered.TalentRecommendations, item => item.EmployeeId == star);

        var detail = await _workspace.LoadTalentDetailAsync(star);
        Assert.NotNull(detail);
        Assert.Equal(star, detail!.EmployeeId);
    }

    [Fact]
    public async Task Viewer_CanMatchButCannotSeeTalentRecommendations()
    {
        var deptId = await SeedDepartmentAsync("بیننده");
        var employeeId = await SeedEmployeeAsync("بین", "شونده", deptId);
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-VIEW", "نقش بیننده", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 3, IsCritical = true }
        });
        await SeedReadyAxesAsync(employeeId, 85, 85);

        SignIn(AppRoles.Viewer);
        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { JobProfileId = profile.Id });
        Assert.False(snapshot.CanManage);
        Assert.False(snapshot.CanViewTalent);
        Assert.Equal(RecommendationsWorkspaceService.TalentAccessMessage, snapshot.TalentAccessMessage);
        Assert.Empty(snapshot.TalentRecommendations);
        Assert.True(snapshot.TalentIsEmpty);
        Assert.Single(snapshot.Matches);
        Assert.Equal(employeeId, snapshot.Matches[0].EmployeeId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task LoadWorkspace_RejectsSignedOut_AndTalentRequiresPeopleManagement(string? role)
    {
        if (role == null)
        {
            AuthSession.SignOut();
            var signedOut = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadWorkspaceAsync());
            Assert.Equal(SignInRequired, signedOut.Message);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadCandidateDetailAsync(Guid.NewGuid()));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadTalentDetailAsync(Guid.NewGuid()));
            return;
        }

        SignIn(role);
        var snapshot = await _workspace.LoadWorkspaceAsync();
        Assert.False(snapshot.CanViewTalent);
        Assert.Equal(RecommendationsWorkspaceService.TalentAccessMessage, snapshot.TalentAccessMessage);
        _ = PeopleDenied;
    }

    private static JobProfileRecord SampleProfile(string code, string title, short? departmentId)
        => new()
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

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short? departmentId)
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
        var emp = SqlitePersonnelStore.NewEmployee($"420000{seq:D4}", $"recs-{seq}@example.com");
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
                PersonnelCode = $"R-{seq:D5}",
                DepartmentId = departmentId
            });
        }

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

    private async Task<(Guid AssessmentId, Guid QuestionId)> SeedRetentionAssessmentAsync()
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var questionId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = RecommendationUiLabels.RetentionAssessmentCode,
            Title = "نبض ماندگاری",
            Category = "ماندگاری",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            EvaluationAxis = EvaluationAxes.Criticality,
            CreatedAt = DateTime.UtcNow,
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = questionId, AssessmentId = assessmentId, Code = "R1", SortOrder = 1, QuestionType = "slider", Text = "ماندگاری", CountsTowardTotal = true, Weight = 1 }
            }
        });
        await db.SaveChangesAsync();
        return (assessmentId, questionId);
    }

    private async Task SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        DateTime submittedAt,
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
            StartedAt = submittedAt.AddMinutes(-15),
            SubmittedAt = submittedAt,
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

    private async Task SeedReadyAxesAsync(Guid employeeId, double performanceScore, double potentialScore)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var performanceId = await SeedAxisAssessmentAsync("perf-" + suffix, EvaluationAxes.Performance);
        var potentialId = await SeedAxisAssessmentAsync("pot-" + suffix, EvaluationAxes.Potential);
        await SeedAttemptAsync(performanceId, employeeId, new DateTime(2026, 2, 1, 10, 0, 0, DateTimeKind.Utc), performanceScore);
        await SeedAttemptAsync(performanceId, employeeId, new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc), performanceScore);
        await SeedAttemptAsync(potentialId, employeeId, new DateTime(2026, 4, 1, 10, 0, 0, DateTimeKind.Utc), potentialScore);
    }

    private async Task<Guid> SeedAxisAssessmentAsync(string code, string axis)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = code,
            Category = "استعداد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            EvaluationAxis = axis,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<int> SeedProjectAsync(string code, string title, short? departmentId)
    {
        await using var db = _store.Open();
        var project = new Project
        {
            Code = code,
            Title = title,
            DepartmentId = departmentId,
            Status = ProjectStatuses.Active,
            ProgressPercent = 20,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "recs-test"
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    private async Task SeedProjectMemberAsync(int projectId, Guid employeeId, string roleTitle)
    {
        await using var db = _store.Open();
        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = projectId,
            EmployeeId = employeeId,
            RoleTitle = roleTitle,
            AllocationPercent = 100,
            JoinedAt = DateTime.UtcNow.AddDays(-3),
            IsActive = true
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedRoleRequirementsAsync(
        int projectId,
        string roleTitle,
        params (string CompetencyCode, int MinimumScore, decimal Weight, bool IsMandatory)[] requirements)
    {
        await using var db = _store.Open();
        foreach (var (code, minScore, weight, isMandatory) in requirements)
        {
            db.ProjectRoleRequirements.Add(new ProjectRoleRequirement
            {
                ProjectId = projectId,
                RoleTitle = roleTitle,
                CompetencyCode = code,
                MinimumScore = minScore,
                Weight = weight,
                IsMandatory = isMandatory
            });
        }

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
}
