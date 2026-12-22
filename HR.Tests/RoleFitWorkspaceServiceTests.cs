using HR.Data.Entities;
using HR.Services.Ai;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class RoleFitWorkspaceServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private string _aiRoot = null!;
    private RoleFitWorkspaceService _service = null!;
    private JobProfileService _profiles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _aiRoot = Path.Combine(Path.GetTempPath(), "hr-rolefit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_aiRoot);
        var local = new AiLocalStore(_aiRoot);
        local.SaveSettings(new AiConnectionSettings { Enabled = false });
        var orchestrator = new AiOrchestratorService(local);
        _service = new RoleFitWorkspaceService(_store.Factory(), orchestrator, local);
        _profiles = new JobProfileService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
        try { Directory.Delete(_aiRoot, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task DeterministicInference_UsesProfileFamilyKpisAndWorksWithoutModel()
    {
        await SeedCatalogAsync();
        var dept = await SeedDepartmentAsync("فناوری");
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var profile = await _profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-TECH-1",
            Title = "مدیر فنی",
            JobFamily = JobFamilies.Management,
            CareerTrack = CareerTracks.Management,
            Level = 8,
            Purpose = "هدایت تیم مهندسی",
            DepartmentId = dept,
            IsActive = true
        });
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 4, IsCritical = true }
        });
        await _profiles.SetKpisAsync(profile.Id, new[]
        {
            new JobProfileKpiRecord { Code = "QLT", Title = "کیفیت تحویل", Dimension = JobProfileKpiDimensions.Quality, WeightPercent = 100, TargetValue = 90, MinAcceptableValue = 70, MaxScoreValue = 100 }
        });

        var inferred = await _service.InferForJobProfileAsync(profile.Id);
        Assert.False(inferred.UsedAi);
        Assert.Contains("منطق داخلی", inferred.SourceLabel);
        Assert.Contains(inferred.Requirements, item => item.CompetencyCode == "leadership" && item.IsCritical);
        Assert.Contains(inferred.Requirements, item => item.CompetencyCode == "technical-execution" || item.CompetencyCode == "decision-making");
        Assert.Contains(inferred.Requirements, item => item.CompetencyCode == "attention-detail" || item.SourceLabel.Contains("شاخص"));
        Assert.Empty(inferred.AiSuggestions);
    }

    [Fact]
    public async Task Ranking_PrefersStrongerCompetencyCoverageAndReportsGaps()
    {
        await SeedCatalogAsync();
        var dept = await SeedDepartmentAsync("عملیات");
        var leadership = await LookupCompetencyAsync("leadership");
        var communication = await LookupCompetencyAsync("communication");
        var strong = await SeedEmployeeAsync("آوا", "قوی", dept);
        var weak = await SeedEmployeeAsync("بابک", "شکاف", dept);
        var profile = await _profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-OPS-1",
            Title = "کارشناس عملیات",
            JobFamily = JobFamilies.Operational,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            DepartmentId = dept,
            IsActive = true
        });
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 4, IsCritical = true },
            new JobProfileCompetencyRecord { CompetencyId = communication, RequiredLevel = 3, IsCritical = false }
        });

        var assessment = await SeedCompetencyAssessmentAsync(leadership, communication);
        await SeedAttemptAsync(assessment.AssessmentId, strong, 90, assessment.Q1, 90, assessment.Q2, 85);
        await SeedAttemptAsync(assessment.AssessmentId, weak, 40, assessment.Q1, 35, assessment.Q2, 40);

        var ranking = await _service.RankCandidatesAsync(profile.Id, topN: 5, includeAiNarrative: true);
        Assert.True(ranking.Candidates.Count >= 2);
        Assert.Equal(strong, ranking.Candidates[0].EmployeeId);
        Assert.True(ranking.Candidates[0].MatchScore > ranking.Candidates[1].MatchScore);
        Assert.Contains(ranking.Candidates[0].Strengths, item => item.Contains("رهبری") || item.Contains("ارتباطات"));
        Assert.NotEmpty(ranking.Candidates.First(item => item.EmployeeId == weak).Gaps);
        Assert.Contains("شکاف", ranking.Candidates.First(item => item.EmployeeId == weak).Explanation);
        Assert.False(ranking.UsedAiNarrative);
    }

    [Fact]
    public async Task AiSuggestion_IsLabeledAndAppliesOnlyAfterExplicitCall()
    {
        await SeedCatalogAsync();
        var dept = await SeedDepartmentAsync("ستاد");
        var profile = await _profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-AI-1",
            Title = "کارشناس منابع انسانی",
            JobFamily = JobFamilies.Administrative,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            DepartmentId = dept,
            IsActive = true
        });

        var local = new AiLocalStore(_aiRoot);
        local.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://ai.test/v1",
            ModelName = "hr-mini",
            TimeoutSeconds = 8
        });
        var handler = new JsonChatHandler("""
            {"choices":[{"message":{"content":"{\"suggestions\":[{\"code\":\"empathy\",\"title\":\"همدلی حرفه‌ای\",\"level\":4,\"weight\":1.5,\"rationale\":\"نقش منابع انسانی به همدلی نیاز دارد\",\"critical\":false}]}"}}]}
            """);
        var service = new RoleFitWorkspaceService(
            _store.Factory(),
            new AiOrchestratorService(local, new OpenAiCompatibleProvider(handler)),
            local);

        var inferred = await service.InferForJobProfileAsync(profile.Id);
        Assert.True(inferred.UsedAi);
        Assert.Contains(inferred.AiSuggestions, item => item.AiSuggested && item.CompetencyCode == "empathy");

        var before = await _profiles.GetByCodeAsync(profile.Code);
        Assert.DoesNotContain(before!.CompetencyRequirements, item => item.CompetencyCode == "empathy");

        await service.ApplySuggestionsToJobProfileAsync(profile.Id, inferred.AiSuggestions);
        var after = await _profiles.GetByCodeAsync(profile.Code);
        Assert.Contains(after!.CompetencyRequirements, item => item.CompetencyCode == "empathy");
    }

    [Fact]
    public async Task UnreachableModel_InferenceAndRankingStayDeterministic()
    {
        await SeedCatalogAsync();
        var dept = await SeedDepartmentAsync("مالی");
        await SeedEmployeeAsync("سیما", "مالی", dept);
        var profile = await _profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-FIN-1",
            Title = "کارشناس مالی",
            JobFamily = JobFamilies.Administrative,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            DepartmentId = dept,
            IsActive = true
        });

        var local = new AiLocalStore(_aiRoot);
        local.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://127.0.0.1:1/v1",
            ModelName = "missing",
            TimeoutSeconds = 3
        });
        var service = new RoleFitWorkspaceService(_store.Factory(), new AiOrchestratorService(local), local);

        var inferred = await service.InferForJobProfileAsync(profile.Id);
        var ranking = await service.RankCandidatesAsync(profile.Id);
        Assert.False(inferred.UsedAi);
        Assert.NotEmpty(inferred.Requirements);
        Assert.NotEmpty(ranking.Candidates);
        Assert.False(ranking.UsedAiNarrative);
    }

    private async Task SeedCatalogAsync()
    {
        foreach (var item in CompetencyService.DefaultCatalog)
            await SeedCompetencyAsync(item.Code, item.Title);
    }

    private async Task<Guid> LookupCompetencyAsync(string code)
    {
        await using var db = _store.Open();
        return await db.Competencies.Where(item => item.Code == code).Select(item => item.Id).SingleAsync();
    }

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
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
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
        var emp = SqlitePersonnelStore.NewEmployee($"440000{seq:D4}", $"rolefit-{seq}@example.com");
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
            StartDate = new DateTime(2023, 1, 1),
            Salary = 1,
            PersonnelCode = $"F-{seq:D5}",
            DepartmentId = departmentId
        });
        db.EmploymentHistories.Add(new EmploymentHistory
        {
            EmploymentHistoryId = Guid.NewGuid(),
            EmployeeId = emp.EmployeeId,
            WorkplaceName = "سازمان قبلی",
            JobTitle = "کارشناس",
            PhoneNumber = "02100000000",
            StartDate = new DateTime(2020, 1, 1),
            EndDate = new DateTime(2023, 1, 1),
            Description = "سابقه"
        });
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<(Guid AssessmentId, Guid Q1, Guid Q2)> SeedCompetencyAssessmentAsync(Guid first, Guid second)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var q1 = Guid.NewGuid();
        var q2 = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "rolefit-" + Guid.NewGuid().ToString("N")[..8],
            Title = "ارزیابی نقش",
            Category = "تخصصی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions =
            {
                new AssessmentDimension { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = first, Key = "c1", Title = "یک", Weight = 1 },
                new AssessmentDimension { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = second, Key = "c2", Title = "دو", Weight = 1 }
            },
            Questions =
            {
                new AssessmentQuestion { QuestionId = q1, AssessmentId = assessmentId, Code = "Q1", SortOrder = 1, QuestionType = "slider", Text = "یک", CountsTowardTotal = true, Weight = 1, DimensionKey = "c1" },
                new AssessmentQuestion { QuestionId = q2, AssessmentId = assessmentId, Code = "Q2", SortOrder = 2, QuestionType = "slider", Text = "دو", CountsTowardTotal = true, Weight = 1, DimensionKey = "c2" }
            }
        });
        await db.SaveChangesAsync();
        return (assessmentId, q1, q2);
    }

    private async Task SeedAttemptAsync(Guid assessmentId, Guid employeeId, double total, Guid q1, double s1, Guid q2, double s2)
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
            TotalScore = total,
            Answers =
            {
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = q1, Score = s1 },
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = q2, Score = s2 }
            }
        });
        await db.SaveChangesAsync();
    }

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "HR",
            Roles = new[] { AppRoles.Hr }
        });

    private sealed class JsonChatHandler : HttpMessageHandler
    {
        private readonly string _json;
        public JsonChatHandler(string json) => _json = json;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(_json, System.Text.Encoding.UTF8, "application/json")
            });
    }
}
