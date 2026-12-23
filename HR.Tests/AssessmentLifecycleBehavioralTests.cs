using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Assessment draft/publish/version/retire/clone lifecycle and immutable attempts.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentLifecycleBehavioralTests
{
    [Fact]
    public async Task Lifecycle_CreateDraftThroughClone_KeepsHistoricalAttemptsImmutable()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        Guid draftId;
        Guid publishedId;
        Guid versionDraftId;
        Guid cloneId;
        Guid attemptId;
        AssessmentAttempt frozen;
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);

            var draft = await service.CreateDraftAsync(Sample("life-eval", "پیش‌نویس چرخه"));
            draftId = draft.AssessmentId;
            Assert.Equal(AssessmentStatuses.Draft, draft.Status);
            Assert.Equal(1, draft.Version);

            var storedDraft = await db.Assessments.SingleAsync(item => item.AssessmentId == draftId);
            Assert.False(storedDraft.IsActive);

            var updated = await service.UpdateDraftAsync(draftId, Sample("life-eval", "پیش‌نویس ویرایش‌شده"));
            Assert.Equal("پیش‌نویس ویرایش‌شده", updated.Title);
            Assert.Equal(AssessmentStatuses.Draft, updated.Status);

            var published = await service.PublishAsync(draftId);
            publishedId = published.AssessmentId;
            Assert.Equal(AssessmentStatuses.Published, published.Status);
            Assert.Equal("پیش‌نویس ویرایش‌شده", published.Title);

            await using (var check = store.Open())
            {
                var live = await check.Assessments.SingleAsync(item => item.AssessmentId == publishedId);
                Assert.True(live.IsActive);
                Assert.NotNull(live.PublishedAt);
            }

            attemptId = await service.SaveAttemptAsync(LikertAttempt(employeeId, "life-eval"));
            await using (var snapshot = store.Open())
            {
                frozen = await snapshot.AssessmentAttempts.AsNoTracking()
                    .SingleAsync(item => item.AttemptId == attemptId);
            }

            var version = await service.CreateNewVersionAsync(publishedId);
            versionDraftId = version.AssessmentId;
            Assert.Equal(AssessmentStatuses.Draft, version.Status);
            Assert.Equal(2, version.Version);
            Assert.Equal(publishedId, version.ParentAssessmentId);
            Assert.Equal("life-eval", version.Code);
            Assert.NotEqual(publishedId, versionDraftId);

            var publishedV2 = await service.PublishAsync(versionDraftId);
            Assert.Equal(AssessmentStatuses.Published, publishedV2.Status);
            Assert.Equal(2, publishedV2.Version);

            await using (var afterPublish = store.Open())
            {
                var previous = await afterPublish.Assessments.SingleAsync(item => item.AssessmentId == publishedId);
                Assert.Equal(AssessmentStatuses.Retired, previous.Status);
                Assert.False(previous.IsActive);
            }

            var retired = await service.RetireAsync(versionDraftId);
            Assert.Equal(AssessmentStatuses.Retired, retired.Status);

            var blockedRetired = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AssignAsync(employeeId, "life-eval", DateTime.Today.AddDays(4)));
            Assert.Contains("بازنشسته", blockedRetired.Message);

            var history = Assert.Single(await service.HistoryAsync(employeeId), item => item.AssessmentCode == "life-eval");
            Assert.Equal(attemptId, history.AttemptId);
            Assert.Equal(1, history.Version);
            Assert.Equal("پیش‌نویس ویرایش‌شده", history.Title);

            var reactivated = await service.ReactivateAsync(versionDraftId);
            Assert.Equal(AssessmentStatuses.Published, reactivated.Status);

            var clone = await service.CloneAsync(versionDraftId, "life-eval-copy");
            cloneId = clone.AssessmentId;
            Assert.Equal(AssessmentStatuses.Draft, clone.Status);
            Assert.Equal(1, clone.Version);
            Assert.Null(clone.ParentAssessmentId);
            Assert.Equal("life-eval-copy", clone.Code);
            Assert.NotEqual(versionDraftId, cloneId);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        var attempt = await fresh.AssessmentAttempts.AsNoTracking().SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(frozen.AssessmentId, attempt.AssessmentId);
        Assert.Equal(frozen.TotalScore, attempt.TotalScore);
        Assert.Equal(frozen.LevelLabel, attempt.LevelLabel);
        Assert.Equal(frozen.AssessmentVersion, attempt.AssessmentVersion);
        Assert.Equal(frozen.AssessmentTitleSnapshot, attempt.AssessmentTitleSnapshot);
        Assert.Equal(frozen.AssessmentCategorySnapshot, attempt.AssessmentCategorySnapshot);
        Assert.Equal(frozen.SubmittedAt, attempt.SubmittedAt);
        Assert.Equal(publishedId, attempt.AssessmentId);

        var original = await fresh.Assessments.AsNoTracking().SingleAsync(item => item.AssessmentId == publishedId);
        Assert.Equal(1, original.Version);
        Assert.Equal("پیش‌نویس ویرایش‌شده", original.Title);

        var answers = await fresh.AssessmentAnswers.CountAsync(item => item.AttemptId == attemptId);
        Assert.Equal(1, answers);
        Assert.Equal(AssessmentStatuses.Draft, (await fresh.Assessments.SingleAsync(item => item.AssessmentId == cloneId)).Status);
    }

    [Fact]
    public async Task PublishAsync_RejectsMissingQuestionsInvalidWeightsOptionsAndLevels()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Hr);
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);

            var empty = await service.CreateDraftAsync(new AssessmentRecord
            {
                Code = "empty-draft",
                Title = "بدون سؤال",
                Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "کل" } }
            });
            var noQuestions = await Assert.ThrowsAsync<InvalidOperationException>(() => service.PublishAsync(empty.AssessmentId));
            Assert.Contains("سؤال", noQuestions.Message);

            var badWeight = Sample("bad-weight", "وزن نامعتبر");
            badWeight.Questions[0].Weight = 0;
            var weightDraft = await service.CreateDraftAsync(badWeight);
            var weightError = await Assert.ThrowsAsync<InvalidOperationException>(() => service.PublishAsync(weightDraft.AssessmentId));
            Assert.Contains("وزن", weightError.Message);

            var noLevels = Sample("no-levels", "بدون سطح");
            noLevels.Levels.Clear();
            var levelDraft = await service.CreateDraftAsync(noLevels);
            var levelError = await Assert.ThrowsAsync<InvalidOperationException>(() => service.PublishAsync(levelDraft.AssessmentId));
            Assert.Contains("سطح", levelError.Message);

            var badLevel = Sample("bad-level", "سطح نامعتبر");
            badLevel.Levels[0].MinScore = 80;
            badLevel.Levels[0].MaxScore = 10;
            var badLevelDraft = await service.CreateDraftAsync(badLevel);
            var badLevelError = await Assert.ThrowsAsync<InvalidOperationException>(() => service.PublishAsync(badLevelDraft.AssessmentId));
            Assert.Contains("سطح", badLevelError.Message);

            var choice = Sample("choice-draft", "بدون گزینه");
            choice.Questions[0].QuestionType = "SingleChoice";
            choice.Questions[0].Options.Clear();
            var choiceDraft = await service.CreateDraftAsync(choice);
            var optionError = await Assert.ThrowsAsync<InvalidOperationException>(() => service.PublishAsync(choiceDraft.AssessmentId));
            Assert.Contains("گزینه", optionError.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task UpdateDraftAsync_IsRejectedOnPublishedAndRetired()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Admin);
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            var draft = await service.CreateDraftAsync(Sample("locked-eval", "قفل"));
            await service.PublishAsync(draft.AssessmentId);

            var publishedError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.UpdateDraftAsync(draft.AssessmentId, Sample("locked-eval", "نباید")));
            Assert.Contains("پیش‌نویس", publishedError.Message);

            await service.RetireAsync(draft.AssessmentId);
            var retiredError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.UpdateDraftAsync(draft.AssessmentId, Sample("locked-eval", "نباید")));
            Assert.Contains("پیش‌نویس", retiredError.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task AssignAsync_IsBlockedOnDraftAndRetired_WhileHistoryRemainsReadable()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        Guid attemptId;
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            var draft = await service.CreateDraftAsync(Sample("assign-eval", "اختصاص"));
            var draftError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AssignAsync(employeeId, "assign-eval", DateTime.Today.AddDays(1)));
            Assert.Equal("آزمون پیش‌نویس قابل اختصاص یا اجرا نیست.", draftError.Message);

            await service.PublishAsync(draft.AssessmentId);
            await service.AssignAsync(employeeId, "assign-eval", DateTime.Today.AddDays(1));
            attemptId = await service.SaveAttemptAsync(LikertAttempt(employeeId, "assign-eval"));
            await service.RetireAsync(draft.AssessmentId);

            var retiredError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AssignAsync(employeeId, "assign-eval", DateTime.Today.AddDays(2)));
            Assert.Equal("آزمون بازنشسته قابل اختصاص یا اجرا نیست.", retiredError.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }

        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var history = Assert.Single(await new AssessmentService(db).HistoryAsync(employeeId),
                item => item.AssessmentCode == "assign-eval");
            Assert.Equal(attemptId, history.AttemptId);
            Assert.Equal("اختصاص", history.Title);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task LifecycleWrites_RequirePeopleManagement(string? role)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        if (role == null) AuthSession.SignOut();
        else SignIn(role);
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateDraftAsync(Sample("denied", "ممنوع")));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.PublishAsync(Guid.NewGuid()));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RetireAsync(Guid.NewGuid()));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static AssessmentRecord Sample(string code, string title) => new()
    {
        Code = code,
        Title = title,
        Category = "مهارتی",
        ScoringMode = "weightedSum",
        Questions =
        {
            new QuestionRecord
            {
                Code = "q1",
                SortOrder = 1,
                QuestionType = "Likert",
                Text = "سؤال چرخه عمر",
                Weight = 1,
                MinValue = 1,
                MaxValue = 5
            }
        },
        Levels =
        {
            new LevelRecord { MinScore = 0, MaxScore = 49.99, Label = "نیاز به توسعه", ColorHex = "#FB7185" },
            new LevelRecord { MinScore = 50, MaxScore = 100, Label = "قوی", ColorHex = "#34D399" }
        }
    };

    private static AttemptSave LikertAttempt(Guid employeeId, string code) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        SubmittedAt = DateTime.UtcNow,
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = 4 } }
    };

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
