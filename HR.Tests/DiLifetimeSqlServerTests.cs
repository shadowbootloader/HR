using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// SQL-SERVER-REQUIRED: successful reads, tracked entities, shared transactions,
/// SaveChanges failure, and rollback cannot run on the offline HierarchyId stub.
/// These tests skip unless HR_DI_LIFETIME_SQL_OPT_IN is set. They never target Personnel.
/// </summary>
[Collection("DiLifetimeSql")]
public class DiLifetimeSqlServerTests
{
    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task SuccessfulIndependentReads_UseAndDisposeSeparateContexts()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var setup = DiLifetimeSql.CreateFactory();
            var created = await new EmployeeService(setup).CreateAsync(
                DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-RD", "sql-read"));

            var factory = DiLifetimeSql.CreateFactory();
            var service = new EmployeeService(factory);

            var first = await service.GetAllAsync(includeDeleted: true);
            var second = await service.GetAllAsync(includeDeleted: true);

            Assert.Contains(first, employee => employee.EmployeeId == created.EmployeeId);
            Assert.Contains(second, employee => employee.EmployeeId == created.EmployeeId);
            Assert.Equal(
                first.Select(employee => employee.EmployeeId).OrderBy(id => id),
                second.Select(employee => employee.EmployeeId).OrderBy(id => id));
            Assert.Equal(2, factory.CreateCalls);
            Assert.False(ReferenceEquals(factory.Created[0], factory.Created[1]));
            Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
            Assert.All(factory.Created, context => Assert.True(context.IsDisposed));

            await using var check = DiLifetimeSql.Open(connection);
            Assert.True(await check.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task NestedSearch_ReusesContext_AndDoesNotStartATransaction()
    {
        await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var recorder = new RecordingInterceptor();
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var service = new EmployeeService(factory);

            var rows = await service.SearchAsync(" ");

            Assert.NotNull(rows);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(0, recorder.TransactionStarts);
            Assert.All(recorder.CommandContexts, context => Assert.Same(factory.Created[0], context));
            Assert.Equal(1, factory.Created[0].DisposeCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task ConcurrentReads_DoNotShareTrackedEntities()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var setup = DiLifetimeSql.CreateFactory();
            var created = await new EmployeeService(setup).CreateAsync(
                DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-TRK", "sql-track"));

            var firstEntered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondEntered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = 0;
            var factory = new TrackingFactory(() =>
            {
                var index = Interlocked.Increment(ref started);
                var entered = index == 1 ? firstEntered : secondEntered;
                return new TrackingContext(
                    connection,
                    useHierarchyId: true,
                    new HoldAndCancelInterceptor(entered, release.Task));
            });
            var service = new EmployeeService(factory);

            var first = Task.Run(() => service.GetByIdAsync(created.EmployeeId, includeDetails: false));
            var second = Task.Run(() => service.GetByIdAsync(created.EmployeeId, includeDetails: false));
            var firstContext = await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var secondContext = await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));

            Assert.False(ReferenceEquals(firstContext, secondContext));
            release.SetResult();

            var firstEmployee = await first;
            var secondEmployee = await second;
            Assert.NotNull(firstEmployee);
            Assert.NotNull(secondEmployee);
            Assert.Equal(created.EmployeeId, firstEmployee!.EmployeeId);
            Assert.Equal(created.EmployeeId, secondEmployee!.EmployeeId);
            Assert.False(ReferenceEquals(firstEmployee, secondEmployee));
            Assert.All(factory.Created, context => Assert.True(context.IsDisposed));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        await DiLifetimeSql.EnsureSelfAssessmentCatalogAsync(connection);
        DiLifetimeSupport.SignInHr();
        try
        {
            var recorder = new RecordingInterceptor();
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var service = new EmployeeService(factory);
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-XS", "sql-cross");
            employee.SelfAssessment = new EmployeeSelfAssessment
            {
                Discipline = 20, Speed = 20, Effort = 20, Negotiation = 20, Patience = 20,
                Creativity = 20, Punctuality = 20, Teamwork = 20, Accuracy = 20, Planning = 20
            };

            var saved = await service.CreateAsync(employee);

            Assert.Equal(saved.EmployeeId, employee.EmployeeId);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(1, recorder.TransactionCommits);
            Assert.All(recorder.CommandContexts, context => Assert.Same(factory.Created[0], context));
            Assert.Contains(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(recorder.CommandTexts, text => text.Contains("Assessment", StringComparison.OrdinalIgnoreCase));
            AssertDocumentCommandsShareTheEmployeeTransaction(recorder);
            AssertAssessmentCommandsShareTheEmployeeTransaction(recorder);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.True(await check.Employees.AnyAsync(item => item.EmployeeId == saved.EmployeeId && !item.IsDeleted));
            Assert.True(await check.AssessmentAttempts.AnyAsync(item =>
                item.EmployeeId == saved.EmployeeId && item.Assessment.Code == SelfAssessmentCatalog.Code));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task HardDelete_PassesTheOperationContextToDocumentLinkService()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var setup = DiLifetimeSql.CreateFactory();
            var created = await new EmployeeService(setup).CreateAsync(
                DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-HD", "sql-hard"));

            var recorder = new RecordingInterceptor();
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var deleted = await new EmployeeService(factory).HardDeleteAsync(created.EmployeeId);

            Assert.True(deleted);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(1, recorder.TransactionCommits);
            Assert.All(recorder.CommandContexts, context => Assert.Same(factory.Created[0], context));
            Assert.Contains(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.All(recorder.CommandHadTransaction, Assert.True);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.False(await check.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        await DiLifetimeSql.EnsureSelfAssessmentCatalogAsync(connection);
        DiLifetimeSupport.SignInHr();
        try
        {
            var factory = DiLifetimeSql.CreateFactory();
            factory = new TrackingFactory(() =>
            {
                var context = new TrackingContext(connection, useHierarchyId: true)
                {
                    SaveChangesError = call => call >= 2
                        ? new InvalidOperationException("SQL-SERVER-REQUIRED: SaveChanges دوم عمداً شکست.")
                        : null
                };
                return context;
            });
            var service = new EmployeeService(factory);
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-RB", "sql-roll");
            employee.SelfAssessment = new EmployeeSelfAssessment
            {
                Discipline = 30, Speed = 30, Effort = 30, Negotiation = 30, Patience = 30,
                Creativity = 30, Punctuality = 30, Teamwork = 30, Accuracy = 30, Planning = 30
            };

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(employee));
            Assert.Contains("SaveChanges دوم عمداً شکست", error.Message);
            Assert.Equal(1, factory.CreateCalls);
            Assert.True(factory.Created[0].SaveChangesCalls >= 2);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.False(await check.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
            Assert.False(await check.EmployeeSelfAssessments.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task SaveChangesFailure_OnSoftDelete_DisposesTheContext_AndLeavesTheRowUnchanged()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var setup = DiLifetimeSql.CreateFactory();
            var created = await new EmployeeService(setup).CreateAsync(
                DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-SD", "sql-soft"));

            var factory = new TrackingFactory(() => new TrackingContext(connection, useHierarchyId: true)
            {
                SaveChangesError = _ => new DbUpdateException("SQL-SERVER-REQUIRED: SaveChanges عمداً شکست.")
            });
            var service = new EmployeeService(factory);

            await Assert.ThrowsAsync<DbUpdateException>(() => service.SoftDeleteAsync(created.EmployeeId));
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.Created[0].SaveChangesCalls);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.False(await check.Employees.Where(item => item.EmployeeId == created.EmployeeId).Select(item => item.IsDeleted).SingleAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task TransactionCommitFailure_RollsBack_AndDisposesTheContext()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var recorder = new RecordingInterceptor
            {
                CommitError = new InvalidOperationException("SQL-SERVER-REQUIRED: Commit عمداً شکست.")
            };
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-TX", "sql-tx");

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(factory).CreateAsync(employee));

            Assert.Contains("Commit عمداً شکست", error.Message);
            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(0, recorder.TransactionCommits);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.False(await check.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task TransactionStartFailure_DisposesTheContext_AndDoesNotPersist()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var recorder = new RecordingInterceptor
            {
                TransactionStartError = new InvalidOperationException("SQL-SERVER-REQUIRED: شروع تراکنش عمداً شکست.")
            };
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-TS", "sql-ts");

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(factory).CreateAsync(employee));

            Assert.Contains("شروع تراکنش عمداً شکست", error.Message);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.Created[0].DisposeCalls);
            Assert.DoesNotContain(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(0, recorder.TransactionStarts);
            Assert.Equal(0, recorder.TransactionCommits);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.False(await check.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task IndependentCreates_RemainIsolated_WhenOneTransactionFails()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var okFactory = DiLifetimeSql.CreateFactory();
            var okEmployee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-OK", "sql-ok");
            await new EmployeeService(okFactory).CreateAsync(okEmployee);

            var failRecorder = new RecordingInterceptor
            {
                CommitError = new InvalidOperationException("SQL-SERVER-REQUIRED: عملیات مستقل شکست.")
            };
            var failFactory = DiLifetimeSql.CreateFactory(failRecorder);
            var failEmployee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-BAD", "sql-bad");
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(failFactory).CreateAsync(failEmployee));

            Assert.False(ReferenceEquals(okFactory.Created[0], failFactory.Created[0]));
            Assert.Equal(1, okFactory.Created[0].DisposeCalls);
            Assert.Equal(1, failFactory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.True(await check.Employees.AnyAsync(item => item.EmployeeId == okEmployee.EmployeeId));
            Assert.False(await check.Employees.AnyAsync(item => item.EmployeeId == failEmployee.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task CreateAsync_DocumentSelectAndWrite_RunInsideTheEmployeeTransaction()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        await DiLifetimeSql.EnsureSelfAssessmentCatalogAsync(connection);
        using var storage = PinTempStorage();
        DiLifetimeSupport.SignInHr();
        try
        {
            var staged = await StageResumeAsync(connection, storage.Root);
            var recorder = new RecordingInterceptor();
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-DX", "sql-doc-tx");
            employee.PersonFiles.Add(new PersonFile
            {
                FileTypeId = staged.FileTypeId,
                FileAddress = staged.RelativePath,
                FileSize = staged.SizeBytes
            });
            employee.SelfAssessment = SelfAssessment(25);

            var saved = await new EmployeeService(factory).CreateAsync(employee);

            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(1, recorder.TransactionCommits);
            Assert.All(recorder.CommandContexts, context => Assert.Same(factory.Created[0], context));
            AssertDocumentCommandsShareTheEmployeeTransaction(recorder);
            AssertAssessmentCommandsShareTheEmployeeTransaction(recorder);
            Assert.Contains(
                recorder.CommandTexts,
                text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase)
                     && text.Contains("SELECT", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.True(await check.Employees.AnyAsync(item => item.EmployeeId == saved.EmployeeId && !item.IsDeleted));
            Assert.True(await check.Documents.AnyAsync(item => item.EmployeeId == saved.EmployeeId && !item.IsDeleted));
            Assert.True(await check.AssessmentAttempts.AnyAsync(item =>
                item.EmployeeId == saved.EmployeeId && item.Assessment.Code == SelfAssessmentCatalog.Code));
            var loaded = await check.PersonFiles.SingleAsync(item => item.EmployeeId == saved.EmployeeId);
            Assert.StartsWith("employees/" + saved.EmployeeId.ToString("N"), loaded.FileAddress.Replace('\\', '/'));
            Assert.True(File.Exists(new FileStorageService(storage.Root).FullPath(loaded.FileAddress)));
            Assert.False(File.Exists(new FileStorageService(storage.Root).FullPath(staged.RelativePath)));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task CreateAsync_WhenTransactionStartFails_DocumentLinkHasNotRun()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        using var storage = PinTempStorage();
        DiLifetimeSupport.SignInHr();
        try
        {
            var staged = await StageResumeAsync(connection, storage.Root);
            var recorder = new RecordingInterceptor
            {
                TransactionStartError = new InvalidOperationException("SQL-SERVER-REQUIRED: شروع تراکنش قبل از پیوند سند عمداً شکست.")
            };
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-TS2", "sql-ts-doc");
            employee.PersonFiles.Add(new PersonFile
            {
                FileTypeId = staged.FileTypeId,
                FileAddress = staged.RelativePath,
                FileSize = staged.SizeBytes
            });

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(factory).CreateAsync(employee));

            Assert.Contains("قبل از پیوند سند عمداً شکست", error.Message);
            Assert.Equal(0, recorder.TransactionStarts);
            Assert.Equal(0, recorder.TransactionCommits);
            Assert.DoesNotContain(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(1, factory.Created[0].DisposeCalls);
            Assert.True(File.Exists(new FileStorageService(storage.Root).FullPath(staged.RelativePath)));
            Assert.False(Directory.Exists(Path.Combine(storage.Root, "employees", employee.EmployeeId.ToString("N"))));

            await using var check = DiLifetimeSql.Open(connection);
            Assert.False(await check.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
            Assert.False(await check.Documents.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task UpdateAsync_DocumentAndAssessmentCommands_ShareTheEmployeeTransaction()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        await DiLifetimeSql.EnsureSelfAssessmentCatalogAsync(connection);
        using var storage = PinTempStorage();
        DiLifetimeSupport.SignInHr();
        try
        {
            var staged = await StageResumeAsync(connection, storage.Root);
            var createdEmployee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-UX", "sql-upd");
            createdEmployee.PersonFiles.Add(new PersonFile
            {
                FileTypeId = staged.FileTypeId,
                FileAddress = staged.RelativePath,
                FileSize = staged.SizeBytes
            });
            createdEmployee.SelfAssessment = SelfAssessment(15);
            var created = await new EmployeeService(DiLifetimeSql.CreateFactory()).CreateAsync(createdEmployee);

            await using var load = DiLifetimeSql.Open(connection);
            var incoming = await new EmployeeService(load).GetByIdAsync(created.EmployeeId);
            Assert.NotNull(incoming);
            incoming!.LastName = "ویرایش";
            incoming.SelfAssessment = SelfAssessment(40);
            var replacement = await StageResumeAsync(connection, storage.Root, "resume-2.pdf", new byte[] { 9, 8, 7 });
            incoming.PersonFiles.Clear();
            incoming.PersonFiles.Add(new PersonFile
            {
                FileTypeId = replacement.FileTypeId,
                FileAddress = replacement.RelativePath,
                FileSize = replacement.SizeBytes
            });

            var recorder = new RecordingInterceptor();
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var updated = await new EmployeeService(factory).UpdateAsync(incoming);

            Assert.Equal("ویرایش", updated.LastName);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(1, recorder.TransactionCommits);
            Assert.All(recorder.CommandContexts, context => Assert.Same(factory.Created[0], context));
            AssertDocumentCommandsShareTheEmployeeTransaction(recorder);
            AssertAssessmentCommandsShareTheEmployeeTransaction(recorder);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.Equal("ویرایش", await check.Employees.Where(item => item.EmployeeId == created.EmployeeId).Select(item => item.LastName).SingleAsync());
            var live = await check.Documents.Where(item => item.EmployeeId == created.EmployeeId && !item.IsDeleted).ToListAsync();
            Assert.Single(live);
            Assert.Equal("resume-2.pdf", live[0].OriginalFileName);
            var file = await check.PersonFiles.SingleAsync(item => item.EmployeeId == created.EmployeeId);
            Assert.True(File.Exists(new FileStorageService(storage.Root).FullPath(file.FileAddress)));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task CreateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        await DiLifetimeSql.EnsureSelfAssessmentCatalogAsync(connection);
        using var storage = PinTempStorage();
        DiLifetimeSupport.SignInHr();
        try
        {
            var staged = await StageResumeAsync(connection, storage.Root);
            var recorder = new RecordingInterceptor();
            var factory = new TrackingFactory(() =>
            {
                var context = new TrackingContext(connection, useHierarchyId: true, recorder)
                {
                    SaveChangesError = call => call >= 2
                        ? new InvalidOperationException("SQL-SERVER-REQUIRED: شکست ارزیابی پس از درج کارمند.")
                        : null
                };
                return context;
            });
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-RB2", "sql-roll-doc");
            employee.PersonFiles.Add(new PersonFile
            {
                FileTypeId = staged.FileTypeId,
                FileAddress = staged.RelativePath,
                FileSize = staged.SizeBytes
            });
            employee.SelfAssessment = SelfAssessment(35);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(factory).CreateAsync(employee));

            Assert.Contains("شکست ارزیابی پس از درج کارمند", error.Message);
            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(0, recorder.TransactionCommits);
            Assert.True(recorder.TransactionRollbacks >= 1);
            AssertDocumentCommandsShareTheEmployeeTransaction(recorder);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.False(await check.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
            Assert.False(await check.Documents.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
            Assert.False(await check.AssessmentAttempts.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task UpdateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        await DiLifetimeSql.EnsureSelfAssessmentCatalogAsync(connection);
        using var storage = PinTempStorage();
        DiLifetimeSupport.SignInHr();
        try
        {
            var staged = await StageResumeAsync(connection, storage.Root);
            var createdEmployee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-UR", "sql-upd-roll");
            createdEmployee.PersonFiles.Add(new PersonFile
            {
                FileTypeId = staged.FileTypeId,
                FileAddress = staged.RelativePath,
                FileSize = staged.SizeBytes
            });
            createdEmployee.SelfAssessment = SelfAssessment(12);
            var created = await new EmployeeService(DiLifetimeSql.CreateFactory()).CreateAsync(createdEmployee);

            await using var load = DiLifetimeSql.Open(connection);
            var incoming = await new EmployeeService(load).GetByIdAsync(created.EmployeeId);
            Assert.NotNull(incoming);
            incoming!.LastName = "نباید بماند";
            incoming.SelfAssessment = SelfAssessment(44);
            var replacement = await StageResumeAsync(connection, storage.Root, "resume-fail.pdf", new byte[] { 3, 3, 3 });
            incoming.PersonFiles.Clear();
            incoming.PersonFiles.Add(new PersonFile
            {
                FileTypeId = replacement.FileTypeId,
                FileAddress = replacement.RelativePath,
                FileSize = replacement.SizeBytes
            });

            var recorder = new RecordingInterceptor();
            var factory = new TrackingFactory(() => new TrackingContext(connection, useHierarchyId: true, recorder)
            {
                SaveChangesError = call => call >= 2
                    ? new InvalidOperationException("SQL-SERVER-REQUIRED: شکست ارزیابی پس از ویرایش کارمند.")
                    : null
            });

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(factory).UpdateAsync(incoming));

            Assert.Contains("شکست ارزیابی پس از ویرایش کارمند", error.Message);
            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(0, recorder.TransactionCommits);
            Assert.True(recorder.TransactionRollbacks >= 1);
            AssertDocumentCommandsShareTheEmployeeTransaction(recorder);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.Equal("عمر", await check.Employees.Where(item => item.EmployeeId == created.EmployeeId).Select(item => item.LastName).SingleAsync());
            var live = await check.Documents.Where(item => item.EmployeeId == created.EmployeeId && !item.IsDeleted).ToListAsync();
            Assert.Single(live);
            Assert.Equal("resume.pdf", live[0].OriginalFileName);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task UpdateAsync_WhenTransactionStartFails_DocumentLinkHasNotRun()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        using var storage = PinTempStorage();
        DiLifetimeSupport.SignInHr();
        try
        {
            var created = await new EmployeeService(DiLifetimeSql.CreateFactory()).CreateAsync(
                DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-UTS", "sql-upd-ts"));

            await using var load = DiLifetimeSql.Open(connection);
            var incoming = await new EmployeeService(load).GetByIdAsync(created.EmployeeId);
            Assert.NotNull(incoming);
            incoming!.LastName = "شروع‌نشده";
            var staged = await StageResumeAsync(connection, storage.Root);
            incoming.PersonFiles.Add(new PersonFile
            {
                FileTypeId = staged.FileTypeId,
                FileAddress = staged.RelativePath,
                FileSize = staged.SizeBytes
            });

            var recorder = new RecordingInterceptor
            {
                TransactionStartError = new InvalidOperationException("SQL-SERVER-REQUIRED: شروع تراکنش ویرایش قبل از پیوند سند عمداً شکست.")
            };
            var factory = DiLifetimeSql.CreateFactory(recorder);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(factory).UpdateAsync(incoming));

            Assert.Contains("قبل از پیوند سند عمداً شکست", error.Message);
            Assert.Equal(0, recorder.TransactionStarts);
            Assert.DoesNotContain(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(new FileStorageService(storage.Root).FullPath(staged.RelativePath)));
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.Equal("عمر", await check.Employees.Where(item => item.EmployeeId == created.EmployeeId).Select(item => item.LastName).SingleAsync());
            Assert.False(await check.Documents.AnyAsync(item => item.EmployeeId == created.EmployeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task HardDeleteAsync_UsesOneExplicitTransaction_CoveringReadsAndWrites()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        using var storage = PinTempStorage();
        DiLifetimeSupport.SignInHr();
        try
        {
            var staged = await StageResumeAsync(connection, storage.Root);
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-HD2", "sql-hard-tx");
            employee.PersonFiles.Add(new PersonFile
            {
                FileTypeId = staged.FileTypeId,
                FileAddress = staged.RelativePath,
                FileSize = staged.SizeBytes
            });
            var created = await new EmployeeService(DiLifetimeSql.CreateFactory()).CreateAsync(employee);

            await using var before = DiLifetimeSql.Open(connection);
            var promoted = await before.PersonFiles.Where(item => item.EmployeeId == created.EmployeeId).Select(item => item.FileAddress).SingleAsync();
            Assert.True(File.Exists(new FileStorageService(storage.Root).FullPath(promoted)));

            var recorder = new RecordingInterceptor();
            var factory = DiLifetimeSql.CreateFactory(recorder);
            var deleted = await new EmployeeService(factory).HardDeleteAsync(created.EmployeeId);

            Assert.True(deleted);
            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(1, recorder.TransactionCommits);
            Assert.All(recorder.CommandContexts, context => Assert.Same(factory.Created[0], context));
            Assert.All(recorder.CommandHadTransaction, Assert.True);
            Assert.Contains(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.False(await check.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId));
            Assert.False(await check.Documents.AnyAsync(item => item.EmployeeId == created.EmployeeId));
            Assert.False(File.Exists(new FileStorageService(storage.Root).FullPath(promoted)));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task HardDeleteAsync_SaveChangesFailure_LeavesTheTransactionUncommitted()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        using var storage = PinTempStorage();
        DiLifetimeSupport.SignInHr();
        try
        {
            var staged = await StageResumeAsync(connection, storage.Root);
            var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-HF", "sql-hard-fail");
            employee.PersonFiles.Add(new PersonFile
            {
                FileTypeId = staged.FileTypeId,
                FileAddress = staged.RelativePath,
                FileSize = staged.SizeBytes
            });
            var created = await new EmployeeService(DiLifetimeSql.CreateFactory()).CreateAsync(employee);

            await using var before = DiLifetimeSql.Open(connection);
            var promoted = await before.PersonFiles.Where(item => item.EmployeeId == created.EmployeeId).Select(item => item.FileAddress).SingleAsync();

            var recorder = new RecordingInterceptor();
            var factory = new TrackingFactory(() => new TrackingContext(connection, useHierarchyId: true, recorder)
            {
                SaveChangesError = _ => new DbUpdateException("SQL-SERVER-REQUIRED: SaveChanges حذف سخت عمداً شکست.")
            });

            await Assert.ThrowsAsync<DbUpdateException>(() =>
                new EmployeeService(factory).HardDeleteAsync(created.EmployeeId));

            Assert.Equal(1, recorder.TransactionStarts);
            Assert.Equal(0, recorder.TransactionCommits);
            Assert.True(recorder.TransactionRollbacks >= 1);
            Assert.All(recorder.CommandHadTransaction, Assert.True);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.True(await check.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId));
            Assert.True(await check.Documents.AnyAsync(item => item.EmployeeId == created.EmployeeId && !item.IsDeleted));
            // Hard delete journals file removal until after SQL commit. A failed
            // SaveChanges rolls the transaction back and must leave the live file.
            Assert.True(File.Exists(new FileStorageService(storage.Root).FullPath(promoted)));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    [Trait("Requirement", "SQL-SERVER-REQUIRED")]
    public async Task HardDeleteAsync_WhenTransactionStartFails_DoesNotReadOrDelete()
    {
        var connection = await DiLifetimeSql.RequireConnectionAsync();
        DiLifetimeSupport.SignInHr();
        try
        {
            var created = await new EmployeeService(DiLifetimeSql.CreateFactory()).CreateAsync(
                DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "SQL-HTS", "sql-hard-ts"));

            var recorder = new RecordingInterceptor
            {
                TransactionStartError = new InvalidOperationException("SQL-SERVER-REQUIRED: شروع تراکنش حذف سخت عمداً شکست.")
            };
            var factory = DiLifetimeSql.CreateFactory(recorder);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(factory).HardDeleteAsync(created.EmployeeId));

            Assert.Contains("حذف سخت عمداً شکست", error.Message);
            Assert.Equal(0, recorder.TransactionStarts);
            Assert.Empty(recorder.CommandTexts);
            Assert.Equal(1, factory.Created[0].DisposeCalls);

            await using var check = DiLifetimeSql.Open(connection);
            Assert.True(await check.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId && !item.IsDeleted));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static void AssertDocumentCommandsShareTheEmployeeTransaction(RecordingInterceptor recorder)
    {
        var documentCommands = recorder.CommandHadTransaction
            .Zip(recorder.CommandTexts)
            .Where(pair => pair.Second.Contains("[Document]", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(documentCommands);
        Assert.All(documentCommands, pair => Assert.True(pair.First));
    }

    private static void AssertAssessmentCommandsShareTheEmployeeTransaction(RecordingInterceptor recorder)
    {
        var assessmentCommands = recorder.CommandHadTransaction
            .Zip(recorder.CommandTexts)
            .Where(pair => pair.Second.Contains("AssessmentAttempt", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(assessmentCommands);
        Assert.All(assessmentCommands, pair => Assert.True(pair.First));
    }

    private static EmployeeSelfAssessment SelfAssessment(byte score) => new()
    {
        Discipline = score, Speed = score, Effort = score, Negotiation = score, Patience = score,
        Creativity = score, Punctuality = score, Teamwork = score, Accuracy = score, Planning = score
    };

    private static async Task<StagedResume> StageResumeAsync(
        string connection,
        string storage,
        string fileName = "resume.pdf",
        byte[]? bytes = null)
    {
        await using var lookup = DiLifetimeSql.Open(connection);
        var fileTypeId = await lookup.FileTypes
            .Where(item => item.Title == "رزومه")
            .Select(item => item.FileTypeId)
            .SingleAsync();
        var folder = Path.Combine(Path.GetTempPath(), "hr-di-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, fileName);
        await File.WriteAllBytesAsync(source, bytes ?? new byte[] { 1, 2, 3, 4 });
        var staged = new FileStorageService(storage).Stage(source, FileKind.Document);
        return new StagedResume(fileTypeId, staged.RelativePath, staged.SizeBytes);
    }

    private static TempStorageScope PinTempStorage() => new();

    private sealed record StagedResume(byte FileTypeId, string RelativePath, long SizeBytes);

    private sealed class TempStorageScope : IDisposable
    {
        private readonly string? _previous =
            Environment.GetEnvironmentVariable(FileStorageService.EnvironmentVariable);

        public TempStorageScope()
        {
            Root = DiLifetimeSql.UseTempStorage();
        }

        public string Root { get; }

        public void Dispose()
        {
            DiLifetimeSql.ClearTempStorage(Root);
            if (!string.IsNullOrWhiteSpace(_previous))
                Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, _previous);
        }
    }
}
