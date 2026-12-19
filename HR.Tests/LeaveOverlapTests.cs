using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

public class LeaveIntervalTests
{
    private static readonly DateTime Day = new(2026, 6, 10);

    [Fact]
    public void InclusiveOverlap_DetectsEnclosedEnclosingPartialDuplicateAndSharedEndpoints()
    {
        Assert.True(LeaveService.Overlaps(Day, Day.AddDays(10), Day.AddDays(2), Day.AddDays(4)));
        Assert.True(LeaveService.Overlaps(Day.AddDays(2), Day.AddDays(4), Day, Day.AddDays(10)));
        Assert.True(LeaveService.Overlaps(Day, Day.AddDays(5), Day.AddDays(3), Day.AddDays(8)));
        Assert.True(LeaveService.Overlaps(Day.AddDays(3), Day.AddDays(8), Day, Day.AddDays(5)));
        Assert.True(LeaveService.Overlaps(Day, Day.AddDays(4), Day, Day.AddDays(4)));
        Assert.True(LeaveService.Overlaps(Day, Day.AddDays(4), Day.AddDays(4), Day.AddDays(6)));
        Assert.True(LeaveService.Overlaps(Day, Day, Day, Day));
    }

    [Fact]
    public void AdjacentAndDisjointRanges_DoNotOverlap()
    {
        Assert.False(LeaveService.Overlaps(Day, Day.AddDays(4), Day.AddDays(5), Day.AddDays(8)));
        Assert.False(LeaveService.Overlaps(Day.AddDays(5), Day.AddDays(8), Day, Day.AddDays(4)));
        Assert.False(LeaveService.Overlaps(Day, Day.AddDays(2), Day.AddDays(10), Day.AddDays(12)));
        Assert.False(LeaveService.Overlaps(Day, Day, Day.AddDays(1), Day.AddDays(1)));
    }

    [Fact]
    public void RangeValidation_RejectsEndBeforeStart_AndAcceptsSingleDay()
    {
        Assert.False(LeaveService.IsValidRange(Day, Day.AddDays(-1)));
        Assert.True(LeaveService.IsValidRange(Day, Day));
        Assert.True(LeaveService.IsValidRange(Day.AddHours(18), Day.AddHours(3)));
        Assert.Equal(Day, LeaveService.NormalizeDate(Day.AddHours(21)));
    }

    [Fact]
    public void CancelledLeaves_DoNotBlock_AndEditedLeaveDoesNotBlockItself()
    {
        var leaveId = Guid.NewGuid();
        var active = new LeaveRecord
        {
            LeaveId = leaveId,
            StartDate = Day,
            EndDate = Day.AddDays(3),
            IsCancelled = false
        };
        var cancelled = new LeaveRecord
        {
            LeaveId = Guid.NewGuid(),
            StartDate = Day,
            EndDate = Day.AddDays(3),
            IsCancelled = true
        };

        Assert.True(LeaveService.BlocksOverlap(active, Day.AddDays(1), Day.AddDays(2)));
        Assert.False(LeaveService.BlocksOverlap(cancelled, Day.AddDays(1), Day.AddDays(2)));
        Assert.False(LeaveService.BlocksOverlap(active, Day, Day.AddDays(3), leaveId));
        Assert.True(LeaveService.BlocksOverlap(active, Day.AddDays(2), Day.AddDays(6), Guid.NewGuid()));
    }
}

