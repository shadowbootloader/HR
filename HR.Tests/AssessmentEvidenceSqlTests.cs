using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// SQL Server proof that Verify, Reject, and Link re-check related cycles
/// immediately before commit. Skipped when HR_TEST_SQL is unset.
/// </summary>
[Collection("AuthSession")]
public class AssessmentEvidenceSqlTests
{
    private readonly SqlServerFixture _sql;

    public AssessmentEvidenceSqlTests(SqlServerFixture sql) => _sql = sql;

    [SkippableFact]
    public async Task VerifyRejectAndLink_PausedBeforeSave_AreRefusedAfterLinkAndFinalize()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var factory = new SqlFactory(_sql.PersonnelConnection);

        await AssertPausedWriteRefusedAsync(factory, "verify", async (evidence, _) =>
        {
            SignInReviewer();
            await new AssessmentEvidenceService(factory).VerifyEvidenceAsync(
                evidence.Id, EvidenceVerificationStatuses.Verified);
        });
        await AssertPausedWriteRefusedAsync(factory, "reject", async (evidence, _) =>
        {
            SignInReviewer();
            await new AssessmentEvidenceService(factory).VerifyEvidenceAsync(
                evidence.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "رد پس از نهایی");
        });
        await AssertPausedWriteRefusedAsync(factory, "link", async (evidence, cycleId) =>
            await new AssessmentEvidenceService(factory).LinkEvidenceToCriterionAsync(
                evidence.Id, "LEAD", cycleId));
    }

    private async Task AssertPausedWriteRefusedAsync(
        SqlFactory factory,
        string suffix,
        Func<AssessmentEvidence, Guid, Task> write)
    {
        var seeded = await SeedUnassignedEvidenceAsync(factory, suffix);
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseOnce = 0;
        AssessmentEvidenceService.TestHookBeforeEvidenceSaveChanges = async () =>
        {
            if (Interlocked.Increment(ref pauseOnce) != 1)
                return;
            paused.TrySetResult();
            await resume.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };

        try
        {
            var pending = write(seeded.Evidence, seeded.CycleId);
            var first = await Task.WhenAny(paused.Task, pending).WaitAsync(TimeSpan.FromSeconds(20));
            if (first == pending)
                await pending;

            var link = Task.Run(async () =>
            {
                SignInHr();
                await new AssessmentEvidenceService(factory).LinkEvidenceToCriterionAsync(
                    seeded.Evidence.Id, "COMM", seeded.CycleId);
                await using var db = factory.CreateDbContext();
                var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == seeded.CycleId);
                cycle.Status = EvaluationCycleStatuses.Closed;
                cycle.LifecycleStatus = EvaluationCycleLifecycleStatuses.Finalized;
                cycle.IsActive = false;
                await db.SaveChangesAsync();
            });

            await link.WaitAsync(TimeSpan.FromSeconds(20));
            resume.TrySetResult();
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
            Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, error.Message);

            await using var check = factory.CreateDbContext();
            var stored = await check.AssessmentEvidences.AsNoTracking().SingleAsync(item => item.Id == seeded.Evidence.Id);
            Assert.Equal(EvidenceVerificationStatuses.Pending, stored.VerificationStatus);
            if (suffix == "link")
            {
                Assert.False(await check.AssessmentEvidenceCriterionLinks.AsNoTracking()
                    .AnyAsync(item => item.EvidenceId == seeded.Evidence.Id && item.CriterionCode == "LEAD"));
            }
        }
        finally
        {
            resume.TrySetResult();
            AssessmentEvidenceService.TestHookBeforeEvidenceSaveChanges = null;
        }
    }

    private static async Task<Seeded> SeedUnassignedEvidenceAsync(SqlFactory factory, string suffix)
    {
        await using var db = factory.CreateDbContext();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var employee = new Employee
        {
            EmployeeId = Guid.NewGuid(),
            FirstName = "آوا",
            LastName = "مدرک",
            FatherName = "حسن",
            NationalCode = "31" + Random.Shared.Next(10000000, 99999999),
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = "sql-ev-" + Guid.NewGuid().ToString("N")[..8] + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1
        };
        db.Employees.Add(employee);
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = "SQL-EV-" + suffix + "-" + Guid.NewGuid().ToString("N")[..6],
            Title = "چرخه مدرک",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            LifecycleStatus = EvaluationCycleLifecycleStatuses.Open,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();

        SignInHr();
        var evidence = await new AssessmentEvidenceService(factory).RecordEvidenceAsync(
            employee.EmployeeId,
            EvidenceTypes.Document,
            "مدرک بدون چرخه " + suffix);
        return new Seeded(evidence, cycle.Id);
    }

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "hr-sql-evidence",
            DisplayName = "HR",
            Roles = new[] { AppRoles.Hr }
        });

    private static void SignInReviewer()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "reviewer-sql-evidence",
            DisplayName = "بازبین",
            Roles = new[] { AppRoles.Hr }
        });

    private sealed record Seeded(AssessmentEvidence Evidence, Guid CycleId);

    private sealed class SqlFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _connection;
        public SqlFactory(string connection) => _connection = connection;

        public PersonnelDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(_connection, sql => sql.UseHierarchyId())
                .Options;
            return new PersonnelDbContext(options);
        }
    }
}
