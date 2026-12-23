using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class EmployeeServiceFactoryLifetimeTests
{
    [Fact]
    public void FactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        Assert.Equal(0, factory.CreateCalls);
        service.Dispose();

        Assert.Equal(0, factory.CreateCalls);
        Assert.False(factory.Disposed);
        Assert.Throws<ArgumentNullException>(() => new EmployeeService((IDbContextFactory<PersonnelDbContext>)null!));
    }

    [Fact]
    public async Task Read_CreatesOneContext_AndDisposesItWhenTheQueryThrows()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        await AssertOneUseAsync(factory, () => service.GetAllAsync());
        await AssertOneUseAsync(factory, () => service.GetByIdAsync(Guid.NewGuid()));

        Assert.Equal(2, factory.CreateCalls);
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
        Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Search_ReusesTheOperationContext_WhenItDelegatesToGetAll()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync("  "));

        Assert.Contains("HierarchyId", error.Message);
        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task CreateAndUpdate_CreateOneContext_AndDisposeItBeforeAnySave()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        await AssertRejectedBeforeSaveAsync(factory, () => service.CreateAsync(null!));
        await AssertRejectedBeforeSaveAsync(factory, () => service.UpdateAsync(null!));

        Assert.Equal(2, factory.CreateCalls);
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
        Assert.False(factory.Disposed);
    }

    [Fact]
    public async Task FactoryDispose_DoesNotStopTheNextOperationFromCreatingAContext()
    {
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        service.Dispose();
        DiLifetimeSupport.SignInHr();
        try
        {
            await AssertOneUseAsync(factory, () => service.GetAllAsync());
            Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows()
    {
        var service = new EmployeeService();

        service.Dispose();

        DiLifetimeSupport.SignInHr();
        try
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => service.GetAllAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void BorrowedContext_StaysAlive_AfterServiceDispose()
    {
        var db = new TrackingContext();
        try
        {
            var service = new EmployeeService(db);
            service.Dispose();
            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
        }

        Assert.Equal(1, db.DisposeCalls);
    }

    [Fact]
    public void OwnedInjectedContext_IsDisposedWithTheService()
    {
        var db = new TrackingContext();
        var service = new EmployeeService(db, ownsContext: true);

        service.Dispose();

        Assert.Equal(1, db.DisposeCalls);
    }

    private static async Task AssertOneUseAsync(TrackingFactory factory, Func<Task> call)
    {
        var before = factory.CreateCalls;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(call);
        Assert.Contains("HierarchyId", error.Message);
        Assert.Equal(before + 1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[^1].DisposeCalls);
    }

    private static async Task AssertRejectedBeforeSaveAsync(TrackingFactory factory, Func<Task> call)
    {
        var before = factory.CreateCalls;
        var error = await Assert.ThrowsAnyAsync<Exception>(call);
        Assert.True(error is UnauthorizedAccessException or ArgumentNullException);
        Assert.Equal(before + 1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[^1].DisposeCalls);
    }

    private sealed class TrackingFactory : IDbContextFactory<PersonnelDbContext>, IDisposable
    {
        public int CreateCalls { get; private set; }
        public bool Disposed { get; private set; }
        public List<TrackingContext> Created { get; } = new();

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            var context = new TrackingContext();
            Created.Add(context);
            return context;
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
