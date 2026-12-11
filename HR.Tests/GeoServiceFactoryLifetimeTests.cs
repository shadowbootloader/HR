using HR.Data;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

public class GeoServiceFactoryLifetimeTests
{
    [Fact]
    public void FactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory()
    {
        var factory = new TrackingFactory();
        var service = new GeoService(factory);

        Assert.Equal(0, factory.CreateCalls);
        service.Dispose();

        Assert.Equal(0, factory.CreateCalls);
        Assert.False(factory.Disposed);
        Assert.Throws<ArgumentNullException>(() => new GeoService((IDbContextFactory<PersonnelDbContext>)null!));
    }

    [Fact]
    public async Task BlankInputs_DoNotCreateAContext()
    {
        var factory = new TrackingFactory();
        var service = new GeoService(factory);

        Assert.Null(await service.FindCountryAsync(null));
        Assert.Null(await service.FindCountryAsync("  "));
        Assert.Null(await service.FindCountryNodeAsync(null));
        Assert.Null(await service.ResolveLocationNodeAsync("  ", "تهران"));
        Assert.Null(await service.FindLocationNodeByNameAsync(null));
        Assert.Null(await service.FindLocationNameByNodeAsync(null));

        Assert.Equal(0, factory.CreateCalls);
        Assert.False(factory.Disposed);
    }

    [Fact]
    public async Task QueryingOperations_CreateOneContext_AndDisposeItWhenTheQueryThrows()
    {
        var factory = new TrackingFactory();
        var service = new GeoService(factory);

        await AssertOneQueryAsync(factory, () => service.GetCountriesAsync());
        await AssertOneQueryAsync(factory, () => service.GetProvincesAsync());
        await AssertOneQueryAsync(factory, () => service.GetCitiesAsync(1));
        await AssertOneQueryAsync(factory, () => service.FindCountryAsync("ایران"));
        await AssertOneQueryAsync(factory, () => service.FindCountryNodeAsync("ایران"));
        await AssertOneQueryAsync(factory, () => service.ResolveLocationNodeAsync("تهران", "ری"));
        await AssertOneQueryAsync(factory, () => service.FindLocationNodeByNameAsync("تهران"));
        await AssertOneQueryAsync(factory, () => service.FindLocationNameByNodeAsync(HierarchyId.Parse("/1/")));
        await AssertOneQueryAsync(factory, () => service.FindCountryNameByIdAsync(1));

        Assert.Equal(9, factory.CreateCalls);
        Assert.Equal(9, factory.Created.Count);
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
        Assert.False(factory.Disposed);
    }

    [Fact]
    public async Task FactoryDispose_DoesNotStopTheNextOperationFromCreatingAContext()
    {
        var factory = new TrackingFactory();
        var service = new GeoService(factory);

        service.Dispose();
        await AssertOneQueryAsync(factory, () => service.GetCountriesAsync());

        Assert.False(factory.Disposed);
    }

    [Fact]
    public async Task ParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows()
    {
        var service = new GeoService();

        service.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.GetCountriesAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.GetProvincesAsync());
    }

    [Fact]
    public void BorrowedContext_StaysAlive_AfterServiceDispose()
    {
        var db = new TrackingContext();
        try
        {
            var service = new GeoService(db);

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
        var service = new GeoService(db, ownsContext: true);

        service.Dispose();

        Assert.Equal(1, db.DisposeCalls);
    }

    private static async Task AssertOneQueryAsync(TrackingFactory factory, Func<Task> call)
    {
        var before = factory.CreateCalls;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(call);

        Assert.Contains("HierarchyId", error.Message);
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
