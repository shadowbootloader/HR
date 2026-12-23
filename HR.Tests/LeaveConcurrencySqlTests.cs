using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Isolated SQL Server concurrency proof. Opt-in through <c>HR_TEST_SQL</c>.
/// This class must not join the AuthSession/SqlServerFixture collection,
/// because that fixture drops and recreates <c>Personnel</c>.
/// </summary>
[Collection("LeaveConcurrencySql")]
public class LeaveConcurrencySqlTests
{
    private readonly IsolatedLeaveSqlDatabase _sql;

    public LeaveConcurrencySqlTests(IsolatedLeaveSqlDatabase sql) => _sql = sql;

    [SkippableFact]
    public async Task ConcurrentRegister_SameEmployee_OnSqlServer_PersistsExactlyOneLeave()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(_sql.DatabaseName);
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(_sql.ConnectionString);

        AuthSession.SignIn(new CurrentUser
        {
            Username = "leave-conc-sql",
            DisplayName = "مرخصی",
            Roles = new[] { AppRoles.Hr }
        });

        try
        {
            var factory = new SqlLeaveFactory(_sql.ConnectionString);
            Guid employeeId;
            await using (var seed = factory.CreateDbContext())
                employeeId = await SeedEmployeeAsync(seed, "4099000001");

            var today = DateTime.Today;
            var first = TryRegister(factory, employeeId, "استحقاقی", today, today.AddDays(2));
            var second = TryRegister(factory, employeeId, "استعلاجی", today.AddDays(1), today.AddDays(3));
            var results = await Task.WhenAll(first, second);

            Assert.Equal(1, results.Count(item => item.Leave != null));
            Assert.Equal(1, results.Count(item => item.Error != null));

            await using var verify = factory.CreateDbContext();
            Assert.Equal(1, await verify.LeaveRecords.CountAsync(item => item.EmployeeId == employeeId));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    public async Task ConcurrentRegister_TwoEmployees_OnSqlServer_BothSucceed()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(_sql.DatabaseName);
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(_sql.ConnectionString);

        AuthSession.SignIn(new CurrentUser
        {
            Username = "leave-conc-sql",
            DisplayName = "مرخصی",
            Roles = new[] { AppRoles.Hr }
        });

        try
        {
            var factory = new SqlLeaveFactory(_sql.ConnectionString);
            Guid firstId;
            Guid secondId;
            await using (var seed = factory.CreateDbContext())
            {
                firstId = await SeedEmployeeAsync(seed, "4099000002");
                secondId = await SeedEmployeeAsync(seed, "4099000003");
            }

            var today = DateTime.Today;
            var results = await Task.WhenAll(
                TryRegister(factory, firstId, "استحقاقی", today, today.AddDays(2)),
                TryRegister(factory, secondId, "استعلاجی", today, today.AddDays(2)));

            Assert.All(results, item => Assert.Null(item.Error));

            await using var verify = factory.CreateDbContext();
            Assert.Equal(1, await verify.LeaveRecords.CountAsync(item => item.EmployeeId == firstId));
            Assert.Equal(1, await verify.LeaveRecords.CountAsync(item => item.EmployeeId == secondId));
        }
        finally
        {
            AuthSession.SignOut();
        }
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

    private static async Task<Guid> SeedEmployeeAsync(PersonnelDbContext db, string nationalCode)
    {
        // CK_Employee_Military: male rows require MilitaryStatusId, and a non-exempt
        // status (MilitaryStatusId <> 1) must leave ExemptionTypeId/ExemptionReasonId null.
        // DbScript.sql already seeds Gender 1/2, MaritalStatus 1, and MilitaryStatus 2.
        if (!await db.Genders.AnyAsync(item => item.GenderId == 1))
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        if (!await db.MaritalStatuses.AnyAsync(item => item.MaritalStatusId == 1))
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        if (!await db.MilitaryStatuses.AnyAsync(item => item.MilitaryStatusId == 2))
            db.MilitaryStatuses.Add(new MilitaryStatus { MilitaryStatusId = 2, Title = "پایان خدمت" });
        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync();

        var employeeId = Guid.NewGuid();
        db.Employees.Add(new Employee
        {
            EmployeeId = employeeId,
            FirstName = "آزمون",
            LastName = "اسکیوال",
            FatherName = "رضا",
            NationalCode = nationalCode,
            BirthCertificateNumber = "1",
            BirthDate = new DateTime(1990, 1, 1),
            IssueDate = new DateTime(1990, 1, 2),
            Email = nationalCode + "@example.com",
            InsuranceNumber = "1234567890",
            ChildrenCount = 0,
            IsDeleted = false,
            GenderId = 1,
            MaritalStatusId = 1,
            MilitaryStatusId = 2,
            ExemptionTypeId = null,
            ExemptionReasonId = null
        });
        await db.SaveChangesAsync();
        return employeeId;
    }

    private sealed class SqlLeaveFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _connectionString;

        public SqlLeaveFactory(string connectionString) => _connectionString = connectionString;

        public PersonnelDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(_connectionString, sql => sql.UseHierarchyId())
                .Options;
            return new PersonnelDbContext(options);
        }
    }
}
