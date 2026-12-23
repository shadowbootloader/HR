using HR.Data;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class AuthServiceFactoryLifetimeTests
{
    [Fact]
    public async Task SetActiveAsync_DisposesTheFactoryContext_WhenSelfDeactivationThrows()
    {
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "admin",
            DisplayName = "مدیر",
            Roles = new[] { AppRoles.Admin }
        });
        var factory = new DisposingFactory();
        var auth = new AuthService(factory);
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => auth.SetActiveAsync(userId, false));

            Assert.Equal("نمی‌توانید حساب خود را غیرفعال کنید.", error.Message);
            Assert.Equal(1, factory.CreateCalls);
            Assert.NotNull(factory.Created);
            Assert.Equal(1, factory.Created.DisposeAsyncCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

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

    private sealed class DisposingFactory : IDbContextFactory<PersonnelDbContext>
    {
        public int CreateCalls { get; private set; }
        public TrackingContext? Created { get; private set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            Created = new TrackingContext();
            return Created;
        }
    }

    private sealed class TrackingContext : PersonnelDbContext
    {
        public int DisposeAsyncCalls { get; private set; }

        public TrackingContext()
            : base(new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer("Server=127.0.0.1,1;Database=unused;Connect Timeout=1;Pooling=false;TrustServerCertificate=True")
                .Options)
        {
        }

        public override ValueTask DisposeAsync()
        {
            DisposeAsyncCalls++;
            return ValueTask.CompletedTask;
        }
    }
}
