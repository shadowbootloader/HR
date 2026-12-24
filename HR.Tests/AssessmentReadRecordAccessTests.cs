using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Record access for assessment history and pending reads.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentReadRecordAccessTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Employee_ReadsOwnHistoryAndPending(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTwoEmployeesWithResultsAsync(store);
        SignIn(AppRoles.Employee, seeded.SelfId);
        try
        {
            await AssertOwnReadsAsync(store, useFactory, seeded);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Employee_OtherHistoryAndPending_AreRefused(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTwoEmployeesWithResultsAsync(store);
        SignIn(AppRoles.Employee, seeded.SelfId);
        try
        {
            await AssertOtherReadsRefusedAsync(store, useFactory, seeded.OtherId);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnlinkedEmployee_HistoryAndPending_AreRefused(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTwoEmployeesWithResultsAsync(store);
        SignIn(AppRoles.Employee, employeeId: null);
        try
        {
            await AssertOtherReadsRefusedAsync(store, useFactory, seeded.SelfId);
            await AssertOtherReadsRefusedAsync(store, useFactory, seeded.OtherId);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(AppRoles.Admin, false)]
    [InlineData(AppRoles.Admin, true)]
    [InlineData(AppRoles.Hr, false)]
    [InlineData(AppRoles.Hr, true)]
    [InlineData(AppRoles.DepartmentManager, false)]
    [InlineData(AppRoles.DepartmentManager, true)]
    [InlineData(AppRoles.Viewer, false)]
    [InlineData(AppRoles.Viewer, true)]
    public async Task DirectoryRoles_ReadAnotherPersonsHistoryAndPending(string role, bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTwoEmployeesWithResultsAsync(store);
        SignIn(role);
        try
        {
            await AssertReadsAsync(store, useFactory, seeded.OtherId, seeded.OtherAttemptId);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoreRefresh_DirectoryAccessRemovedAfterSignIn_IsRefused(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTwoEmployeesWithResultsAsync(store);
        var userId = await SeedAccountAsync(store, "viewer-refresh", AppRoles.Viewer, seeded.SelfId);
        await EnsurePermissionSchemaAsync(store);

        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "viewer-refresh",
            DisplayName = "بیننده تازه‌سازی",
            EmployeeId = seeded.SelfId,
            Roles = new[] { AppRoles.Viewer }
        });
        try
        {
            await AssertReadsAsync(store, useFactory, seeded.OtherId, seeded.OtherAttemptId);

            await ReplaceRoleAsync(store, userId, AppRoles.Employee);
            await AssertOtherReadsRefusedAsync(store, useFactory, seeded.OtherId);
            await AssertReadsAsync(store, useFactory, seeded.SelfId, seeded.SelfAttemptId);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoreRefresh_EmployeeLinkChangedAfterSignIn_FollowsTheNewLink(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTwoEmployeesWithResultsAsync(store);
        var userId = await SeedAccountAsync(store, "employee-refresh", AppRoles.Employee, seeded.SelfId);
        await EnsurePermissionSchemaAsync(store);

        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "employee-refresh",
            DisplayName = "کارمند تازه‌سازی",
            EmployeeId = seeded.SelfId,
            Roles = new[] { AppRoles.Employee }
        });
        try
        {
            await AssertReadsAsync(store, useFactory, seeded.SelfId, seeded.SelfAttemptId);
            await AssertOtherReadsRefusedAsync(store, useFactory, seeded.OtherId);

            await using (var db = store.Open())
            {
                var user = await db.AppUsers.SingleAsync(item => item.AppUserId == userId);
                user.EmployeeId = seeded.OtherId;
                await db.SaveChangesAsync();
            }

            // The pre-context check still sees the signed-in link. The live refresh
            // then follows the database, so the previous employee is refused and
            // the new link is what later reads use.
            await AssertOtherReadsRefusedAsync(store, useFactory, seeded.SelfId);
            Assert.Equal(seeded.OtherId, AuthSession.Current?.EmployeeId);
            await AssertReadsAsync(store, useFactory, seeded.OtherId, seeded.OtherAttemptId);
            await AssertOtherReadsRefusedAsync(store, useFactory, seeded.SelfId);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoreRefresh_DeactivatedAccount_IsRefused(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTwoEmployeesWithResultsAsync(store);
        var userId = await SeedAccountAsync(store, "hr-refresh", AppRoles.Hr, employeeId: null);
        await EnsurePermissionSchemaAsync(store);

        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "hr-refresh",
            DisplayName = "منابع انسانی تازه‌سازی",
            Roles = new[] { AppRoles.Hr }
        });
        try
        {
            await AssertReadsAsync(store, useFactory, seeded.OtherId, seeded.OtherAttemptId);

            await using (var db = store.Open())
            {
                var user = await db.AppUsers.SingleAsync(item => item.AppUserId == userId);
                user.IsActive = false;
                await db.SaveChangesAsync();
            }

            await AssertDeactivatedAsync(store, useFactory, userId, seeded.OtherId);
            Assert.Null(AuthSession.Current);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Fact]
    public async Task SignedOut_HistoryAndPending_ThrowBeforeAContextIsCreated()
    {
        AuthSession.SignOut();
        var factory = new RejectingFactory();
        var service = new AssessmentService(factory);

        var history = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.HistoryAsync(Guid.NewGuid()));
        var pending = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.PendingAsync(Guid.NewGuid()));

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, history.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, pending.Message);
        Assert.Equal(0, factory.CreateCalls);
    }

    private static async Task AssertOwnReadsAsync(
        SqlitePersonnelStore store,
        bool useFactory,
        SeededPair seeded)
        => await AssertReadsAsync(store, useFactory, seeded.SelfId, seeded.SelfAttemptId);

    private static async Task AssertReadsAsync(
        SqlitePersonnelStore store,
        bool useFactory,
        Guid employeeId,
        Guid attemptId)
    {
        using var service = Open(store, useFactory);
        var history = await service.HistoryAsync(employeeId);
        var pending = await service.PendingAsync(employeeId);

        Assert.Contains(history, item => item.AttemptId == attemptId && item.EmployeeId == employeeId);
        Assert.Contains(pending, item => item.AssessmentCode == "disc-short" && item.EmployeeId == employeeId);
    }

    private static async Task AssertOtherReadsRefusedAsync(
        SqlitePersonnelStore store,
        bool useFactory,
        Guid employeeId)
    {
        using var service = Open(store, useFactory);
        var history = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.HistoryAsync(employeeId));
        var pending = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.PendingAsync(employeeId));

        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, history.Message);
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, pending.Message);
    }

    private static async Task AssertDeactivatedAsync(
        SqlitePersonnelStore store,
        bool useFactory,
        Guid userId,
        Guid employeeId)
    {
        using var historyService = Open(store, useFactory);
        var history = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            historyService.HistoryAsync(employeeId));
        Assert.Equal(EmployeeReadAccess.SessionRevokedMessage, history.Message);

        AuthSession.EnableStoreRefresh();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "hr-refresh",
            DisplayName = "منابع انسانی تازه‌سازی",
            Roles = new[] { AppRoles.Hr }
        });
        using var pendingService = Open(store, useFactory);
        var pending = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            pendingService.PendingAsync(employeeId));
        Assert.Equal(EmployeeReadAccess.SessionRevokedMessage, pending.Message);
    }

    private static AssessmentService Open(SqlitePersonnelStore store, bool useFactory)
        => useFactory
            ? new AssessmentService(store.Factory())
            : new AssessmentService(store.Open());

    private static async Task<SeededPair> SeedTwoEmployeesWithResultsAsync(SqlitePersonnelStore store)
    {
        var (selfId, _) = await store.SeedEmployeeAndManagerEvalAsync();
        await store.BootstrapCatalogAsync();
        var otherId = Guid.NewGuid();
        await using (var db = store.Open())
        {
            db.Employees.Add(SqlitePersonnelStore.NewEmployee("0013542419", "other-assess@example.com", otherId));
            await db.SaveChangesAsync();
        }

        SignIn(AppRoles.Hr);
        Guid selfAttemptId;
        Guid otherAttemptId;
        try
        {
            await using var db = store.Open();
            var service = new AssessmentService(db);
            await service.AssignAsync(selfId, "disc-short", DateTime.Today.AddDays(3));
            await service.AssignAsync(otherId, "disc-short", DateTime.Today.AddDays(3));
            selfAttemptId = await service.SaveAttemptAsync(ManagerAttempt(selfId));
            otherAttemptId = await service.SaveAttemptAsync(ManagerAttempt(otherId));
        }
        finally
        {
            RestoreSession();
        }

        return new SeededPair(selfId, otherId, selfAttemptId, otherAttemptId);
    }

    private static async Task<Guid> SeedAccountAsync(
        SqlitePersonnelStore store,
        string username,
        string role,
        Guid? employeeId)
    {
        await using var db = store.Open();
        if (!await db.Roles.AnyAsync())
        {
            db.Roles.AddRange(
                new Role { RoleId = 1, Name = AppRoles.Admin },
                new Role { RoleId = 2, Name = AppRoles.Hr },
                new Role { RoleId = 3, Name = AppRoles.Viewer },
                new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
                new Role { RoleId = 5, Name = AppRoles.Employee });
            await db.SaveChangesAsync();
        }

        var roleId = await db.Roles.Where(item => item.Name == role).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = username,
            EmployeeId = employeeId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private static async Task ReplaceRoleAsync(SqlitePersonnelStore store, Guid userId, string role)
    {
        await using var db = store.Open();
        var roleId = await db.Roles.Where(item => item.Name == role).Select(item => item.RoleId).SingleAsync();
        var links = await db.UserRoles.Where(item => item.AppUserId == userId).ToListAsync();
        db.UserRoles.RemoveRange(links);
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
    }

    private static async Task EnsurePermissionSchemaAsync(SqlitePersonnelStore store)
    {
        await using var db = store.Open();
        await PermissionSchema.EnsureAsync(db);
    }

    private static AttemptSave ManagerAttempt(Guid employeeId) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = ManagerAssessmentSeed.Code,
        SubmittedAt = DateTime.UtcNow,
        Answers =
        {
            new AnswerSave { QuestionCode = "q1", NumericValue = 4 },
            new AnswerSave { QuestionCode = "q2", OptionCode = "b" },
            new AnswerSave { QuestionCode = "q3", NumericValue = 8 },
            new AnswerSave { QuestionCode = "q4", NumericValue = 4 },
            new AnswerSave { QuestionCode = "q5", NumericValue = 7 },
            new AnswerSave { QuestionCode = "q6", TextValue = "بازخورد کتبی دادم." }
        }
    };

    private static void SignIn(string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
    }

    private static void RestoreSession()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
    }

    private sealed record SeededPair(Guid SelfId, Guid OtherId, Guid SelfAttemptId, Guid OtherAttemptId);

    private sealed class RejectingFactory : IDbContextFactory<PersonnelDbContext>
    {
        public int CreateCalls { get; private set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            throw new InvalidOperationException("زمینه نباید پیش از ورود ساخته شود.");
        }
    }
}
