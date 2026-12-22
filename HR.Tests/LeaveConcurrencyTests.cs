using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class LeaveConcurrencyTests
{
    [Fact]
    public async Task ConcurrentRegister_SameEmployeeOverlappingRanges_PersistsExactlyOneLeave()
    {
        SignInHr();
        try
        {
            var database = "leave-conc-overlap-" + Guid.NewGuid().ToString("N");
            Guid employeeId;
            await using (var seed = CreateDb(database))
                employeeId = await SeedEmployeeAsync(seed, "4000000001");

            var factory = new OfflineLeaveFactory(database);
            var today = DateTime.Today;
            var first = TryRegister(factory, employeeId, "استحقاقی", today, today.AddDays(2));
            var second = TryRegister(factory, employeeId, "استعلاجی", today.AddDays(1), today.AddDays(3));
            var results = await Task.WhenAll(first, second);

            Assert.Equal(1, results.Count(item => item.Leave != null));
            Assert.Equal(1, results.Count(item => item.Error != null));
            var rejected = results.Single(item => item.Error != null).Error!;
            Assert.True(
                rejected.Message == LeaveService.OverlapMessage || rejected.Message == LeaveService.OpenLeaveMessage,
                rejected.Message);

            await using var verify = CreateDb(database);
            Assert.Equal(1, await verify.LeaveRecords.CountAsync(item => item.EmployeeId == employeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ConcurrentRegister_SameEmployeeSecondOpenLeave_PersistsExactlyOneLeave()
    {
        SignInHr();
        try
        {
            var database = "leave-conc-open-" + Guid.NewGuid().ToString("N");
            Guid employeeId;
            await using (var seed = CreateDb(database))
                employeeId = await SeedEmployeeAsync(seed, "4000000002");

            var factory = new OfflineLeaveFactory(database);
            var today = DateTime.Today;
            var first = TryRegister(factory, employeeId, "استحقاقی", today, today.AddDays(1));
            var second = TryRegister(factory, employeeId, "بدون حقوق", today, today);
            var results = await Task.WhenAll(first, second);

            Assert.Equal(1, results.Count(item => item.Leave != null));
            Assert.Equal(1, results.Count(item => item.Error != null));

            await using var verify = CreateDb(database);
            var stored = await verify.LeaveRecords.Where(item => item.EmployeeId == employeeId).ToListAsync();
            Assert.Single(stored);
            Assert.True(LeaveService.Covers(stored[0], today));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ConcurrentRegister_TwoEmployees_BothSucceed()
    {
        SignInHr();
        try
        {
            var database = "leave-conc-two-" + Guid.NewGuid().ToString("N");
            Guid firstId;
            Guid secondId;
            await using (var seed = CreateDb(database))
            {
                firstId = await SeedEmployeeAsync(seed, "4000000003");
                secondId = await SeedEmployeeAsync(seed, "4000000004");
            }

            var factory = new OfflineLeaveFactory(database);
            var today = DateTime.Today;
            var results = await Task.WhenAll(
                TryRegister(factory, firstId, "استحقاقی", today, today.AddDays(2)),
                TryRegister(factory, secondId, "استعلاجی", today, today.AddDays(2)));

            Assert.All(results, item => Assert.Null(item.Error));
            Assert.All(results, item => Assert.NotNull(item.Leave));

            await using var verify = CreateDb(database);
            Assert.Equal(1, await verify.LeaveRecords.CountAsync(item => item.EmployeeId == firstId));
            Assert.Equal(1, await verify.LeaveRecords.CountAsync(item => item.EmployeeId == secondId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ConcurrentRegister_DifferentEmployees_AreNotBlockedByAGlobalLock()
    {
        SignInHr();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var database = "leave-conc-noglobal-" + Guid.NewGuid().ToString("N");
            Guid heldEmployee;
            Guid freeEmployee;
            await using (var seed = CreateDb(database))
            {
                heldEmployee = await SeedEmployeeAsync(seed, "4000000005");
                freeEmployee = await SeedEmployeeAsync(seed, "4000000006");
            }

            LeaveEmployeeCoordinator.AfterLockProbe = async employeeId =>
            {
                if (employeeId != heldEmployee)
                    return;
                entered.TrySetResult(employeeId);
                await held.Task;
            };

            var factory = new OfflineLeaveFactory(database);
            var today = DateTime.Today;
            var blocked = TryRegister(factory, heldEmployee, "استحقاقی", today, today.AddDays(1));
            var enteredId = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(heldEmployee, enteredId);

            var free = await TryRegister(factory, freeEmployee, "استعلاجی", today, today.AddDays(1))
                .WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Null(free.Error);
            Assert.NotNull(free.Leave);
            Assert.False(blocked.IsCompleted);

            held.TrySetResult();
            var heldResult = await blocked.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Null(heldResult.Error);
            Assert.NotNull(heldResult.Leave);

            await using var verify = CreateDb(database);
            Assert.Equal(2, await verify.LeaveRecords.CountAsync());
        }
        finally
        {
            held.TrySetResult();
            LeaveEmployeeCoordinator.AfterLockProbe = null;
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ConcurrentRegisterAndUpdate_SameEmployee_DoNotPersistOverlappingLeaves()
    {
        SignInHr();
        try
        {
            var database = "leave-conc-update-" + Guid.NewGuid().ToString("N");
            Guid employeeId;
            Guid leaveId;
            var start = DateTime.Today.AddDays(20);
            await using (var seed = CreateDb(database))
            {
                employeeId = await SeedEmployeeAsync(seed, "4000000007");
                leaveId = (await new LeaveService(seed).RegisterAsync(
                    employeeId, "استحقاقی", start, start.AddDays(2))).LeaveId;
            }

            var factory = new OfflineLeaveFactory(database);
            var register = TryRegister(factory, employeeId, "استعلاجی", start.AddDays(1), start.AddDays(3));
            var update = TryUpdate(factory, leaveId, "بدون حقوق", start.AddDays(10), start.AddDays(12));
            await Task.WhenAll(register, update);

            await using var verify = CreateDb(database);
            var stored = await verify.LeaveRecords
                .Where(item => item.EmployeeId == employeeId && !item.IsCancelled)
                .ToListAsync();
            AssertNoActiveOverlap(stored);

            var registerResult = await register;
            var updateResult = await update;
            if (registerResult.Leave != null)
            {
                Assert.Null(updateResult.Error);
                Assert.Equal(2, stored.Count);
            }
            else
            {
                Assert.NotNull(registerResult.Error);
                Assert.Equal(LeaveService.OverlapMessage, registerResult.Error!.Message);
                Assert.Null(updateResult.Error);
                Assert.Single(stored);
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ConcurrentRegisterAndEnd_SameEmployee_DoNotLeaveTwoCoveringLeaves()
    {
        SignInHr();
        try
        {
            var database = "leave-conc-end-" + Guid.NewGuid().ToString("N");
            Guid employeeId;
            Guid openId;
            var today = DateTime.Today;
            await using (var seed = CreateDb(database))
            {
                employeeId = await SeedEmployeeAsync(seed, "4000000008");
                openId = (await new LeaveService(seed).RegisterAsync(
                    employeeId, "استحقاقی", today, today.AddDays(3))).LeaveId;
            }

            var factory = new OfflineLeaveFactory(database);
            var ending = TryEnd(factory, openId, today);
            var registering = TryRegister(factory, employeeId, "استعلاجی", today, today.AddDays(1));
            await Task.WhenAll(ending, registering);

            Assert.Null((await ending).Error);

            await using var verify = CreateDb(database);
            var stored = await verify.LeaveRecords.Where(item => item.EmployeeId == employeeId).ToListAsync();
            var covering = stored.Where(item => LeaveService.Covers(item, today)).ToList();
            Assert.True(covering.Count <= 1);
            AssertNoActiveOverlap(stored.Where(item => !item.IsCancelled).ToList());

            var registerResult = await registering;
            if (registerResult.Leave != null)
            {
                Assert.Single(covering);
                Assert.Equal(registerResult.Leave.LeaveId, covering[0].LeaveId);
            }
            else
            {
                Assert.NotNull(registerResult.Error);
                Assert.True(
                    registerResult.Error!.Message == LeaveService.OpenLeaveMessage
                    || registerResult.Error.Message == LeaveService.OverlapMessage,
                    registerResult.Error.Message);
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task ConcurrentUpdates_SameEmployee_DoNotPersistOverlappingLeaves()
    {
        SignInHr();
        try
        {
            var database = "leave-conc-two-updates-" + Guid.NewGuid().ToString("N");
            Guid employeeId;
            Guid firstId;
            Guid secondId;
            var start = DateTime.Today.AddDays(30);
            await using (var seed = CreateDb(database))
            {
                employeeId = await SeedEmployeeAsync(seed, "4000000009");
                var leaves = new LeaveService(seed);
                firstId = (await leaves.RegisterAsync(employeeId, "استحقاقی", start, start.AddDays(2))).LeaveId;
                secondId = (await leaves.RegisterAsync(employeeId, "استعلاجی", start.AddDays(10), start.AddDays(12))).LeaveId;
            }

            var factory = new OfflineLeaveFactory(database);
            var first = TryUpdate(factory, firstId, "استحقاقی", start.AddDays(4), start.AddDays(8));
            var second = TryUpdate(factory, secondId, "استعلاجی", start.AddDays(6), start.AddDays(11));
            var results = await Task.WhenAll(first, second);

            Assert.Equal(1, results.Count(item => item.Error == null));
            Assert.Equal(1, results.Count(item => item.Error != null));
            Assert.Equal(LeaveService.OverlapMessage, results.Single(item => item.Error != null).Error!.Message);

            await using var verify = CreateDb(database);
            var stored = await verify.LeaveRecords
                .Where(item => item.EmployeeId == employeeId && !item.IsCancelled)
                .ToListAsync();
            Assert.Equal(2, stored.Count);
            AssertNoActiveOverlap(stored);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void IsolatedSqlDatabaseName_FailsClosedForPersonnelHrSmokeAndUnsafeNames()
    {
        Assert.Throws<InvalidOperationException>(() => IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName("Personnel"));
        Assert.Throws<InvalidOperationException>(() => IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName("HRSmoke"));
        Assert.Throws<InvalidOperationException>(() => IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName("personnel"));
        Assert.Throws<InvalidOperationException>(() => IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName("hrsmoke"));
        Assert.Throws<InvalidOperationException>(() => IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(""));
        Assert.Throws<InvalidOperationException>(() => IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName("HRLeaveConc_not-a-guid"));

        var safe = IsolatedLeaveSqlDatabase.CreateUniqueDatabaseName();
        IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(safe);
        Assert.StartsWith(IsolatedLeaveSqlDatabase.NamePrefix, safe, StringComparison.Ordinal);
        Assert.DoesNotContain("Personnel", safe, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("HRSmoke", safe, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<(LeaveRecord? Leave, Exception? Error)> TryRegister(
        IDbContextFactory<PersonnelDbContext> factory,
        Guid employeeId,
        string leaveType,
        DateTime start,
        DateTime end)
    {
        try
        {
            var leave = await new LeaveService(factory).RegisterAsync(employeeId, leaveType, start, end);
            return (leave, null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

    private static async Task<(LeaveRecord? Leave, Exception? Error)> TryUpdate(
        IDbContextFactory<PersonnelDbContext> factory,
        Guid leaveId,
        string leaveType,
        DateTime start,
        DateTime end)
    {
        try
        {
            var leave = await new LeaveService(factory).UpdateAsync(leaveId, leaveType, start, end);
            return (leave, null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

    private static async Task<(bool Ok, Exception? Error)> TryEnd(
        IDbContextFactory<PersonnelDbContext> factory,
        Guid leaveId,
        DateTime today)
    {
        try
        {
            await new LeaveService(factory).EndAsync(leaveId, today);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex);
        }
    }

    private static void AssertNoActiveOverlap(IReadOnlyList<LeaveRecord> leaves)
    {
        for (var i = 0; i < leaves.Count; i++)
        {
            for (var j = i + 1; j < leaves.Count; j++)
            {
                Assert.False(
                    LeaveService.Overlaps(leaves[i].StartDate, leaves[i].EndDate, leaves[j].StartDate, leaves[j].EndDate),
                    "Active leaves must not overlap after coordinated mutations.");
            }
        }
    }

    private static OfflinePersonnelDbContext CreateDb(string name)
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseInMemoryDatabase(name)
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
            LastName = "همزمان",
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

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "leave-conc",
            DisplayName = "مرخصی",
            Roles = new[] { AppRoles.Hr }
        });
    }
}
