using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Record access for profile completeness and the dashboard snapshot.
/// In-memory storage matches <see cref="EmployeeReadAuthorizationTests"/>.
/// </summary>
[Collection("AuthSession")]
public class ProfileDashboardReadRecordAccessTests
{
    private static readonly DateTime Today = new(2026, 11, 17);
    private const string OtherName = "سارا دیگر";
    private const string SelfName = "آوا تست";
    private const double OtherScore = 73.5;
    private const double SelfScore = 41;

    [Fact]
    public async Task Employee_ReadsOwnCompleteness()
    {
        await using var db = await SeedAsync();
        var seeded = Ids(db);
        SignIn(AppRoles.Employee, seeded.SelfId);
        try
        {
            using var reader = new ProfileCompletenessReader(db);
            var report = await reader.ReadAsync(seeded.SelfId);
            Assert.NotNull(report);
            Assert.InRange(report!.Percent, 0, 100);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Employee_OtherCompleteness_IsRefused()
    {
        await using var db = await SeedAsync();
        var seeded = Ids(db);
        SignIn(AppRoles.Employee, seeded.SelfId);
        try
        {
            using var reader = new ProfileCompletenessReader(db);
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(seeded.OtherId));
            Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task UnlinkedEmployee_Completeness_IsRefused()
    {
        await using var db = await SeedAsync();
        var seeded = Ids(db);
        SignIn(AppRoles.Employee, employeeId: null);
        try
        {
            using var reader = new ProfileCompletenessReader(db);
            var own = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(seeded.SelfId));
            var other = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(seeded.OtherId));
            Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, own.Message);
            Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, other.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Employee_ReadAll_ReturnsOnlyOwnId()
    {
        await using var db = await SeedAsync();
        var seeded = Ids(db);
        SignIn(AppRoles.Employee, seeded.SelfId);
        try
        {
            using var reader = new ProfileCompletenessReader(db);
            var reports = await reader.ReadAllAsync();
            Assert.Equal(seeded.SelfId, Assert.Single(reports).Key);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task UnlinkedEmployee_ReadAll_IsEmpty()
    {
        await using var db = await SeedAsync();
        SignIn(AppRoles.Employee, employeeId: null);
        try
        {
            using var reader = new ProfileCompletenessReader(db);
            Assert.Empty(await reader.ReadAllAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Employee_Dashboard_HidesTheOtherPerson_AndOmitsDepartmentRows()
    {
        await using var db = await SeedAsync();
        var seeded = Ids(db);
        SignIn(AppRoles.Employee, seeded.SelfId);
        try
        {
            var snapshot = await new DashboardService(db).GetAsync(Today);
            Assert.Equal(1, snapshot.Headcount);
            Assert.Equal(0, snapshot.OnLeaveCount);
            Assert.Empty(snapshot.DepartmentLoads);
            Assert.Equal(0, snapshot.DepartmentCount);
            Assert.DoesNotContain(snapshot.Issues, item => item.DepartmentId != null);
            Assert.DoesNotContain(snapshot.Issues, item => item.EmployeeId == seeded.OtherId);
            Assert.DoesNotContain(snapshot.Issues, item => item.Title.Contains(OtherName, StringComparison.Ordinal));
            Assert.DoesNotContain(snapshot.Issues, item => item.Subtitle.Contains("آزمون عقب‌افتاده سارا", StringComparison.Ordinal));
            Assert.DoesNotContain(snapshot.OpenLeaves, item => item.Title.Contains(OtherName, StringComparison.Ordinal));
            Assert.DoesNotContain(snapshot.RecentAttempts, item => item.Subtitle.Contains(OtherName, StringComparison.Ordinal));
            Assert.DoesNotContain(snapshot.RecentAttempts, item => item.Subtitle.Contains(OtherScore.ToString("0.#"), StringComparison.Ordinal));
            Assert.DoesNotContain(snapshot.NewHires, item => item.Title.Contains(OtherName, StringComparison.Ordinal));
            Assert.Contains(snapshot.Issues, item => item.EmployeeId == seeded.SelfId && item.Title.Contains("آوا", StringComparison.Ordinal));
            Assert.Contains(snapshot.RecentAttempts, item => item.Subtitle.Contains(SelfName, StringComparison.Ordinal)
                && item.Subtitle.Contains(SelfScore.ToString("0.#"), StringComparison.Ordinal));
            AssertNoLeak(snapshot, seeded.OtherId);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task UnlinkedEmployee_Dashboard_IsAnEmptySnapshot()
    {
        await using var db = await SeedAsync();
        SignIn(AppRoles.Employee, employeeId: null);
        try
        {
            var snapshot = await new DashboardService(db).GetAsync(Today);
            Assert.Equal(0, snapshot.Headcount);
            Assert.Equal(0, snapshot.OnLeaveCount);
            Assert.Equal(0, snapshot.AssessmentsThisMonth);
            Assert.Empty(snapshot.DepartmentLoads);
            Assert.Equal(0, snapshot.DepartmentCount);
            Assert.Empty(snapshot.OpenLeaves);
            Assert.Empty(snapshot.RecentAttempts);
            Assert.Empty(snapshot.NewHires);
            Assert.Empty(snapshot.Issues);
            Assert.DoesNotContain(snapshot.ByDepartment, item => item.Count > 0);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Viewer)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Hr)]
    public async Task DirectoryRoles_CompletenessAndDashboard_StillSeeBothPeople(string role)
    {
        await using var db = await SeedAsync();
        var seeded = Ids(db);
        SignIn(role);
        try
        {
            using var reader = new ProfileCompletenessReader(db);
            Assert.NotNull(await reader.ReadAsync(seeded.SelfId));
            Assert.NotNull(await reader.ReadAsync(seeded.OtherId));
            Assert.Null(await reader.ReadAsync(Guid.NewGuid()));
            var reports = await reader.ReadAllAsync();
            Assert.Contains(seeded.SelfId, reports.Keys);
            Assert.Contains(seeded.OtherId, reports.Keys);

            var snapshot = await new DashboardService(db).GetAsync(Today);
            Assert.Equal(2, snapshot.Headcount);
            Assert.True(snapshot.OnLeaveCount >= 1);
            Assert.NotEmpty(snapshot.DepartmentLoads);
            Assert.Contains(snapshot.Issues, item => item.EmployeeId == seeded.OtherId);
            Assert.Contains(snapshot.Issues, item => item.Subtitle.Contains("آزمون عقب‌افتاده سارا", StringComparison.Ordinal));
            Assert.Contains(snapshot.Issues, item => item.DepartmentId != null);
            Assert.Contains(snapshot.OpenLeaves, item => item.Title.Contains(OtherName, StringComparison.Ordinal));
            Assert.Contains(snapshot.RecentAttempts, item => item.Subtitle.Contains(OtherName, StringComparison.Ordinal)
                && item.Subtitle.Contains(OtherScore.ToString("0.#"), StringComparison.Ordinal));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task SignedOut_CompletenessAndDashboard_KeepTheSignInMessage()
    {
        await using var db = await SeedAsync();
        var seeded = Ids(db);
        AuthSession.SignOut();

        using var reader = new ProfileCompletenessReader(db);
        var one = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(seeded.SelfId));
        var all = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAllAsync());
        var dashboard = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new DashboardService(db).GetAsync(Today));

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, one.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, all.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, dashboard.Message);
    }

    [Fact]
    public async Task StoreRefresh_RoleLoweredToEmployee_TakesEffectOnTheRead()
    {
        await using var db = await SeedAsync();
        var seeded = Ids(db);
        var userId = await SeedAccountAsync(db, "viewer-refresh", AppRoles.Viewer, seeded.SelfId);
        await PermissionSchema.EnsureAsync(db);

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
            using (var reader = new ProfileCompletenessReader(db))
            {
                Assert.NotNull(await reader.ReadAsync(seeded.OtherId));
                Assert.Equal(2, (await reader.ReadAllAsync()).Count);
            }

            var before = await new DashboardService(db).GetAsync(Today);
            Assert.Equal(2, before.Headcount);

            await ReplaceRoleAsync(db, userId, AppRoles.Employee);

            using (var reader = new ProfileCompletenessReader(db))
            {
                var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(seeded.OtherId));
                Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
                Assert.NotNull(await reader.ReadAsync(seeded.SelfId));
                Assert.Equal(seeded.SelfId, Assert.Single(await reader.ReadAllAsync()).Key);
            }

            var after = await new DashboardService(db).GetAsync(Today);
            Assert.Equal(1, after.Headcount);
            AssertNoLeak(after, seeded.OtherId);
            Assert.Empty(after.DepartmentLoads);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static void AssertNoLeak(DashboardSnapshot snapshot, Guid otherId)
    {
        var blob = string.Join('\n',
            snapshot.NewHires.Select(item => item.Title + " " + item.Subtitle)
                .Concat(snapshot.OpenLeaves.Select(item => item.Title + " " + item.Subtitle))
                .Concat(snapshot.RecentAttempts.Select(item => item.Title + " " + item.Subtitle))
                .Concat(snapshot.Issues.Select(item => item.Title + " " + item.Subtitle + " " + item.EmployeeId)));
        Assert.DoesNotContain(OtherName, blob, StringComparison.Ordinal);
        Assert.DoesNotContain(otherId.ToString(), blob, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OtherScore.ToString("0.#"), blob, StringComparison.Ordinal);
        Assert.DoesNotContain("سارا", blob, StringComparison.Ordinal);
    }

    private static SeededPair Ids(OfflinePersonnelDbContext db)
    {
        var selfId = db.Employees.Where(item => item.FirstName == "آوا").Select(item => item.EmployeeId).Single();
        var otherId = db.Employees.Where(item => item.FirstName == "سارا").Select(item => item.EmployeeId).Single();
        return new SeededPair(selfId, otherId);
    }

    private static async Task<OfflinePersonnelDbContext> SeedAsync()
    {
        var db = OfflinePersonnelStore.Create();
        db.Genders.Add(new Gender { GenderId = 1, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        db.FileTypes.Add(new FileType { FileTypeId = 1, Title = "عکس پرسنلی" });
        await db.SaveChangesAsync();

        var department = new Department { Title = "منابع انسانی", IsActive = true, ApprovedCapacity = 4 };
        db.Departments.Add(department);
        await db.SaveChangesAsync();

        var self = NewEmployee("آوا", "تست", "0499370899", "ava-scope@example.com");
        var other = NewEmployee("سارا", "دیگر", "0013542419", "sara-scope@example.com");
        db.Employees.AddRange(self, other);
        await db.SaveChangesAsync();

        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = self.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = Today.AddDays(-10),
            Salary = 0,
            PersonnelCode = "P-1001",
            DepartmentId = department.DepartmentId
        });
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = other.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = Today.AddYears(-2),
            Salary = 0,
            PersonnelCode = "P-1002",
            DepartmentId = department.DepartmentId
        });
        db.LeaveRecords.Add(new LeaveRecord
        {
            LeaveId = Guid.NewGuid(),
            EmployeeId = other.EmployeeId,
            LeaveType = "استحقاقی",
            StartDate = Today.AddDays(-1),
            EndDate = Today.AddDays(2),
            CreatedAt = Today.AddDays(-2)
        });

        var assessment = new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = "disc-short",
            Title = "DISC محرمانه",
            Category = "شخصیت",
            CreatedAt = Today
        };
        var overdueAssessment = new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = "overdue-scope",
            Title = "آزمون عقب‌افتاده سارا",
            Category = "شخصیت",
            CreatedAt = Today
        };
        db.Assessments.AddRange(assessment, overdueAssessment);
        db.AssessmentAttempts.Add(CompletedAttempt(assessment.AssessmentId, self.EmployeeId, SelfScore, Today.AddDays(-3)));
        db.AssessmentAttempts.Add(CompletedAttempt(assessment.AssessmentId, other.EmployeeId, OtherScore, Today.AddDays(-1)));
        db.AssessmentAssignments.Add(new AssessmentAssignment
        {
            AssignmentId = Guid.NewGuid(),
            EmployeeId = other.EmployeeId,
            AssessmentId = overdueAssessment.AssessmentId,
            DueDate = Today.AddDays(-2),
            AssignedAt = Today.AddDays(-8)
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return db;
    }

    private static AssessmentAttempt CompletedAttempt(Guid assessmentId, Guid employeeId, double score, DateTime submittedAt)
        => new()
        {
            AttemptId = Guid.NewGuid(),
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

    private static Employee NewEmployee(string firstName, string lastName, string nationalCode, string email)
        => new()
        {
            EmployeeId = Guid.NewGuid(),
            FirstName = firstName,
            LastName = lastName,
            FatherName = "حسن",
            NationalCode = nationalCode,
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = email,
            InsuranceNumber = "1234567890",
            GenderId = 1,
            MaritalStatusId = 1
        };

    private static async Task<Guid> SeedAccountAsync(
        OfflinePersonnelDbContext db,
        string username,
        string role,
        Guid? employeeId)
    {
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
        db.ChangeTracker.Clear();
        return userId;
    }

    private static async Task ReplaceRoleAsync(OfflinePersonnelDbContext db, Guid userId, string role)
    {
        var roleId = await db.Roles.Where(item => item.Name == role).Select(item => item.RoleId).SingleAsync();
        var links = await db.UserRoles.Where(item => item.AppUserId == userId).ToListAsync();
        db.UserRoles.RemoveRange(links);
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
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

    private sealed record SeededPair(Guid SelfId, Guid OtherId);
}
