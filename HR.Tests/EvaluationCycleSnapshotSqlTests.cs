using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Opt-in SQL Server proof for cycle snapshot activation.
/// Skipped when the disposable SQL fixture is not configured.
/// Never opens Personnel.
/// </summary>
[Collection("AuthSession")]
public class EvaluationCycleSnapshotSqlTests
{
    private readonly SqlServerFixture _sql;

    public EvaluationCycleSnapshotSqlTests(SqlServerFixture sql) => _sql = sql;

    [SkippableFact]
    public async Task TwoPublishesOfSameProfile_KeepOneVersion()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var factory = Factory();
        var profiles = new JobProfileService(factory);
        var versions = new JobProfileVersionService(factory);
        var profile = await profiles.CreateJobProfileAsync(Profile("SQL-PUB-" + Suffix(), "انتشار هم‌زمان"));

        var first = versions.PublishAsync(profile.Id);
        var second = versions.PublishAsync(profile.Id);
        var results = await Task.WhenAll(first, second);
        Assert.Equal(results[0].Id, results[1].Id);

        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.JobProfileVersions.CountAsync(item => item.JobProfileId == profile.Id));
    }

    [SkippableFact]
    public async Task ActivateAndCreateActive_TakeSnapshotInOneTransaction()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var factory = Factory();
        var cycles = new EvaluationCycleService(factory);
        var planned = await cycles.CreateCycleAsync(Cycle("SQL-ACT-" + Suffix(), EvaluationCycleStatuses.Planned));
        await cycles.UpdateCycleAsync(Active(planned));
        var createdActive = await cycles.CreateCycleAsync(Cycle("SQL-NEW-" + Suffix(), EvaluationCycleStatuses.Active));

        await using var db = factory.CreateDbContext();
        foreach (var id in new[] { planned.Id, createdActive.Id })
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == id);
            Assert.Equal(EvaluationCycleStatuses.Active, cycle.Status);
            Assert.NotNull(cycle.SnapshotId);
            Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == id));
            Assert.Equal(1, await db.EvaluationCycleEvents.CountAsync(item =>
                item.EvaluationCycleId == id && item.ToStatus == EvaluationCycleStatuses.Active));
        }
    }

    [SkippableFact]
    public async Task FailureInTheMiddle_LeavesNothingBehind()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var factory = Factory(new FailOnSaveChangesInterceptor(2));
        var cycles = new EvaluationCycleService(factory);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cycles.CreateCycleAsync(Cycle("SQL-FAIL-" + Suffix(), EvaluationCycleStatuses.Active)));
        Assert.Equal("forced-assessment-persistence-failure", error.Message);

        await using var db = Factory().CreateDbContext();
        Assert.False(await db.EvaluationCycles.AnyAsync(item => item.Code.StartsWith("SQL-FAIL-")));
        Assert.Equal(0, await db.EvaluationCycleEvents.CountAsync(item => item.ToStatus == EvaluationCycleStatuses.Active
            && db.EvaluationCycles.Any(cycle => cycle.Id == item.EvaluationCycleId && cycle.Code.StartsWith("SQL-FAIL-"))));
    }

    [SkippableFact]
    public async Task TwoActivationsAtOnce_LeaveOneSnapshot()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var factory = Factory();
        var cycles = new EvaluationCycleService(factory);
        var created = await cycles.CreateCycleAsync(Cycle("SQL-RACE-" + Suffix(), EvaluationCycleStatuses.Planned));
        var firstDraft = Active(created);
        firstDraft.Title = "عنوان یک";
        var secondDraft = Active(created);
        secondDraft.Title = "عنوان دو";
        var arrived = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EvaluationCycleService.TestHookAfterCycleLoad = async () =>
        {
            if (release.Task.IsCompleted)
                return;
            if (Interlocked.Increment(ref arrived) >= 2)
                release.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        (bool Ok, Exception? Error)[] results;
        try
        {
            results = await Task.WhenAll(TryActivate(factory, firstDraft), TryActivate(factory, secondDraft));
        }
        finally
        {
            EvaluationCycleService.TestHookAfterCycleLoad = null;
        }

        Assert.Equal(1, results.Count(item => item.Ok));
        var winnerTitle = results[0].Ok ? firstDraft.Title : secondDraft.Title;
        var loser = Assert.Single(results, item => item.Error != null);
        Assert.Equal(EvaluationCycleService.ConcurrentActivationMessage, loser.Error!.Message);

        await using var db = factory.CreateDbContext();
        var stored = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
        Assert.Equal(winnerTitle, stored.Title);
        Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == created.Id));
        Assert.Equal(1, await db.EvaluationCycleEvents.CountAsync(item =>
            item.EvaluationCycleId == created.Id && item.ToStatus == EvaluationCycleStatuses.Active));
        Assert.Equal(EvaluationCycleStatuses.Active, stored.Status);
        Assert.NotNull(stored.SnapshotId);
    }

    [SkippableFact]
    public async Task Reader_LoadsTwoThousandAndTwentyFiveHundredIds()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var factory = Factory();
        await AssertReaderIdCountAsync(factory, 2000, "SQL-R2K-" + Suffix());
        await AssertReaderIdCountAsync(factory, 2500, "SQL-R25-" + Suffix());
    }

    [SkippableFact]
    public async Task DepartmentDelete_WithJobProfile_RefusesInPersian()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var storageRoot = Path.Combine(Path.GetTempPath(), "hr-sql-dept-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        try
        {
            await using var db = Factory().CreateDbContext();
            var departments = new DepartmentService(db, storage: new FileStorageService(storageRoot));
            var dept = await departments.CreateAsync(new Department { Title = "حذف SQL " + Suffix(), IsActive = true });
            db.JobProfiles.Add(new JobProfile
            {
                Id = Guid.NewGuid(),
                Code = "SQL-DEPT-" + Suffix(),
                Title = "وابسته",
                JobFamily = JobFamilies.Technical,
                CareerTrack = CareerTracks.Specialist,
                Level = 1,
                DepartmentId = dept.DepartmentId,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => departments.DeleteAsync(dept.DepartmentId));
            Assert.Contains("شناسنامه شغل", error.Message);
            Assert.True(await db.Departments.AnyAsync(item => item.DepartmentId == dept.DepartmentId));
        }
        finally
        {
            try { Directory.Delete(storageRoot, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [SkippableFact]
    public async Task ProfileEditDuringActivation_KeepsOldTitleAndKpis()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var pause = new PauseAfterWriterProfileReadInterceptor();
        var factory = Factory(pause);
        var profiles = new JobProfileService(Factory());
        var cycles = new EvaluationCycleService(factory);
        var profile = await profiles.CreateJobProfileAsync(Profile("SQL-ED-" + Suffix(), "قبل"));
        await profiles.SetKpisAsync(profile.Id, Kpis(40));
        var employeeId = await SeedEmployeeAsync(Factory(), profile.Id);
        var cycle = await cycles.CreateCycleAsync(Cycle("SQL-EDC-" + Suffix(), EvaluationCycleStatuses.Planned));

        var activation = cycles.UpdateCycleAsync(Active(cycle));
        try
        {
            await pause.WaitUntilPausedAsync(timeout.Token);

            var edit = EditProfileAsync(profile, "بعد", 70);
            var finishedEarly = await Task.WhenAny(edit, Task.Delay(1500, timeout.Token)) == edit;
            Assert.False(finishedEarly, "ویرایش نباید تا پایان فعال‌سازی تمام شود.");
            pause.Resume();
            await activation.WaitAsync(timeout.Token);
            await edit.WaitAsync(timeout.Token);

            await AssertVersionAndLiveAsync(employeeId, profile.Id, "قبل", 40m, "بعد", 70m);
        }
        finally
        {
            pause.Resume();
        }
    }

    [SkippableFact]
    public async Task ProfileEditBeforeActivationRead_SavesNewTitleAndKpis()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var pause = new PauseBeforeAssignmentReadInterceptor();
        var factory = Factory(pause);
        var profiles = new JobProfileService(Factory());
        var cycles = new EvaluationCycleService(factory);
        var profile = await profiles.CreateJobProfileAsync(Profile("SQL-ED2-" + Suffix(), "قبل"));
        await profiles.SetKpisAsync(profile.Id, Kpis(40));
        var employeeId = await SeedEmployeeAsync(Factory(), profile.Id);
        var cycle = await cycles.CreateCycleAsync(Cycle("SQL-EDC2-" + Suffix(), EvaluationCycleStatuses.Planned));

        var activation = cycles.UpdateCycleAsync(Active(cycle));
        try
        {
            await pause.WaitUntilPausedAsync(timeout.Token);
            await EditProfileAsync(profile, "بعد", 70).WaitAsync(timeout.Token);
            pause.Resume();
            await activation.WaitAsync(timeout.Token);

            await AssertVersionAndLiveAsync(employeeId, profile.Id, "بعد", 70m, "بعد", 70m);
        }
        finally
        {
            pause.Resume();
        }
    }

    [SkippableFact]
    public async Task ManualPublishDuringActivation_KeepsOneVersionAndSnapshot()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var pause = new PauseAfterVersionReadInterceptor();
        var activationSession = new CaptureSessionInterceptor();
        var publishSession = new CaptureSessionInterceptor();
        var factory = Factory(pause, activationSession);
        var profiles = new JobProfileService(Factory());
        var cycles = new EvaluationCycleService(factory);
        var profile = await profiles.CreateJobProfileAsync(Profile("SQL-COL-" + Suffix(), "برخورد"));
        var employeeId = await SeedEmployeeAsync(Factory(), profile.Id);
        var cycle = await cycles.CreateCycleAsync(Cycle("SQL-COLC-" + Suffix(), EvaluationCycleStatuses.Planned));

        var activation = cycles.UpdateCycleAsync(Active(cycle));
        try
        {
            await pause.WaitUntilPausedAsync(timeout.Token);
            var publish = new JobProfileVersionService(Factory(publishSession)).PublishAsync(profile.Id);
            await WaitUntilPublishBlockedByActivationAsync(publish, publishSession, activationSession, timeout.Token);
            pause.Resume();
            await Task.WhenAll(activation, publish).WaitAsync(timeout.Token);

            await using var db = Factory().CreateDbContext();
            Assert.Equal(1, await db.JobProfileVersions.CountAsync(item => item.JobProfileId == profile.Id));
            var versionId = (await db.JobProfileVersions.SingleAsync(item => item.JobProfileId == profile.Id)).Id;
            var stored = await db.EvaluationCycles.SingleAsync(item => item.Id == cycle.Id);
            Assert.Equal(EvaluationCycleStatuses.Active, stored.Status);
            Assert.NotNull(stored.SnapshotId);
            Assert.Equal(versionId, (await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item =>
                item.CycleSnapshotId == stored.SnapshotId && item.EmployeeId == employeeId)).JobProfileVersionId);
        }
        finally
        {
            pause.Resume();
        }
    }

    [SkippableFact]
    public async Task EqualEffectiveFrom_PicksSameAssignmentAsGetActiveJobProfiles()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var factory = Factory();
        var profiles = new JobProfileService(factory);
        var firstProfile = await profiles.CreateJobProfileAsync(Profile("SQL-TB1-" + Suffix(), "یک"));
        var secondProfile = await profiles.CreateJobProfileAsync(Profile("SQL-TB2-" + Suffix(), "دو"));
        var employeeId = await SeedEmployeeAsync(factory, firstProfile.Id);
        var when = DateTime.UtcNow.AddDays(-1);
        var lowerNet = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var higherNet = Guid.Parse("00000001-0000-0000-0000-000000000001");
        await using (var db = factory.CreateDbContext())
        {
            var existing = await db.EmployeeJobAssignments.SingleAsync(item => item.EmployeeId == employeeId);
            db.EmployeeJobAssignments.Remove(existing);
            db.EmployeeJobAssignments.Add(new EmployeeJobAssignment
            {
                Id = lowerNet,
                EmployeeId = employeeId,
                JobProfileId = firstProfile.Id,
                EffectiveFrom = when,
                IsPrimary = true
            });
            db.EmployeeJobAssignments.Add(new EmployeeJobAssignment
            {
                Id = higherNet,
                EmployeeId = employeeId,
                JobProfileId = secondProfile.Id,
                EffectiveFrom = when,
                IsPrimary = true
            });
            await db.SaveChangesAsync();
        }

        var live = await profiles.GetActiveJobProfilesAsync(new[] { employeeId });
        var cycle = await new EvaluationCycleService(factory).CreateCycleAsync(Cycle("SQL-TB-" + Suffix(), EvaluationCycleStatuses.Active));

        await using var read = factory.CreateDbContext();
        var snapshotId = await read.EvaluationCycles.Where(item => item.Id == cycle.Id).Select(item => item.SnapshotId).SingleAsync();
        var snapshot = await read.EvaluationCycleEmployeeSnapshots.SingleAsync(item =>
            item.EmployeeId == employeeId && item.CycleSnapshotId == snapshotId);
        Assert.Equal(live[employeeId].Id, snapshot.EmployeeJobAssignmentId);
    }

    [SkippableFact]
    public async Task RawDepartmentDelete_WithJobProfile_IsForeignKeyFailure()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        SignInHr();
        var storageRoot = Path.Combine(Path.GetTempPath(), "hr-sql-raw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        try
        {
            await using var db = Factory().CreateDbContext();
            var departments = new DepartmentService(db, storage: new FileStorageService(storageRoot));
            var dept = await departments.CreateAsync(new Department { Title = "حذف خام " + Suffix(), IsActive = true });
            db.JobProfiles.Add(new JobProfile
            {
                Id = Guid.NewGuid(),
                Code = "SQL-RAW-" + Suffix(),
                Title = "وابسته",
                JobFamily = JobFamilies.Technical,
                CareerTrack = CareerTracks.Specialist,
                Level = 1,
                DepartmentId = dept.DepartmentId,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            var error = await Assert.ThrowsAnyAsync<Exception>(() =>
                db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM Department WHERE DepartmentId = {dept.DepartmentId}"));
            Assert.True(DepartmentDeleteBlockers.IsForeignKeyFailure(error), error.ToString());
            Assert.True(await db.Departments.AnyAsync(item => item.DepartmentId == dept.DepartmentId));
        }
        finally
        {
            try { Directory.Delete(storageRoot, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task EditProfileAsync(JobProfileRecord profile, string title, decimal quantity)
    {
        var editor = new JobProfileService(Factory());
        await editor.UpdateJobProfileAsync(new JobProfileRecord
        {
            Id = profile.Id,
            Code = profile.Code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        });
        await editor.SetKpisAsync(profile.Id, Kpis(quantity));
    }

    private async Task AssertVersionAndLiveAsync(
        Guid employeeId,
        Guid profileId,
        string versionTitle,
        decimal versionWeight,
        string liveTitle,
        decimal liveWeight)
    {
        await using var db = Factory().CreateDbContext();
        var snapshot = await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item => item.EmployeeId == employeeId);
        var version = await db.JobProfileVersions.SingleAsync(item => item.Id == snapshot.JobProfileVersionId);
        var versionKpi = await db.JobProfileVersionKpis.SingleAsync(item =>
            item.JobProfileVersionId == version.Id && item.Code == "QTY");
        Assert.Equal(versionTitle, version.Title);
        Assert.Equal(versionWeight, versionKpi.WeightPercent);
        Assert.Equal(liveTitle, (await db.JobProfiles.SingleAsync(item => item.Id == profileId)).Title);
        Assert.Equal(liveWeight, (await db.JobProfileKpis.SingleAsync(item =>
            item.JobProfileId == profileId && item.Code == "QTY")).WeightPercent);
    }

    private static async Task AssertReaderIdCountAsync(
        IDbContextFactory<PersonnelDbContext> factory,
        int count,
        string cycleCode)
    {
        var cycle = await new EvaluationCycleService(factory).CreateCycleAsync(Cycle(cycleCode, EvaluationCycleStatuses.Planned));
        var snapshotId = Guid.NewGuid();
        var ids = new List<Guid>(count);
        await using (var db = factory.CreateDbContext())
        {
            if (!await db.Genders.AnyAsync())
            {
                db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
                db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
                db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
                await db.SaveChangesAsync();
            }

            db.EvaluationCycleSnapshots.Add(new EvaluationCycleSnapshot
            {
                Id = snapshotId,
                EvaluationCycleId = cycle.Id,
                TakenAt = DateTime.UtcNow,
                TakenBy = "sql-reader-test"
            });
            for (var i = 0; i < count; i++)
            {
                var employee = new Employee
                {
                    EmployeeId = Guid.NewGuid(),
                    FirstName = "آوا",
                    LastName = "خواندن",
                    FatherName = "حسن",
                    NationalCode = (3000000000L + Math.Abs(cycleCode.GetHashCode() % 100000) * 10000L + i).ToString(),
                    BirthCertificateNumber = "123",
                    BirthDate = new DateTime(1992, 3, 4),
                    IssueDate = new DateTime(1992, 3, 5),
                    Email = cycleCode.ToLowerInvariant() + "-" + i + "@example.com",
                    InsuranceNumber = "1234567890",
                    GenderId = 2,
                    MaritalStatusId = 1
                };
                db.Employees.Add(employee);
                ids.Add(employee.EmployeeId);
                db.EvaluationCycleEmployeeSnapshots.Add(new EvaluationCycleEmployeeSnapshot
                {
                    Id = Guid.NewGuid(),
                    CycleSnapshotId = snapshotId,
                    EmployeeId = employee.EmployeeId
                });
            }

            await db.SaveChangesAsync();
        }

        var missing = Guid.NewGuid();
        await using (var db = factory.CreateDbContext())
        {
            var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
                db,
                cycle.Id,
                ids.Concat(new[] { missing }).ToList());
            Assert.True(result.HasSnapshot);
            Assert.Equal(count + 1, result.Employees.Count);
            Assert.All(ids, id =>
                Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithoutJobProfile, result.Employees[id].Kind));
            Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.NotInSnapshot, result.Employees[missing].Kind);
        }
    }

    private async Task WaitUntilPublishBlockedByActivationAsync(
        Task publish,
        CaptureSessionInterceptor publishSession,
        CaptureSessionInterceptor activationSession,
        CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (publish.IsCompleted)
            {
                throw new InvalidOperationException(
                    "Publish finished before it was blocked by the paused activation.");
            }

            if (publishSession.SessionId is int publishSpid
                && activationSession.SessionId is int activationSpid
                && await IsBlockedByAsync(publishSpid, activationSpid))
                return;

            await Task.Delay(100, ct);
        }

        throw new TimeoutException(
            "Publish session was not blocked by the activation session before the timeout.");
    }

    private async Task<bool> IsBlockedByAsync(int publishSpid, int activationSpid)
    {
        await using var connection = new SqlConnection(_sql.PersonnelConnection);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*)
            FROM sys.dm_exec_requests
            WHERE session_id = @publishSpid
              AND blocking_session_id = @activationSpid
              AND database_id = DB_ID();
            """;
        command.Parameters.Add(new SqlParameter("@publishSpid", publishSpid));
        command.Parameters.Add(new SqlParameter("@activationSpid", activationSpid));
        var count = Convert.ToInt32(await command.ExecuteScalarAsync());
        return count > 0;
    }

    private SqlDbContextFactory Factory(params IInterceptor[] interceptors)
        => new(_sql.PersonnelConnection, interceptors);

    private static async Task<(bool Ok, Exception? Error)> TryActivate(
        IDbContextFactory<PersonnelDbContext> factory,
        EvaluationCycleRecord draft)
    {
        try
        {
            await new EvaluationCycleService(factory).UpdateCycleAsync(draft);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex);
        }
    }

    private static async Task<Guid> SeedEmployeeAsync(IDbContextFactory<PersonnelDbContext> factory, Guid profileId)
    {
        await using var db = factory.CreateDbContext();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var employee = new Employee
        {
            EmployeeId = Guid.NewGuid(),
            FirstName = "آوا",
            LastName = "اس‌کیوال",
            FatherName = "حسن",
            NationalCode = "21" + Random.Shared.Next(10000000, 99999999),
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = "sql-" + Guid.NewGuid().ToString("N")[..8] + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1
        };
        db.Employees.Add(employee);
        db.EmployeeJobAssignments.Add(new EmployeeJobAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            JobProfileId = profileId,
            EffectiveFrom = DateTime.UtcNow.AddDays(-1),
            IsPrimary = true
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static EvaluationCycleRecord Cycle(string code, string status)
        => new()
        {
            Code = code,
            Title = code,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = status,
            IsActive = true
        };

    private static EvaluationCycleRecord Active(EvaluationCycleRecord cycle)
        => new()
        {
            Id = cycle.Id,
            Code = cycle.Code,
            Title = cycle.Title,
            StartDate = cycle.StartDate,
            EndDate = cycle.EndDate,
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        };

    private static JobProfileRecord Profile(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        };

    private static JobProfileKpiRecord[] Kpis(decimal quantity)
        =>
        [
            new() { Code = "QTY", Title = "کمیت", Dimension = JobProfileKpiDimensions.Quantity, WeightPercent = quantity, TargetValue = 80, MinAcceptableValue = 50, MaxScoreValue = 100, MissingDataPolicy = JobProfileMissingDataPolicies.Zero },
            new() { Code = "QLT", Title = "کیفیت", Dimension = JobProfileKpiDimensions.Quality, WeightPercent = 100m - quantity, TargetValue = 80, MinAcceptableValue = 50, MaxScoreValue = 100, MissingDataPolicy = JobProfileMissingDataPolicies.Zero }
        ];

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8];

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "hr-sql",
            DisplayName = "HR",
            Roles = new[] { AppRoles.Hr }
        });

    private sealed class SqlDbContextFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _connection;
        private readonly IInterceptor[] _interceptors;

        public SqlDbContextFactory(string connection, IInterceptor[] interceptors)
        {
            _connection = connection;
            _interceptors = interceptors;
        }

        public PersonnelDbContext CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(_connection, sql => sql.UseHierarchyId());
            if (_interceptors.Length > 0)
                builder.AddInterceptors(_interceptors);
            return new PersonnelDbContext(builder.Options);
        }
    }

    private static bool IsWriterProfileRead(string sql)
        => sql.Contains("JobProfile", StringComparison.OrdinalIgnoreCase)
            && !sql.Contains("EmployeeJobAssignment", StringComparison.OrdinalIgnoreCase)
            && !sql.Contains("JobProfileKpi", StringComparison.OrdinalIgnoreCase)
            && !sql.Contains("JobProfileCompetenc", StringComparison.OrdinalIgnoreCase)
            && !sql.Contains("JobProfileVersion", StringComparison.OrdinalIgnoreCase);

    private sealed class PauseAfterWriterProfileReadInterceptor : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public Task WaitUntilPausedAsync(CancellationToken ct) => _paused.Task.WaitAsync(ct);

        public void Resume() => _resume.TrySetResult();

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (IsWriterProfileRead(command.CommandText) && Interlocked.Increment(ref _reads) == 1)
            {
                _paused.TrySetResult();
                await _resume.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }

    private sealed class PauseBeforeAssignmentReadInterceptor : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public Task WaitUntilPausedAsync(CancellationToken ct) => _paused.Task.WaitAsync(ct);

        public void Resume() => _resume.TrySetResult();

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("EmployeeJobAssignment", StringComparison.OrdinalIgnoreCase)
                && Interlocked.Increment(ref _reads) == 1)
            {
                _paused.TrySetResult();
                await _resume.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }

    private sealed class CaptureSessionInterceptor : DbConnectionInterceptor
    {
        public int? SessionId { get; private set; }

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
            => Capture(connection);

        public override async Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT @@SPID";
            SessionId = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        private void Capture(DbConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT @@SPID";
            SessionId = Convert.ToInt32(command.ExecuteScalar());
        }
    }

    private sealed class PauseAfterVersionReadInterceptor : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public Task WaitUntilPausedAsync(CancellationToken ct) => _paused.Task.WaitAsync(ct);

        public void Resume() => _resume.TrySetResult();

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("JobProfileVersion", StringComparison.OrdinalIgnoreCase)
                && !command.CommandText.Contains("JobProfileVersionKpi", StringComparison.OrdinalIgnoreCase)
                && !command.CommandText.Contains("JobProfileVersionCompetenc", StringComparison.OrdinalIgnoreCase)
                && Interlocked.Increment(ref _reads) == 1)
            {
                _paused.TrySetResult();
                await _resume.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
