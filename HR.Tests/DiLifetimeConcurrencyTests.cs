using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class DiLifetimeConcurrencyTests
{
    public DiLifetimeConcurrencyTests() => DiLifetimeSupport.SignInHr();

    [Fact]
    public async Task TwoIndependentOperations_DoNotShareADbContext()
    {
        using var barrier = new Barrier(2);
        var factory = new TrackingFactory(() =>
            new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false))
        {
            BeforeReturn = () => barrier.SignalAndWait(TimeSpan.FromSeconds(10))
        };
        var service = new EmployeeService(factory);

        var first = Task.Run(() => service.GetAllAsync());
        var second = Task.Run(() => service.GetByNationalCodeAsync("1234567891"));

        await Assert.ThrowsAnyAsync<Exception>(() => first);
        await Assert.ThrowsAnyAsync<Exception>(() => second);

        Assert.Equal(2, factory.CreateCalls);
        Assert.Equal(2, factory.Created.Count);
        Assert.False(ReferenceEquals(factory.Created[0], factory.Created[1]));
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
        Assert.All(factory.Created, context => Assert.True(context.IsDisposed));
    }

    [Fact]
    public async Task ParallelOperations_KeepDistinctContexts_WhileBothAreInFlight()
    {
        var firstEntered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;

        var factory = new TrackingFactory(() =>
        {
            var index = Interlocked.Increment(ref started);
            var entered = index == 1 ? firstEntered : secondEntered;
            return new TrackingContext(
                DiLifetimeSupport.DummySql,
                useHierarchyId: true,
                new HoldAndCancelInterceptor(entered, release.Task));
        });
        var service = new EmployeeService(factory);

        var first = Task.Run(() => service.GetAllAsync());
        var second = Task.Run(() => service.ExistsPersonnelCodeAsync("PX-1"));

        var firstContext = await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var secondContext = await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(ReferenceEquals(firstContext, secondContext));
        Assert.Equal(0, factory.Created[0].DisposeCalls);
        Assert.Equal(0, factory.Created[1].DisposeCalls);
        Assert.Empty(firstContext.ChangeTracker.Entries());
        Assert.Empty(secondContext.ChangeTracker.Entries());

        release.SetResult();
        await Assert.ThrowsAnyAsync<Exception>(() => first);
        await Assert.ThrowsAnyAsync<Exception>(() => second);

        Assert.All(factory.Created, context => Assert.True(context.IsDisposed));
    }

    [Fact]
    public async Task ScopeState_DoesNotCrossContaminateParallelExecutionFlows()
    {
        using var created = new Barrier(3);
        var factory = new TrackingFactory(() =>
            new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false))
        {
            BeforeReturn = () => created.SignalAndWait(TimeSpan.FromSeconds(10))
        };
        var service = new EmployeeService(factory);

        var nested = Task.Run(() => service.SearchAsync(""));
        var independent = Task.Run(() => service.GetByIdAsync(Guid.NewGuid(), includeDetails: false));
        created.SignalAndWait(TimeSpan.FromSeconds(10));

        Assert.Equal(2, factory.CreateCalls);
        Assert.False(ReferenceEquals(factory.Created[0], factory.Created[1]));

        await Assert.ThrowsAnyAsync<Exception>(() => nested);
        await Assert.ThrowsAnyAsync<Exception>(() => independent);

        Assert.Equal(2, factory.CreateCalls);
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
    }
}
