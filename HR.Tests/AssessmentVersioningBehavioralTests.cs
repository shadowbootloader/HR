using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Behavioral assessment versioning: live definition Version plus frozen
/// attempt title/category/version snapshots. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentVersioningBehavioralTests
{
    private const string AdminDenied = "فقط مدیر سامانه به این بخش دسترسی دارد.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    [Fact]
    public async Task SaveAttemptAsync_SnapshotsVersionTitleAndCategory()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, assessmentId) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        Guid attemptId;
        try
        {
            await using var db = store.Open();
            attemptId = await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        var definition = await fresh.Assessments.SingleAsync(item => item.AssessmentId == assessmentId);
        var attempt = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(1, definition.Version);
        Assert.Equal(1, attempt.AssessmentVersion);
        Assert.Equal(definition.Title, attempt.AssessmentTitleSnapshot);
        Assert.Equal(definition.Category, attempt.AssessmentCategorySnapshot);
        Assert.Equal("ارزیابی مدیر", attempt.AssessmentTitleSnapshot);
        Assert.Equal("شغلی", attempt.AssessmentCategorySnapshot);
    }

    [Fact]
    public async Task HistoryAndRecent_KeepFrozenSnapshot_AfterLiveDefinitionChanges()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, assessmentId) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        Guid firstAttemptId;
        try
        {
            await using var db = store.Open();
            firstAttemptId = await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using (var mutate = store.Open())
        {
            var definition = await mutate.Assessments.SingleAsync(item => item.AssessmentId == assessmentId);
            definition.Title = "عنوان نسخه دو";
            definition.Category = "دسته نسخه دو";
            definition.Version = 2;
            await mutate.SaveChangesAsync();
        }

        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            var history = Assert.Single(await service.HistoryAsync(employeeId));
            var recent = Assert.Single(await service.RecentAsync(10));
            Assert.Equal(firstAttemptId, history.AttemptId);
            Assert.Equal("ارزیابی مدیر", history.Title);
            Assert.Equal("شغلی", history.Category);
            Assert.Equal(1, history.Version);
            Assert.Equal("ارزیابی مدیر", recent.Title);
            Assert.Equal("شغلی", recent.Category);
            Assert.Equal(1, recent.Version);
        }
        finally
        {
            AuthSession.SignOut();
        }

        SignIn(AppRoles.Hr);
        Guid secondAttemptId;
        try
        {
            await using var db = store.Open();
            secondAttemptId = await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }

        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var history = await new AssessmentService(db).HistoryAsync(employeeId);
            Assert.Equal(2, history.Count);
            var latest = history[0];
            var original = history[1];
            Assert.Equal(secondAttemptId, latest.AttemptId);
            Assert.Equal("عنوان نسخه دو", latest.Title);
            Assert.Equal("دسته نسخه دو", latest.Category);
            Assert.Equal(2, latest.Version);
            Assert.Equal(firstAttemptId, original.AttemptId);
            Assert.Equal("ارزیابی مدیر", original.Title);
            Assert.Equal("شغلی", original.Category);
            Assert.Equal(1, original.Version);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        var first = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == firstAttemptId);
        var second = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == secondAttemptId);
        Assert.Equal(1, first.AssessmentVersion);
        Assert.Equal("ارزیابی مدیر", first.AssessmentTitleSnapshot);
        Assert.Equal("شغلی", first.AssessmentCategorySnapshot);
        Assert.Equal(2, second.AssessmentVersion);
        Assert.Equal("عنوان نسخه دو", second.AssessmentTitleSnapshot);
        Assert.Equal("دسته نسخه دو", second.AssessmentCategorySnapshot);
    }

    [Fact]
    public async Task RecordSelfAssessmentAsync_CapturesFrozenSnapshots()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        await store.BootstrapCatalogAsync();
        SignIn(AppRoles.Hr);
        try
        {
            await using var db = store.Open();
            await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SampleScores());
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using (var mutate = store.Open())
        {
            var self = await mutate.Assessments.SingleAsync(item => item.Code == SelfAssessmentCatalog.Code);
            self.Title = "خودارزیابی ویرایش‌شده";
            self.Category = "دسته خودارزیابی جدید";
            self.Version = 4;
            await mutate.SaveChangesAsync();
        }

        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var history = Assert.Single(await new AssessmentService(db).HistoryAsync(employeeId, includeSelfAssessment: true),
                item => item.AssessmentCode == SelfAssessmentCatalog.Code);
            Assert.Equal("خودارزیابی", history.Title);
            Assert.Equal("خودارزیابی", history.Category);
            Assert.Equal(1, history.Version);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        var attempt = await fresh.AssessmentAttempts.SingleAsync(item => item.Assessment.Code == SelfAssessmentCatalog.Code);
        Assert.Equal(1, attempt.AssessmentVersion);
        Assert.Equal("خودارزیابی", attempt.AssessmentTitleSnapshot);
        Assert.Equal("خودارزیابی", attempt.AssessmentCategorySnapshot);
    }

    [Fact]
    public async Task LegacyAttempt_WithEmptySnapshots_FallsBackToLiveDefinition()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, assessmentId) = await store.SeedEmployeeAndManagerEvalAsync();

        await using (var db = store.Open())
        {
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                AssessmentId = assessmentId,
                EmployeeId = employeeId,
                Status = "Completed",
                StartedAt = DateTime.UtcNow,
                SubmittedAt = DateTime.UtcNow,
                TotalScore = 55,
                LevelLabel = "قابل قبول",
                AssessmentVersion = null,
                AssessmentTitleSnapshot = null,
                AssessmentCategorySnapshot = "   "
            });
            await db.SaveChangesAsync();
        }

        await using (var mutate = store.Open())
        {
            var definition = await mutate.Assessments.SingleAsync(item => item.AssessmentId == assessmentId);
            definition.Title = "عنوان زنده";
            definition.Category = "دسته زنده";
            definition.Version = 3;
            await mutate.SaveChangesAsync();
        }

        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var history = Assert.Single(await new AssessmentService(db).HistoryAsync(employeeId));
            Assert.Equal("عنوان زنده", history.Title);
            Assert.Equal("دسته زنده", history.Category);
            Assert.Equal(3, history.Version);
            Assert.Equal(55, history.TotalScore);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task EmptyCatalogReads_StillPerformZeroWrites_AndDoNotSeed()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var writes = new CountingSaveChangesInterceptor();
        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open(writes);
            var service = new AssessmentService(db);
            Assert.Empty(await service.ListAsync());
            Assert.Null(await service.GetByCodeAsync(ManagerAssessmentSeed.Code));
            Assert.Empty(await service.HistoryAsync(Guid.NewGuid()));
            Assert.Empty(await service.RecentAsync(10));
        }
        finally
        {
            AuthSession.SignOut();
        }

        Assert.Equal(0, writes.Calls);
        await using var fresh = store.Open();
        Assert.Equal(0, await fresh.Assessments.CountAsync());
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SignedOutAndViewer_RemainUnauthorized_AndSeedPreservesVersion()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignOut();
        await using (var db = store.Open())
        {
            var signedOut = new AssessmentService(db);
            Assert.Equal(SignInRequired, (await Assert.ThrowsAsync<UnauthorizedAccessException>(() => signedOut.HistoryAsync(Guid.NewGuid()))).Message);
        }

        await store.BootstrapCatalogAsync();
        await using (var bump = store.Open())
        {
            var manager = await bump.Assessments.SingleAsync(item => item.Code == ManagerAssessmentSeed.Code);
            manager.Version = 5;
            manager.Title = "عنوان حفظ‌شده";
            await bump.SaveChangesAsync();
        }

        await store.BootstrapCatalogAsync();
        await using (var afterSeed = store.Open())
        {
            var manager = await afterSeed.Assessments.SingleAsync(item => item.Code == ManagerAssessmentSeed.Code);
            Assert.Equal(5, manager.Version);
            Assert.Equal("عنوان حفظ‌شده", manager.Title);
            Assert.Equal(DefaultAssessmentsCatalog.ExpectedTotalSeededCount, await afterSeed.Assessments.CountAsync());
            Assert.All(await afterSeed.Assessments.ToListAsync(), item => Assert.True(item.Version >= 1));
        }

        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAttemptAsync(ManagerAttempt(employeeId)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RecordSelfAssessmentAsync(employeeId, SampleScores()));
            var seed = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SeedCatalogAsync());
            Assert.Equal(AdminDenied, seed.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
    }

    private static AttemptSave ManagerAttempt(Guid employeeId) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = ManagerAssessmentSeed.Code,
        SubmittedAt = DateTime.UtcNow,
        Answers =
        {
            new AnswerSave { QuestionCode = "q1", NumericValue = 4 },
            new AnswerSave { QuestionCode = "q2", OptionCode = "b" },
            new AnswerSave { QuestionCode = "q3", NumericValue = 8 },
            new AnswerSave { QuestionCode = "q4", NumericValue = 4 },
            new AnswerSave { QuestionCode = "q5", NumericValue = 7 },
            new AnswerSave { QuestionCode = "q6", TextValue = "بازخورد کتبی دادم." }
        }
    };

    private static SelfAssessmentScores SampleScores() => new()
    {
        Discipline = 80,
        Speed = 70,
        Effort = 90,
        Negotiation = 60,
        Patience = 75,
        Creativity = 85,
        Punctuality = 65,
        Teamwork = 88,
        Accuracy = 77,
        Planning = 72
    };

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
