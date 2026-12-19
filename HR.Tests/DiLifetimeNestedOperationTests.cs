using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class DiLifetimeNestedOperationTests
{
    public DiLifetimeNestedOperationTests() => DiLifetimeSupport.SignInHr();

    [Fact]
    public async Task NestedSearch_ReusesTheOuterOperationContext()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync("   "));

        Assert.Contains("HierarchyId", error.Message);
        Assert.Equal(1, factory.CreateCalls);
        Assert.Single(factory.Created);
        Assert.Equal(1, factory.Created[0].DisposeCalls);
        Assert.True(factory.Created[0].IsDisposed);
    }

    [Fact]
    public async Task NestedSearch_DoesNotOpenASecondContext_ThatCouldStartAnIndependentTransaction()
    {
        var entered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var interceptor = new HoldAndCancelInterceptor(entered, release.Task);
        var factory = new TrackingFactory(() =>
            new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: true, interceptor));
        var service = new EmployeeService(factory);

        var search = service.SearchAsync("");
        var live = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, factory.CreateCalls);
        Assert.Same(factory.Created[0], live);
        Assert.Null(live.Database.CurrentTransaction);

        release.SetResult();
        await Assert.ThrowsAnyAsync<Exception>(() => search);

        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeCalls);
    }

    [Fact]
    public async Task OperationScope_IsClearedAfterCompletion_SoTheNextCallGetsANewContext()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync(""));
        var first = factory.Created[0];
        Assert.True(first.IsDisposed);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAllAsync());

        Assert.Equal(2, factory.CreateCalls);
        Assert.False(ReferenceEquals(first, factory.Created[1]));
        Assert.Equal(1, factory.Created[1].DisposeCalls);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => first.Employees.AnyAsync());
    }

    [Fact]
    public async Task NestedFailure_ClearsScope_AndDoesNotPoisonTheFollowingOperation()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        var nested = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync("\t"));
        Assert.Contains("HierarchyId", nested.Message);
        Assert.True(factory.Created[0].IsDisposed);

        var next = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExistsNationalCodeAsync("1234567891"));
        Assert.Contains("HierarchyId", next.Message);
        Assert.Equal(2, factory.CreateCalls);
        Assert.False(ReferenceEquals(factory.Created[0], factory.Created[1]));
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
    }

    [Fact]
    public async Task AsyncExecution_DoesNotLeakScopeIntoAnUnrelatedOperation()
    {
        var firstEntered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;

        var factory = new TrackingFactory(() =>
        {
            var index = Interlocked.Increment(ref started);
            var entered = index == 1 ? firstEntered : secondEntered;
            var release = index == 1 ? firstRelease.Task : secondRelease.Task;
            return new TrackingContext(
                DiLifetimeSupport.DummySql,
                useHierarchyId: true,
                new HoldAndCancelInterceptor(entered, release));
        });
        var service = new EmployeeService(factory);

        var first = service.SearchAsync(" ");
        var firstContext = await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var second = Task.Run(() => service.GetByIdAsync(Guid.NewGuid()));
        var secondContext = await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(2, factory.CreateCalls);
        Assert.False(ReferenceEquals(firstContext, secondContext));
        Assert.Same(factory.Created[0], firstContext);
        Assert.Same(factory.Created[1], secondContext);

        firstRelease.SetResult();
        secondRelease.SetResult();
        await Assert.ThrowsAnyAsync<Exception>(() => first);
        await Assert.ThrowsAnyAsync<Exception>(() => second);

        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
        Assert.All(factory.Created, context => Assert.True(context.IsDisposed));
    }
}
