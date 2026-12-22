using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Competency catalog CRUD, uniqueness, authorization, explicit seed, and
/// AssessmentDimension.CompetencyId linking. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class CompetencyServiceTests
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    [Fact]
    public async Task CreateListGetUpdateAndSetActive_RoundTrip()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Hr);
        CompetencyRecord created;
        try
        {
            await using var db = store.Open();
            var service = new CompetencyService(db);
            created = await service.CreateAsync(new CompetencyRecord
            {
                Code = "  Custom-Skill  ",
                Title = " مهارت سفارشی ",
                Category = " تخصصی ",
                Description = " توضیح ",
                IsActive = true
            });

            Assert.Equal("custom-skill", created.Code);
            Assert.Equal("مهارت سفارشی", created.Title);
            Assert.Equal("تخصصی", created.Category);
            Assert.Equal("توضیح", created.Description);
            Assert.True(created.IsActive);
            Assert.False(string.IsNullOrWhiteSpace(created.CreatedBy));

            var listed = Assert.Single(await service.ListAsync());
            Assert.Equal(created.Id, listed.Id);

            var loaded = await service.GetByCodeAsync("CUSTOM-SKILL");
            Assert.NotNull(loaded);
            Assert.Equal(created.Id, loaded!.Id);

            var updated = await service.UpdateAsync(new CompetencyRecord
            {
                Id = created.Id,
                Code = "custom-skill",
                Title = "عنوان تازه",
                Category = "مدیریتی",
                Description = "شرح تازه",
                IsActive = true
            });
            Assert.Equal("عنوان تازه", updated.Title);
            Assert.Equal("مدیریتی", updated.Category);
            Assert.NotNull(updated.UpdatedAt);
            Assert.False(string.IsNullOrWhiteSpace(updated.UpdatedBy));

            var deactivated = await service.SetActiveAsync(created.Id, false);
            Assert.False(deactivated.IsActive);
            Assert.Empty(await service.ListAsync());
            Assert.Single(await service.ListAsync(includeInactive: true));
            Assert.Single(await service.ListAsync(includeInactive: true, category: "مدیریتی"));
            Assert.Empty(await service.ListAsync(includeInactive: true, category: "تخصصی"));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task CreateAndUpdate_RejectDuplicateNormalizedCode()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Admin);
        try
        {
            await using var db = store.Open();
            var service = new CompetencyService(db);
            var first = await service.CreateAsync(Sample("alpha", "آلفا"));
            await service.CreateAsync(Sample("beta", "بتا"));

            var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CreateAsync(Sample(" ALPHA ", "تکراری")));
            Assert.Equal("این شناسه شایستگی قبلاً ثبت شده است.", duplicate.Message);

            var clash = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.UpdateAsync(new CompetencyRecord
                {
                    Id = first.Id,
                    Code = "beta",
                    Title = "آلفا",
                    Category = "عمومی",
                    IsActive = true
                }));
            Assert.Equal("این شناسه شایستگی قبلاً ثبت شده است.", clash.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task SeedDefaultsAsync_IsIdempotent_AndReadsDoNotSeed()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var writes = new CountingSaveChangesInterceptor();
        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open(writes);
            var service = new CompetencyService(db);
            Assert.Empty(await service.ListAsync());
            Assert.Null(await service.GetByCodeAsync("leadership"));
        }
        finally
        {
            AuthSession.SignOut();
        }

        Assert.Equal(0, writes.Calls);
        await using (var empty = store.Open())
            Assert.Equal(0, await empty.Competencies.CountAsync());

        SignIn(AppRoles.Hr);
        try
        {
            await using var db = store.Open();
            var service = new CompetencyService(db);
            await service.SeedDefaultsAsync();
            await service.SeedDefaultsAsync();
            var listed = await service.ListAsync();
            Assert.Equal(CompetencyService.DefaultCatalog.Count, listed.Count);
            Assert.Contains(listed, item => item.Code == "leadership");
            Assert.Contains(listed, item => item.Code == "communication");
            Assert.Contains(listed, item => item.Code == "teamwork");
            Assert.Contains(listed, item => item.Code == "problem-solving");
            Assert.Contains(listed, item => item.Code == "technical-execution");
            Assert.Contains(listed, item => item.Code == "planning");
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.Equal(CompetencyService.DefaultCatalog.Count, await fresh.Competencies.CountAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task WritesAndSeed_RequirePeopleManagement(string? role)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        if (role == null) AuthSession.SignOut();
        else SignIn(role);
        try
        {
            await using var db = store.Open();
            var service = new CompetencyService(db);
            var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.CreateAsync(Sample("blocked", "ممنوع")));
            var seed = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SeedDefaultsAsync());
            if (role == null)
            {
                Assert.Equal(SignInRequired, create.Message);
                Assert.Equal(SignInRequired, seed.Message);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ListAsync());
            }
            else
            {
                Assert.Equal(PeopleDenied, create.Message);
                Assert.Equal(PeopleDenied, seed.Message);
                Assert.Empty(await service.ListAsync());
            }
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.Equal(0, await fresh.Competencies.CountAsync());
    }

    [Fact]
    public async Task AssessmentDimension_CanLinkCompetencyId()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Hr);
        Guid competencyId;
        Guid assessmentId;
        try
        {
            await using var db = store.Open();
            var competencies = new CompetencyService(db);
            var competency = await competencies.CreateAsync(Sample("leadership", "رهبری"));
            competencyId = competency.Id;

            var assessments = new AssessmentService(db);
            var draft = await assessments.CreateDraftAsync(SampleAssessment("link-eval", competency.Id));
            assessmentId = draft.AssessmentId;
            Assert.Equal(competency.Id, Assert.Single(draft.Dimensions).CompetencyId);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        var dimension = await fresh.AssessmentDimensions.SingleAsync(item => item.AssessmentId == assessmentId);
        Assert.Equal(competencyId, dimension.CompetencyId);
    }

    private static CompetencyRecord Sample(string code, string title) => new()
    {
        Code = code,
        Title = title,
        Category = "عمومی",
        Description = title,
        IsActive = true
    };

    private static AssessmentRecord SampleAssessment(string code, Guid competencyId) => new()
    {
        Code = code,
        Title = "آزمون پیوند شایستگی",
        Category = "مهارتی",
        ScoringMode = "dimensionWeighted",
        Dimensions = { new DimensionRecord { Key = "leadership", Title = "رهبری", Weight = 1, CompetencyId = competencyId } },
        Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "کل", ColorHex = "#94A3B8" } },
        Questions =
        {
            new QuestionRecord
            {
                Code = "q1",
                SortOrder = 1,
                QuestionType = "Likert",
                Text = "سؤال پیوند",
                Weight = 1,
                MinValue = 1,
                MaxValue = 5,
                DimensionKey = "leadership"
            }
        }
    };

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
