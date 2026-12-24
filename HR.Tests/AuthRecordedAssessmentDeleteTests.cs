using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Deleting an account that recorded an assessment is refused. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AuthRecordedAssessmentDeleteTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task Delete_AccountThatRecordedAnAttempt_IsRefused_AndBothRowsRemain()
    {
        var admin = await SeedUserAsync("admin-del", AppRoles.Admin);
        var recorder = await SeedUserAsync("hr-recorder", AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        var assessmentId = await SeedAssessmentAsync();
        var attemptId = Guid.NewGuid();
        await using (var db = _store.Open())
        {
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = attemptId,
                AssessmentId = assessmentId,
                EmployeeId = employeeId,
                Status = "Completed",
                StartedAt = DateTime.UtcNow,
                SubmittedAt = DateTime.UtcNow,
                TotalScore = 50,
                EvaluationType = EvaluationTypes.Self,
                RecordedByUserId = recorder
            });
            await db.SaveChangesAsync();
        }

        SignIn(admin);
        await using (var db = _store.Open())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new AuthService(db).DeleteUserAsync(recorder));
            Assert.Equal(AuthService.RecordedAssessmentsDeletionMessage, error.Message);
        }

        await using var fresh = _store.Open();
        Assert.True(await fresh.AppUsers.AnyAsync(item => item.AppUserId == recorder));
        var attempt = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(recorder, attempt.RecordedByUserId);
    }

    [Fact]
    public void RecordedAssessmentDeleteConflict_MapsOnlyThatForeignKey()
    {
        var recorded = new DbUpdateException(
            "save failed",
            new InvalidOperationException("FOREIGN KEY constraint failed: AssessmentAttempt.RecordedByUserId"));
        Assert.True(AuthService.IsRecordedAssessmentDeleteConflict(recorded));

        var other = new DbUpdateException(
            "save failed",
            new InvalidOperationException("FOREIGN KEY constraint failed: UserRole.AppUserId"));
        Assert.False(AuthService.IsRecordedAssessmentDeleteConflict(other));
    }

    [Fact]
    public async Task Delete_AccountThatRecordedNothing_StillSucceeds()
    {
        var admin = await SeedUserAsync("admin-ok", AppRoles.Admin);
        var unused = await SeedUserAsync("viewer-unused", AppRoles.Viewer);
        SignIn(admin);

        await using (var db = _store.Open())
            await new AuthService(db).DeleteUserAsync(unused);

        await using var fresh = _store.Open();
        Assert.False(await fresh.AppUsers.AnyAsync(item => item.AppUserId == unused));
    }

    [Fact]
    public async Task Delete_OwnAccountAndLastAdmin_KeepTheirExistingOrder()
    {
        var admin = await SeedUserAsync("admin-order", AppRoles.Admin);
        var recorder = await SeedUserAsync("hr-order", AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        var assessmentId = await SeedAssessmentAsync();
        await using (var db = _store.Open())
        {
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                AssessmentId = assessmentId,
                EmployeeId = employeeId,
                Status = "Completed",
                StartedAt = DateTime.UtcNow,
                SubmittedAt = DateTime.UtcNow,
                TotalScore = 40,
                EvaluationType = EvaluationTypes.Self,
                RecordedByUserId = admin
            });
            await db.SaveChangesAsync();
        }

        SignIn(admin);
        await using (var db = _store.Open())
        {
            var own = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new AuthService(db).DeleteUserAsync(admin));
            Assert.Equal("نمی‌توانید حساب خود را حذف کنید.", own.Message);
        }

        var actor = await SeedUserAsync("hr-order-actor", AppRoles.Hr);
        AuthSession.SignIn(new CurrentUser
        {
            UserId = actor,
            Username = "actor",
            DisplayName = "actor",
            Roles = new[] { AppRoles.Admin }
        });
        await using (var db = _store.Open())
        {
            var last = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new AuthService(db).DeleteUserAsync(admin));
            Assert.Equal(AuthService.LastActiveAdminDeletionMessage, last.Message);
        }

        await using var fresh = _store.Open();
        Assert.True(await fresh.AppUsers.AnyAsync(item => item.AppUserId == admin));
        Assert.True(await fresh.AppUsers.AnyAsync(item => item.AppUserId == recorder));
    }

    private async Task<Guid> SeedUserAsync(string username, string role)
    {
        await using var db = _store.Open();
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
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private async Task<Guid> SeedEmployeeAsync()
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var employee = SqlitePersonnelStore.NewEmployee("3200000001", "delete-recorder@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync()
    {
        await using var db = _store.Open();
        var assessment = new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = "del-assess",
            Title = "حذف",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Version = 1,
            Status = AssessmentStatuses.Published
        };
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.AssessmentId;
    }

    private static void SignIn(Guid userId)
        => AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "admin",
            DisplayName = "admin",
            Roles = new[] { AppRoles.Admin }
        });
}
