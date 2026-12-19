using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Offline last-active-Admin invariant tests. Persistence uses a SQLite file and a
/// PersonnelDbContext subclass that ignores SQL Server HierarchyId columns. These tests
/// do not connect to SQL Server, LocalDB, or Personnel.
/// </summary>
[Collection("AuthSession")]
public class LastAdminInvariantTests : IAsyncLifetime
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(),
        "hr-last-admin-" + Guid.NewGuid().ToString("N") + ".db");

    public async Task InitializeAsync()
    {
        await using var db = Open();
        await db.Database.EnsureCreatedAsync();
    }

    public Task DisposeAsync()
    {
        AuthSession.SignOut();
        TryDelete(_databasePath);
        TryDelete(_databasePath + "-wal");
        TryDelete(_databasePath + "-shm");
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SoleAdmin_CannotBeDemoted()
    {
        var admin = await SeedAdminAsync("sole-admin");
        SignIn(admin);

        await using var db = Open();
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(admin.UserId, new[] { AppRoles.Viewer }));

        Assert.Equal(AuthService.LastActiveAdminDemotionMessage, error.Message);
        Assert.Equal(1, await CountActiveAdminsAsync());
        Assert.True(await HasRoleAsync(admin.UserId, AppRoles.Admin));
    }

    [Fact]
    public async Task SoleAdmin_CannotBeDeactivated()
    {
        var admin = await SeedAdminAsync("sole-admin");
        var otherOperator = await SeedUserAsync("second-operator", AppRoles.Admin, isActive: false);
        SignIn(otherOperator);

        await using var db = Open();
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.SetActiveAsync(admin.UserId, false));

        Assert.Equal(AuthService.LastActiveAdminDeactivationMessage, error.Message);
        Assert.Equal(1, await CountActiveAdminsAsync());
        Assert.True(await IsActiveAsync(admin.UserId));
    }

    [Fact]
    public async Task SoleAdmin_CannotBeDeleted()
    {
        var admin = await SeedAdminAsync("sole-admin");
        var actor = await SeedUserAsync("hr-actor", AppRoles.Hr);
        SignInAdminActor(actor.UserId);

        await using var db = Open();
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.DeleteUserAsync(admin.UserId));

        Assert.Equal(AuthService.LastActiveAdminDeletionMessage, error.Message);
        Assert.Equal(1, await CountActiveAdminsAsync());
    }

    [Fact]
    public async Task TwoActiveAdmins_DemotingOne_IsAllowed()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        SignIn(first);

        await using var db = Open();
        var auth = new AuthService(db);
        await auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr });

        Assert.Equal(1, await CountActiveAdminsAsync());
        Assert.True(await HasRoleAsync(first.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Hr));
    }

    [Fact]
    public async Task TwoActiveAdmins_DeactivatingOne_IsAllowed()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        SignIn(first);

        await using var db = Open();
        var auth = new AuthService(db);
        await auth.SetActiveAsync(second.UserId, false);

        Assert.Equal(1, await CountActiveAdminsAsync());
        Assert.True(await IsActiveAsync(first.UserId));
        Assert.False(await IsActiveAsync(second.UserId));
    }

    [Fact]
    public async Task UnrelatedRoleChange_DoesNotRequireASecondAdmin()
    {
        var admin = await SeedAdminAsync("sole-admin");
        var viewer = await SeedUserAsync("viewer-user", AppRoles.Viewer);
        SignIn(admin);

        await using var db = Open();
        var auth = new AuthService(db);
        await auth.AssignRolesAsync(viewer.UserId, new[] { AppRoles.Hr });
        await auth.AssignRolesAsync(admin.UserId, new[] { AppRoles.Admin, AppRoles.Hr });

        Assert.Equal(1, await CountActiveAdminsAsync());
        Assert.True(await HasRoleAsync(viewer.UserId, AppRoles.Hr));
        Assert.False(await HasRoleAsync(viewer.UserId, AppRoles.Viewer));
        Assert.True(await HasRoleAsync(admin.UserId, AppRoles.Admin));
        Assert.True(await HasRoleAsync(admin.UserId, AppRoles.Hr));
    }

    [Fact]
    public async Task ConcurrentDemotions_OfTheLastTwoAdmins_LeaveAtLeastOneActiveAdmin()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        SignIn(first);

        var factory = new OfflineAuthFactory(_databasePath);
        var left = Task.Run(() => new AuthService(factory).AssignRolesAsync(first.UserId, new[] { AppRoles.Viewer }));
        var right = Task.Run(() => new AuthService(factory).AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));

        var outcomes = await Task.WhenAll(Wrap(left), Wrap(right));

        Assert.Equal(1, outcomes.Count(item => item == null));
        Assert.Equal(1, outcomes.Count(item => item is InvalidOperationException error &&
                                               error.Message == AuthService.LastActiveAdminDemotionMessage));
        Assert.True(await CountActiveAdminsAsync() >= 1);
        Assert.Equal(1, await CountActiveAdminsAsync());
    }

    [Fact]
    public async Task ConcurrentDeactivations_OfTheLastTwoAdmins_LeaveAtLeastOneActiveAdmin()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        var actor = await SeedUserAsync("hr-actor", AppRoles.Hr);
        SignInAdminActor(actor.UserId);

        var factory = new OfflineAuthFactory(_databasePath);
        var left = Task.Run(() => new AuthService(factory).SetActiveAsync(first.UserId, false));
        var right = Task.Run(() => new AuthService(factory).SetActiveAsync(second.UserId, false));

        var outcomes = await Task.WhenAll(Wrap(left), Wrap(right));

        Assert.Equal(1, outcomes.Count(item => item == null));
        Assert.Equal(1, outcomes.Count(item => item is InvalidOperationException error &&
                                               error.Message == AuthService.LastActiveAdminDeactivationMessage));
        Assert.Equal(1, await CountActiveAdminsAsync());
    }

    [Fact]
    public async Task ConcurrentDemotionAndDeactivation_OfTheLastTwoAdmins_LeaveAtLeastOneActiveAdmin()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        var actor = await SeedUserAsync("hr-actor", AppRoles.Hr);
        SignInAdminActor(actor.UserId);

        var factory = new OfflineAuthFactory(_databasePath);
        var demote = Task.Run(() => new AuthService(factory).AssignRolesAsync(first.UserId, new[] { AppRoles.Viewer }));
        var deactivate = Task.Run(() => new AuthService(factory).SetActiveAsync(second.UserId, false));

        var outcomes = await Task.WhenAll(Wrap(demote), Wrap(deactivate));

        Assert.Equal(1, outcomes.Count(item => item == null));
        Assert.Contains(outcomes, item => item is InvalidOperationException);
        Assert.True(await CountActiveAdminsAsync() >= 1);
    }

    private async Task<CurrentUser> SeedAdminAsync(string username)
        => await SeedUserAsync(username, AppRoles.Admin);

    private async Task<CurrentUser> SeedUserAsync(string username, string role, bool isActive = true)
    {
        await using var db = Open();
        var auth = new AuthService(db);
        await auth.EnsureRolesAsync();

        if (!await db.AppUsers.AnyAsync())
        {
            var created = await auth.CreateInitialAdminAsync(username, "AdminPass1", username);
            if (role != AppRoles.Admin || !isActive)
                throw new InvalidOperationException("اولین کاربر باید مدیر فعال باشد.");
            return created;
        }

        SignInAdminActor((await db.AppUsers.FirstAsync(user => user.IsActive &&
            user.Roles.Any(link => link.Role.Name == AppRoles.Admin))).AppUserId);

        var user = await auth.CreateUserAsync(username, "AdminPass1", username, new[] { role }, null);
        if (!isActive)
        {
            var tracked = await db.AppUsers.FirstAsync(item => item.AppUserId == user.AppUserId);
            tracked.IsActive = false;
            await db.SaveChangesAsync();
        }

        return AuthService.ToCurrent(user);
    }

    private OfflineAuthDbContext Open()
        => new(BuildOptions(_databasePath));

    private async Task<int> CountActiveAdminsAsync()
    {
        await using var db = Open();
        return await db.AppUsers.CountAsync(user =>
            user.IsActive && user.Roles.Any(link => link.Role.Name == AppRoles.Admin));
    }

    private async Task<bool> HasRoleAsync(Guid userId, string role)
    {
        await using var db = Open();
        return await db.UserRoles.AnyAsync(link => link.AppUserId == userId && link.Role.Name == role);
    }

    private async Task<bool> IsActiveAsync(Guid userId)
    {
        await using var db = Open();
        return await db.AppUsers.Where(user => user.AppUserId == userId).Select(user => user.IsActive).SingleAsync();
    }

    private static void SignIn(CurrentUser user) => AuthSession.SignIn(user);

    private static void SignInAdminActor(Guid userId)
        => AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "actor",
            DisplayName = "actor",
            Roles = new[] { AppRoles.Admin }
        });

    private static async Task<Exception?> Wrap(Task task)
    {
        try
        {
            await task;
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private static DbContextOptions<PersonnelDbContext> BuildOptions(string databasePath)
        => new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlite("Data Source=" + databasePath + ";Cache=Shared;Default Timeout=30;Pooling=false")
            .Options;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private sealed class OfflineAuthFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _databasePath;

        public OfflineAuthFactory(string databasePath) => _databasePath = databasePath;

        public PersonnelDbContext CreateDbContext()
            => new OfflineAuthDbContext(BuildOptions(_databasePath));
    }
}

internal sealed class OfflineAuthDbContext : PersonnelDbContext
{
    public OfflineAuthDbContext(DbContextOptions<PersonnelDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Geo>().Ignore(entity => entity.Node);
        modelBuilder.Entity<Geo>().Property(entity => entity.Level).HasComputedColumnSql(null);
        modelBuilder.Entity<Employee>().Ignore(entity => entity.IssueNode);
        modelBuilder.Entity<Employee>().Ignore(entity => entity.BirthNode);
        modelBuilder.Entity<Employee>().Ignore(entity => entity.ResidenceNode);
        modelBuilder.Entity<Education>().Ignore(entity => entity.EducationLocationNode);
        modelBuilder.Entity<RelatedPerson>().Ignore(entity => entity.IssueCity);
        modelBuilder.Entity<RelatedPerson>().Ignore(entity => entity.BirthCity);
        modelBuilder.Entity<ForeignTravel>().Ignore(entity => entity.GeoOrigin);
        modelBuilder.Entity<ForeignTravel>().Ignore(entity => entity.GeoDestination);
        modelBuilder.Entity<ForeignRelative>().Ignore(entity => entity.GeoLocation);
    }
}
