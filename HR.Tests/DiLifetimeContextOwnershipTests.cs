using HR.Composition;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HR.Tests;

[Collection("AuthSession")]
public class DiLifetimeContextOwnershipTests
{
    public DiLifetimeContextOwnershipTests() => DiLifetimeSupport.SignInHr();

    [Fact]
    public async Task IndependentPublicOperations_ReceiveIndependentContexts()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        await AssertQueryFailsAsync(() => service.GetAllAsync());
        await AssertQueryFailsAsync(() => service.GetByIdAsync(Guid.NewGuid()));
        await AssertQueryFailsAsync(() => service.ExistsNationalCodeAsync("1234567891"));

        Assert.Equal(3, factory.CreateCalls);
        Assert.Equal(3, factory.Created.Count);
        Assert.False(ReferenceEquals(factory.Created[0], factory.Created[1]));
        Assert.False(ReferenceEquals(factory.Created[1], factory.Created[2]));
        Assert.False(ReferenceEquals(factory.Created[0], factory.Created[2]));
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
        Assert.False(factory.Disposed);
    }

    [Fact]
    public async Task Context_IsDisposedAfterSuccessfulFactoryOperationPath_WhenTheQueryThrows()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetByNationalCodeAsync("1234567891"));

        Assert.Contains("HierarchyId", error.Message);
        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);
        Assert.True(factory.Created[0].IsDisposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => factory.Created[0].Employees.AnyAsync());
    }

    [Fact]
    public async Task Exceptions_DoNotLeakTheOperationContext()
    {
        AuthSession.SignOut();
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        var unauthorized = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.CreateAsync(DiLifetimeSupport.ValidEmployee("1234567891", "LT-1", "own-unauth")));
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, unauthorized.Message);
        Assert.Equal(1, factory.Created[0].DisposeCalls);

        DiLifetimeSupport.SignInHr();
        try
        {
            await Assert.ThrowsAsync<ArgumentNullException>(() => service.CreateAsync(null!));
            Assert.Equal(1, factory.Created[1].DisposeCalls);

            var missingName = DiLifetimeSupport.ValidEmployee("1234567891", "LT-2", "own-name");
            missingName.FirstName = " ";
            var validation = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(missingName));
            Assert.Equal("نام الزامی است.", validation.Message);
            Assert.Equal(1, factory.Created[2].DisposeCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }

        Assert.Equal(3, factory.CreateCalls);
        Assert.All(factory.Created, context => Assert.True(context.IsDisposed));
        Assert.False(factory.Disposed);
    }

    [Fact]
    public async Task Cancellation_DoesNotLeakTheOperationContext()
    {
        var entered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var interceptor = new HoldAndCancelInterceptor(entered, release.Task, cts.Token);
        var factory = new TrackingFactory(() =>
            new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: true, interceptor));
        var service = new EmployeeService(factory);

        var operation = service.GetAllAsync();
        var live = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Same(factory.Created[0], live);
        Assert.Equal(0, factory.Created[0].DisposeCalls);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);

        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);
        Assert.True(factory.Created[0].IsDisposed);

        var next = new TrackingFactory();
        var nextService = new EmployeeService(next);
        await AssertQueryFailsAsync(() => nextService.GetByPersonnelCodeAsync("LT-NEXT"));
        Assert.Equal(1, next.CreateCalls);
        Assert.Equal(1, next.Created[0].DisposeCalls);
    }

    [Fact]
    public void CompositionRootFactory_CreatesIndependentContexts_ForEmployeeServiceOperations()
    {
        using var provider = AppComposition.Build();
        var factory = provider.GetRequiredService<IDbContextFactory<PersonnelDbContext>>();
        using var first = factory.CreateDbContext();
        using var second = factory.CreateDbContext();

        Assert.False(ReferenceEquals(first, second));
        Assert.Null(provider.GetService<PersonnelDbContext>());
    }

    [Fact]
    public void AssessmentService_DoesNotDisposeABorrowedContext()
    {
        var db = new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false);
        try
        {
            var assessments = new HR.Services.Assessments.AssessmentService(db);
            assessments.Dispose();
            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
        }

        Assert.Equal(1, db.DisposeCalls);
    }

    private static async Task AssertQueryFailsAsync(Func<Task> call)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(call);
        Assert.Contains("HierarchyId", error.Message);
    }
}
