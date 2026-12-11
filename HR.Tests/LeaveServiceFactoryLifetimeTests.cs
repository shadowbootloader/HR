using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class LeaveServiceFactoryLifetimeTests
{
    private const string AccessDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string BadType = "نوع مرخصی معتبر نیست.";
    private const string BadDate = "تاریخ پایان نمی‌تواند قبل از شروع باشد.";
    private const string FactoryStop = "ساخت زمینه در آزمون به پایگاه وصل نمی‌شود.";

    [Fact]
    public void L1_FactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory()
    {
        var factory = new CountingFactory();
        var service = new LeaveService(factory);

        Assert.Equal(0, factory.CreateCalls);
        service.Dispose();

        Assert.Equal(0, factory.CreateCalls);
        Assert.False(factory.Disposed);
        Assert.Throws<ArgumentNullException>(() => new LeaveService((IDbContextFactory<PersonnelDbContext>)null!));
    }

    [Fact]
    public async Task L2_AccessChecks_RunBeforeAContextIsCreated()
    {
        AuthSession.SignOut();
        var factory = new CountingFactory();
        var service = new LeaveService(factory);

        var register = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.RegisterAsync(Guid.NewGuid(), "استحقاقی", DateTime.Today, DateTime.Today));
        var end = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.EndAsync(Guid.NewGuid()));

        Assert.Equal(AccessDenied, register.Message);
        Assert.Equal(AccessDenied, end.Message);
        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public async Task L3_TypeAndDateChecks_RunBeforeAContextIsCreated()
    {
        SignInHr();
        try
        {
            var factory = new CountingFactory();
            var service = new LeaveService(factory);
            var today = DateTime.Today;

            var typeError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(Guid.NewGuid(), "نامعتبر", today, today));
            var dateError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(Guid.NewGuid(), "استحقاقی", today, today.AddDays(-1)));

            Assert.Equal(BadType, typeError.Message);
            Assert.Equal(BadDate, dateError.Message);
            Assert.Equal(0, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task L4_RepeatedValidation_StillDoesNotCreateAContext()
    {
        SignInHr();
        try
        {
            var factory = new CountingFactory();
            var service = new LeaveService(factory);
            var today = DateTime.Today;

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(Guid.NewGuid(), "نامعتبر", today, today));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(Guid.NewGuid(), "استحقاقی", today, today.AddDays(-1)));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(Guid.NewGuid(), "نامعتبر", today, today));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(Guid.NewGuid(), "استحقاقی", today, today.AddDays(-1)));

            Assert.Equal(0, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task L5_ValidRegister_CreatesAContextOnlyAfterValidation_AndTheNextCallWaits()
    {
        SignInHr();
        try
        {
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var factory = new CountingFactory { Entered = entered, Error = new InvalidOperationException(FactoryStop) };
            var service = new LeaveService(factory);
            var today = DateTime.Today;

            var first = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(Guid.NewGuid(), "استحقاقی", today, today));

            Assert.True(entered.Task.IsCompleted);
            Assert.Equal(FactoryStop, first.Message);
            Assert.Equal(1, factory.CreateCalls);

            var secondEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            factory.Entered = secondEntered;
            var second = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RegisterAsync(Guid.NewGuid(), "استحقاقی", today, today));

            Assert.True(secondEntered.Task.IsCompleted);
            Assert.Equal(FactoryStop, second.Message);
            Assert.Equal(2, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void L6_OldConstructor_DoesNotDisposeTheInjectedContext()
    {
        using var db = new TrackingContext();
        var service = new LeaveService(db);

        service.Dispose();

        Assert.Equal(0, db.DisposeCalls);
    }

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "leave-factory",
            DisplayName = "منابع",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private sealed class CountingFactory : IDbContextFactory<PersonnelDbContext>, IDisposable
    {
        public int CreateCalls { get; private set; }
        public bool Disposed { get; private set; }
        public TaskCompletionSource<bool>? Entered { get; set; }
        public Exception? Error { get; set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            Entered?.TrySetResult(true);
            throw Error ?? new InvalidOperationException(FactoryStop);
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class TrackingContext : PersonnelDbContext
    {
        public int DisposeCalls { get; private set; }

        public TrackingContext()
            : base(new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer("Server=127.0.0.1,1;Database=unused;Connect Timeout=1;Pooling=false;TrustServerCertificate=True")
                .Options)
        {
        }

        public override void Dispose()
        {
            DisposeCalls++;
            base.Dispose();
        }

        public override ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return base.DisposeAsync();
        }
    }
}
