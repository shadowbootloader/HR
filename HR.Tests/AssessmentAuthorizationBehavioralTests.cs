using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Behavioral P0-3 tests. Each case calls a real service against real SQLite
/// relational persistence and verifies rows in a fresh context.
/// SQLite is not SQL Server and does not prove SQL Server behavior.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentAuthorizationBehavioralTests
{
    private const string AccessDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    [Fact]
    public async Task SignedOut_SaveAttemptAsync_DoesNotWriteAttemptOrAnswerRows()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        var before = await SnapshotAsync(store);
        AuthSession.SignOut();

        await using (var db = store.Open())
        {
            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId)));
            Assert.Equal(SignInRequired, error.Message);
        }

        var factoryError = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            new AssessmentService(store.Factory()).SaveAttemptAsync(ManagerAttempt(employeeId)));
        Assert.Equal(SignInRequired, factoryError.Message);

        await AssertUnchangedAsync(store, before);
    }

    [Fact]
    public async Task Viewer_SaveAttemptAsync_DoesNotWriteAttemptOrAnswerRows()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        var before = await SnapshotAsync(store);
        SignIn(AppRoles.Viewer);
        try
        {
            await using (var db = store.Open())
            {
                var borrowed = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId)));
                Assert.Equal(AccessDenied, borrowed.Message);
            }

            var factory = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                new AssessmentService(store.Factory()).SaveAttemptAsync(ManagerAttempt(employeeId)));
            Assert.Equal(AccessDenied, factory.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await AssertUnchangedAsync(store, before);
    }

    [Fact]
    public async Task Viewer_RecordSelfAssessmentAsync_DoesNotWriteSelfAssessmentRows()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        var before = await SnapshotAsync(store);
        SignIn(AppRoles.Viewer);
        try
        {
            await using (var db = store.Open())
            {
                var borrowed = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SampleScores()));
                Assert.Equal(AccessDenied, borrowed.Message);
            }

            var factory = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                new AssessmentService(store.Factory()).RecordSelfAssessmentAsync(employeeId, SampleScores()));
            Assert.Equal(AccessDenied, factory.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await AssertUnchangedAsync(store, before);
        await using var fresh = store.Open();
        Assert.False(await fresh.Assessments.AnyAsync(item => item.Code == SelfAssessmentCatalog.Code));
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SignedOut_RecordSelfAssessmentAsync_DoesNotWriteSelfAssessmentRows()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        var before = await SnapshotAsync(store);
        AuthSession.SignOut();

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            new AssessmentService(store.Factory()).RecordSelfAssessmentAsync(employeeId, SampleScores()));
        Assert.Equal(SignInRequired, error.Message);

        await AssertUnchangedAsync(store, before);
    }

    [Fact]
    public async Task Viewer_CreateAssignAndEmployeeWrites_DoNotCreatePartialAssessmentRows()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        var before = await SnapshotAsync(store);
        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var assessments = new AssessmentService(db);
            var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                assessments.CreateAsync(new AssessmentRecord
                {
                    Title = "آزمون ممنوع",
                    Questions = { new QuestionRecord { Code = "q1", Text = "سؤال", SortOrder = 1 } }
                }));
            var assign = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                assessments.AssignAsync(employeeId, ManagerAssessmentSeed.Code, DateTime.Today.AddDays(7)));

            var employees = new EmployeeService(db);
            var createEmployee = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                employees.CreateAsync(EmployeeWithSelfAssessment("0013542419", "viewer-create@example.com")));
            var updateEmployee = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                employees.UpdateAsync(EmployeeWithSelfAssessment("0499370899", "ava-assess@example.com", employeeId)));

            Assert.Equal(AccessDenied, create.Message);
            Assert.Equal(AccessDenied, assign.Message);
            Assert.Equal(AccessDenied, createEmployee.Message);
            Assert.Equal(AccessDenied, updateEmployee.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await AssertUnchangedAsync(store, before);
        await using var fresh = store.Open();
        Assert.Equal(1, await fresh.Employees.CountAsync());
        Assert.Equal(0, await fresh.AssessmentAssignments.CountAsync());
        Assert.False(await fresh.Assessments.AnyAsync(item => item.Title == "آزمون ممنوع"));
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_SaveAttemptAsync_PersistsOwnedAttemptAndAnswers(string role)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, assessmentId) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(role);
        try
        {
            Guid attemptId;
            await using (var db = store.Open())
            {
                attemptId = await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId, forgedScore: 999));
            }

            await using var fresh = store.Open();
            var attempt = await fresh.AssessmentAttempts
                .Include(item => item.Answers)
                .Include(item => item.Assessment)
                .Include(item => item.Employee)
                .SingleAsync();

            Assert.Equal(attemptId, attempt.AttemptId);
            Assert.Equal(employeeId, attempt.EmployeeId);
            Assert.Equal(assessmentId, attempt.AssessmentId);
            Assert.Equal(employeeId, attempt.Employee.EmployeeId);
            Assert.Equal(ManagerAssessmentSeed.Code, attempt.Assessment.Code);
            Assert.Equal("Completed", attempt.Status);
            Assert.NotNull(attempt.SubmittedAt);
            Assert.NotEqual(999, attempt.TotalScore);
            Assert.Equal(6, attempt.Answers.Count);
            Assert.All(attempt.Answers, answer => Assert.Equal(attempt.AttemptId, answer.AttemptId));
            Assert.Equal(6, await fresh.AssessmentAnswers.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_FactorySaveAttemptAsync_PersistsThroughTheUiServiceConstructor(string role)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, assessmentId) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(role);
        try
        {
            var attemptId = await new AssessmentService(store.Factory())
                .SaveAttemptAsync(ManagerAttempt(employeeId));

            await using var fresh = store.Open();
            var attempt = await fresh.AssessmentAttempts.Include(item => item.Answers).SingleAsync();
            Assert.Equal(attemptId, attempt.AttemptId);
            Assert.Equal(employeeId, attempt.EmployeeId);
            Assert.Equal(assessmentId, attempt.AssessmentId);
            Assert.Equal(6, attempt.Answers.Count);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_RecordSelfAssessmentAsync_PersistsCatalogAttemptAndAnswers(string role)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        await store.BootstrapCatalogAsync();
        SignIn(role);
        try
        {
            await using (var db = store.Open())
            {
                await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SampleScores());
            }

            await using var fresh = store.Open();
            var catalog = await fresh.Assessments
                .Include(item => item.Questions)
                .SingleAsync(item => item.Code == SelfAssessmentCatalog.Code);
            var attempt = await fresh.AssessmentAttempts
                .Include(item => item.Answers)
                .SingleAsync();

            Assert.Equal(10, catalog.Questions.Count);
            Assert.Equal(employeeId, attempt.EmployeeId);
            Assert.Equal(catalog.AssessmentId, attempt.AssessmentId);
            Assert.Equal(10, attempt.Answers.Count);
            Assert.All(attempt.Answers, answer =>
            {
                Assert.Equal(attempt.AttemptId, answer.AttemptId);
                Assert.Contains(catalog.Questions, question => question.QuestionId == answer.QuestionId);
            });
            Assert.Equal(80, attempt.Answers.Single(answer =>
                catalog.Questions.Single(question => question.QuestionId == answer.QuestionId).Code == "s1").NumericValue);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Hr_EmployeeCreate_WithSelfAssessment_PersistsEmployeeAndLinkedAttempt()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await store.SeedEmployeeAndManagerEvalAsync();
        await store.BootstrapCatalogAsync();
        var storage = Path.Combine(Path.GetTempPath(), "hr-assess-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storage);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, storage);
        SignIn(AppRoles.Hr);
        try
        {
            var employee = EmployeeWithSelfAssessment("0013542419", "hr-create@example.com");
            await using (var db = store.Open())
            {
                await new EmployeeService(db).CreateAsync(employee);
            }

            await using var fresh = store.Open();
            Assert.True(await fresh.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted));
            var self = await fresh.EmployeeSelfAssessments.SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            Assert.Equal(80, self.Discipline);
            var catalog = await fresh.Assessments.SingleAsync(item => item.Code == SelfAssessmentCatalog.Code);
            var attempt = await fresh.AssessmentAttempts.Include(item => item.Answers)
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            Assert.Equal(catalog.AssessmentId, attempt.AssessmentId);
            Assert.Equal(10, attempt.Answers.Count);
        }
        finally
        {
            AuthSession.SignOut();
            Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
            if (Directory.Exists(storage)) Directory.Delete(storage, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAttemptAsync_PersistenceFailure_LeavesNoPartialRows_AndRetrySucceeds()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        try
        {
            var fail = new FailOnceSaveChangesInterceptor();
            await using (var db = store.Open(fail))
            {
                var service = new AssessmentService(db);
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    service.SaveAttemptAsync(ManagerAttempt(employeeId)));
                Assert.Equal("forced-assessment-persistence-failure", error.Message);
                Assert.DoesNotContain(db.ChangeTracker.Entries(), entry =>
                    entry.Entity is AssessmentAttempt or AssessmentAnswer
                    && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

                await using (var freshAfterFailure = store.Open())
                {
                    Assert.Equal(0, await freshAfterFailure.AssessmentAttempts.CountAsync());
                    Assert.Equal(0, await freshAfterFailure.AssessmentAnswers.CountAsync());
                }

                var attemptId = await service.SaveAttemptAsync(ManagerAttempt(employeeId));
                await using var freshAfterRetry = store.Open();
                var attempt = await freshAfterRetry.AssessmentAttempts.Include(item => item.Answers).SingleAsync();
                Assert.Equal(attemptId, attempt.AttemptId);
                Assert.Equal(6, attempt.Answers.Count);
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task RecordSelfAssessmentAsync_FailureAfterCatalogWrite_RollsBackPartialRows_AndRetrySucceeds()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        await store.BootstrapCatalogAsync();
        SignIn(AppRoles.Hr);
        try
        {
            var fail = new FailOnceSaveChangesInterceptor();
            await using (var db = store.Open(fail))
            {
                var service = new AssessmentService(db);
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    service.RecordSelfAssessmentAsync(employeeId, SampleScores()));
                Assert.Equal("forced-assessment-persistence-failure", error.Message);
                Assert.DoesNotContain(db.ChangeTracker.Entries(), entry =>
                    entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

                await using (var freshAfterFailure = store.Open())
                {
                    Assert.True(await freshAfterFailure.Assessments.AnyAsync(item => item.Code == SelfAssessmentCatalog.Code));
                    Assert.Equal(0, await freshAfterFailure.AssessmentAttempts.CountAsync());
                    Assert.Equal(0, await freshAfterFailure.AssessmentAnswers.CountAsync());
                }

                await service.RecordSelfAssessmentAsync(employeeId, SampleScores());
            }

            await using var freshAfterRetry = store.Open();
            Assert.Equal(1, await freshAfterRetry.Assessments.CountAsync(item => item.Code == SelfAssessmentCatalog.Code));
            Assert.Equal(1, await freshAfterRetry.AssessmentAttempts.CountAsync());
            Assert.Equal(10, await freshAfterRetry.AssessmentAnswers.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task BorrowedContext_JoinsOuterTransaction_AndFailureLeavesNoAssessmentRows()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        try
        {
            var fail = new FailOnceSaveChangesInterceptor();
            await using (var db = store.Open(fail))
            {
                await using (var tx = await db.Database.BeginTransactionAsync())
                {
                    var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                        new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId)));
                    Assert.Equal("forced-assessment-persistence-failure", error.Message);
                    Assert.DoesNotContain(db.ChangeTracker.Entries(), entry =>
                        entry.Entity is AssessmentAttempt or AssessmentAnswer
                        && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
                    await tx.RollbackAsync();
                }

                db.ChangeTracker.Clear();
                var attemptId = await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));
                await using var freshAfterRetry = store.Open();
                Assert.Equal(attemptId, (await freshAfterRetry.AssessmentAttempts.SingleAsync()).AttemptId);
            }

            await using var fresh = store.Open();
            Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync());
            Assert.Equal(6, await fresh.AssessmentAnswers.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task BorrowedContext_OuterRollback_LeavesNoPersistedAssessmentRows()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        try
        {
            await using (var db = store.Open())
            {
                await using (var tx = await db.Database.BeginTransactionAsync())
                {
                    await new AssessmentService(db).SaveAttemptAsync(ManagerAttempt(employeeId));
                    Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
                    await tx.RollbackAsync();
                }
            }

            await using var fresh = store.Open();
            Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
            Assert.Equal(0, await fresh.AssessmentAnswers.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task FactorySaveAttemptAsync_PersistenceFailure_LeavesNoRows_AndRetryOnANewContextSucceeds()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        SignIn(AppRoles.Hr);
        try
        {
            var fail = new FailOnceSaveChangesInterceptor();
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new AssessmentService(store.Factory(fail)).SaveAttemptAsync(ManagerAttempt(employeeId)));
            Assert.Equal("forced-assessment-persistence-failure", error.Message);

            await using (var freshAfterFailure = store.Open())
            {
                Assert.Equal(0, await freshAfterFailure.AssessmentAttempts.CountAsync());
                Assert.Equal(0, await freshAfterFailure.AssessmentAnswers.CountAsync());
            }

            var attemptId = await new AssessmentService(store.Factory())
                .SaveAttemptAsync(ManagerAttempt(employeeId));
            await using var freshAfterRetry = store.Open();
            Assert.Equal(attemptId, (await freshAfterRetry.AssessmentAttempts.SingleAsync()).AttemptId);
            Assert.Equal(6, await freshAfterRetry.AssessmentAnswers.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_CanReadExistingHistoryPendingScoresAndRecentAttempts()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var (employeeId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        await store.BootstrapCatalogAsync();
        SignIn(AppRoles.Hr);
        Guid attemptId;
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            await service.AssignAsync(employeeId, "disc-short", DateTime.Today.AddDays(3));
            attemptId = await service.SaveAttemptAsync(ManagerAttempt(employeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }

        SignIn(AppRoles.Viewer);
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            var history = await service.HistoryAsync(employeeId);
            var pending = await service.PendingAsync(employeeId);
            var averages = await service.ScoreAveragesAsync();
            var recent = await service.RecentAsync(10);
            var listed = await service.ListAsync();

            Assert.Contains(history, item => item.AttemptId == attemptId && item.EmployeeId == employeeId);
            Assert.Contains(pending, item => item.AssessmentCode == "disc-short" && item.EmployeeId == employeeId);
            Assert.True(averages.ContainsKey(employeeId));
            Assert.Contains(recent, item => item.AttemptId == attemptId);
            Assert.Contains(listed, item => item.Code == ManagerAssessmentSeed.Code);
        }
        finally
        {
            AuthSession.SignOut();
        }

        await using var fresh = store.Open();
        Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync(item => item.Assessment.Code == ManagerAssessmentSeed.Code));
        Assert.Equal(6, await fresh.AssessmentAnswers.CountAsync(item => item.Attempt.Assessment.Code == ManagerAssessmentSeed.Code));
    }

    [Fact]
    public void AssessmentWriteEntryPoints_RequirePeopleManagementBeforePersistence()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Assessments", "AssessmentService.cs"));
        Assert.StartsWith("AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);", FirstStatement(source, "SaveAttemptCoreAsync"));
        Assert.Contains("RequireRecordAttempt", MethodBody(source, "SaveAttemptCoreAsync"));
        var replayAt = MethodBody(source, "SaveAttemptCoreAsync").IndexOf("FindReplayAttemptIdAsync", StringComparison.Ordinal);
        var permissionAt = MethodBody(source, "SaveAttemptCoreAsync").IndexOf("RequirePermission", StringComparison.Ordinal);
        var recordAccessAt = MethodBody(source, "SaveAttemptCoreAsync").IndexOf("RequireRecordAttempt", StringComparison.Ordinal);
        Assert.True(permissionAt >= 0 && recordAccessAt > permissionAt && replayAt > recordAccessAt);
        Assert.StartsWith("AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);", FirstStatement(source, "RecordSelfAssessmentAsync"));
        Assert.StartsWith("AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);", FirstStatement(source, "AssignAsync"));
        Assert.StartsWith("AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);", FirstStatement(source, "CreateAsync"));
        Assert.StartsWith("AssessmentCatalogBootstrap.RequireSeedAuthorization();", FirstStatement(source, "SeedCatalogAsync"));
        Assert.StartsWith("AccessGuard.RequireAuthenticated();", FirstStatement(source, "ListAsync"));
        Assert.StartsWith("AccessGuard.RequireAuthenticated();", FirstStatement(source, "GetByCodeAsync"));
        Assert.StartsWith("AccessGuard.RequireAuthenticated();", FirstStatement(source, "HistoryAsync"));
        Assert.StartsWith("AccessGuard.RequireAuthenticated();", FirstStatement(source, "PendingAsync"));
        Assert.StartsWith("AccessGuard.RequireAuthenticated();", FirstStatement(source, "ScoreAveragesAsync"));
        Assert.StartsWith("AccessGuard.RequireAuthenticated();", FirstStatement(source, "RecentAsync"));
        Assert.DoesNotContain("EnsureManagerSeedAsync", source);
        Assert.DoesNotContain("EnsurePersonalityAsync", source);
        Assert.DoesNotContain("EnsureSelfAssessmentAsync", source);

        var employee = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Data", "EmployeeService.cs"));
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);", MethodBody(employee, "CreateAsync"));
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);", MethodBody(employee, "UpdateAsync"));
        Assert.Contains("RecordSelfAssessmentAsync", MethodBody(employee, "CreateAsync"));
        Assert.Contains("UpdateCoreAsync", MethodBody(employee, "UpdateAsync"));
        Assert.Contains("RecordSelfAssessmentAsync", MethodBody(employee, "UpdateCoreAsync"));
    }

    private static AttemptSave ManagerAttempt(Guid employeeId, double? forgedScore = null) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = ManagerAssessmentSeed.Code,
        TotalScore = forgedScore ?? 0,
        LevelLabel = forgedScore == null ? null : "جعلی",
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

    private static Employee EmployeeWithSelfAssessment(string nationalCode, string email, Guid? id = null)
    {
        var employee = SqlitePersonnelStore.NewEmployee(nationalCode, email, id);
        employee.SelfAssessment = new EmployeeSelfAssessment
        {
            EmployeeSelfAssessmentId = Guid.NewGuid(),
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
        employee.Supplement = new EmployeeSupplement
        {
            PositionTitle = "کارشناس",
            PersonnelCode = "P-" + nationalCode[^4..],
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 0
        };
        return employee;
    }

    private static async Task<AssessmentSnapshot> SnapshotAsync(SqlitePersonnelStore store)
    {
        await using var db = store.Open();
        return new AssessmentSnapshot(
            await db.Assessments.CountAsync(),
            await db.AssessmentQuestions.CountAsync(),
            await db.AssessmentAttempts.CountAsync(),
            await db.AssessmentAnswers.CountAsync(),
            await db.AssessmentAssignments.CountAsync(),
            await db.Employees.CountAsync(),
            await db.EmployeeSelfAssessments.CountAsync());
    }

    private static async Task AssertUnchangedAsync(SqlitePersonnelStore store, AssessmentSnapshot before)
    {
        var after = await SnapshotAsync(store);
        Assert.Equal(before, after);
    }

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private static string FirstStatement(string source, string methodName)
    {
        var body = MethodBody(source, methodName);
        return body.TrimStart();
    }

    private static string MethodBody(string source, string methodName)
    {
        var start = -1;
        var searchFrom = 0;
        while (true)
        {
            var found = source.IndexOf(methodName + "(", searchFrom, StringComparison.Ordinal);
            if (found < 0) break;
            var lineStart = source.LastIndexOf('\n', found) + 1;
            var line = source[lineStart..found];
            if (line.Contains("Task", StringComparison.Ordinal) || line.Contains("void ", StringComparison.Ordinal))
            {
                start = found;
                break;
            }

            searchFrom = found + methodName.Length;
        }

        Assert.True(start >= 0, methodName + " پیدا نشد.");
        var brace = source.IndexOf('{', start);
        var depth = 0;
        for (var i = brace; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source.Substring(brace + 1, i - brace - 1);
            }
        }

        throw new InvalidOperationException(methodName);
    }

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

    private sealed record AssessmentSnapshot(
        int Assessments,
        int Questions,
        int Attempts,
        int Answers,
        int Assignments,
        int Employees,
        int SelfAssessments);
}
