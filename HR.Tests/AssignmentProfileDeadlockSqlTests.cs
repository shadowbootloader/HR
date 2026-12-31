using System.Data.Common;
using System.Diagnostics;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Opt-in SQL Server proof for the job-profile assignment / destination profile-edit deadlock.
/// Uses the disposable SqlServerFixture catalog. Never opens Personnel.
/// </summary>
[Collection("AuthSession")]
public class AssignmentProfileDeadlockSqlTests
{
    private readonly SqlServerFixture _sql;

    public AssignmentProfileDeadlockSqlTests(SqlServerFixture sql) => _sql = sql;

    [SkippableFact]
    public async Task AssignmentLock_TakesDestinationAndCurrentProfileUpdateLocks()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        AssertSafeCatalog(_sql.PersonnelConnection);
        SignInHr();
        try
        {
            var factory = new SqlFactory(_sql.PersonnelConnection);
            var seed = await SeedEmployeeWithCurrentAndDestinationAsync(factory);

            await using var db = factory.CreateDbContext();
            await using var tx = await db.Database.BeginTransactionAsync();
            await CompensationAutoRecalc.LockJobProfilesForAssignmentSaveAsync(db, seed.EmployeeId, seed.DestinationProfileId);

            var locked = await ReadUpdateLockedProfileIdsAsync(factory.ConnectionString);
            Assert.Contains(seed.CurrentProfileId, locked);
            Assert.Contains(seed.DestinationProfileId, locked);
            await tx.RollbackAsync();
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    public async Task ConcurrentAssignmentAndDestinationProfileEdit_DoNotDeadlock()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        AssertSafeCatalog(_sql.PersonnelConnection);
        SignInHr();
        try
        {
            var factory = new SqlFactory(_sql.PersonnelConnection);
            var destination = await CreateProfileAsync(factory, "ASN-DST-" + Suffix(), "مقصد");
            var current = await CreateProfileAsync(factory, "ASN-CUR-" + Suffix(), "جاری");
            var assignmentDeadlocks = 0;
            var profileDeadlocks = 0;

            for (var i = 0; i < 20; i++)
            {
                var employeeId = await SeedEmployeeAsync(factory);
                await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                    employeeId, current.Id, new DateTime(2025, 1, 1), true);

                var title = "مقصد " + i;
                var assignmentTask = Task.Run(async () =>
                {
                    try
                    {
                        await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                            employeeId, destination.Id, new DateTime(2026, 1, 1), true);
                        return (Exception?)null;
                    }
                    catch (Exception ex)
                    {
                        return ex;
                    }
                });
                var profileTask = Task.Run(async () =>
                {
                    try
                    {
                        await new JobProfileService(factory).UpdateJobProfileAsync(new JobProfileRecord
                        {
                            Id = destination.Id,
                            Code = destination.Code,
                            Title = title,
                            JobFamily = JobFamilies.Technical,
                            CareerTrack = CareerTracks.Specialist,
                            Level = 3,
                            IsActive = true
                        });
                        return (Exception?)null;
                    }
                    catch (Exception ex)
                    {
                        return ex;
                    }
                });

                var assignmentError = await assignmentTask;
                var profileError = await profileTask;
                if (assignmentError != null && EmployeeSaveDeadlock.IsSqlDeadlock(assignmentError))
                    assignmentDeadlocks++;
                else if (assignmentError != null)
                    throw assignmentError;
                if (profileError != null && EmployeeSaveDeadlock.IsSqlDeadlock(profileError))
                    profileDeadlocks++;
                else if (profileError != null)
                    throw profileError;

                if (assignmentError == null && profileError == null)
                {
                    await using var verify = factory.CreateDbContext();
                    var open = await verify.EmployeeJobAssignments.AsNoTracking()
                        .SingleAsync(item => item.EmployeeId == employeeId && item.IsPrimary && item.EffectiveTo == null);
                    Assert.Equal(destination.Id, open.JobProfileId);
                    var stored = await verify.JobProfiles.AsNoTracking().SingleAsync(item => item.Id == destination.Id);
                    Assert.Equal(title, stored.Title);
                }
            }

