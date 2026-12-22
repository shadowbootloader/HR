using HR.Data.Entities;
using HR.Services.Ai;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class SkillsEvidenceVerificationTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private string _aiRoot = null!;
    private ResumeExtractionService _resume = null!;
    private SkillsVerificationWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _aiRoot = Path.Combine(Path.GetTempPath(), "hr-skills-verify-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_aiRoot);
        var store = new AiLocalStore(_aiRoot);
        store.SaveSettings(new AiConnectionSettings { Enabled = false });
        var orchestrator = new AiOrchestratorService(store);
        _resume = new ResumeExtractionService(_store.Factory(), orchestrator, store);
        _workspace = new SkillsVerificationWorkspaceService(_store.Factory(), orchestrator, store);
        SignInHr();
        await SeedLookupsAsync();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
        try { Directory.Delete(_aiRoot, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void GroundingCheck_MatchesNormalizedQuoteAndRejectsHallucination()
    {
        const string raw = "مهارت‌ها\nC# پیشرفته و SQL Server";
        Assert.True(ResumeGroundingCheck.QuoteAppearsInRawText("C# پیشرفته", raw));
        Assert.True(ResumeGroundingCheck.QuoteAppearsInRawText("c#  پیشرفته", raw));
        Assert.False(ResumeGroundingCheck.QuoteAppearsInRawText("Kubernetes در مقیاس ابری", raw));

        var matched = new ResumeSkillItem { EvidenceQuote = "SQL Server" };
        ResumeGroundingCheck.Apply(matched, raw);
        Assert.True(matched.QuoteVerified);

        var hallucinated = new ResumeSkillItem { EvidenceQuote = "تجربه ده ساله کوبرنتیز", Source = ResumeSkillSources.Ai };
        ResumeGroundingCheck.Apply(hallucinated, raw);
        Assert.False(hallucinated.QuoteVerified);
        Assert.True(hallucinated.NeedsGroundingWarning);
        Assert.True(hallucinated.BlocksAutoApproval);
    }

    [Theory]
    [InlineData("Low", SkillConfidenceLevels.Low)]
    [InlineData("medium", SkillConfidenceLevels.Medium)]
    [InlineData("بالا", SkillConfidenceLevels.High)]
    [InlineData("2", SkillConfidenceLevels.Medium)]
    [InlineData("85", SkillConfidenceLevels.High)]
    [InlineData("15", SkillConfidenceLevels.Low)]
    public void ConfidenceMapping_UsesThreeDiscreteLevels(string input, string expected)
    {
        Assert.Equal(expected, SkillConfidenceLevels.Normalize(input));
        Assert.Contains(SkillConfidenceLevels.ToPersian(expected), new[] { "پایین", "متوسط", "بالا" });
    }

    [Fact]
    public async Task OfflineParser_KeepsSelfTaughtClaimsWithoutCertificate()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedCompetencyAsync("technical-execution", "اجرای فنی");
        var path = Path.Combine(_aiRoot, "offline.txt");
        await File.WriteAllTextAsync(path, "مهارت‌ها\nC# پیشرفته و کار تیمی");

        var draft = await _workspace.ExtractDraftAsync(employeeId, path);
        Assert.False(draft.UsedAi);
        Assert.Equal(ResumeSkillSources.LocalParser, draft.DraftSource);
        Assert.NotEmpty(draft.Skills);
        Assert.All(draft.Skills, item =>
        {
            Assert.Equal(SkillVerificationStatuses.Claimed, item.VerificationStatus);
            Assert.Equal(ResumeSkillSources.LocalParser, item.Source);
            Assert.True(SkillConfidenceLevels.IsDefined(item.ConfidenceLevel));
        });
        Assert.Contains(draft.Skills, item => item.QuoteVerified);
    }

    [Fact]
    public async Task ManualEntry_WorksWithoutAiOrResumeFile()
    {
        var employeeId = await SeedEmployeeAsync();
        var draft = await _workspace.CreateManualDraftAsync(employeeId, SkillsReviewContexts.Hiring);
        Assert.Equal(ResumeSkillSources.Manual, draft.DraftSource);
        Assert.Empty(draft.Skills);

        var skill = _workspace.AddManualSkill("Blazor", ResumeSkillCategories.Technical, 4);
        Assert.Equal(SkillVerificationStatuses.Claimed, skill.VerificationStatus);
        Assert.Equal(ResumeSkillSources.Manual, skill.Source);

        var applied = await _workspace.ApplyToFileAsync(employeeId, new[] { skill });
        Assert.Equal(1, applied.SavedAbilities);
        Assert.Equal(1, applied.SavedClaimed);
        Assert.Equal(0, applied.SavedEvidence);
    }

    [Fact]
    public void SelfTaughtLadder_WorkSampleProjectAndApprovalUpgradeClaimedToVerified()
    {
        var work = _workspace.AddManualSkill("Git", ResumeSkillCategories.Technical, 4);
        _workspace.VerifyWithEvidence(work, EvidenceTypes.WorkSample, "نمونه مخزن گیت", "https://github.com/example/hr-app", null, null);
        Assert.Equal(SkillVerificationStatuses.Verified, work.VerificationStatus);

        var project = _workspace.AddManualSkill("مدیریت پروژه", ResumeSkillCategories.Soft, 3);
        _workspace.VerifyWithEvidence(project, EvidenceTypes.ProjectDeliverable, "خروجی فاز اول", null, "تحویل داخلی تأیید شد", null);
        Assert.Equal(SkillVerificationStatuses.Verified, project.VerificationStatus);

        var interview = _workspace.AddManualSkill("رهبری", ResumeSkillCategories.Soft, 5);
        _workspace.VerifyWithEvidence(interview, EvidenceTypes.Approval, null, null, "تأیید سرپرست پس از مصاحبه فنی", null);
        Assert.Equal(SkillVerificationStatuses.Verified, interview.VerificationStatus);
        Assert.Null(interview.EvidenceType == EvidenceTypes.Document ? "certificate-required" : null);
    }

    [Fact]
    public void Verify_BlocksWithoutEvidenceReference()
    {
        var skill = _workspace.AddManualSkill("Python", ResumeSkillCategories.Technical, 3);
        var error = Assert.Throws<InvalidOperationException>(() =>
            _workspace.VerifyWithEvidence(skill, EvidenceTypes.WorkSample, null, null, null, null));
        Assert.Equal(ResumeExtractionService.VerifiedWithoutEvidenceMessage, error.Message);
        Assert.Equal(SkillVerificationStatuses.Claimed, skill.VerificationStatus);
    }

    [Fact]
    public void UngroundedAiQuote_RequiresHumanOverrideNote()
    {
        var skill = new ResumeSkillItem
        {
            Name = "Kubernetes",
            Source = ResumeSkillSources.Ai,
            EvidenceQuote = "اداره کلاستر در مقیاس جهانی",
            OriginalAiLevel = 4,
            ProficiencyLevel = 4,
            VerificationStatus = SkillVerificationStatuses.Claimed
        };
        ResumeGroundingCheck.Apply(skill, "رزومه فقط شامل C# است");
        Assert.False(skill.QuoteVerified);

        var blocked = Assert.Throws<InvalidOperationException>(() =>
            _workspace.VerifyWithEvidence(skill, EvidenceTypes.WorkSample, skill.EvidenceQuote, "https://github.com/example/k8s", null, "رزومه فقط شامل C# است"));
        Assert.Equal(ResumeExtractionService.UngroundedOverrideMessage, blocked.Message);

        _workspace.VerifyWithEvidence(
            skill,
            EvidenceTypes.BehavioralExample,
            skill.EvidenceQuote,
            null,
            "مصاحبه فنی صحت مهارت را نشان داد",
            "رزومه فقط شامل C# است");
        Assert.Equal(SkillVerificationStatuses.Verified, skill.VerificationStatus);
        Assert.True(skill.HumanOverride);
    }

    [Fact]
    public async Task ApplyVerified_WritesAbilitiesAndMatchingAssessmentEvidence()
    {
        var employeeId = await SeedEmployeeAsync();
        var competencyId = await SeedCompetencyAsync("technical-execution", "اجرای فنی");
        var verified = _workspace.AddManualSkill("C#", ResumeSkillCategories.Technical, 4, "technical-execution");
        verified.CompetencyId = competencyId;
        _workspace.VerifyWithEvidence(verified, EvidenceTypes.WorkSample, "نمونه کد سی‌شارپ", "https://github.com/example/csharp", "بازبینی شد", null);

        var claimed = _workspace.AddManualSkill("Excel", ResumeSkillCategories.Technical, 3);
        var applied = await _workspace.ApplyToFileAsync(employeeId, new[] { verified, claimed });

        Assert.Equal(2, applied.SavedAbilities);
        Assert.Equal(1, applied.SavedVerified);
        Assert.Equal(1, applied.SavedClaimed);
        Assert.Equal(1, applied.SavedEvidence);

        await using var db = _store.Open();
        var abilities = await db.EmployeeAbilities.Include(item => item.Ability)
            .Where(item => item.EmployeeId == employeeId)
            .ToListAsync();
        Assert.Equal(2, abilities.Count);
        Assert.Contains(abilities, item => item.Ability.Title == "C#" && item.Description!.Contains("تأییدشده"));
        Assert.Contains(abilities, item => item.Ability.Title == "Excel" && item.Description!.Contains("خوداظهاری"));

        var evidence = await db.AssessmentEvidences.Where(item => item.EmployeeId == employeeId).ToListAsync();
        Assert.Single(evidence);
        Assert.Equal(EvidenceTypes.WorkSample, evidence[0].EvidenceType);
        Assert.Equal(EvidenceVerificationStatuses.Verified, evidence[0].VerificationStatus);
        Assert.Equal(competencyId, evidence[0].CompetencyId);
        Assert.Equal("https://github.com/example/csharp", evidence[0].ReferencePathOrUrl);
        Assert.False(string.IsNullOrWhiteSpace(evidence[0].VerifiedBy));
        Assert.NotNull(evidence[0].VerifiedAt);
    }

    [Fact]
    public async Task ConnectedAi_FlagsHallucinatedQuoteAndBlocksAutoApproval()
    {
        var employeeId = await SeedEmployeeAsync();
        var store = new AiLocalStore(_aiRoot);
        store.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://ai.test/v1",
            ModelName = "hr-mini",
            TimeoutSeconds = 8
        });
        var handler = new JsonChatHandler("""
            {"choices":[{"message":{"content":"{\"technicalSkills\":[{\"name\":\"Kubernetes\",\"level\":4,\"evidenceQuote\":\"اداره کلاسترهای جهانی\",\"confidenceLevel\":\"High\"}],\"softSkills\":[],\"suggestedCompetencies\":[],\"experience\":[],\"education\":[],\"certifications\":[],\"summary\":\"نامزد\"}"}}]}
            """);
        var workspace = new SkillsVerificationWorkspaceService(
            _store.Factory(),
            new AiOrchestratorService(store, new OpenAiCompatibleProvider(handler)),
            store);
        var path = Path.Combine(_aiRoot, "ai.txt");
        await File.WriteAllTextAsync(path, "مهارت‌ها: C# و SQL");
        var draft = await workspace.ExtractDraftAsync(employeeId, path);
        Assert.True(draft.UsedAi);
        var skill = Assert.Single(draft.Skills, item => item.Name == "Kubernetes");
        Assert.Equal(ResumeSkillSources.Ai, skill.Source);
        Assert.Equal(SkillConfidenceLevels.Low, skill.ConfidenceLevel);
        Assert.False(skill.QuoteVerified);
        Assert.True(draft.BlocksAutoApproval);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            workspace.ApplyToFileAsync(employeeId, draft.Skills));
        Assert.Equal(ResumeExtractionService.AutoApprovalBlockedMessage, error.Message);
    }

    [Fact]
    public void RankingWeights_VerifiedHigherThanClaimed()
    {
        Assert.True(SkillVerificationStatuses.RankingWeight(SkillVerificationStatuses.Verified)
            > SkillVerificationStatuses.RankingWeight(SkillVerificationStatuses.Claimed));
        Assert.Equal(0, SkillVerificationStatuses.RankingWeight(SkillVerificationStatuses.Rejected));
    }

    [Fact]
    public void UiContract_SkillsVerificationPageIsReachableAndRtl()
    {
        var root = FindRepoRoot();
        var pageXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "SkillsVerificationPage.xaml"));
        var pageCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "SkillsVerificationPage.xaml.cs"));
        var assessment = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml"));
        var ai = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AiWorkspacePage.xaml"));
        var main = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", pageXaml);
        Assert.Contains("#0B1120", pageXaml);
        Assert.Contains("#0F172A", pageXaml);
        Assert.Contains("#1E293B", pageXaml);
        Assert.Contains("#3B82F6", pageXaml);
        Assert.Contains("#00E5D4", pageXaml);
        Assert.Contains("B Nazanin", pageXaml);
        Assert.Contains("Foreground=\"#EF4444\"", pageXaml);
        Assert.Contains("تایید و ثبت در پرونده", pageXaml);
        Assert.Contains("افزودن دستی", pageXaml);
        Assert.Contains("تأیید با شاهد", pageXaml);
        Assert.Contains("رد با دلیل", pageXaml);
        Assert.Contains("خوداظهاری", File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Ai", "ResumeModels.cs")));
        Assert.Contains("SkillsVerificationWorkspaceService", pageCode);
        Assert.Contains("راستی‌آزمایی مهارت", assessment);
        Assert.Contains("راستی‌آزمایی مهارت با شاهد", ai);
        Assert.Contains("SkillsVerificationPage", main);
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        db.SkillLevels.AddRange(
            new SkillLevel { SkillLevelId = 1, Title = "مقدماتی" },
            new SkillLevel { SkillLevelId = 2, Title = "متوسط" },
            new SkillLevel { SkillLevelId = 3, Title = "پیشرفته" },
            new SkillLevel { SkillLevelId = 4, Title = "حرفه‌ای" });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedEmployeeAsync()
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
        var emp = SqlitePersonnelStore.NewEmployee($"440000{seq:D4}", $"skills-{seq}@example.com");
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var id = Guid.NewGuid();
        db.Competencies.Add(new Competency
        {
            Id = id,
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "HR",
            Roles = new[] { AppRoles.Hr }
        });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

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
