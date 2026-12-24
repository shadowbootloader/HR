using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Directory and self-scope filtering for assessment averages and recent scores.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentScoreScopeAccessTests
{
    [Theory]
    [InlineData(AppRoles.Admin, false)]
    [InlineData(AppRoles.Admin, true)]
    [InlineData(AppRoles.Hr, false)]
    [InlineData(AppRoles.Hr, true)]
    [InlineData(AppRoles.DepartmentManager, false)]
    [InlineData(AppRoles.DepartmentManager, true)]
    [InlineData(AppRoles.Viewer, false)]
    [InlineData(AppRoles.Viewer, true)]
    public async Task DirectoryRoles_AveragesAndRecent_StayUnchanged(string role, bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTimedScoresAsync(store);
        SignIn(role);
        try
        {
            using var service = Open(store, useFactory);
            var averages = await service.ScoreAveragesAsync();
            var recent = await service.RecentAsync(1);

            Assert.Equal(2, averages.Count);
            Assert.Equal(seeded.SelfScore, averages[seeded.SelfId]);
            Assert.Equal(seeded.OtherScore, averages[seeded.OtherId]);
            var newest = Assert.Single(recent);
            Assert.Equal(seeded.OtherAttemptId, newest.AttemptId);
            Assert.Equal(seeded.OtherId, newest.EmployeeId);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelfScoped_AveragesAndRecent_SeeOnlyOwnRows_BeforeTake(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTimedScoresAsync(store);
        SignIn(AppRoles.Employee, seeded.SelfId);
        try
        {
            using var service = Open(store, useFactory);
            var averages = await service.ScoreAveragesAsync();
            var recent = await service.RecentAsync(1);

            Assert.Equal(seeded.SelfId, Assert.Single(averages).Key);
            Assert.Equal(seeded.SelfScore, averages[seeded.SelfId]);
            var own = Assert.Single(recent);
            Assert.Equal(seeded.SelfAttemptId, own.AttemptId);
            Assert.Equal(seeded.SelfId, own.EmployeeId);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnlinkedEmployee_AveragesAndRecent_AreEmpty(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await SeedTimedScoresAsync(store);
        SignIn(AppRoles.Employee, employeeId: null);
        try
        {
            using var service = Open(store, useFactory);
            Assert.Empty(await service.ScoreAveragesAsync());
            Assert.Empty(await service.RecentAsync(10));
        }
        finally
        {
            RestoreSession();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoreRefresh_DirectoryAccessRemoved_FiltersAveragesAndRecentToSelf(bool useFactory)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var seeded = await SeedTimedScoresAsync(store);
        var userId = await SeedAccountAsync(store, "viewer-scores", AppRoles.Viewer, seeded.SelfId);
        await using (var schema = store.Open())
            await PermissionSchema.EnsureAsync(schema);

        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "viewer-scores",
            DisplayName = "بیننده نمره",
            EmployeeId = seeded.SelfId,
            Roles = new[] { AppRoles.Viewer }
        });
        try
        {
            using (var before = Open(store, useFactory))
            {
                Assert.Equal(2, (await before.ScoreAveragesAsync()).Count);
                Assert.Equal(seeded.OtherAttemptId, Assert.Single(await before.RecentAsync(1)).AttemptId);
            }

            await ReplaceRoleAsync(store, userId, AppRoles.Employee);

            using var after = Open(store, useFactory);
            var averages = await after.ScoreAveragesAsync();
            var recent = await after.RecentAsync(1);
            Assert.Equal(seeded.SelfId, Assert.Single(averages).Key);
            Assert.Equal(seeded.SelfAttemptId, Assert.Single(recent).AttemptId);
        }
        finally
        {
            RestoreSession();
        }
    }

    [Fact]
    public async Task SignedOut_AveragesAndRecent_ThrowBeforeAContextIsCreated()
    {
        AuthSession.SignOut();
        var factory = new RejectingFactory();
        var service = new AssessmentService(factory);

        var averages = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ScoreAveragesAsync());
        var recent = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RecentAsync(5));

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, averages.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, recent.Message);
        Assert.Equal(0, factory.CreateCalls);
    }

    private static AssessmentService Open(SqlitePersonnelStore store, bool useFactory)
        => useFactory
            ? new AssessmentService(store.Factory())
            : new AssessmentService(store.Open());

    private static async Task<SeededScores> SeedTimedScoresAsync(SqlitePersonnelStore store)
    {
        var (selfId, assessmentId) = await store.SeedEmployeeAndManagerEvalAsync();
        var otherId = Guid.NewGuid();
        var selfAttemptId = Guid.NewGuid();
        var otherAttemptId = Guid.NewGuid();
        const double selfScore = 41;
        const double otherScore = 88;
        var older = new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        var newer = new DateTime(2026, 3, 2, 8, 0, 0, DateTimeKind.Utc);

        await using (var db = store.Open())
        {
            db.Employees.Add(SqlitePersonnelStore.NewEmployee("0013542419", "other-scores@example.com", otherId));
            db.AssessmentAttempts.Add(CompletedAttempt(selfAttemptId, assessmentId, selfId, selfScore, older));
            db.AssessmentAttempts.Add(CompletedAttempt(otherAttemptId, assessmentId, otherId, otherScore, newer));
            await db.SaveChangesAsync();
        }

        return new SeededScores(selfId, otherId, selfAttemptId, otherAttemptId, selfScore, otherScore);
    }

    private static AssessmentAttempt CompletedAttempt(
        Guid attemptId,
        Guid assessmentId,
        Guid employeeId,
        double score,
        DateTime submittedAt)
        => new()
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt,
            SubmittedAt = submittedAt,
            TotalScore = score,
            LevelLabel = "قابل قبول",
            EvaluationType = EvaluationTypes.Self,
            AttemptNumber = 1
        };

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

    private sealed record SeededScores(
        Guid SelfId,
        Guid OtherId,
        Guid SelfAttemptId,
        Guid OtherAttemptId,
        double SelfScore,
        double OtherScore);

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
