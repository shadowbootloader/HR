using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Opt-in SQL Server proof for the heavier assignment / two-profile-edit race.
/// Uses the disposable SqlServerFixture catalog. Never opens Personnel.
/// </summary>
[Collection("AuthSession")]
public class RemainingProfileDeadlockSqlTests
{
    private readonly SqlServerFixture _sql;

    public RemainingProfileDeadlockSqlTests(SqlServerFixture sql) => _sql = sql;

    [SkippableFact]
    public async Task TwoEmployees_AssignmentAndBothProfileEdits_WithoutActivation_DoNotDeadlock()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        await RunHeavyRaceAsync(withActivation: false, reps: 200);
    }

    [SkippableFact]
    public async Task TwoEmployees_AssignmentAndBothProfileEdits_WithActivation_DoNotDeadlock()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        await RunHeavyRaceAsync(withActivation: true, reps: 200);
    }

    private async Task RunHeavyRaceAsync(bool withActivation, int reps)
    {
        AssertSafeCatalog(_sql.PersonnelConnection);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "remain-deadlock",
            DisplayName = "remain-deadlock",
            Roles = new[] { AppRoles.Hr }
        });

        try
        {
            var factory = new SqlFactory(_sql.PersonnelConnection);
            var current = await CreateProfileAsync(factory, "HV-CUR-" + Suffix(), "جاری");
            var destination = await CreateProfileAsync(factory, "HV-DST-" + Suffix(), "مقصد");
            var firstEmployee = await SeedEmployeeAsync(factory, "یک");
            var secondEmployee = await SeedEmployeeAsync(factory, "دو");
            await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                firstEmployee, current.Id, new DateTime(2025, 1, 1), true);
            await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                secondEmployee, destination.Id, new DateTime(2025, 1, 1), true);

            var assignmentDeadlocks = 0;
            var currentDeadlocks = 0;
            var destinationDeadlocks = 0;
            var activationDeadlocks = 0;
            CompensationAutoRecalc.ResetLockSetRerunCount();

            for (var i = 0; i < reps; i++)
            {
                await new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                    firstEmployee, current.Id, new DateTime(2025, 6, 1).AddDays(i * 2), true);

                EvaluationCycleRecord? cycle = null;
                if (withActivation)
                {
                    cycle = await new EvaluationCycleService(factory).CreateCycleAsync(new EvaluationCycleRecord
                    {
                        Code = "HV-" + Guid.NewGuid().ToString("N")[..8],
                        Title = "cycle",
                        StartDate = new DateTime(2026, 1, 1),
                        EndDate = new DateTime(2026, 3, 31),
                        Status = EvaluationCycleStatuses.Planned,
                        IsActive = true
                    });
                }

                var assignFrom = new DateTime(2025, 6, 2).AddDays(i * 2);
                var currentTitle = "جاری " + i;
                var destinationTitle = "مقصد " + i;
                var assignmentTask = RunAsync(() => new JobProfileService(factory).AssignEmployeeJobProfileAsync(
                    firstEmployee, destination.Id, assignFrom, true));
                var currentTask = RunAsync(() => UpdateProfileAsync(factory, current, currentTitle));
                var destinationTask = RunAsync(() => UpdateProfileAsync(factory, destination, destinationTitle));
                Task<Exception?>? activationTask = null;
                if (cycle != null)
                {
                    var currentCycle = cycle;
                    activationTask = RunAsync(() => new EvaluationCycleService(factory).UpdateCycleAsync(new EvaluationCycleRecord
                    {
                        Id = currentCycle.Id,
                        Code = currentCycle.Code,
                        Title = currentCycle.Title,
                        StartDate = currentCycle.StartDate,
                        EndDate = currentCycle.EndDate,
                        Status = EvaluationCycleStatuses.Active,
                        IsActive = true
                    }));
                }

                var assignmentError = await assignmentTask;
                var currentError = await currentTask;
                var destinationError = await destinationTask;
                var activationError = activationTask == null ? null : await activationTask;
                assignmentDeadlocks += CountDeadlock(assignmentError);
                currentDeadlocks += CountDeadlock(currentError);
                destinationDeadlocks += CountDeadlock(destinationError);
                if (activationError != null && EmployeeSaveDeadlock.IsSqlDeadlock(activationError))
                    activationDeadlocks++;
                else if (activationError != null)
                    throw activationError;

                if (assignmentError == null && currentError == null && destinationError == null)
                {
                    await using var verify = factory.CreateDbContext();
                    var open = await verify.EmployeeJobAssignments.AsNoTracking()
                        .SingleAsync(item => item.EmployeeId == firstEmployee && item.IsPrimary && item.EffectiveTo == null);
                    Assert.Equal(destination.Id, open.JobProfileId);
                    Assert.Equal(currentTitle, (await verify.JobProfiles.AsNoTracking().SingleAsync(item => item.Id == current.Id)).Title);
                    Assert.Equal(destinationTitle, (await verify.JobProfiles.AsNoTracking().SingleAsync(item => item.Id == destination.Id)).Title);
                    var secondOpen = await verify.EmployeeJobAssignments.AsNoTracking()
                        .SingleAsync(item => item.EmployeeId == secondEmployee && item.IsPrimary && item.EffectiveTo == null);
                    Assert.Equal(destination.Id, secondOpen.JobProfileId);
                }
            }

            Assert.True(
                assignmentDeadlocks == 0 && currentDeadlocks == 0 && destinationDeadlocks == 0 && activationDeadlocks == 0,
                "assignment=" + assignmentDeadlocks
                + ", current=" + currentDeadlocks
                + ", destination=" + destinationDeadlocks
                + ", activation=" + activationDeadlocks
                + ", reruns=" + CompensationAutoRecalc.LockSetRerunCount);
            Console.WriteLine(
                "heavy-race activation=" + withActivation
                + " reruns=" + CompensationAutoRecalc.LockSetRerunCount);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static async Task<Exception?> RunAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private static int CountDeadlock(Exception? error)
    {
        if (error == null)
            return 0;
        if (EmployeeSaveDeadlock.IsSqlDeadlock(error))
            return 1;
        throw error;
    }

    private static Task UpdateProfileAsync(SqlFactory factory, JobProfileRecord profile, string title)
        => new JobProfileService(factory).UpdateJobProfileAsync(new JobProfileRecord
        {
            Id = profile.Id,
            Code = profile.Code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        });

    private static Task<JobProfileRecord> CreateProfileAsync(SqlFactory factory, string code, string title)
        => new JobProfileService(factory).CreateJobProfileAsync(new JobProfileRecord
        {
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        });

    private static async Task<Guid> SeedEmployeeAsync(SqlFactory factory, string lastName)
    {
        var employeeId = Guid.NewGuid();
        await using var db = factory.CreateDbContext();
        db.Employees.Add(new Employee
        {
            EmployeeId = employeeId,
            FirstName = "آوا",
            LastName = lastName,
            FatherName = "حسن",
            NationalCode = DiLifetimeSupport.NextNationalCode(),
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = "remain-deadlock-" + Guid.NewGuid().ToString("N")[..8] + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1
        });
        await db.SaveChangesAsync();
        return employeeId;
    }

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8];

    private static void AssertSafeCatalog(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        Assert.False(string.Equals(builder.InitialCatalog, "Personnel", StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith("HR_TEST_", builder.InitialCatalog, StringComparison.OrdinalIgnoreCase);
    }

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
