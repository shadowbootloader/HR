using HR.Data;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

public class AuthServiceFactoryLifetimeTests
{
    [Fact]
    public void Constructor_DoesNotCreateAContext()
    {
        var factory = new TrackingFactory();

        _ = new AuthService(factory);

        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public void Dispose_DoesNotDisposeTheFactory_OrCreateAContext()
    {
        var factory = new TrackingFactory();
        var auth = new AuthService(factory);

        auth.Dispose();

        Assert.False(factory.Disposed);
        Assert.Equal(0, factory.CreateCalls);
    }

    private sealed class TrackingFactory : IDbContextFactory<PersonnelDbContext>, IDisposable
    {
        public int CreateCalls { get; private set; }
        public bool Disposed { get; private set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            throw new InvalidOperationException("CreateDbContext نباید در ساخت یا Dispose صدا زده شود.");
        }

        public void Dispose() => Disposed = true;
    }
}
