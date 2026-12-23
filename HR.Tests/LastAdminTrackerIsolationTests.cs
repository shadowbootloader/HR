using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Offline borrowed-context tracker isolation tests. Persistence uses a SQLite file and
/// OfflineAuthDbContext. These tests do not connect to SQL Server, LocalDB, or Personnel.
/// </summary>
[Collection("AuthSession")]
public class LastAdminTrackerIsolationTests : IAsyncLifetime
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(),
        "hr-last-admin-tracker-" + Guid.NewGuid().ToString("N") + ".db");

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

    [Theory]
    [InlineData("AssignRoles")]
    [InlineData("UpdateRolesAndDisplayName")]
    [InlineData("SetActiveFalse")]
    [InlineData("SetActiveTrue")]
    [InlineData("DeleteUser")]
    [InlineData("UpdateDisplayName")]
    [InlineData("ResetPassword")]
    [InlineData("CreateUser")]
    public async Task SuccessfulAdminMutation_PreservesUnrelatedPendingModified(string mutation)
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        await using var db = Open();
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, PendingKind.Modified);
        var auth = new AuthService(db);

        await RunSuccessfulMutationAsync(auth, fixture, mutation);

        await AssertPendingIntactAsync(db, pending, flushed: false);
        await AssertMutationPersistedAsync(fixture, mutation);

        await db.SaveChangesAsync();
        await AssertPendingIntactAsync(db, pending, flushed: true);
        await AssertMutationPersistedAsync(fixture, mutation);
    }

    [Theory]
    [InlineData("AssignRoles")]
    [InlineData("UpdateRolesAndDisplayName")]
    [InlineData("SetActiveFalse")]
    [InlineData("DeleteUser")]
    public async Task SuccessfulProtectedMutation_PreservesUnrelatedPendingAdded(string mutation)
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        await using var db = Open();
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, PendingKind.Added);
        var auth = new AuthService(db);

        await RunSuccessfulMutationAsync(auth, fixture, mutation);

        await AssertPendingIntactAsync(db, pending, flushed: false);
        await AssertMutationPersistedAsync(fixture, mutation);

        await db.SaveChangesAsync();
        await AssertPendingIntactAsync(db, pending, flushed: true);
    }

    [Theory]
    [InlineData("AssignRoles")]
    [InlineData("UpdateRolesAndDisplayName")]
    [InlineData("SetActiveFalse")]
    [InlineData("DeleteUser")]
    public async Task SuccessfulProtectedMutation_PreservesUnrelatedPendingDeleted(string mutation)
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        await using var db = Open();
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, PendingKind.Deleted);
        var auth = new AuthService(db);

        await RunSuccessfulMutationAsync(auth, fixture, mutation);

        await AssertPendingIntactAsync(db, pending, flushed: false);
        Assert.True(await UserExistsAsync(fixture.Viewer.UserId));
        await AssertMutationPersistedAsync(fixture, mutation);

        await db.SaveChangesAsync();
        await AssertPendingIntactAsync(db, pending, flushed: true);
        Assert.False(await UserExistsAsync(fixture.Viewer.UserId));
        await AssertMutationPersistedAsync(fixture, mutation);
    }

    [Theory]
    [InlineData(PendingKind.Added)]
    [InlineData(PendingKind.Modified)]
    [InlineData(PendingKind.Deleted)]
    public async Task FailedSaveChanges_PreservesUnrelatedPendingChanges(PendingKind kind)
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        var interceptor = new ControllableSaveChangesInterceptor { FailNext = true };
        await using var db = Open(interceptor);
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, kind);
        var auth = new AuthService(db);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(fixture.Second.UserId, new[] { AppRoles.Hr }));
        Assert.Equal("simulated save failure", error.Message);

        await AssertPendingIntactAsync(db, pending, flushed: false);
        Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));

        interceptor.FailNext = false;
        await db.SaveChangesAsync();
        await AssertPendingIntactAsync(db, pending, flushed: true);
        Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));
    }

    [Theory]
    [InlineData(PendingKind.Added)]
    [InlineData(PendingKind.Modified)]
    [InlineData(PendingKind.Deleted)]
    public async Task FailedCommit_PreservesUnrelatedPendingChanges(PendingKind kind)
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        var interceptor = new ControllableCommitInterceptor { FailNextCommit = true };
        await using var db = Open(interceptor);
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, kind);
        var auth = new AuthService(db);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(fixture.Second.UserId, new[] { AppRoles.Hr }));
        Assert.Equal("simulated commit failure", error.Message);

        await AssertPendingIntactAsync(db, pending, flushed: false);
        Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));

        interceptor.FailNextCommit = false;
        await db.SaveChangesAsync();
        await AssertPendingIntactAsync(db, pending, flushed: true);
        Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Admin));
        Assert.False(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));
    }

    [Theory]
    [InlineData(PendingKind.Added)]
    [InlineData(PendingKind.Modified)]
    [InlineData(PendingKind.Deleted)]
    public async Task RejectedLastAdminMutation_PreservesUnrelatedPendingChanges(PendingKind kind)
    {
        var admin = await SeedAdminAsync("sole-admin");
        var viewer = await SeedUserAsync("viewer-user", AppRoles.Viewer);
        SignIn(admin);

        await using var db = Open();
        var pending = await PreparePendingAsync(db, viewer.UserId, kind);
        var auth = new AuthService(db);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(admin.UserId, new[] { AppRoles.Viewer }));
        Assert.Equal(AuthService.LastActiveAdminDemotionMessage, error.Message);

        await AssertPendingIntactAsync(db, pending, flushed: false);
        Assert.True(await HasRoleAsync(admin.UserId, AppRoles.Admin));
        Assert.Equal(1, await CountActiveAdminsAsync());

        await db.SaveChangesAsync();
        await AssertPendingIntactAsync(db, pending, flushed: true);
        Assert.True(await HasRoleAsync(admin.UserId, AppRoles.Admin));
        Assert.Equal(1, await CountActiveAdminsAsync());
    }

    [Fact]
    public async Task SuccessfulMutation_LeavesCallerOwnedTransactionOpen_AndDoesNotFlushPendingChanges()
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        await using var db = Open();
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, PendingKind.Modified);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var auth = new AuthService(db);

        await auth.AssignRolesAsync(fixture.Second.UserId, new[] { AppRoles.Hr });

        Assert.Same(transaction, db.Database.CurrentTransaction);
        await AssertPendingIntactAsync(db, pending, flushed: false);
        var mutated = await db.AppUsers
            .Include(user => user.Roles).ThenInclude(link => link.Role)
            .SingleAsync(user => user.AppUserId == fixture.Second.UserId);
        Assert.Contains(mutated.Roles, link => link.Role?.Name == AppRoles.Hr);

        await transaction.CommitAsync();
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Equal("viewer-user", await GetDisplayNameAsync(fixture.Viewer.UserId));
        Assert.Equal(EntityState.Modified, db.Entry(pending.Entity!).State);
        Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));

        await db.SaveChangesAsync();
        Assert.Equal("caller-pending-modified", await GetDisplayNameAsync(fixture.Viewer.UserId));
        Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));
    }

    [Fact]
    public async Task SuccessfulMutation_StartsAndCommitsItsOwnTransaction_WhenCallerHasNone()
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        await using var db = Open();
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, PendingKind.Modified);
        var auth = new AuthService(db);

        Assert.Null(db.Database.CurrentTransaction);
        await auth.AssignRolesAsync(fixture.Second.UserId, new[] { AppRoles.Hr });

        Assert.Null(db.Database.CurrentTransaction);
        await AssertPendingIntactAsync(db, pending, flushed: false);
        Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));
        Assert.False(await HasRoleAsync(fixture.Second.UserId, AppRoles.Admin));
    }

    [Fact]
    public async Task SuccessfulMutation_LetsCallerDiscardUnrelatedPendingChanges()
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        await using var db = Open();
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, PendingKind.Modified);
        var auth = new AuthService(db);

        await auth.AssignRolesAsync(fixture.Second.UserId, new[] { AppRoles.Hr });
        await AssertPendingIntactAsync(db, pending, flushed: false);

        db.Entry(pending.Entity!).CurrentValues.SetValues(db.Entry(pending.Entity!).OriginalValues);
        db.Entry(pending.Entity!).State = EntityState.Unchanged;
        await db.SaveChangesAsync();

        Assert.Equal("viewer-user", await GetDisplayNameAsync(fixture.Viewer.UserId));
        Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));
    }

    [Fact]
    public async Task FailedSaveChanges_OnBorrowedWrite_DoesNotLeaveDirtyAdminEntities()
    {
        var fixture = await SeedTwoAdminsAndViewerAsync();
        var interceptor = new ControllableSaveChangesInterceptor { FailNext = true };
        await using var db = Open(interceptor);
        var pending = await PreparePendingAsync(db, fixture.Viewer.UserId, PendingKind.Modified);
        var auth = new AuthService(db);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.UpdateDisplayNameAsync(fixture.Second.UserId, "should-not-stick"));
        Assert.Equal("simulated save failure", error.Message);

        await AssertPendingIntactAsync(db, pending, flushed: false);
        Assert.Equal("admin-two", await GetDisplayNameAsync(fixture.Second.UserId));

        interceptor.FailNext = false;
        await db.SaveChangesAsync();
        Assert.Equal("caller-pending-modified", await GetDisplayNameAsync(fixture.Viewer.UserId));
        Assert.Equal("admin-two", await GetDisplayNameAsync(fixture.Second.UserId));
    }

    private async Task RunSuccessfulMutationAsync(AuthService auth, SeedFixture fixture, string mutation)
    {
        switch (mutation)
        {
            case "AssignRoles":
                await auth.AssignRolesAsync(fixture.Second.UserId, new[] { AppRoles.Hr });
                break;
            case "UpdateRolesAndDisplayName":
                await auth.UpdateRolesAndDisplayNameAsync(fixture.Second.UserId, new[] { AppRoles.Hr }, "نام ترکیبی");
                break;
            case "SetActiveFalse":
                await auth.SetActiveAsync(fixture.Second.UserId, false);
                break;
            case "SetActiveTrue":
                await auth.SetActiveAsync(fixture.Inactive.UserId, true);
                break;
            case "DeleteUser":
                await auth.DeleteUserAsync(fixture.Second.UserId);
                break;
            case "UpdateDisplayName":
                await auth.UpdateDisplayNameAsync(fixture.Second.UserId, "نام نمایشی");
                break;
            case "ResetPassword":
                await auth.ResetPasswordAsync(fixture.Second.UserId, "ResetPass123");
                break;
            case "CreateUser":
                await auth.CreateUserAsync("created-user", "AdminPass123", "created-user", new[] { AppRoles.Viewer }, null);
                break;
            default:
                throw new InvalidOperationException("Unknown mutation: " + mutation);
        }
    }

    private async Task AssertMutationPersistedAsync(SeedFixture fixture, string mutation)
    {
        switch (mutation)
        {
            case "AssignRoles":
                Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));
                Assert.False(await HasRoleAsync(fixture.Second.UserId, AppRoles.Admin));
                break;
            case "UpdateRolesAndDisplayName":
                Assert.True(await HasRoleAsync(fixture.Second.UserId, AppRoles.Hr));
                Assert.Equal("نام ترکیبی", await GetDisplayNameAsync(fixture.Second.UserId));
                break;
            case "SetActiveFalse":
                Assert.False(await IsActiveAsync(fixture.Second.UserId));
                break;
            case "SetActiveTrue":
                Assert.True(await IsActiveAsync(fixture.Inactive.UserId));
                break;
            case "DeleteUser":
                Assert.False(await UserExistsAsync(fixture.Second.UserId));
                break;
            case "UpdateDisplayName":
                Assert.Equal("نام نمایشی", await GetDisplayNameAsync(fixture.Second.UserId));
                break;
            case "ResetPassword":
                Assert.True(await PasswordMatchesAsync(fixture.Second.UserId, "ResetPass123"));
                break;
            case "CreateUser":
                Assert.True(await UsernameExistsAsync("created-user"));
                break;
        }
    }

    private async Task<PendingWork> PreparePendingAsync(OfflineAuthDbContext db, Guid viewerId, PendingKind kind)
    {
        if (kind == PendingKind.Added)
        {
            var template = await db.AppUsers.AsNoTracking().FirstAsync();
            var added = new AppUser
            {
                AppUserId = Guid.NewGuid(),
                Username = "pending-added",
                DisplayName = "pending-added",
                PasswordEncoded = template.PasswordEncoded,
                PasswordHash = template.PasswordHash,
                PasswordSalt = template.PasswordSalt,
                Iterations = template.Iterations,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.AppUsers.Add(added);
            return new PendingWork(kind, added, added.AppUserId, "pending-added");
        }

        var viewer = await db.AppUsers.Include(user => user.Roles).SingleAsync(user => user.AppUserId == viewerId);
        if (kind == PendingKind.Modified)
        {
            viewer.DisplayName = "caller-pending-modified";
            Assert.True(db.Entry(viewer).Property(user => user.DisplayName).IsModified);
            return new PendingWork(kind, viewer, viewer.AppUserId, "caller-pending-modified");
        }

        db.UserRoles.RemoveRange(viewer.Roles);
        db.AppUsers.Remove(viewer);
        return new PendingWork(kind, viewer, viewer.AppUserId, viewer.DisplayName);
    }

    private async Task AssertPendingIntactAsync(OfflineAuthDbContext db, PendingWork pending, bool flushed)
    {
        if (pending.Kind == PendingKind.Added)
        {
            if (!flushed)
            {
                Assert.Equal(EntityState.Added, db.Entry(pending.Entity!).State);
                Assert.Equal("pending-added", pending.Entity!.DisplayName);
                Assert.False(await UsernameExistsAsync("pending-added"));
            }
            else
            {
                Assert.True(await UsernameExistsAsync("pending-added"));
                Assert.Equal("pending-added", await GetDisplayNameByUsernameAsync("pending-added"));
            }

            return;
        }

        if (pending.Kind == PendingKind.Modified)
        {
            if (!flushed)
            {
                Assert.Equal(EntityState.Modified, db.Entry(pending.Entity!).State);
                Assert.Equal("caller-pending-modified", pending.Entity!.DisplayName);
                Assert.True(db.Entry(pending.Entity).Property(user => user.DisplayName).IsModified);
                Assert.Equal("viewer-user", await GetDisplayNameAsync(pending.UserId));
            }
            else
            {
                Assert.Equal("caller-pending-modified", await GetDisplayNameAsync(pending.UserId));
            }

            return;
        }

        if (!flushed)
        {
            Assert.Equal(EntityState.Deleted, db.Entry(pending.Entity!).State);
            Assert.True(await UserExistsAsync(pending.UserId));
        }
        else
        {
            Assert.False(await UserExistsAsync(pending.UserId));
        }
    }

    private async Task<SeedFixture> SeedTwoAdminsAndViewerAsync()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        var viewer = await SeedUserAsync("viewer-user", AppRoles.Viewer);
        var inactive = await SeedUserAsync("admin-inactive", AppRoles.Admin, isActive: false);
        SignIn(first);
        return new SeedFixture(first, second, viewer, inactive);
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

    private async Task<string?> GetDisplayNameByUsernameAsync(string username)
    {
        await using var db = Open();
        return await db.AppUsers.Where(user => user.Username == username).Select(user => user.DisplayName).SingleAsync();
    }

    private async Task<bool> UserExistsAsync(Guid userId)
    {
        await using var db = Open();
        return await db.AppUsers.AnyAsync(user => user.AppUserId == userId);
    }

    private async Task<bool> UsernameExistsAsync(string username)
    {
        await using var db = Open();
        return await db.AppUsers.AnyAsync(user => user.Username == username);
    }

    private async Task<bool> PasswordMatchesAsync(Guid userId, string password)
    {
        await using var db = Open();
        var user = await db.AppUsers.SingleAsync(item => item.AppUserId == userId);
        var result = PasswordHasher.Verify(password, user.PasswordEncoded, user.PasswordHash, user.PasswordSalt, user.Iterations);
        return result is PasswordVerifyResult.Success or PasswordVerifyResult.SuccessNeedsRehash;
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

    public enum PendingKind
    {
        Added,
        Modified,
        Deleted
    }

    private sealed record SeedFixture(CurrentUser First, CurrentUser Second, CurrentUser Viewer, CurrentUser Inactive);

    private sealed record PendingWork(PendingKind Kind, AppUser? Entity, Guid UserId, string? DisplayName);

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