            Assert.True(
                assignmentDeadlocks == 0 && profileDeadlocks == 0,
                "assignment deadlocks=" + assignmentDeadlocks + ", profile deadlocks=" + profileDeadlocks);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static async Task<Seed> SeedEmployeeWithCurrentAndDestinationAsync(SqlFactory factory)
    {
        var employeeId = await SeedEmployeeAsync(factory);
        var current = await CreateProfileAsync(factory, "ASN-LK-C-" + Suffix(), "قفل جاری");
        var destination = await CreateProfileAsync(factory, "ASN-LK-D-" + Suffix(), "قفل مقصد");
        await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
            employeeId, current.Id, new DateTime(2025, 1, 1), true);
        return new Seed(employeeId, current.Id, destination.Id);
    }

    private static async Task<JobProfileRecord> CreateProfileAsync(SqlFactory factory, string code, string title)
        => await new JobProfileService(factory).CreateJobProfileAsync(new JobProfileRecord
        {
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        });

    private static async Task<Guid> SeedEmployeeAsync(SqlFactory factory)
    {
        var employeeId = Guid.NewGuid();
        await using var db = factory.CreateDbContext();
        db.Employees.Add(new Employee
        {
            EmployeeId = employeeId,
            FirstName = "آوا",
            LastName = "انتصاب",
            FatherName = "حسن",
            NationalCode = DiLifetimeSupport.NextNationalCode(),
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = "assign-deadlock-" + Guid.NewGuid().ToString("N")[..8] + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1
        });
        await db.SaveChangesAsync();
        return employeeId;
    }

    [SkippableFact]
    public async Task ProfileLock_UsesAFixedNumberOfLockCommands_ForTwoOrTwoThousandEmployees()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        AssertSafeCatalog(_sql.PersonnelConnection);
        SignInHr();
        try
        {
            var small = await CountLockCommandsAsync(2);
            var large = await CountLockCommandsAsync(2000);
            Assert.Equal(small, large);
            Assert.InRange(small, 1, 8);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    public async Task ProfileLock_Timing_AtFiveHundredAndTwoThousandEmployees()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        AssertSafeCatalog(_sql.PersonnelConnection);
        SignInHr();
        try
        {
            var at500 = await TimeProfileLockAsync(500);
            var at2000 = await TimeProfileLockAsync(2000);
            Console.WriteLine("profile-lock-ms 500=" + at500.ToString("0.0") + " 2000=" + at2000.ToString("0.0"));
            Assert.True(at500 > 0 && at2000 > 0);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [SkippableFact]
    public async Task ProfileLock_WhenAffectedEmployeesGrow_ThrowsLockSetChanged()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        AssertSafeCatalog(_sql.PersonnelConnection);
        SignInHr();
        try
        {
            var factory = new SqlFactory(_sql.PersonnelConnection);
            var profile = await CreateProfileAsync(factory, "ASN-GROW-" + Suffix(), "رشد");
            var first = await SeedEmployeeAsync(factory);
            var second = await SeedEmployeeAsync(factory);
            await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                first, profile.Id, new DateTime(2025, 1, 1), true);

            var pause = new PauseBeforeLockInterceptor();
            await using var db = factory.CreateDbContext(pause);
            await using var tx = await db.Database.BeginTransactionAsync();
            var lockTask = CompensationAutoRecalc.LockForJobProfileChangeAsync(db, profile.Id);
            await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                second, profile.Id, new DateTime(2025, 1, 2), true);
            pause.Resume.TrySetResult();
            var error = await Record.ExceptionAsync(() => lockTask);
            Assert.True(CompensationAutoRecalc.IsLockSetChanged(error));
            await tx.RollbackAsync();
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private async Task<int> CountLockCommandsAsync(int employeeCount)
    {
        var factory = new SqlFactory(_sql.PersonnelConnection);
        var profile = await CreateProfileAsync(factory, "ASN-CNT-" + employeeCount + "-" + Suffix(), "شمارش");
        for (var i = 0; i < employeeCount; i++)
        {
            var employeeId = await SeedEmployeeAsync(factory);
            await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                employeeId, profile.Id, new DateTime(2025, 1, 1), true);
        }

        var commands = new List<string>();
        await using var db = factory.CreateDbContext(new CaptureSqlInterceptor(commands));
        await using var tx = await db.Database.BeginTransactionAsync();
        await CompensationAutoRecalc.LockForJobProfileChangeAsync(db, profile.Id);
        await tx.RollbackAsync();
        return commands.Count(sql => sql.Contains("UPDLOCK", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<double> TimeProfileLockAsync(int employeeCount)
    {
        var factory = new SqlFactory(_sql.PersonnelConnection);
        var profile = await CreateProfileAsync(factory, "ASN-TM-" + employeeCount + "-" + Suffix(), "زمان");
        for (var i = 0; i < employeeCount; i++)
        {
            var employeeId = await SeedEmployeeAsync(factory);
            await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                employeeId, profile.Id, new DateTime(2025, 1, 1), true);
        }

        await using var db = factory.CreateDbContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        var watch = Stopwatch.StartNew();
        await CompensationAutoRecalc.LockForJobProfileChangeAsync(db, profile.Id);
        watch.Stop();
        await tx.RollbackAsync();

        var ids = await db.EmployeeJobAssignments.AsNoTracking()
            .Where(item => item.JobProfileId == profile.Id)
            .Select(item => item.EmployeeId)
            .ToListAsync();
        var json = System.Text.Json.JsonSerializer.Serialize(ids);
        await using var lockTx = await db.Database.BeginTransactionAsync();
        var lockWatch = Stopwatch.StartNew();
        await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [EmployeeId]
FROM [Employee] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_Employee))
WHERE [EmployeeId] IN (
    SELECT TRY_CONVERT(uniqueidentifier, [value])
    FROM OPENJSON({json})
)
ORDER BY [EmployeeId]");
        lockWatch.Stop();
        await lockTx.RollbackAsync();
        Console.WriteLine("employee-lock-sql-ms " + employeeCount + "=" + lockWatch.Elapsed.TotalMilliseconds.ToString("0.0"));
        return watch.Elapsed.TotalMilliseconds;
    }

    private static async Task<HashSet<Guid>> ReadUpdateLockedProfileIdsAsync(string connectionString)
    {
        var ids = new HashSet<Guid>();
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        AssertSafeCatalog(conn.ConnectionString);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT p.[Id]
FROM sys.dm_tran_locks AS l
INNER JOIN dbo.JobProfile AS p
    ON l.resource_description = p.%%lockres%%
WHERE l.resource_database_id = DB_ID()
  AND l.request_status = 'GRANT'
  AND l.request_mode IN ('U', 'X', 'RangeS-U')
  AND l.resource_type IN ('KEY', 'RID');";
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            ids.Add(reader.GetGuid(0));
        return ids;
    }

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8];

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "assign-deadlock",
            DisplayName = "assign-deadlock",
            Roles = new[] { AppRoles.Hr }
        });

    private static void AssertSafeCatalog(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        Assert.False(string.Equals(builder.InitialCatalog, "Personnel", StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith("HR_TEST_", builder.InitialCatalog, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record Seed(Guid EmployeeId, Guid CurrentProfileId, Guid DestinationProfileId);

    private sealed class SqlFactory : IDbContextFactory<PersonnelDbContext>
    {
        public SqlFactory(string connectionString) => ConnectionString = connectionString;

        public string ConnectionString { get; }

        public PersonnelDbContext CreateDbContext() => CreateDbContext(null);

        public PersonnelDbContext CreateDbContext(DbCommandInterceptor? interceptor)
        {
            var builder = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(ConnectionString, sql => sql.UseHierarchyId());
            if (interceptor != null)
                builder.AddInterceptors(interceptor);
            return new PersonnelDbContext(builder.Options);
        }
    }

    private sealed class CaptureSqlInterceptor : DbCommandInterceptor
    {
        private readonly List<string> _commands;

        public CaptureSqlInterceptor(List<string> commands) => _commands = commands;

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result)
        {
            _commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            _commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class PauseBeforeLockInterceptor : DbCommandInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDLOCK", StringComparison.OrdinalIgnoreCase))
            {
                Reached.TrySetResult();
                await Resume.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
