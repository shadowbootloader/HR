using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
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
            Assert.Contains(
                recorder.CommandHadTransaction.Zip(recorder.CommandTexts),
                pair => pair.Second.Contains("AssessmentAttempt", StringComparison.OrdinalIgnoreCase) && pair.First);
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
            Assert.All(recorder.CommandContexts, context => Assert.Same(factory.Created[0], context));
            Assert.Contains(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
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
}
