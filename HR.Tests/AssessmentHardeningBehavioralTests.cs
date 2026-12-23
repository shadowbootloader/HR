using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Behavioral P0-3 hardening: seed-on-read removal, catalog bootstrap,
/// definition/attempt separation, borrowed-context rollback, and authorization.
/// SQLite is not SQL Server and does not prove SQL Server behavior.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentHardeningBehavioralTests
{
    private const string AdminDenied = "فقط مدیر سامانه به این بخش دسترسی دارد.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    [Fact]
    public async Task EmptyCatalogReads_PerformZeroWrites_AndDoNotSeed()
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
            Assert.Empty(await service.PendingAsync(Guid.NewGuid()));
            Assert.Empty(await service.ScoreAveragesAsync());
            Assert.Empty(await service.RecentAsync(10));
        }
        finally
        {
            AuthSession.SignOut();
        }

        Assert.Equal(0, writes.Calls);
        await using var fresh = store.Open();
        Assert.Equal(0, await fresh.Assessments.CountAsync());
        Assert.Equal(0, await fresh.AssessmentQuestions.CountAsync());
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
        Assert.Equal(0, await fresh.AssessmentAnswers.CountAsync());
        Assert.Equal(0, await fresh.AssessmentAssignments.CountAsync());
    }

    [Fact]
    public async Task SignedOut_ReadEntryPoints_AreRejected_AndWriteNothing()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignOut();
        await using var db = store.Open();
        var service = new AssessmentService(db);

        Assert.Equal(SignInRequired, (await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ListAsync())).Message);
        Assert.Equal(SignInRequired, (await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetByCodeAsync("manager-eval"))).Message);
        Assert.Equal(SignInRequired, (await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.HistoryAsync(Guid.NewGuid()))).Message);
        Assert.Equal(SignInRequired, (await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.PendingAsync(Guid.NewGuid()))).Message);
        Assert.Equal(SignInRequired, (await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ScoreAveragesAsync())).Message);
        Assert.Equal(SignInRequired, (await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RecentAsync(5))).Message);

        await using var fresh = store.Open();
        Assert.Equal(0, await fresh.Assessments.CountAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    [InlineData(AppRoles.Hr)]
    public async Task SeedCatalogAsync_RequiresAdminOrStartupBootstrap(string? role)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        if (role == null) AuthSession.SignOut();
        else SignIn(role);
        try
        {
            await using var db = store.Open();
            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                new AssessmentService(db).SeedCatalogAsync());
            Assert.Equal(role == null ? SignInRequired : AdminDenied, error.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.Equal(0, await fresh.Assessments.CountAsync());
    }

    [Fact]
    public async Task AdminSeedCatalogAsync_IsAuthorizedAndIdempotent()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Admin);
        try
        {
            await using (var db = store.Open())
            {
                var service = new AssessmentService(db);
                await service.SeedCatalogAsync();
                await service.SeedCatalogAsync();
            }
        }
        finally
        {
            AuthSession.SignOut();
        }

        await AssertCatalogSeededOnceAsync(store);
    }

    [Fact]
    public async Task StartupBootstrap_SeedsWithoutASession_AndIsIdempotent()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignOut();

        await store.BootstrapCatalogAsync();
        await store.BootstrapCatalogAsync();

        await AssertCatalogSeededOnceAsync(store);

        Guid[] questionIds;
        await using (var first = store.Open())
        {
            questionIds = await first.AssessmentQuestions
                .Where(item => item.Assessment.Code == ManagerAssessmentSeed.Code)
                .OrderBy(item => item.Code)
                .Select(item => item.QuestionId)
                .ToArrayAsync();
        }

        await store.BootstrapCatalogAsync();
        await using var second = store.Open();
        var again = await second.AssessmentQuestions
            .Where(item => item.Assessment.Code == ManagerAssessmentSeed.Code)
            .OrderBy(item => item.Code)
            .Select(item => item.QuestionId)
            .ToArrayAsync();
        Assert.Equal(questionIds, again);
        Assert.Equal("مهارتی", await second.Assessments.Where(item => item.Code == ManagerAssessmentSeed.Code).Select(item => item.Category).SingleAsync());
    }

    [Fact]
    public async Task RecordSelfAssessmentAsync_DoesNotSeed_WhenCatalogIsMissing()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        try
        {
            await using var db = store.Open();
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SampleScores()));
            Assert.Equal("آزمون پیدا نشد.", error.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.False(await fresh.Assessments.AnyAsync(item => item.Code == SelfAssessmentCatalog.Code));
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task AttemptSnapshot_KeepsScoreAndLevel_WhenDefinitionLaterChanges()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, assessmentId) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        Guid attemptId;
        double storedScore;
        string? storedLevel;
        try
        {
            await using var db = store.Open();
            attemptId = await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));
            var saved = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
            storedScore = saved.TotalScore!.Value;
            storedLevel = saved.LevelLabel;
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using (var mutate = store.Open())
        {
            var definition = await mutate.Assessments.Include(item => item.Levels).SingleAsync(item => item.AssessmentId == assessmentId);
            definition.Title = "عنوان عوض‌شده";
            definition.Category = "دسته عوض‌شده";
            foreach (var level in definition.Levels)
                level.Label = "سطح عوض‌شده";
            await mutate.SaveChangesAsync();
        }

        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var history = Assert.Single(await new AssessmentService(db).HistoryAsync(employeeId));
            Assert.Equal(attemptId, history.AttemptId);
            Assert.Equal(storedScore, history.TotalScore);
            Assert.Equal(storedLevel, history.LevelLabel);
            Assert.Equal("ارزیابی مدیر", history.Title);
            Assert.Equal("شغلی", history.Category);
            Assert.Equal(1, history.Version);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        var attempt = await fresh.AssessmentAttempts.Include(item => item.Answers).SingleAsync();
        Assert.Equal(storedScore, attempt.TotalScore);
        Assert.Equal(storedLevel, attempt.LevelLabel);
        Assert.Equal(6, attempt.Answers.Count);
        Assert.All(attempt.Answers, answer => Assert.Equal(attempt.AttemptId, answer.AttemptId));
    }

    [Fact]
    public async Task SelfAssessmentWorkflow_WritesSeparateAttempt_AndSkipsUnchangedScores()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        await store.BootstrapCatalogAsync();
        SignIn(AppRoles.Hr);
        try
        {
            await using (var db = store.Open())
            {
                var service = new AssessmentService(db);
                await service.RecordSelfAssessmentAsync(employeeId, SampleScores());
                await service.RecordSelfAssessmentAsync(employeeId, SampleScores());
                await service.RecordSelfAssessmentAsync(employeeId, SampleScores(planning: 10));

            }
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.Equal(0, await fresh.EmployeeSelfAssessments.CountAsync());
        var attempts = await fresh.AssessmentAttempts
            .Include(item => item.Answers)
            .Where(item => item.Assessment.Code == SelfAssessmentCatalog.Code)
            .OrderBy(item => item.SubmittedAt)
            .ToListAsync();
        Assert.Equal(2, attempts.Count);
        Assert.All(attempts, attempt =>
        {
            Assert.Equal(employeeId, attempt.EmployeeId);
            Assert.Equal(10, attempt.Answers.Count);
            Assert.NotNull(attempt.TotalScore);
            Assert.False(string.IsNullOrWhiteSpace(attempt.LevelLabel));
        });
        Assert.NotEqual(attempts[0].TotalScore, attempts[1].TotalScore);
    }

    [Fact]
    public async Task SeedCatalogAsync_OwnedFailure_ClearsTracker_AndRetrySucceeds()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Admin);
        try
        {
            var fail = new FailOnceSaveChangesInterceptor();
            await using (var db = store.Open(fail))
            {
                var service = new AssessmentService(db);
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SeedCatalogAsync());
                Assert.Equal("forced-assessment-persistence-failure", error.Message);
                Assert.DoesNotContain(db.ChangeTracker.Entries(), entry =>
                    entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

                await using (var freshAfterFailure = store.Open())
                    Assert.Equal(0, await freshAfterFailure.Assessments.CountAsync());

                await service.SeedCatalogAsync();
            }
        }
        finally
        {
            AuthSession.SignOut();
        }

        await AssertCatalogSeededOnceAsync(store);
    }

    [Fact]
    public async Task BorrowedContext_CallerOwnedFailure_DoesNotRollbackCallerTransaction_ButClearsPoisonedTracker()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        try
        {
            var fail = new FailOnceSaveChangesInterceptor();
            await using var db = store.Open(fail);
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId)));
                Assert.Equal("forced-assessment-persistence-failure", error.Message);
                Assert.NotNull(db.Database.CurrentTransaction);
                Assert.DoesNotContain(db.ChangeTracker.Entries(), entry =>
                    entry.Entity is AssessmentAttempt or AssessmentAnswer
                    && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
                await tx.RollbackAsync();
            }

            db.ChangeTracker.Clear();
            await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync());
        Assert.Equal(6, await fresh.AssessmentAnswers.CountAsync());
    }

    [Fact]
    public async Task ViewerAndSignedOut_CannotUseWriteOrSeedEntryPoints()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        await store.BootstrapCatalogAsync();
        var beforeAssessments = 0;
        await using (var count = store.Open())
            beforeAssessments = await count.Assessments.CountAsync();

        foreach (var role in new string?[] { null, AppRoles.Viewer })
        {
            if (role == null) AuthSession.SignOut();
            else SignIn(role);
            try
            {
                await using var db = store.Open();
                var service = new AssessmentService(db);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAttemptAsync(ManagerAttempt(employeeId)));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RecordSelfAssessmentAsync(employeeId, SampleScores()));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AssignAsync(employeeId, ManagerAssessmentSeed.Code, DateTime.Today.AddDays(2)));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateAsync(new AssessmentRecord
                {
                    Title = "ممنوع",
                    Questions = { new QuestionRecord { Code = "q1", Text = "سؤال", SortOrder = 1 } }
                }));
                var seed = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SeedCatalogAsync());
                Assert.Equal(role == null ? SignInRequired : AdminDenied, seed.Message);
            }
            finally
            {
                AuthSession.SignOut();
            }
        }

        await using var fresh = store.Open();
        Assert.Equal(beforeAssessments, await fresh.Assessments.CountAsync());
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
        Assert.Equal(0, await fresh.AssessmentAssignments.CountAsync());
        Assert.False(await fresh.Assessments.AnyAsync(item => item.Title == "ممنوع"));
    }

    [Fact]
    public async Task Hr_CannotSeedCatalog_ButCanAssignAfterBootstrap()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            var seed = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SeedCatalogAsync());
            Assert.Equal(AdminDenied, seed.Message);

            var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AssignAsync(employeeId, "disc-short", DateTime.Today.AddDays(4)));
            Assert.Equal("آزمون پیدا نشد.", missing.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await store.BootstrapCatalogAsync();
        SignIn(AppRoles.Hr);
        try
        {
            await using var db = store.Open();
            await new AssessmentService(db).AssignAsync(employeeId, "disc-short", DateTime.Today.AddDays(4));
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.Equal(1, await fresh.AssessmentAssignments.CountAsync());
    }

    private static async Task AssertCatalogSeededOnceAsync(SqlitePersonnelStore store)
    {
        await using var fresh = store.Open();
        Assert.Equal(1, await fresh.Assessments.CountAsync(item => item.Code == ManagerAssessmentSeed.Code));
        Assert.Equal(1, await fresh.Assessments.CountAsync(item => item.Code == SelfAssessmentCatalog.Code));
        Assert.Equal(1, await fresh.Assessments.CountAsync(item => item.Code == "disc-short"));
        Assert.Equal(1, await fresh.Assessments.CountAsync(item => item.Code == "big-five-short"));
        Assert.Equal(DefaultAssessmentsCatalog.ExpectedTotalSeededCount, await fresh.Assessments.CountAsync());
        Assert.Equal(10, await fresh.AssessmentQuestions.CountAsync(item => item.Assessment.Code == SelfAssessmentCatalog.Code));
        Assert.Equal(4, await fresh.AssessmentLevels.CountAsync(item => item.Assessment.Code == SelfAssessmentCatalog.Code));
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

    private static SelfAssessmentScores SampleScores(byte planning = 72) => new()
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
        Planning = planning
    };

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
