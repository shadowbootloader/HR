using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Offline P0-6 concurrency protocol tests. Persistence uses SQLite.
/// These tests do not connect to SQL Server, LocalDB, Personnel, or HRSmoke.
/// Live sp_getapplock execution is NOT RUN.
/// </summary>
[Collection("AuthSession")]
public class P0_6ConcurrencyProtocolTests : IAsyncLifetime
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(),
        "hr-p0-6-concurrency-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly string _storagePath = Path.Combine(
        Path.GetTempPath(),
        "hr-p0-6-files-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_storagePath);
        Environment.SetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable, _storagePath);
        await using var db = Open();
        await db.Database.EnsureCreatedAsync();
    }

    public Task DisposeAsync()
    {
        AuthConcurrency.AppLockOverride.Value = null;
        AuthSession.SignOut();
        Environment.SetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable, null);
        TryDelete(_databasePath);
        TryDelete(_databasePath + "-wal");
        TryDelete(_databasePath + "-shm");
        try
        {
            if (Directory.Exists(_storagePath))
                Directory.Delete(_storagePath, recursive: true);
        }
        catch (IOException)
        {
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task AdminMutation_AcquiresRoleCatalogBeforeAnyInTransactionRoleSql()
    {
        var first = await SeedAdminAsync("admin-one");
        var second = await SeedAdminAsync("admin-two");
        SignIn(first);

        var commands = new List<string>();
        var trace = new List<AuthLockTraceEntry>();
        await using var db = Open(new SqlRecorder(commands));
        using var _ = AuthConcurrency.BeginTrace(trace);
        var auth = new AuthService(db);
        await auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr });

        var catalog = IndexOfGranted(trace, AuthLockCatalog.RoleCatalog);
        var lastAdmin = IndexOfGranted(trace, AuthLockCatalog.LastActiveAdmin);
        var userLock = IndexOfGrantedPrefix(trace, AuthLockCatalog.AppUserPrefix);
        var roleSql = trace.FindIndex(entry => entry.Kind == "sql" && entry.Resource == "RoleCatalogReRead");

        Assert.True(catalog >= 0, "RoleCatalog lock was not recorded.");
        Assert.True(catalog < lastAdmin, "RoleCatalog must precede LastActiveAdmin.");
        Assert.True(lastAdmin < userLock, "LastActiveAdmin must precede the per-user lock.");
        Assert.True(userLock < roleSql, "Admin SERIALIZABLE Role SQL must wait until every applock is held.");

        var begin = commands.FindIndex(text => text.Contains("BEGIN", StringComparison.OrdinalIgnoreCase) ||
                                               text.Contains("TRANSACTION", StringComparison.OrdinalIgnoreCase));
        var firstRoleRead = commands.FindIndex(text =>
            text.Contains("Role", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("SELECT", StringComparison.OrdinalIgnoreCase));
        Assert.True(firstRoleRead >= 0, "Expected a Role completeness observation.");
        if (begin >= 0)
            Assert.True(firstRoleRead < begin, "Owned Role observation must run before BEGIN.");
    }

    [Fact]
    public async Task Login_AcquiresRoleCatalogBeforeRoleSql_AndDoesNotTakeLastActiveAdmin()
    {
        var admin = await SeedAdminAsync("login-admin");
        var commands = new List<string>();
        var trace = new List<AuthLockTraceEntry>();
        await using var db = Open(new SqlRecorder(commands));
        using var _ = AuthConcurrency.BeginTrace(trace);
        var auth = new AuthService(db);

        var trackerBefore = db.ChangeTracker.Entries<AppUser>().Count();
        var result = await auth.LoginAsync("login-admin", "AdminPass123");
        Assert.Equal(LoginOutcome.Success, result.Outcome);
        Assert.Contains(AppRoles.Admin, result.User!.Roles);
        Assert.Equal(admin.UserId, result.User.UserId);

        Assert.DoesNotContain(trace, entry => entry.Resource == AuthLockCatalog.LastActiveAdmin);
        var catalog = IndexOfGranted(trace, AuthLockCatalog.RoleCatalog);
        var roleSql = trace.FindIndex(entry => entry.Kind == "sql" && entry.Resource == "RoleCatalogReRead");
        var userLock = IndexOfGrantedPrefix(trace, AuthLockCatalog.AppUserPrefix);
        Assert.True(catalog >= 0 && catalog < roleSql, "Login must take RoleCatalog before Role SQL.");
        Assert.True(roleSql < userLock, "Login re-reads Role after RoleCatalog and before the user lock.");
        Assert.True(trackerBefore == 0 || db.ChangeTracker.Entries<AppUser>().Any());
    }

    [Fact]
    public async Task Login_UntrackedLookup_DoesNotAttachAppUserDuringDiscovery()
    {
        await SeedAdminAsync("discover-admin");
        await using var db = Open();
        var before = db.ChangeTracker.Entries().Count();
        var id = await AuthConcurrency.DiscoverUserIdByUsernameAsync(db, "discover-admin", CancellationToken.None);
        Assert.NotNull(id);
        Assert.Equal(before, db.ChangeTracker.Entries().Count());
        Assert.Empty(db.ChangeTracker.Entries<AppUser>());
    }

    [Fact]
    public async Task BorrowedLogin_UsesFreshRoleProjection_AndLeavesUnrelatedPendingDisplayName()
    {
        var admin = await SeedAdminAsync("borrow-admin");
        var viewer = await SeedUserAsync("borrow-viewer", AppRoles.Viewer);
        SignIn(admin);

        await using var db = Open();
        var listed = await db.AppUsers.Include(user => user.Roles).ThenInclude(link => link.Role).ToListAsync();
        var pending = listed.Single(user => user.AppUserId == viewer.UserId);
        pending.DisplayName = "caller-pending-login";

        await using (var other = Open())
        {
            var otherAuth = new AuthService(other);
            await otherAuth.AssignRolesAsync(admin.UserId, new[] { AppRoles.Admin, AppRoles.Hr });
        }

        var auth = new AuthService(db);
        var result = await auth.LoginAsync("borrow-admin", "AdminPass123");
        Assert.Equal(LoginOutcome.Success, result.Outcome);
        Assert.Contains(AppRoles.Hr, result.User!.Roles);
        Assert.Equal(EntityState.Modified, db.Entry(pending).State);
        Assert.Equal("caller-pending-login", pending.DisplayName);
        Assert.Equal("borrow-viewer", await GetDisplayNameAsync(viewer.UserId));
    }

    [Fact]
    public async Task BorrowedAssignRoles_ReloadsCommittedRoles_WithoutReplacingTheCollectionInstance()
    {
        var first = await SeedAdminAsync("reload-admin");
        var second = await SeedAdminAsync("reload-second");
        SignIn(first);

        await using var db = Open();
        var tracked = await db.AppUsers.Include(user => user.Roles).ThenInclude(link => link.Role)
            .SingleAsync(user => user.AppUserId == second.UserId);
        var collection = tracked.Roles;

        await using (var other = Open())
        {
            await new AuthService(other).AssignRolesAsync(second.UserId, new[] { AppRoles.Hr });
        }

        var auth = new AuthService(db);
        await auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Viewer });

        Assert.Same(collection, tracked.Roles);
        Assert.Contains(tracked.Roles, link => link.Role?.Name == AppRoles.Viewer);
        Assert.DoesNotContain(tracked.Roles, link => link.Role?.Name == AppRoles.Admin);
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Viewer));
    }

    [Fact]
    public async Task NegativeAppLockCodes_SurfaceDistinctFailures_AndOwnedTimeoutRetries()
    {
        var first = await SeedAdminAsync("lock-admin");
        var second = await SeedAdminAsync("lock-second");
        SignIn(first);

        var calls = 0;
        AuthConcurrency.AppLockOverride.Value = (resource, _, _, _) =>
        {
            if (resource == AuthLockCatalog.LastActiveAdmin)
            {
                calls++;
                return Task.FromResult(calls == 1 ? -1 : 0);
            }

            return Task.FromResult(0);
        };

        await using var db = Open();
        var auth = new AuthService(db);
        await auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr });
        Assert.True(calls >= 2, "Owned last-admin timeout must retry the whole owned transaction.");
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Hr));
    }

    [Fact]
    public async Task JoinedDeadlock_IsClassified_AndIsNotRetried()
    {
        var first = await SeedAdminAsync("join-admin");
        var second = await SeedAdminAsync("join-second");
        SignIn(first);

        var calls = 0;
        AuthConcurrency.AppLockOverride.Value = (resource, _, _, _) =>
        {
            if (resource == AuthLockCatalog.LastActiveAdmin)
            {
                calls++;
                return Task.FromResult(-3);
            }

            return Task.FromResult(0);
        };

        await using var db = Open();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<AuthLockDeadlockException>(
            () => auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));
        Assert.Equal(AuthConcurrency.LockDeadlockMessage, error.Message);
        Assert.Equal(1, calls);
        Assert.Same(tx, db.Database.CurrentTransaction);
    }

    [Fact]
    public async Task JoinedTimeout_DoesNotRetry_AndLeavesCallerTransactionOpen()
    {
        var first = await SeedAdminAsync("timeout-admin");
        var second = await SeedAdminAsync("timeout-second");
        SignIn(first);

        var calls = 0;
        AuthConcurrency.AppLockOverride.Value = (resource, _, _, _) =>
        {
            if (resource == AuthLockCatalog.LastActiveAdmin)
            {
                calls++;
                return Task.FromResult(-1);
            }

            return Task.FromResult(0);
        };

        await using var db = Open();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));
        Assert.Equal(AuthService.LastActiveAdminLockFailedMessage, error.Message);
        Assert.Equal(1, calls);
        Assert.Same(tx, db.Database.CurrentTransaction);
    }

    [Fact]
    public async Task CancelAndParameterCodes_AreNotMappedToTimeout()
    {
        var first = await SeedAdminAsync("cancel-admin");
        var second = await SeedAdminAsync("cancel-second");
        SignIn(first);

        AuthConcurrency.AppLockOverride.Value = (_, _, _, _) => Task.FromResult(-2);
        await using (var db = Open())
        {
            var auth = new AuthService(db);
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));
        }

        AuthConcurrency.AppLockOverride.Value = (_, _, _, _) => Task.FromResult(-999);
        await using (var db = Open())
        {
            var auth = new AuthService(db);
            var error = await Assert.ThrowsAsync<AuthLockParameterException>(
                () => auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));
            Assert.Equal(AuthConcurrency.LockParameterMessage, error.Message);
        }
    }

    [Fact]
    public async Task JoinedLastAdmin_OnNonSerializableSqliteTransaction_IsRefused()
    {
        var first = await SeedAdminAsync("iso-admin");
        var second = await SeedAdminAsync("iso-second");
        SignIn(first);

        await using var db = Open();
        await db.Database.ExecuteSqlRawAsync("PRAGMA read_uncommitted = 1;");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadUncommitted);
        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.AssignRolesAsync(second.UserId, new[] { AppRoles.Hr }));
        Assert.Equal(AuthConcurrency.JoinedLastAdminIsolationMessage, error.Message);
        Assert.True(await HasRoleAsync(second.UserId, AppRoles.Admin));
    }

    [Fact]
    public async Task HardDelete_LocksLinkedUsersInAscendingGuidOrder_AndClearsEmployeeId()
    {
        var admin = await SeedAdminAsync("hd-admin");
        SignInPeopleManager(admin);
        var employeeId = await SeedEmployeeAsync();
        var first = await SeedUserAsync("hd-user-a", AppRoles.Viewer);
        var second = await SeedUserAsync("hd-user-b", AppRoles.Hr);
        await LinkUserAsync(first.UserId, employeeId);
        await LinkUserAsync(second.UserId, employeeId);

        var expected = new[] { first.UserId, second.UserId }.OrderBy(id => id).Select(AuthLockCatalog.AppUser).ToList();
        var trace = new List<AuthLockTraceEntry>();
        await using var db = Open();
        using var _ = AuthConcurrency.BeginTrace(trace);
        SignInPeopleManager(admin);
        var deleted = await new EmployeeService(db).HardDeleteAsync(employeeId);
        Assert.True(deleted);

        var grantedUsers = trace
            .Where(entry => entry.Kind == "lock" && entry.Granted && !entry.Reentrant &&
                            entry.Resource.StartsWith(AuthLockCatalog.AppUserPrefix, StringComparison.Ordinal))
            .Select(entry => entry.Resource)
            .ToList();
        Assert.Equal(expected, grantedUsers);
        Assert.Contains(trace, entry => entry.Resource == AuthLockCatalog.Employee(employeeId) && entry.Granted);
        Assert.DoesNotContain(trace, entry => entry.Resource == AuthLockCatalog.LastActiveAdmin);
        Assert.DoesNotContain(trace, entry => entry.Resource == AuthLockCatalog.RoleCatalog);

        Assert.Null(await GetEmployeeIdAsync(first.UserId));
        Assert.Null(await GetEmployeeIdAsync(second.UserId));
        Assert.True(await HasRoleAsync(first.UserId, AppRoles.Viewer));
        Assert.True(await IsActiveAsync(first.UserId));
    }

    [Fact]
    public async Task HardDelete_RebasesLinkedUserEmployeeId_AndPreservesUnrelatedPendingDisplayName()
    {
        var admin = await SeedAdminAsync("hd-rebase-admin");
        SignInPeopleManager(admin);
        var employeeId = await SeedEmployeeAsync();
        var user = await SeedUserAsync("hd-rebase-user", AppRoles.Viewer);
        await LinkUserAsync(user.UserId, employeeId);

        await using var db = Open();
        var tracked = await db.AppUsers.SingleAsync(item => item.AppUserId == user.UserId);
        tracked.DisplayName = "caller-pending-hard-delete";
        Assert.Equal(employeeId, tracked.EmployeeId);
        Assert.False(db.Entry(tracked).Property(item => item.EmployeeId).IsModified);

        SignInPeopleManager(admin);
        Assert.True(await new EmployeeService(db).HardDeleteAsync(employeeId));

        Assert.Null(await GetEmployeeIdAsync(user.UserId));
        Assert.Null(tracked.EmployeeId);
        Assert.False(db.Entry(tracked).Property(item => item.EmployeeId).IsModified);
        Assert.Null(db.Entry(tracked).Property(item => item.EmployeeId).OriginalValue);
        Assert.Equal(EntityState.Modified, db.Entry(tracked).State);
        Assert.Equal("caller-pending-hard-delete", tracked.DisplayName);
        Assert.True(db.Entry(tracked).Property(item => item.DisplayName).IsModified);
        Assert.Equal("hd-rebase-user", await GetDisplayNameAsync(user.UserId));

        await db.SaveChangesAsync();

        Assert.Null(await GetEmployeeIdAsync(user.UserId));
        Assert.Equal("caller-pending-hard-delete", await GetDisplayNameAsync(user.UserId));
        Assert.False(await EmployeeExistsAsync(employeeId));
    }

    [Fact]
    public async Task HardDelete_ConflictBeforePark_WhenTrackedEmployeeIdChangedAway()
    {
        var admin = await SeedAdminAsync("hd-conflict-admin");
        SignInPeopleManager(admin);
        var employeeId = await SeedEmployeeAsync();
        var user = await SeedUserAsync("hd-conflict-user", AppRoles.Viewer);
        await LinkUserAsync(user.UserId, employeeId);

        await using var db = Open();
        var tracked = await db.AppUsers.SingleAsync(item => item.AppUserId == user.UserId);
        tracked.EmployeeId = null;

        SignInPeopleManager(admin);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new EmployeeService(db).HardDeleteAsync(employeeId));
        Assert.Equal(HR.Services.Auth.BorrowedContextTracker.SameEntityConflictMessage, error.Message);
        Assert.Equal(EntityState.Modified, db.Entry(tracked).State);
        Assert.Null(tracked.EmployeeId);
        Assert.True(await EmployeeExistsAsync(employeeId));
        Assert.Equal(employeeId, await GetEmployeeIdAsync(user.UserId));
    }

    [Fact]
    public async Task HardDelete_PendingAddedLinkedUser_IsConflictBeforePark()
    {
        var admin = await SeedAdminAsync("hd-added-admin");
        SignInPeopleManager(admin);
        var employeeId = await SeedEmployeeAsync();

        await using var db = Open();
        var template = await db.AppUsers.AsNoTracking().FirstAsync();
        var added = new AppUser
        {
            AppUserId = Guid.NewGuid(),
            Username = "pending-linked",
            DisplayName = "pending-linked",
            PasswordEncoded = template.PasswordEncoded,
            PasswordHash = template.PasswordHash,
            PasswordSalt = template.PasswordSalt,
            Iterations = template.Iterations,
            EmployeeId = employeeId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.AppUsers.Add(added);

        SignInPeopleManager(admin);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new EmployeeService(db).HardDeleteAsync(employeeId));
        Assert.Equal(HR.Services.Auth.BorrowedContextTracker.SameEntityConflictMessage, error.Message);
        Assert.Equal(EntityState.Added, db.Entry(added).State);
        Assert.True(await EmployeeExistsAsync(employeeId));
    }

    [Fact]
    public async Task NestedLoginAfterHardDeleteLocks_IsRefusedByLedger()
    {
        var admin = await SeedAdminAsync("nest-admin");
        SignInPeopleManager(admin);
        var employeeId = await SeedEmployeeAsync();
        var user = await SeedUserAsync("nest-user", AppRoles.Viewer);
        await LinkUserAsync(user.UserId, employeeId);

        await using var db = Open();
        await using var tx = await db.Database.BeginTransactionAsync();
        await AuthConcurrency.AcquireEmployeeAsync(db, employeeId, CancellationToken.None);
        await AuthConcurrency.AcquireAppUserAsync(db, user.UserId, AuthLockCatalog.DefaultTimeoutMs, CancellationToken.None);

        var auth = new AuthService(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.LoginAsync("nest-user", "AdminPass123"));
        Assert.Equal(AuthConcurrency.LockOrderViolationMessage, error.Message);
        Assert.Same(tx, db.Database.CurrentTransaction);
    }

    [Fact]
    public async Task NestedHardDeleteAfterPerUserLock_IsRefusedByLedger()
    {
        var admin = await SeedAdminAsync("nest-hd-admin");
        SignInPeopleManager(admin);
        var employeeId = await SeedEmployeeAsync();
        var user = await SeedUserAsync("nest-hd-user", AppRoles.Viewer);
        await LinkUserAsync(user.UserId, employeeId);

        await using var db = Open();
        await using var tx = await db.Database.BeginTransactionAsync();
        await AuthConcurrency.AcquireAppUserAsync(db, user.UserId, AuthLockCatalog.DefaultTimeoutMs, CancellationToken.None);

        SignInPeopleManager(admin);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new EmployeeService(db).HardDeleteAsync(employeeId));
        Assert.Equal(AuthConcurrency.LockOrderViolationMessage, error.Message);
        Assert.True(await EmployeeExistsAsync(employeeId));
    }

    [Fact]
    public async Task ConcurrentCreateInitialAdmin_OnEmptyTable_InsertsExactlyOneAdmin()
    {
        var factory = new OfflineFactory(_databasePath);
        var left = Task.Run(() => new AuthService(factory).CreateInitialAdminAsync("boot-one", "AdminPass123", "boot-one"));
        var right = Task.Run(() => new AuthService(factory).CreateInitialAdminAsync("boot-two", "AdminPass123", "boot-two"));
        var outcomes = await Task.WhenAll(Wrap(left), Wrap(right));

        Assert.Equal(1, outcomes.Count(item => item == null));
        Assert.Equal(1, outcomes.Count(item => item is InvalidOperationException));
        await using var db = Open();
        Assert.Equal(1, await db.AppUsers.CountAsync());
        Assert.Equal(1, await db.AppUsers.CountAsync(user => user.IsActive && user.Roles.Any(link => link.Role.Name == AppRoles.Admin)));
    }

    [Fact]
    public void Source_DoesNotAssignRolesFreshCollection_AndDoesNotThrow50001()
    {
        var auth = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Auth", "AuthService.cs"));
        var concurrency = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Auth", "AuthConcurrency.cs"));
        var hardDelete = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Data", "EmployeeService.cs"));

        Assert.DoesNotContain("Roles = freshRoles", auth);
        Assert.DoesNotContain("user.Roles = resolved", auth);
        Assert.DoesNotContain("THROW 50001", auth);
        Assert.DoesNotContain("THROW 50001", concurrency);
        Assert.Contains("LoadFreshLoginStateAsync", auth);
        Assert.Contains("ReloadTrackedUserWithRolesAsync", concurrency);
        Assert.Contains("collection.IsLoaded = false", concurrency);
        Assert.Contains("ParkExceptUsers", hardDelete);
        Assert.Contains("AcquireAppUsersAscendingAsync", hardDelete);
        Assert.Contains("ThrowIfHardDeleteConflict", hardDelete);
    }

    private async Task<CurrentUser> SeedAdminAsync(string username)
        => await SeedUserAsync(username, AppRoles.Admin);

    private async Task<CurrentUser> SeedUserAsync(string username, string role)
    {
        await using var db = Open();
        var auth = new AuthService(db);
        await auth.EnsureRolesAsync();

        if (!await db.AppUsers.AnyAsync())
        {
            var created = await auth.CreateInitialAdminAsync(username, "AdminPass123", username);
            if (role != AppRoles.Admin)
                throw new InvalidOperationException("اولین کاربر باید مدیر فعال باشد.");
            return created;
        }

        SignInAdminActor((await db.AppUsers.FirstAsync(user => user.IsActive &&
            user.Roles.Any(link => link.Role.Name == AppRoles.Admin))).AppUserId);

        var user = await auth.CreateUserAsync(username, "AdminPass123", username, new[] { role }, null);
        return AuthService.ToCurrent(user);
    }

    private async Task<Guid> SeedEmployeeAsync()
    {
        await using var db = Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var employee = new Employee
        {
            EmployeeId = Guid.NewGuid(),
            FirstName = "نام",
            LastName = "خانوادگی",
            FatherName = "پدر",
            NationalCode = Guid.NewGuid().ToString("N")[..10],
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1990, 1, 1),
            IssueDate = new DateTime(2008, 1, 1),
            Email = "user@example.test",
            InsuranceNumber = "123",
            GenderId = 1,
            MaritalStatusId = 1
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task LinkUserAsync(Guid userId, Guid employeeId)
    {
        await using var db = Open();
        var user = await db.AppUsers.SingleAsync(item => item.AppUserId == userId);
        user.EmployeeId = employeeId;
        await db.SaveChangesAsync();
    }

    private OfflineAuthDbContext Open(params IInterceptor[] interceptors)
        => new(BuildOptions(_databasePath, interceptors));

    private async Task<string?> GetDisplayNameAsync(Guid userId)
    {
        await using var db = Open();
        return await db.AppUsers.Where(user => user.AppUserId == userId).Select(user => user.DisplayName).SingleAsync();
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

    private async Task<Guid?> GetEmployeeIdAsync(Guid userId)
    {
        await using var db = Open();
        return await db.AppUsers.Where(user => user.AppUserId == userId).Select(user => user.EmployeeId).SingleAsync();
    }

    private async Task<bool> EmployeeExistsAsync(Guid employeeId)
    {
        await using var db = Open();
        return await db.Employees.AnyAsync(employee => employee.EmployeeId == employeeId);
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

    private static void SignInPeopleManager(CurrentUser user)
        => AuthSession.SignIn(new CurrentUser
        {
            UserId = user.UserId,
            Username = user.Username,
            DisplayName = user.DisplayName,
            Roles = new[] { AppRoles.Admin, AppRoles.Hr }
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

    private static int IndexOfGranted(List<AuthLockTraceEntry> trace, string resource)
        => trace.FindIndex(entry => entry.Kind == "lock" && entry.Granted && entry.Resource == resource);

    private static int IndexOfGrantedPrefix(List<AuthLockTraceEntry> trace, string prefix)
        => trace.FindIndex(entry => entry.Kind == "lock" && entry.Granted &&
                                    entry.Resource.StartsWith(prefix, StringComparison.Ordinal));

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

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed class OfflineFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _databasePath;
        public OfflineFactory(string databasePath) => _databasePath = databasePath;
        public PersonnelDbContext CreateDbContext() => new OfflineAuthDbContext(BuildOptions(_databasePath));
    }

    private sealed class SqlRecorder : DbCommandInterceptor
    {
        private readonly List<string> _commands;
        public SqlRecorder(List<string> commands) => _commands = commands;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            _commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            _commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            _commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            _commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