[Collection("AuthSession")]
public class LeaveOverlapServiceTests
{
    [Fact]
    public async Task Register_RejectsEndBeforeStart_BeforeTouchingStorage()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000001");
            var leaves = new LeaveService(db);
            var start = Future(10);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(-1)));

            Assert.Equal(LeaveService.InvalidRangeMessage, error.Message);
            Assert.Equal(0, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Register_AcceptsSingleDayLeave_AndNormalizesTimeOfDay()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000002");
            var leaves = new LeaveService(db);
            var day = Future(12);

            var created = await leaves.RegisterAsync(
                employeeId,
                "استحقاقی",
                day.AddHours(15),
                day.AddHours(8));

            Assert.Equal(day, created.StartDate);
            Assert.Equal(day, created.EndDate);
            Assert.False(created.IsCancelled);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Register_BlocksFullyOverlappingEnclosedAndEnclosingRanges()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000003");
            var leaves = new LeaveService(db);
            var start = Future(20);

            await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(10));

            var enclosed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استعلاجی", start.AddDays(2), start.AddDays(4)));
            var enclosing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "بدون حقوق", start.AddDays(-2), start.AddDays(12)));

            Assert.Equal(LeaveService.OverlapMessage, enclosed.Message);
            Assert.Equal(LeaveService.OverlapMessage, enclosing.Message);
            Assert.Equal(1, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Register_BlocksPartialOverlapAtStartAndAtEnd()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000004");
            var leaves = new LeaveService(db);
            var start = Future(40);

            await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(5));

            var overlapStart = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استعلاجی", start.AddDays(-2), start.AddDays(1)));
            var overlapEnd = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "زایمان", start.AddDays(4), start.AddDays(8)));

            Assert.Equal(LeaveService.OverlapMessage, overlapStart.Message);
            Assert.Equal(LeaveService.OverlapMessage, overlapEnd.Message);
            Assert.Equal(1, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Register_AllowsAdjacentBackToBackRanges()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000005");
            var leaves = new LeaveService(db);
            var start = Future(60);

            await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(3));
            var next = await leaves.RegisterAsync(employeeId, "استعلاجی", start.AddDays(4), start.AddDays(6));
            var previous = await leaves.RegisterAsync(employeeId, "بدون حقوق", start.AddDays(-3), start.AddDays(-1));

            Assert.Equal(start.AddDays(4), next.StartDate);
            Assert.Equal(start.AddDays(-1), previous.EndDate);
            Assert.Equal(3, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Register_BlocksDuplicateIdenticalRanges()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000006");
            var leaves = new LeaveService(db);
            var start = Future(80);

            await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(2));
            var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(2)));

            Assert.Equal(LeaveService.OverlapMessage, duplicate.Message);
            Assert.Equal(1, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Register_AllowsDisjointRanges_ForSameAndDifferentEmployees()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var firstId = await SeedEmployeeAsync(db, "1000000007");
            var secondId = await SeedEmployeeAsync(db, "1000000008");
            var leaves = new LeaveService(db);
            var start = Future(100);

            await leaves.RegisterAsync(firstId, "استحقاقی", start, start.AddDays(2));
            var sameEmployee = await leaves.RegisterAsync(firstId, "استعلاجی", start.AddDays(10), start.AddDays(12));
            var otherEmployee = await leaves.RegisterAsync(secondId, "استحقاقی", start, start.AddDays(2));

            Assert.Equal(firstId, sameEmployee.EmployeeId);
            Assert.Equal(secondId, otherEmployee.EmployeeId);
            Assert.Equal(3, await db.LeaveRecords.CountAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Register_IgnoresCancelledLeaves_WhenCheckingOverlap()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000009");
            var leaves = new LeaveService(db);
            var start = Future(120);

            var created = await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(4));
            await leaves.EndAsync(created.LeaveId, start);

            var stored = await db.LeaveRecords.SingleAsync(item => item.LeaveId == created.LeaveId);
            Assert.True(stored.IsCancelled);

            var replacement = await leaves.RegisterAsync(employeeId, "استعلاجی", start.AddDays(1), start.AddDays(3));
            Assert.Equal("استعلاجی", replacement.LeaveType);
            Assert.Equal(2, await db.LeaveRecords.CountAsync());

            var todayEmployee = await SeedEmployeeAsync(db, "1000000014");
            var todayLeave = await leaves.RegisterAsync(todayEmployee, "استحقاقی", DateTime.Today, DateTime.Today.AddDays(2));
            await leaves.EndAsync(todayLeave.LeaveId, DateTime.Today);
            var todayReplacement = await leaves.RegisterAsync(todayEmployee, "زایمان", DateTime.Today, DateTime.Today);
            Assert.Equal(DateTime.Today, todayReplacement.StartDate);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Register_StillBlocks_WhenANonCancelledLeaveWasShortenedButRemainsActive()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000010");
            var leaves = new LeaveService(db);
            var start = DateTime.Today.AddDays(-5);
            var created = await leaves.RegisterAsync(employeeId, "استحقاقی", start, DateTime.Today.AddDays(4));

            await leaves.EndAsync(created.LeaveId, DateTime.Today);
            var stored = await db.LeaveRecords.SingleAsync(item => item.LeaveId == created.LeaveId);
            Assert.False(stored.IsCancelled);
            Assert.Equal(DateTime.Today.AddDays(-1), stored.EndDate);

            var overlap = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.RegisterAsync(employeeId, "استعلاجی", start.AddDays(1), start.AddDays(2)));
            Assert.Equal(LeaveService.OverlapMessage, overlap.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Update_DoesNotConflictWithItself_ButConflictsWithAnotherLeave()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000011");
            var leaves = new LeaveService(db);
            var start = Future(140);

            var first = await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(3));
            var second = await leaves.RegisterAsync(employeeId, "استعلاجی", start.AddDays(10), start.AddDays(12));

            var sameRange = await leaves.UpdateAsync(first.LeaveId, "استحقاقی", start, start.AddDays(3));
            var shifted = await leaves.UpdateAsync(first.LeaveId, "بدون حقوق", start.AddDays(1), start.AddDays(4));
            var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.UpdateAsync(second.LeaveId, "استعلاجی", start.AddDays(3), start.AddDays(11)));

            Assert.Equal(first.LeaveId, sameRange.LeaveId);
            Assert.Equal("بدون حقوق", shifted.LeaveType);
            Assert.Equal(start.AddDays(1), shifted.StartDate);
            Assert.Equal(LeaveService.OverlapMessage, conflict.Message);

            var unchanged = await db.LeaveRecords.SingleAsync(item => item.LeaveId == second.LeaveId);
            Assert.Equal(start.AddDays(10), unchanged.StartDate);
            Assert.Equal(start.AddDays(12), unchanged.EndDate);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Update_RejectsInvalidRange_AndCancelledLeave()
    {
        SignInHr();
        try
        {
            await using var db = CreateDb();
            var employeeId = await SeedEmployeeAsync(db, "1000000012");
            var leaves = new LeaveService(db);
            var start = Future(160);

            var created = await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(2));
            var badRange = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.UpdateAsync(created.LeaveId, "استحقاقی", start, start.AddDays(-1)));
            Assert.Equal(LeaveService.InvalidRangeMessage, badRange.Message);

            await leaves.EndAsync(created.LeaveId, start);
            var cancelled = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                leaves.UpdateAsync(created.LeaveId, "استعلاجی", start, start.AddDays(1)));
            Assert.Equal(LeaveService.CancelledLeaveEditMessage, cancelled.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task FactoryConstructor_EnforcesTheSameOverlapRule()
    {
        SignInHr();
        try
        {
            var database = "leave-overlap-" + Guid.NewGuid().ToString("N");
            await using (var seed = CreateDb(database))
            {
                var employeeId = await SeedEmployeeAsync(seed, "1000000013");
                var factory = new OfflineLeaveFactory(database);
                var leaves = new LeaveService(factory);
                var start = Future(180);

                await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(2));
                var overlap = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    leaves.RegisterAsync(employeeId, "استعلاجی", start.AddDays(1), start.AddDays(3)));
                Assert.Equal(LeaveService.OverlapMessage, overlap.Message);
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static DateTime Future(int daysAhead) => DateTime.Today.AddDays(daysAhead);

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "leave-overlap",
            DisplayName = "مرخصی",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static OfflinePersonnelDbContext CreateDb(string? name = null)
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseInMemoryDatabase(name ?? "leave-overlap-" + Guid.NewGuid().ToString("N"))
            .Options;
        return new OfflinePersonnelDbContext(options);
    }

    private static async Task<Guid> SeedEmployeeAsync(PersonnelDbContext db, string nationalCode)
    {
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        }

        var employeeId = Guid.NewGuid();
        db.Employees.Add(new Employee
        {
            EmployeeId = employeeId,
            FirstName = "آزمون",
            LastName = "مرخصی",
            FatherName = "رضا",
            NationalCode = nationalCode,
            BirthCertificateNumber = "1",
            BirthDate = new DateTime(1990, 1, 1),
            IssueDate = new DateTime(1990, 1, 2),
            Email = nationalCode + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 1,
            MaritalStatusId = 1
        });
        await db.SaveChangesAsync();
        return employeeId;
    }
}

internal sealed class OfflinePersonnelDbContext : PersonnelDbContext
{
    public OfflinePersonnelDbContext(DbContextOptions<PersonnelDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        foreach (var entity in modelBuilder.Model.GetEntityTypes().ToList())
        {
            foreach (var property in entity.ClrType.GetProperties())
            {
                var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                if (type.Name == "HierarchyId")
                    modelBuilder.Entity(entity.ClrType).Ignore(property.Name);
            }
        }
    }
}

internal sealed class OfflineLeaveFactory : IDbContextFactory<PersonnelDbContext>
{
    private readonly string _database;

    public OfflineLeaveFactory(string database) => _database = database;

    public PersonnelDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseInMemoryDatabase(_database)
            .Options;
        return new OfflinePersonnelDbContext(options);
    }
}
