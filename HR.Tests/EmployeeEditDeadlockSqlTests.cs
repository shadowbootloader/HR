using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Opt-in SQL Server proof for the employee-edit / job-profile-edit deadlock.
/// Uses the disposable SqlServerFixture catalog. Never opens Personnel.
/// </summary>
[Collection("AuthSession")]
public class EmployeeEditDeadlockSqlTests
{
    private readonly SqlServerFixture _sql;

    public EmployeeEditDeadlockSqlTests(SqlServerFixture sql) => _sql = sql;

    [SkippableFact]
    public async Task ForcedDeadlock_RollsBackEmployeeSave_AndRetryWithSameDataSucceeds()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        AssertSafeCatalog(_sql.PersonnelConnection);

        var storageRoot = Path.Combine(Path.GetTempPath(), "hr-deadlock-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        var storage = new FileStorageService(storageRoot);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "deadlock-sql",
            DisplayName = "deadlock-sql",
            Roles = new[] { AppRoles.Hr }
        });

        try
        {
            var factory = new SqlFactory(_sql.PersonnelConnection);
            var seed = await SeedAssignedEmployeeAsync(factory);
            var originalName = seed.FirstName;

            var payload = await LoadEmployeeAsync(factory, storage, seed.EmployeeId);
            Exception? victim = null;
            for (var attempt = 0; attempt < 8 && victim == null; attempt++)
                victim = await TryForceDeadlockAsync(factory, storage, seed, payload);

            Assert.NotNull(victim);
            Assert.True(EmployeeSaveDeadlock.IsSqlDeadlock(victim), victim!.ToString());

            await using (var verify = factory.CreateDbContext())
            {
                var stored = await verify.Employees.AsNoTracking().SingleAsync(item => item.EmployeeId == seed.EmployeeId);
                Assert.Equal(originalName, stored.FirstName);
                Assert.Equal(0, await verify.InterviewRecords.CountAsync(item => item.EmployeeId == seed.EmployeeId));
            }

            Assert.Empty(Directory.GetFiles(storageRoot, "*", SearchOption.AllDirectories));

            var retryName = "پس‌از‌بن‌بست";
            await SaveEmployeeAsync(factory, storage, seed.EmployeeId, retryName, "مصاحبه‌گر");
            await using (var verify = factory.CreateDbContext())
            {
                var stored = await verify.Employees.AsNoTracking().SingleAsync(item => item.EmployeeId == seed.EmployeeId);
                Assert.Equal(retryName, stored.FirstName);
                Assert.Equal(1, await verify.InterviewRecords.CountAsync(item => item.EmployeeId == seed.EmployeeId));
            }
        }
        finally
        {
            AuthSession.SignOut();
            TryDelete(storageRoot);
        }
    }

    [SkippableFact]
    public async Task ConcurrentEmployeeAndProfileEdits_WithoutActivation_DoNotDeadlock()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        await RunRaceAsync(withActivation: false, reps: 20);
    }

    [SkippableFact]
    public async Task ConcurrentEmployeeAndProfileEdits_WithActivation_DoNotDeadlock()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        await RunRaceAsync(withActivation: true, reps: 20);
    }

    private async Task RunRaceAsync(bool withActivation, int reps)
    {
        AssertSafeCatalog(_sql.PersonnelConnection);
        var storageRoot = Path.Combine(Path.GetTempPath(), "hr-deadlock-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        var storage = new FileStorageService(storageRoot);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "deadlock-race",
            DisplayName = "deadlock-race",
            Roles = new[] { AppRoles.Hr }
        });

        try
        {
            var factory = new SqlFactory(_sql.PersonnelConnection);
            var seed = await SeedAssignedEmployeeAsync(factory);
            var employeeDeadlocks = 0;
            var profileDeadlocks = 0;

            for (var i = 0; i < reps; i++)
            {
                EvaluationCycleRecord? cycle = null;
                if (withActivation)
                {
                    cycle = await new EvaluationCycleService(factory).CreateCycleAsync(new EvaluationCycleRecord
                    {
                        Code = "DL-" + Guid.NewGuid().ToString("N")[..8],
                        Title = "cycle",
                        StartDate = new DateTime(2026, 1, 1),
                        EndDate = new DateTime(2026, 3, 31),
                        Status = EvaluationCycleStatuses.Planned,
                        IsActive = true
                    });
                }

                var employeeTask = Task.Run(async () =>
                {
                    try
                    {
                        await SaveEmployeeAsync(factory, storage, seed.EmployeeId, "مسابقه" + i, null);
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
                            Id = seed.ProfileId,
                            Code = seed.ProfileCode,
                            Title = "نقش " + i,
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
                Task<Exception?>? activationTask = null;
                if (cycle != null)
                {
                    var current = cycle;
                    activationTask = Task.Run(async () =>
                    {
                        try
                        {
                            await new EvaluationCycleService(factory).UpdateCycleAsync(new EvaluationCycleRecord
                            {
                                Id = current.Id,
                                Code = current.Code,
                                Title = current.Title,
                                StartDate = current.StartDate,
                                EndDate = current.EndDate,
                                Status = EvaluationCycleStatuses.Active,
                                IsActive = true
                            });
                            return (Exception?)null;
                        }
                        catch (Exception ex)
                        {
                            return ex;
                        }
                    });
                }

                var employeeError = await employeeTask;
                var profileError = await profileTask;
                var activationError = activationTask == null ? null : await activationTask;
                if (employeeError != null && EmployeeSaveDeadlock.IsSqlDeadlock(employeeError))
                    employeeDeadlocks++;
                else if (employeeError != null)
                    throw employeeError;
                if (profileError != null && EmployeeSaveDeadlock.IsSqlDeadlock(profileError))
                    profileDeadlocks++;
                else if (profileError != null)
                    throw profileError;
                if (activationError != null)
                    throw activationError;
            }

            Assert.Equal(0, employeeDeadlocks);
            Assert.Equal(0, profileDeadlocks);
        }
        finally
        {
            AuthSession.SignOut();
            TryDelete(storageRoot);
        }
    }

    private static async Task<Exception?> TryForceDeadlockAsync(
        SqlFactory factory,
        FileStorageService storage,
        Seed seed,
        Employee payload)
    {
        await using var holder = new SqlConnection(factory.ConnectionString);
        await holder.OpenAsync();
        AssertSafeCatalog(holder.ConnectionString);
        await using var tx = (SqlTransaction)await holder.BeginTransactionAsync();
        await ExecuteAsync(holder, tx, "UPDATE dbo.Employee SET FirstName = FirstName WHERE EmployeeId = @id", seed.EmployeeId);

        var save = Task.Run(async () =>
        {
            try
            {
                await SaveLoadedEmployeeAsync(factory, storage, payload, "قربانی", "مصاحبه‌گر");
                return (Exception?)null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        });

        var blocked = await WaitUntilSaveIsBlockedAsync(factory.ConnectionString, save);
        if (!blocked)
        {
            await tx.RollbackAsync();
            var early = await save;
            if (early != null)
                throw early;
            return null;
        }

        Exception? holderError = null;
        try
        {
            await ExecuteAsync(holder, tx, "UPDATE dbo.JobProfile SET Title = Title WHERE Id = @id", seed.ProfileId);
        }
        catch (Exception ex)
        {
            holderError = ex;
        }

        try { await tx.RollbackAsync(); } catch (Exception) { }

        var saveError = await save;
        if (saveError != null && EmployeeSaveDeadlock.IsSqlDeadlock(saveError))
            return saveError;
        if (holderError != null && EmployeeSaveDeadlock.IsSqlDeadlock(holderError) && saveError == null)
            return null;
        if (saveError != null)
            throw saveError;
        if (holderError != null)
            throw holderError;
        return null;
    }

    private static async Task<bool> WaitUntilSaveIsBlockedAsync(string connectionString, Task save)
    {
        for (var i = 0; i < 50; i++)
        {
            if (save.IsCompleted)
                return false;

            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
SELECT COUNT(*)
FROM sys.dm_tran_locks
WHERE request_status = 'WAIT'
  AND resource_database_id = DB_ID();";
            var waiting = Convert.ToInt32(await cmd.ExecuteScalarAsync());
            if (waiting > 0)
                return true;
            await Task.Delay(100);
        }

        return !save.IsCompleted;
    }

    private static async Task<Employee> LoadEmployeeAsync(
        SqlFactory factory,
        FileStorageService storage,
        Guid employeeId)
    {
        await using var db = factory.CreateDbContext();
        return await new EmployeeService(db, storage: storage).GetByIdAsync(employeeId, includeDetails: true)
            ?? throw new InvalidOperationException("کارمند یافت نشد.");
    }

    private static async Task SaveEmployeeAsync(
        SqlFactory factory,
        FileStorageService storage,
        Guid employeeId,
        string firstName,
        string? interviewer)
    {
        var loaded = await LoadEmployeeAsync(factory, storage, employeeId);
        await SaveLoadedEmployeeAsync(factory, storage, loaded, firstName, interviewer);
    }

    private static async Task SaveLoadedEmployeeAsync(
        SqlFactory factory,
        FileStorageService storage,
        Employee loaded,
        string firstName,
        string? interviewer)
    {
        loaded.FirstName = firstName;
        IReadOnlyList<InterviewDraft>? drafts = interviewer == null
            ? null
            : new[]
            {
                new InterviewDraft
                {
                    HeldOn = DateTime.Today,
                    Interviewer = interviewer,
                    Notes = "پیش‌نویس"
                }
            };
        using var writes = new EmployeeInterviewAtomicService(factory, storage);
        await writes.UpdateAsync(loaded, drafts);
    }

    private static async Task<Seed> SeedAssignedEmployeeAsync(SqlFactory factory)
    {
        Guid employeeId;
        await using (var db = factory.CreateDbContext())
        {
            employeeId = Guid.NewGuid();
            db.Employees.Add(new Employee
            {
                EmployeeId = employeeId,
                FirstName = "آوا",
                LastName = "آزمون",
                FatherName = "حسن",
                NationalCode = DiLifetimeSupport.NextNationalCode(),
                BirthCertificateNumber = "123",
                BirthDate = new DateTime(1992, 3, 4),
                IssueDate = new DateTime(1992, 3, 5),
                Email = "deadlock-" + Guid.NewGuid().ToString("N")[..8] + "@example.com",
                InsuranceNumber = "1234567890",
                GenderId = 2,
                MaritalStatusId = 1
            });
            await db.SaveChangesAsync();
        }

        var profiles = new JobProfileService(factory);
        var code = "DL-" + Guid.NewGuid().ToString("N")[..8];
        var profile = await profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = code,
            Title = "نقش آزمون",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        });
        await profiles.AssignEmployeeJobProfileAsync(employeeId, profile.Id, new DateTime(2025, 1, 1), true);
        return new Seed(employeeId, "آوا", profile.Id, code);
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction tx, string sql, Guid id)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    private static void AssertSafeCatalog(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        Assert.False(string.Equals(builder.InitialCatalog, "Personnel", StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith("HR_TEST_", builder.InitialCatalog, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed record Seed(Guid EmployeeId, string FirstName, Guid ProfileId, string ProfileCode);

    private sealed class SqlFactory : IDbContextFactory<PersonnelDbContext>
    {
        public SqlFactory(string connectionString) => ConnectionString = connectionString;

        public string ConnectionString { get; }

        public PersonnelDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(ConnectionString, sql => sql.UseHierarchyId())
                .Options;
            return new PersonnelDbContext(options);
        }
    }
}
