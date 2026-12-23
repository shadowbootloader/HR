using System.IO.Compression;
using System.Text;
using HR.Data.Entities;
using HR.Services.Ai;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class ResumeExtractionTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private string _aiRoot = null!;
    private ResumeExtractionService _service = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _aiRoot = Path.Combine(Path.GetTempPath(), "hr-resume-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_aiRoot);
        var store = new AiLocalStore(_aiRoot);
        store.SaveSettings(new AiConnectionSettings { Enabled = false });
        _service = new ResumeExtractionService(_store.Factory(), new AiOrchestratorService(store), store);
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
    public async Task ExtractTextDocxAndPdf_ReadsRawContent()
    {
        var txt = Path.Combine(_aiRoot, "resume.txt");
        await File.WriteAllTextAsync(txt, "مهارت‌ها: C# و رهبری");
        Assert.Contains("C#", await ResumeTextExtractor.ExtractAsync(txt));

        var docx = Path.Combine(_aiRoot, "resume.docx");
        WriteDocx(docx, "Python و کار تیمی");
        Assert.Contains("Python", await ResumeTextExtractor.ExtractAsync(docx));

        var pdf = Path.Combine(_aiRoot, "resume.pdf");
        WritePdf(pdf, "SQL leadership");
        var pdfText = await ResumeTextExtractor.ExtractAsync(pdf);
        Assert.Contains("SQL", pdfText);
        Assert.Contains("leadership", pdfText);
    }

    [Fact]
    public async Task OfflineParser_MatchesCatalogAndDictionariesWithoutModel()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedCompetencyAsync("leadership", "رهبری");
        await SeedCompetencyAsync("technical-execution", "اجرای فنی");
        var path = Path.Combine(_aiRoot, "offline.txt");
        await File.WriteAllTextAsync(path, """
            سوابق شغلی
            کارشناس نرم‌افزار در شرکت آلفا
            تحصیلات
            کارشناسی مهندسی کامپیوتر
            مهارت‌ها
            C# پیشرفته، SQL، رهبری تیم، کار تیمی
            """);

        var result = await _service.ExtractFromFileAsync(employeeId, path);
        Assert.False(result.UsedAi);
        Assert.Contains("منطق داخلی", result.SourceLabel);
        Assert.Contains(result.Skills, item => item.Name.Contains("C#", StringComparison.OrdinalIgnoreCase) || item.CompetencyCode == "technical-execution");
        Assert.Contains(result.Skills, item => item.CompetencyCode == "leadership" || item.Name.Contains("رهبری"));
        Assert.NotEmpty(result.Experience);
        Assert.NotEmpty(result.Education);
    }

    [Fact]
    public async Task ApplyApproved_WritesAbilitiesAfterHumanReview()
    {
        var employeeId = await SeedEmployeeAsync();
        var applied = await _service.ApplyApprovedAsync(employeeId, new[]
        {
            new ResumeSkillItem { Selected = true, Name = "C#", Category = ResumeSkillCategories.Technical, ProficiencyLevel = 4, CompetencyCode = "technical-execution" },
            new ResumeSkillItem { Selected = false, Name = "Java", Category = ResumeSkillCategories.Technical, ProficiencyLevel = 2 }
        });

        Assert.Equal(1, applied.SavedAbilities);
        await using var db = _store.Open();
        var abilities = await db.EmployeeAbilities.Include(item => item.Ability).Where(item => item.EmployeeId == employeeId).ToListAsync();
        Assert.Single(abilities);
        Assert.Equal("C#", abilities[0].Ability.Title);
        Assert.DoesNotContain(abilities, item => item.Ability.Title == "Java");
    }

    [Fact]
    public async Task ConnectedModel_UsesStructuredAiPayloadThenKeepsReviewItems()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedCompetencyAsync("leadership", "رهبری");
        var store = new AiLocalStore(_aiRoot);
        store.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://ai.test/v1",
            ModelName = "hr-mini",
            TimeoutSeconds = 8
        });
        var handler = new JsonChatHandler("""
            {"choices":[{"message":{"content":"{\"technicalSkills\":[{\"name\":\"Kubernetes\",\"level\":4}],\"softSkills\":[{\"name\":\"رهبری\",\"level\":5}],\"suggestedCompetencies\":[{\"code\":\"leadership\",\"name\":\"رهبری\",\"level\":4}],\"experience\":[\"مدیر پروژه\"],\"education\":[\"کارشناسی\"],\"certifications\":[\"PMP\"],\"summary\":\"نامزد فنی\"}"}}]}
            """);
        var service = new ResumeExtractionService(
            _store.Factory(),
            new AiOrchestratorService(store, new OpenAiCompatibleProvider(handler)),
            store);

        var path = Path.Combine(_aiRoot, "ai.txt");
        await File.WriteAllTextAsync(path, "resume body");
        var result = await service.ExtractFromFileAsync(employeeId, path);
        Assert.True(result.UsedAi);
        Assert.Contains(result.Skills, item => item.Name == "Kubernetes");
        Assert.Contains(result.Skills, item => item.CompetencyCode == "leadership");
        Assert.Contains("مدیر پروژه", result.Experience);
        Assert.Equal("نامزد فنی", result.Summary);
    }

    [Fact]
    public async Task AiFailure_FallsBackToLocalParser()
    {
        var employeeId = await SeedEmployeeAsync();
        var store = new AiLocalStore(_aiRoot);
        store.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://127.0.0.1:1/v1",
            ModelName = "missing",
            TimeoutSeconds = 3
        });
        var service = new ResumeExtractionService(_store.Factory(), new AiOrchestratorService(store), store);
        var path = Path.Combine(_aiRoot, "fallback.txt");
        await File.WriteAllTextAsync(path, "Experienced with Python and teamwork");
        var result = await service.ExtractFromFileAsync(employeeId, path);
        Assert.False(result.UsedAi);
        Assert.Contains(result.Skills, item => item.Name == "Python" || item.Name == "کار تیمی");
        Assert.False(string.IsNullOrWhiteSpace(result.Warning) && result.Skills.Count == 0);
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
        var emp = SqlitePersonnelStore.NewEmployee($"430000{seq:D4}", $"resume-{seq}@example.com");
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        return emp.EmployeeId;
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
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private static void WriteDocx(string path, string text)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("word/document.xml");
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write("""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body><w:p><w:r><w:t>
            """ + text + """
            </w:t></w:r></w:p></w:body></w:document>
            """);
    }

    private static void WritePdf(string path, string text)
    {
        var stream = $"BT /F1 12 Tf 72 720 Td ({text}) Tj ET";
        var pdf = $"""
            %PDF-1.1
            1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj
            2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj
            3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R >> endobj
            4 0 obj << /Length {stream.Length} >>
            stream
            {stream}
            endstream
            endobj
            trailer << /Root 1 0 R >>
            %%EOF
            """;
        File.WriteAllText(path, pdf, Encoding.ASCII);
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
                Content = new StringContent(_json, Encoding.UTF8, "application/json")
            });
    }
}
