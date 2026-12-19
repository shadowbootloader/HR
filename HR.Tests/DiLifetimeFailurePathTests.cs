using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class DiLifetimeFailurePathTests
{
    public DiLifetimeFailurePathTests() => DiLifetimeSupport.SignInHr();

    [Fact]
    public async Task NestedCallException_DisposesTheSharedOperationContextOnce()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync(null!));

        Assert.Contains("HierarchyId", error.Message);
        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);
        Assert.True(factory.Created[0].IsDisposed);
    }

    [Fact]
    public async Task FactoryCreationFailure_DoesNotLeaveAContext_AndTheNextCallCanCreateOne()
    {
        var factory = new TrackingFactory
        {
            CreateError = new InvalidOperationException("ساخت زمینه در آزمون شکست خورد.")
        };
        var service = new EmployeeService(factory);

        var first = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAllAsync());
        Assert.Equal("ساخت زمینه در آزمون شکست خورد.", first.Message);
        Assert.Equal(1, factory.CreateCalls);
        Assert.Empty(factory.Created);

        factory.CreateError = null;
        var second = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetByIdAsync(Guid.NewGuid()));
        Assert.Contains("HierarchyId", second.Message);
        Assert.Equal(2, factory.CreateCalls);
        Assert.Single(factory.Created);
        Assert.Equal(1, factory.Created[0].DisposeCalls);
        Assert.False(factory.Disposed);
    }

    [Fact]
    public async Task FactoryCreationFailure_DuringAWrite_DoesNotCallSaveChanges()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var factory = new TrackingFactory
            {
                CreateError = new InvalidOperationException("کارخانه زمینه از کار افتاد.")
            };
            var service = new EmployeeService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.SoftDeleteAsync(Guid.NewGuid()));

            Assert.Equal("کارخانه زمینه از کار افتاد.", error.Message);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Empty(factory.Created);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task QueryFailure_DisposesTheContext_AndAFollowUpOperationStillWorks()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ListDirectManagerOptionsAsync(1, null));
        Assert.True(factory.Created[0].IsDisposed);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetByPersonnelCodeAsync("AFTER-FAIL"));
        Assert.Equal(2, factory.CreateCalls);
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
    }

    [Fact]
    public async Task UnauthorizedWrite_StillDisposesTheContextCreatedByEnter()
    {
        AuthSession.SignOut();
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.UpdateAsync(
            DiLifetimeSupport.ValidEmployee("1234567891", "FL-1", "fail-unauth")));

        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeCalls);
        Assert.True(factory.Created[0].IsDisposed);
    }

    [Fact]
    public async Task CancellationDuringNestedSearch_DisposesTheSingleSharedContext()
    {
        var entered = new TaskCompletionSource<DbContext>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var factory = new TrackingFactory(() =>
            new TrackingContext(
                DiLifetimeSupport.DummySql,
                useHierarchyId: true,
                new HoldAndCancelInterceptor(entered, release.Task, cts.Token)));
        var service = new EmployeeService(factory);

        var search = service.SearchAsync("");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, factory.CreateCalls);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);

        Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);
        Assert.True(factory.Created[0].IsDisposed);

        var next = new TrackingFactory();
        await Assert.ThrowsAsync<InvalidOperationException>(() => new EmployeeService(next).GetAllAsync());
        Assert.Equal(1, next.CreateCalls);
        Assert.Equal(1, next.Created[0].DisposeCalls);
    }
}
