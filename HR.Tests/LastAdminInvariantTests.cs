using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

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
        var failure = Assert.Single(outcomes, item => item != null);
        var error = Assert.IsType<InvalidOperationException>(failure);
        Assert.True(
            error.Message == AuthService.LastActiveAdminDemotionMessage ||
            error.Message == AuthService.LastActiveAdminDeactivationMessage,
            "The losing mixed mutation must fail with the last-admin demotion or deactivation message.");
        Assert.Equal(1, await CountActiveAdminsAsync());

        var firstStillAdmin = await HasRoleAsync(first.UserId, AppRoles.Admin);
        var firstActive = await IsActiveAsync(first.UserId);
        var secondStillAdmin = await HasRoleAsync(second.UserId, AppRoles.Admin);
        var secondActive = await IsActiveAsync(second.UserId);
        Assert.True(firstStillAdmin && firstActive || secondStillAdmin && secondActive);
        if (error.Message == AuthService.LastActiveAdminDemotionMessage)
        {
            Assert.True(firstStillAdmin);
            Assert.True(firstActive);
            Assert.True(secondStillAdmin);
            Assert.False(secondActive);
        }
        else
        {
            Assert.False(firstStillAdmin);
            Assert.True(firstActive);
            Assert.True(await HasRoleAsync(first.UserId, AppRoles.Viewer));
            Assert.True(secondStillAdmin);
            Assert.True(secondActive);
        }
    }

    [Fact]
    public async Task LastAdmin_SelfDemotion_IsRejected()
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
        Assert.True(await IsActiveAsync(admin.UserId));
    }

    [Fact]
    public async Task ConcurrentReactivationAndDemotion_NeverLeaveZeroActiveAdmins()
    {
        var active = await SeedAdminAsync("admin-active");
        var inactive = await SeedUserAsync("admin-inactive", AppRoles.Admin, isActive: false);
        SignIn(active);

        var factory = new OfflineAuthFactory(_databasePath);
        var demote = Task.Run(() => new AuthService(factory).AssignRolesAsync(active.UserId, new[] { AppRoles.Viewer }));
        var reactivate = Task.Run(() => new AuthService(factory).SetActiveAsync(inactive.UserId, true));

        var outcomes = await Task.WhenAll(Wrap(demote), Wrap(reactivate));

        Assert.Null(outcomes[1]);
        Assert.True(await IsActiveAsync(inactive.UserId));
        Assert.True(await HasRoleAsync(inactive.UserId, AppRoles.Admin));
        Assert.True(await CountActiveAdminsAsync() >= 1);

        if (outcomes[0] == null)
        {
            Assert.False(await HasRoleAsync(active.UserId, AppRoles.Admin));
            Assert.Equal(1, await CountActiveAdminsAsync());
        }
        else
        {
            var error = Assert.IsType<InvalidOperationException>(outcomes[0]);
            Assert.Equal(AuthService.LastActiveAdminDemotionMessage, error.Message);
            Assert.True(await HasRoleAsync(active.UserId, AppRoles.Admin));
            Assert.True(await IsActiveAsync(active.UserId));
            Assert.Equal(2, await CountActiveAdminsAsync());
        }
    }

    [Fact]
    public async Task UpdateRolesAndDisplayName_PersistsBothValuesTogether()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        SignIn(first);

        await using var db = Open();
        var auth = new AuthService(db);
        await auth.UpdateRolesAndDisplayNameAsync(second.UserId, new[] { AppRoles.Hr }, "نام جدید");

        Assert.Equal("نام جدید", await GetDisplayNameAsync(second.UserId));
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Hr));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.Equal(1, await CountActiveAdminsAsync());
    }

    [Fact]
    public async Task UpdateRolesAndDisplayName_RejectedDemotion_LeavesRoleAndDisplayNameUnchanged()
    {
        var admin = await SeedAdminAsync("sole-admin");
        SignIn(admin);

        await using var db = Open();
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.UpdateRolesAndDisplayNameAsync(admin.UserId, new[] { AppRoles.Viewer }, "نام ردشده"));

        Assert.Equal(AuthService.LastActiveAdminDemotionMessage, error.Message);
        Assert.Equal("sole-admin", await GetDisplayNameAsync(admin.UserId));
        Assert.True(await HasRoleAsync(admin.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(admin.UserId, AppRoles.Viewer));
        Assert.Equal(1, await CountActiveAdminsAsync());
    }

    [Fact]
    public async Task UpdateRolesAndDisplayName_FailedSave_RollsBackRoleAndDisplayName()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        SignIn(first);

        var interceptor = new ControllableSaveChangesInterceptor { FailNext = true };
        await using var db = Open(interceptor);
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.UpdateRolesAndDisplayNameAsync(second.UserId, new[] { AppRoles.Hr }, "نام ذخیره‌نشده"));

        Assert.Equal("simulated save failure", error.Message);
        Assert.Equal("admin-two", await GetDisplayNameAsync(second.UserId));
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Hr));
        Assert.Equal(2, await CountActiveAdminsAsync());
    }

    [Fact]
    public async Task SharedContext_FailedSaveChanges_DoesNotPersistRolledBackMutation_AndKeepsCallerPendingChanges()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        var viewer = await SeedUserAsync("viewer-user", AppRoles.Viewer);
        SignIn(first);

        var interceptor = new ControllableSaveChangesInterceptor { FailNext = true };
        await using var db = Open(interceptor);
        var pending = await db.AppUsers.SingleAsync(user => user.AppUserId == viewer.UserId);
        pending.DisplayName = "caller-pending";

        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));
        Assert.Equal("simulated save failure", error.Message);

        Assert.Equal(EntityState.Modified, db.Entry(pending).State);
        Assert.Equal("caller-pending", pending.DisplayName);
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Hr));

        interceptor.FailNext = false;
        await db.SaveChangesAsync();

        Assert.Equal("caller-pending", await GetDisplayNameAsync(viewer.UserId));
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Hr));

        await auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr });
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Hr));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.Equal("caller-pending", await GetDisplayNameAsync(viewer.UserId));
    }

    [Fact]
    public async Task SharedContext_FailedCommit_DoesNotLeaveReusableDirtyTrackedEntities()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        SignIn(first);

        var interceptor = new ControllableCommitInterceptor { FailNextCommit = true };
        await using var db = Open(interceptor);
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));
        Assert.Equal("simulated commit failure", error.Message);

        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Hr));

        var tracked = await db.AppUsers
            .Include(user => user.Roles).ThenInclude(link => link.Role)
            .SingleAsync(user => user.AppUserId == second.UserId);
        Assert.Contains(tracked.Roles, link => link.Role?.Name == AppRoles.Admin);
        Assert.DoesNotContain(tracked.Roles, link => link.Role?.Name == AppRoles.Hr);

        await db.SaveChangesAsync();
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Hr));

        interceptor.FailNextCommit = false;
        await auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr });
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Hr));
        Assert.Equal(1, await CountActiveAdminsAsync());
    }

    [Fact]
    public async Task SharedContext_FailedCommit_PreservesUnrelatedCallerPendingChanges()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        var viewer = await SeedUserAsync("viewer-user", AppRoles.Viewer);
        SignIn(first);

        var interceptor = new ControllableCommitInterceptor { FailNextCommit = true };
        await using var db = Open(interceptor);
        var pending = await db.AppUsers.SingleAsync(user => user.AppUserId == viewer.UserId);
        pending.DisplayName = "caller-pending-commit";

        var auth = new AuthService(db);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));

        Assert.Equal(EntityState.Modified, db.Entry(pending).State);
        Assert.Equal("caller-pending-commit", pending.DisplayName);

        interceptor.FailNextCommit = false;
        await db.SaveChangesAsync();

        Assert.Equal("caller-pending-commit", await GetDisplayNameAsync(viewer.UserId));
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(second.UserId, AppRoles.Hr));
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
            var created = await auth.CreateInitialAdminAsync(username, "AdminPass123", username);
            if (role != AppRoles.Admin || !isActive)
                throw new InvalidOperationException("اولین کاربر باید مدیر فعال باشد.");
            return created;
        }

        SignInAdminActor((await db.AppUsers.FirstAsync(user => user.IsActive &&
            user.Roles.Any(link => link.Role.Name == AppRoles.Admin))).AppUserId);

        var user = await auth.CreateUserAsync(username, "AdminPass123", username, new[] { role }, null);
        if (!isActive)
        {
            var tracked = await db.AppUsers.FirstAsync(item => item.AppUserId == user.AppUserId);
            tracked.IsActive = false;
            await db.SaveChangesAsync();
        }

        return AuthService.ToCurrent(user);
    }

    private OfflineAuthDbContext Open(params IInterceptor[] interceptors)
        => new(BuildOptions(_databasePath, interceptors));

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

    private async Task<string?> GetDisplayNameAsync(Guid userId)
    {
        await using var db = Open();
        return await db.AppUsers.Where(user => user.AppUserId == userId).Select(user => user.DisplayName).SingleAsync();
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

    private static DbContextOptions<PersonnelDbContext> BuildOptions(
        string databasePath,
        params IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlite("Data Source=" + databasePath + ";Cache=Shared;Default Timeout=30;Pooling=false");
        if (interceptors.Length > 0)
            builder.AddInterceptors(interceptors);
        return builder.Options;
    }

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

    private sealed class ControllableSaveChangesInterceptor : SaveChangesInterceptor
    {
        public bool FailNext { get; set; }

        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData,
            InterceptionResult<int> result)
        {
            ThrowIfArmed();
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            ThrowIfArmed();
            return ValueTask.FromResult(result);
        }

        private void ThrowIfArmed()
        {
            if (!FailNext)
                return;

            FailNext = false;
            throw new InvalidOperationException("simulated save failure");
        }
    }

    private sealed class ControllableCommitInterceptor : DbTransactionInterceptor
    {
        public bool FailNextCommit { get; set; }

        public override InterceptionResult TransactionCommitting(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result)
        {
            ThrowIfArmed();
            return result;
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            ThrowIfArmed();
            return ValueTask.FromResult(result);
        }

        private void ThrowIfArmed()
        {
            if (!FailNextCommit)
                return;

            FailNextCommit = false;
            throw new InvalidOperationException("simulated commit failure");
        }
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
        SqliteJournalModel.Adapt(modelBuilder);
    }
}
