using HR.Services.Auth;
using HR.Services.Data;

namespace HR.Tests;

/// <summary>
/// Offline transaction-boundary and context-ownership checks.
/// Closed-endpoint failures cannot prove SQL membership; they prove disposal
/// and that HardDelete now starts a transaction before document-link work.
/// </summary>
[Collection("AuthSession")]
public class DiLifetimeTransactionBoundaryTests
{
    [Fact]
    public async Task CreateAsync_ValidationFailure_DoesNotStartATransaction_AndDisposesTheContext()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var recorder = new RecordingInterceptor();
            var factory = new TrackingFactory(() =>
                new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false, recorder));
            var service = new EmployeeService(factory);
            var employee = DiLifetimeSupport.ValidEmployee("1234567891", "TB-CR", "tx-create");

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(employee));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(0, recorder.TransactionStarts);
            Assert.Equal(0, recorder.TransactionCommits);
            Assert.DoesNotContain(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.Created[0].DisposeCalls);
            Assert.True(factory.Created[0].IsDisposed);
            Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task UpdateAsync_LoadFailure_DoesNotStartATransaction_AndDisposesTheContext()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var recorder = new RecordingInterceptor();
            var factory = new TrackingFactory(() =>
                new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false, recorder));
            var service = new EmployeeService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.UpdateAsync(DiLifetimeSupport.ValidEmployee("1234567891", "TB-UP", "tx-update")));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(0, recorder.TransactionStarts);
            Assert.DoesNotContain(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(1, factory.Created[0].DisposeCalls);
            Assert.True(factory.Created[0].IsDisposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task HardDeleteAsync_ClosedEndpoint_StartsTransactionBeforeDocumentLink_AndDisposesTheContext()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var recorder = new RecordingInterceptor();
            var factory = new TrackingFactory(() =>
                new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false, recorder));
            var service = new EmployeeService(factory);

            await Assert.ThrowsAnyAsync<Exception>(() => service.HardDeleteAsync(Guid.NewGuid()));

            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.Created[0].DisposeCalls);
            Assert.True(factory.Created[0].IsDisposed);
            Assert.Equal(0, recorder.TransactionCommits);
            Assert.DoesNotContain(recorder.CommandTexts, text => text.Contains("[Document]", StringComparison.OrdinalIgnoreCase));
            Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task HardDeleteAsync_Unauthorized_DoesNotStartATransaction_AndDisposesTheContext()
    {
        AuthSession.SignOut();
        var recorder = new RecordingInterceptor();
        var factory = new TrackingFactory(() =>
            new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false, recorder));
        var service = new EmployeeService(factory);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.HardDeleteAsync(Guid.NewGuid()));

        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(0, recorder.TransactionStarts);
        Assert.Empty(recorder.CommandTexts);
        Assert.Equal(1, factory.Created[0].DisposeCalls);
        Assert.True(factory.Created[0].IsDisposed);
    }

    [Fact]
    public async Task BorrowedEmployeeService_HardDeleteFailure_DoesNotDisposeTheCallerContext()
    {
        DiLifetimeSupport.SignInHr();
        var recorder = new RecordingInterceptor();
        var db = new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false, recorder);
        try
        {
            var service = new EmployeeService(db);
            await Assert.ThrowsAnyAsync<Exception>(() => service.HardDeleteAsync(Guid.NewGuid()));
            service.Dispose();

            Assert.Equal(0, db.DisposeCalls);
            Assert.Equal(0, recorder.TransactionCommits);
        }
        finally
        {
            db.Dispose();
            AuthSession.SignOut();
        }
    }
}
