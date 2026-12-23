using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class DashboardServiceFactoryLifetimeTests
{
    [Fact]
    public void FactoryConstructor_CreatesOneOwnedContext_AndDoesNotKeepTheFactory()
    {
        var factory = new TrackingFactory();

        var service = new DashboardService(factory);

        Assert.Equal(1, factory.CreateCalls);
        Assert.NotNull(factory.Created);
        Assert.Equal(0, factory.Created.DisposeCalls);
        Assert.False(factory.Disposed);
        Assert.Throws<ArgumentNullException>(() => new DashboardService((IDbContextFactory<PersonnelDbContext>)null!));
        service.Dispose();
    }

    [Fact]
    public async Task OwnedContext_IsDisposedWithTheService_AndGetAsyncThenThrows()
    {
        var factory = new TrackingFactory();
        var service = new DashboardService(factory);

        service.Dispose();

        Assert.Equal(1, factory.CreateCalls);
        Assert.NotNull(factory.Created);
        Assert.Equal(1, factory.Created.DisposeCalls);
        Assert.False(factory.Disposed);
        DiLifetimeSupport.SignInHr();
        try
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => service.GetAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
        Assert.Equal(1, factory.CreateCalls);
    }

    [Fact]
    public void BorrowedContext_StaysAlive_AfterServiceDispose()
    {
        var db = new TrackingContext();
        try
        {
            var service = new DashboardService(db);

            service.Dispose();

            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
        }
    }

    private sealed class TrackingFactory : IDbContextFactory<PersonnelDbContext>, IDisposable
    {
        public int CreateCalls { get; private set; }
        public bool Disposed { get; private set; }
        public TrackingContext? Created { get; private set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            Created = new TrackingContext();
            return Created;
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
    }
}
