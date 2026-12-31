using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Cycle snapshot on first activation. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationCycleSnapshotTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private EvaluationCycleService _cycles = null!;
    private EvaluationCyclesWorkspaceService _workspace = null!;
    private JobProfileService _profiles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        await SeedLookupsAsync();
        _cycles = new EvaluationCycleService(_store.Factory());
        _workspace = new EvaluationCyclesWorkspaceService(_store.Factory());
        _profiles = new JobProfileService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EvaluationCycleService.TestHookAfterCycleLoad = null;
        EvaluationCycleService.TestHookBeforeActivationRetry = null;
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task ActivateAsync_TakesSnapshot()
        => await AssertActivationTakesSnapshot(async id => await _workspace.ActivateAsync(id));

    [Fact]
    public async Task FormSaveActive_TakesSnapshot()
        => await AssertActivationTakesSnapshot(async id =>
        {
            var cycle = (await _cycles.ListCyclesAsync(includeInactive: true)).Single(item => item.Id == id);
            return await _cycles.UpdateCycleAsync(ActiveDraft(cycle));
        });

    [Fact]
    public async Task TransitionAsync_TakesSnapshot()
        => await AssertActivationTakesSnapshot(async id => await _workspace.TransitionAsync(id, EvaluationCycleStatuses.Active));

    [Fact]
    public async Task CreateAlreadyActive_TakesSnapshot()
    {
        var employee = await SeedEmployeeAsync("فعال‌ساز");
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-CREATE", "ایجاد فعال", EvaluationCycleStatuses.Active));
        await AssertSnapshotAsync(created.Id, employee.EmployeeId);
        Assert.Equal(1, await EventCountAsync(created.Id));
    }

    [Fact]
    public async Task Reactivation_KeepsOriginalSnapshot()
    {
        var employee = await SeedEmployeeAsync("ماندگار");
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-KEEP", "ماندگار"));
        await _workspace.ActivateAsync(created.Id);
        Guid snapshotId;
        DateTime takenAt;
        await using (var db = _store.Open())
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
            snapshotId = cycle.SnapshotId!.Value;
            takenAt = (await db.EvaluationCycleSnapshots.SingleAsync(item => item.Id == snapshotId)).TakenAt;
        }

        var reopen = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.UpdateCycleAsync(Sample("SNAP-KEEP", "ماندگار", created.Id)));
        Assert.Equal(EvaluationCycleLifecycleService.IllegalTransitionMessage, reopen.Message);

        await using (var db = _store.Open())
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
            Assert.Equal(snapshotId, cycle.SnapshotId);
            Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == created.Id));
            Assert.Equal(takenAt, (await db.EvaluationCycleSnapshots.SingleAsync(item => item.Id == snapshotId)).TakenAt);
            Assert.Equal(employee.EmployeeId, (await db.EvaluationCycleEmployeeSnapshots.SingleAsync()).EmployeeId);
        }
    }

    [Fact]
    public async Task SaveWhileAlreadyActive_TakesNoNewSnapshot()
    {
        await SeedEmployeeAsync("فعال");
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-STAY", "فعال بماند"));
        await _workspace.ActivateAsync(created.Id);
        Guid snapshotId;
        await using (var db = _store.Open())
            snapshotId = (await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).SnapshotId!.Value;

        var cycle = (await _cycles.ListCyclesAsync(includeInactive: true)).Single(item => item.Id == created.Id);
        await _cycles.UpdateCycleAsync(new EvaluationCycleRecord
        {
            Id = cycle.Id,
            Code = cycle.Code,
            Title = "عنوان تازه",
            StartDate = cycle.StartDate,
            EndDate = cycle.EndDate,
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });

        await using (var db = _store.Open())
        {
            Assert.Equal(snapshotId, (await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).SnapshotId);
            Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync());
        }
    }

    [Fact]
    public async Task ActivateWithAttempts_TakesNoSnapshot()
    {
        var employee = await SeedEmployeeAsync("تلاش");
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-ATT", "با تلاش"));
        await SeedAttemptAsync(created.Id, employee.EmployeeId);
        await _workspace.ActivateAsync(created.Id);

        await using var db = _store.Open();
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
        Assert.Equal(EvaluationCycleStatuses.Active, cycle.Status);
        Assert.Null(cycle.SnapshotId);
        Assert.Equal(0, await db.EvaluationCycleSnapshots.CountAsync());
        Assert.Equal(2, await db.EvaluationCycleEvents.CountAsync(item => item.EvaluationCycleId == created.Id));
    }

    [Fact]
    public async Task Snapshot_CoversMissingInactiveExpiredFutureAndDeletedEmployees()
    {
        var none = await SeedEmployeeAsync("بدون‌انتصاب");
        var inactive = await SeedEmployeeAsync("غیرفعال");
        var expired = await SeedEmployeeAsync("منقضی");
        var future = await SeedEmployeeAsync("آینده");
        var deleted = await SeedEmployeeAsync("حذف‌شده", deleted: true);
        var live = await SeedEmployeeAsync("جاری");
        var inactiveProfile = await _profiles.CreateJobProfileAsync(Profile("JP-OFF", "خاموش"));
        var liveProfile = await _profiles.CreateJobProfileAsync(Profile("JP-ON", "روشن"));
        await AssignAsync(inactive.EmployeeId, inactiveProfile.Id, DateTime.UtcNow.AddDays(-10), null);
        await _profiles.SetActiveAsync(inactiveProfile.Id, false);
        await AssignAsync(expired.EmployeeId, liveProfile.Id, DateTime.UtcNow.AddDays(-20), DateTime.UtcNow.AddDays(-1));
        await AssignAsync(future.EmployeeId, liveProfile.Id, DateTime.UtcNow.AddDays(2), null);
        var liveAssignment = await AssignAsync(live.EmployeeId, liveProfile.Id, DateTime.UtcNow.AddDays(-3), null);

        var created = await _cycles.CreateCycleAsync(Sample("SNAP-RULE", "قاعده"));
        await _workspace.ActivateAsync(created.Id);

        await using var db = _store.Open();
        var rows = await db.EvaluationCycleEmployeeSnapshots.AsNoTracking().ToListAsync();
        Assert.DoesNotContain(rows, item => item.EmployeeId == deleted.EmployeeId);
        AssertNullAssignment(rows, none.EmployeeId);
        AssertNullAssignment(rows, inactive.EmployeeId);
        AssertNullAssignment(rows, expired.EmployeeId);
        AssertNullAssignment(rows, future.EmployeeId);
        var liveRow = Assert.Single(rows, item => item.EmployeeId == live.EmployeeId);
        Assert.Equal(liveAssignment, liveRow.EmployeeJobAssignmentId);
        Assert.NotNull(liveRow.JobProfileVersionId);
        Assert.Equal(liveRow.EffectiveFrom, (await db.EmployeeJobAssignments.SingleAsync(item => item.Id == liveAssignment)).EffectiveFrom);
    }

    [Fact]
    public async Task Overlap_UsesNewestAndHidesUnreadableNames()
    {
        var visible = await SeedEmployeeAsync("خوانا", first: "سارا");
        var hidden = await SeedEmployeeAsync("پنهان", first: "نیما");
        var older = await _profiles.CreateJobProfileAsync(Profile("JP-OLD", "قدیمی"));
        var newer = await _profiles.CreateJobProfileAsync(Profile("JP-NEW", "جدید"));
        var olderId = await AssignAsync(visible.EmployeeId, older.Id, DateTime.UtcNow.AddDays(-8), null);
        var newerId = await AssignAsync(visible.EmployeeId, newer.Id, DateTime.UtcNow.AddDays(-1), null);
        await AssignAsync(hidden.EmployeeId, older.Id, DateTime.UtcNow.AddDays(-8), null);
        var hiddenNewer = await AssignAsync(hidden.EmployeeId, newer.Id, DateTime.UtcNow.AddDays(-1), null);

        var created = await _cycles.CreateCycleAsync(Sample("SNAP-OVL", "هم‌پوشان"));
        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.EvaluationCyclesWrite }, lastAdminSafety: false);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "cycle-only",
            DisplayName = "فعال‌ساز",
            EmployeeId = visible.EmployeeId,
            Roles = new[] { AppRoles.Employee }
        });

        var activated = await _workspace.ActivateAsync(created.Id);
        Assert.Contains(visible.EmployeeId, activated.OverlappingAssignmentEmployeeIds);
        Assert.Contains(hidden.EmployeeId, activated.OverlappingAssignmentEmployeeIds);
        Assert.Contains("سارا خوانا", activated.OverlappingAssignmentNames);
        Assert.DoesNotContain("نیما پنهان", activated.OverlappingAssignmentNames);
        Assert.Equal(1, activated.OverlappingAssignmentHiddenCount);
        var message = EvaluationCycleService.FormatOverlapMessage(activated);
        Assert.Contains("جدیدترین انتصاب", message);
        Assert.Contains("سارا خوانا", message);
        Assert.DoesNotContain("نیما پنهان", message);
        Assert.Contains("محدودیت دسترسی", message);

        await using var db = _store.Open();
        Assert.Equal(newerId, (await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item => item.EmployeeId == visible.EmployeeId)).EmployeeJobAssignmentId);
        Assert.Equal(hiddenNewer, (await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item => item.EmployeeId == hidden.EmployeeId)).EmployeeJobAssignmentId);
        Assert.NotEqual(olderId, newerId);
    }

    [Fact]
    public async Task LaterLiveEdits_DoNotChangeSnapshot()
    {
        var manager = await SeedEmployeeAsync("اول", first: "مدیر");
        var employee = await SeedEmployeeAsync("کارمند", managerId: manager.EmployeeId);
        var otherDept = await SeedDepartmentAsync("دیگر");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-LIVE", "زنده"));
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-2), null);
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-LIVE", "زنده"));
        await _workspace.ActivateAsync(created.Id);

        Guid versionId;
        short? departmentId;
        Guid? managerId;
        await using (var db = _store.Open())
        {
            var row = await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            versionId = row.JobProfileVersionId!.Value;
            departmentId = row.DepartmentId;
            managerId = row.DirectManagerEmployeeId;
        }

        await _profiles.UpdateJobProfileAsync(new JobProfileRecord
        {
            Id = profile.Id,
            Code = "JP-LIVE",
            Title = "عنوان عوض‌شده",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            IsActive = true
        });
        await using (var db = _store.Open())
        {
            var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            supplement.DepartmentId = otherDept;
            supplement.DirectManagerEmployeeId = employee.EmployeeId;
            await db.SaveChangesAsync();
        }

        await using (var db = _store.Open())
        {
            var row = await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            Assert.Equal(versionId, row.JobProfileVersionId);
            Assert.Equal(departmentId, row.DepartmentId);
            Assert.Equal(managerId, row.DirectManagerEmployeeId);
            Assert.Equal("زنده", (await db.JobProfileVersions.SingleAsync(item => item.Id == versionId)).Title);
        }
    }

    [Fact]
    public async Task SecondCycle_ReusesUnchangedVersion()
    {
        var employee = await SeedEmployeeAsync("نسخه");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-REUSE", "ثابت"));
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
        var first = await _cycles.CreateCycleAsync(Sample("SNAP-R1", "اول"));
        await _workspace.ActivateAsync(first.Id);
        var second = await _cycles.CreateCycleAsync(Sample("SNAP-R2", "دوم"));
        await _workspace.ActivateAsync(second.Id);

        await using var db = _store.Open();
        Assert.Equal(1, await db.JobProfileVersions.CountAsync(item => item.JobProfileId == profile.Id));
        var versionId = (await db.JobProfileVersions.SingleAsync(item => item.JobProfileId == profile.Id)).Id;
        Assert.Equal(versionId, (await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item =>
            item.CycleSnapshotId == db.EvaluationCycles.Single(cycle => cycle.Id == first.Id).SnapshotId
            && item.EmployeeId == employee.EmployeeId)).JobProfileVersionId);
        Assert.Equal(versionId, (await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item =>
            item.CycleSnapshotId == db.EvaluationCycles.Single(cycle => cycle.Id == second.Id).SnapshotId
            && item.EmployeeId == employee.EmployeeId)).JobProfileVersionId);
    }

    [Fact]
    public async Task PolicyId_IsCopied_AndEmptyStaysNull()
    {
        var empty = await _cycles.CreateCycleAsync(Sample("SNAP-POL0", "بدون سیاست"));
        await _workspace.ActivateAsync(empty.Id);

        var policyId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        await using (var db = _store.Open())
        {
            db.AggregationPolicies.Add(new AggregationPolicy
            {
                Id = policyId,
                Code = "POL-1",
                Title = "سیاست",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            db.AggregationPolicyVersions.Add(new AggregationPolicyVersion
            {
                Id = versionId,
                PolicyId = policyId,
                VersionNumber = 1,
                EvaluationTypeScope = "All",
                MissingSourcePolicy = AggregationMissingSourcePolicies.Skip,
                LateResponsePolicy = AggregationLateResponsePolicies.Reject
            });
            await db.SaveChangesAsync();
        }

        var withPolicy = await _cycles.CreateCycleAsync(Sample("SNAP-POL1", "با سیاست"));
        await using (var db = _store.Open())
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == withPolicy.Id);
            cycle.AggregationPolicyVersionId = versionId;
            await db.SaveChangesAsync();
        }

        await _workspace.ActivateAsync(withPolicy.Id);

        await using (var db = _store.Open())
        {
            Assert.Null((await db.EvaluationCycleSnapshots.SingleAsync(item => item.EvaluationCycleId == empty.Id)).AggregationPolicyVersionId);
            Assert.Equal(versionId, (await db.EvaluationCycleSnapshots.SingleAsync(item => item.EvaluationCycleId == withPolicy.Id)).AggregationPolicyVersionId);
        }
    }

    [Fact]
    public async Task Activation_WritesExactlyOneEvent()
    {
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-EVT", "رویداد"));
        await _workspace.ActivateAsync(created.Id);
        Assert.Equal(2, await EventCountAsync(created.Id));
        Assert.Equal(1, await EventCountAsync(created.Id, EvaluationCycleStatuses.Active));
    }

    [Fact]
    public async Task FailedCreateActiveSave_LeavesNothing()
    {
        await SeedEmployeeAsync("شکست");
        var failFirst = new EvaluationCycleService(_store.Factory(new FailOnSaveChangesInterceptor(1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failFirst.CreateCycleAsync(Sample("SNAP-CF1", "شکست اول", EvaluationCycleStatuses.Active)));
        var failSecond = new EvaluationCycleService(_store.Factory(new FailOnSaveChangesInterceptor(2)));
        var second = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failSecond.CreateCycleAsync(Sample("SNAP-CF2", "شکست دوم", EvaluationCycleStatuses.Active)));
        Assert.Equal("forced-assessment-persistence-failure", second.Message);

        await using var db = _store.Open();
        Assert.False(await db.EvaluationCycles.AnyAsync(item => item.Code == "SNAP-CF1" || item.Code == "SNAP-CF2"));
        Assert.Equal(0, await db.EvaluationCycleSnapshots.CountAsync());
        Assert.Equal(0, await db.JobProfileVersions.CountAsync());
        Assert.Equal(0, await db.EvaluationCycleEvents.CountAsync());
    }

    [Fact]
    public async Task FailedActivateSave_LeavesCyclePlanned()
    {
        await SeedEmployeeAsync("شکست‌فعال");
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-UF", "شکست فعال‌سازی"));
        var failing = new EvaluationCycleService(_store.Factory(new FailOnSaveChangesInterceptor(1)));
        var cycle = (await _cycles.ListCyclesAsync(includeInactive: true)).Single(item => item.Id == created.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.UpdateCycleAsync(ActiveDraft(cycle)));

        await using var db = _store.Open();
        var stored = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
        Assert.Equal(EvaluationCycleStatuses.Planned, stored.Status);
        Assert.Null(stored.SnapshotId);
        Assert.Equal(0, await db.EvaluationCycleSnapshots.CountAsync());
        Assert.Equal(1, await db.EvaluationCycleEvents.CountAsync(item => item.EvaluationCycleId == created.Id));
    }

    [Fact]
    public async Task UserWithoutPermission_WritesNothing()
    {
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-DENY", "ممنوع"));
        SignIn(AppRoles.Viewer);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.ActivateAsync(created.Id));
        await using var db = _store.Open();
        Assert.Equal(EvaluationCycleStatuses.Planned, (await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).Status);
        Assert.Equal(0, await db.EvaluationCycleSnapshots.CountAsync());
    }

    [Fact]
    public async Task ActivatorWithoutJobProfilesWrite_StillTakesSnapshot()
    {
        var employee = await SeedEmployeeAsync("بدون‌شناسنامه");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-PERM", "مجوز"));
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-PERM", "مجوز چرخه"));

        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.EvaluationCyclesWrite, PermissionKeys.EmployeesRead }, lastAdminSafety: false);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "cycles-only",
            DisplayName = "چرخه",
            Roles = new[] { AppRoles.Hr }
        });

        await _workspace.ActivateAsync(created.Id);
        await using var db = _store.Open();
        Assert.NotNull((await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).SnapshotId);
        Assert.Equal(1, await db.JobProfileVersions.CountAsync(item => item.JobProfileId == profile.Id));
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Assessments", "EvaluationCycleService.cs"));
        Assert.DoesNotContain("JobProfileVersionService.PublishAsync", source);
        Assert.Contains("JobProfileVersionWriter.PublishAsync", File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Assessments", "EvaluationCycleSnapshotWriter.cs")));
        Assert.Contains("BeginTransactionAsync(IsolationLevel.Serializable)", source);
        Assert.Contains("ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, item => item.Status))", source);
    }

    [Fact]
    public async Task TwoActivationsAtOnce_LeaveOneSnapshotAndOneEvent()
    {
        var path = Path.Combine(Path.GetTempPath(), "hr-snap-race-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var connectionString = "Data Source=" + path + ";Cache=Shared;Default Timeout=30";
            await using (var setup = OpenFile(connectionString))
            {
                await setup.Database.EnsureCreatedAsync();
                await SeedLookupsOnAsync(setup);
            }

            var factory = new FileDbContextFactory(connectionString);
            SignIn(AppRoles.Hr);
            var cycles = new EvaluationCycleService(factory);
            var created = await cycles.CreateCycleAsync(Sample("SNAP-RACE", "رقابت"));
            var draft = ActiveDraft(created);
            var arrived = 0;
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EvaluationCycleService.TestHookAfterCycleLoad = async () =>
            {
                if (Interlocked.Increment(ref arrived) == 2)
                    release.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
            };
            try
            {
                var results = await Task.WhenAll(TryActivate(factory, draft), TryActivate(factory, draft));
                Assert.Equal(1, results.Count(item => item.Ok));
                var loser = Assert.Single(results, item => item.Error != null);
                Assert.IsType<InvalidOperationException>(loser.Error);
                Assert.True(
                    loser.Error!.Message == EvaluationCycleService.ConcurrentActivationMessage
                    || loser.Error.Message == EvaluationCycleService.ActivationFailedMessage,
                    loser.Error.Message);
            }
            finally
            {
                EvaluationCycleService.TestHookAfterCycleLoad = null;
            }

            await using var db = OpenFile(connectionString);
            Assert.Equal(EvaluationCycleStatuses.Active, (await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).Status);
            Assert.NotNull((await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).SnapshotId);
            Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == created.Id));
            Assert.Equal(1, await db.EvaluationCycleEvents.CountAsync(item =>
                item.EvaluationCycleId == created.Id && item.ToStatus == EvaluationCycleStatuses.Active));
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task SnapshotReadQueryCount_StaysFixed_ForFewAndManyEmployees()
    {
        await SeedEmployeesAsync(2, "کم");
        var few = await CountActivationReadsAsync("SNAP-Q1");
        await SeedEmployeesAsync(6, "زیاد");
        var many = await CountActivationReadsAsync("SNAP-Q2");
        Assert.Equal(few, many);
        Assert.True(few > 0);
    }

    [Fact]
    public async Task RetryAfterWinnerActivated_DoesNotOverwriteWinnerTitle()
    {
        await SeedEmployeeAsync("بازنده");
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-RETRY", "پیش‌نویس"));
        var loser = ActiveDraft(created);
        loser.Title = "عنوان بازنده";
        var interceptor = new ThrowRetryableOnceInterceptor();
        var racing = new EvaluationCycleService(_store.Factory(interceptor));
        EvaluationCycleService.TestHookBeforeActivationRetry = async () =>
        {
            var winner = ActiveDraft(created);
            winner.Title = "عنوان برنده";
            await _cycles.UpdateCycleAsync(winner);
        };
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => racing.UpdateCycleAsync(loser));
            Assert.Equal(EvaluationCycleService.ConcurrentActivationMessage, error.Message);
        }
        finally
        {
            EvaluationCycleService.TestHookBeforeActivationRetry = null;
        }

        await using var db = _store.Open();
        var stored = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
        Assert.Equal("عنوان برنده", stored.Title);
        Assert.Equal(EvaluationCycleStatuses.Active, stored.Status);
        Assert.NotNull(stored.SnapshotId);
        Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == created.Id));
        Assert.Equal(1, await db.EvaluationCycleEvents.CountAsync(item =>
            item.EvaluationCycleId == created.Id && item.ToStatus == EvaluationCycleStatuses.Active));
    }

    [Fact]
    public async Task PeekPlannedThenWinnerActivates_DoesNotOverwriteWinnerTitle()
    {
        var path = Path.Combine(Path.GetTempPath(), "hr-snap-peek-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var connectionString = "Data Source=" + path + ";Cache=Shared;Default Timeout=30";
            await using (var setup = OpenFile(connectionString))
            {
                await setup.Database.EnsureCreatedAsync();
                await SeedLookupsOnAsync(setup);
            }

            SignIn(AppRoles.Hr);
            var winnerFactory = new FileDbContextFactory(connectionString);
            var cycles = new EvaluationCycleService(winnerFactory);
            var created = await cycles.CreateCycleAsync(Sample("SNAP-PEEK", "پیش‌نویس"));
            var loser = ActiveDraft(created);
            loser.Title = "عنوان بازنده";
            var interceptor = new ActivateWinnerAfterPeekInterceptor(winnerFactory, created.Id);
            var racing = new EvaluationCycleService(new FileDbContextFactory(connectionString, interceptor));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => racing.UpdateCycleAsync(loser));
            Assert.Equal(EvaluationCycleService.ConcurrentActivationMessage, error.Message);

            await using var db = OpenFile(connectionString);
            var stored = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
            Assert.Equal("عنوان برنده", stored.Title);
            Assert.Equal(EvaluationCycleStatuses.Active, stored.Status);
            Assert.NotNull(stored.SnapshotId);
            Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == created.Id));
            Assert.Equal(1, await db.EvaluationCycleEvents.CountAsync(item =>
                item.EvaluationCycleId == created.Id && item.ToStatus == EvaluationCycleStatuses.Active));
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task WrappedDatabaseFailure_ReturnsPersianActivationMessage()
    {
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-WRAP", "پیچیده"));
        var failing = new EvaluationCycleService(_store.Factory(new ThrowWrappedDatabaseFailureInterceptor()));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.UpdateCycleAsync(ActiveDraft(created)));
        Assert.Equal(EvaluationCycleService.ActivationFailedMessage, error.Message);
        Assert.DoesNotContain("transient failure", error.Message, StringComparison.OrdinalIgnoreCase);

        await using var db = _store.Open();
        var stored = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
        Assert.Equal(EvaluationCycleStatuses.Planned, stored.Status);
        Assert.Null(stored.SnapshotId);
    }

    [Fact]
    public async Task VersionCollisionThenCleanRetry_SucceedsWithOneSnapshot()
    {
        var employee = await SeedEmployeeAsync("برخورد");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-COL", "برخورد نسخه"));
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-COL", "برخورد"));
        var interceptor = new InsertCompetingVersionThenFailOnceInterceptor(_store, profile.Id);
        var racing = new EvaluationCycleService(_store.Factory(interceptor));
        var activated = await racing.UpdateCycleAsync(ActiveDraft(created));
        Assert.Equal(EvaluationCycleStatuses.Active, activated.Status);

        await using var db = _store.Open();
        Assert.Equal(1, await db.JobProfileVersions.CountAsync(item => item.JobProfileId == profile.Id));
        Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == created.Id));
        Assert.Equal(1, await db.EvaluationCycleEvents.CountAsync(item =>
            item.EvaluationCycleId == created.Id && item.ToStatus == EvaluationCycleStatuses.Active));
        Assert.NotNull((await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).SnapshotId);
    }

    [Fact]
    public async Task CloseAndEdit_KeepPreviousBehaviour()
    {
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-EDIT", "ویرایش"));
        var updated = await _cycles.UpdateCycleAsync(Sample("SNAP-EDIT", "ویرایش‌شده", created.Id));
        Assert.Equal("ویرایش‌شده", updated.Title);
        Assert.Equal(EvaluationCycleStatuses.Planned, updated.Status);
        var closed = await _cycles.CloseCycleAsync(created.Id);
        Assert.Equal(EvaluationCycleStatuses.Closed, closed.Status);
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.UpdateCycleAsync(Sample("SNAP-EDIT", "بسته", created.Id)));
        Assert.Equal(EvaluationCycleService.ClosedCycleMessage, blocked.Message);
    }

    [Fact]
    public async Task ActivationLog_RecordsActorSnapshotCountAndVersions()
    {
        var employee = await SeedEmployeeAsync("لاگ");
        var createdProfile = await _profiles.CreateJobProfileAsync(Profile("JP-LOG1", "ساخته"));
        var reusedProfile = await _profiles.CreateJobProfileAsync(Profile("JP-LOG2", "دوباره"));
        await AssignAsync(employee.EmployeeId, createdProfile.Id, DateTime.UtcNow.AddDays(-1), null);
        var other = await SeedEmployeeAsync("لاگ۲");
        await AssignAsync(other.EmployeeId, reusedProfile.Id, DateTime.UtcNow.AddDays(-1), null);
        await using (var db = _store.Open())
        {
            await JobProfileVersionWriter.PublishAsync(db, new[] { reusedProfile.Id }, "قبلی", DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        var logger = new CapturingAuditLogger();
        EncryptedAudit.Current = logger;
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-LOG", "لاگ"));
        await _workspace.ActivateAsync(created.Id);

        var entry = Assert.Single(logger.Entries, item => item.Operation == "Update" && item.Outcome == "success");
        Assert.NotNull(entry.Context);
        Assert.Equal("HR", entry.Context!["activatedBy"]);
        Assert.Equal("true", entry.Context["snapshotTaken"]);
        Assert.Equal("2", entry.Context["snapshotEmployeeCount"]);
        Assert.Contains("JP-LOG1:1", entry.Context["createdVersions"]);
        Assert.Contains("JP-LOG2:1", entry.Context["reusedVersions"]);
        Assert.DoesNotContain("لاگ", string.Join(" ", entry.Context.Values));
    }

    private async Task AssertActivationTakesSnapshot(Func<Guid, Task<EvaluationCycleRecord>> activate)
    {
        var employee = await SeedEmployeeAsync("مسیر");
        var created = await _cycles.CreateCycleAsync(Sample("SNAP-R" + (++_seq), "مسیر"));
        await activate(created.Id);
        await AssertSnapshotAsync(created.Id, employee.EmployeeId);
    }

    private async Task AssertSnapshotAsync(Guid cycleId, Guid employeeId)
    {
        await using var db = _store.Open();
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == cycleId);
        Assert.Equal(EvaluationCycleStatuses.Active, cycle.Status);
        Assert.NotNull(cycle.SnapshotId);
        var header = await db.EvaluationCycleSnapshots.SingleAsync(item => item.Id == cycle.SnapshotId);
        Assert.Equal(cycleId, header.EvaluationCycleId);
        Assert.False(string.IsNullOrWhiteSpace(header.TakenBy));
        Assert.Contains(await db.EvaluationCycleEmployeeSnapshots.Where(item => item.CycleSnapshotId == header.Id).ToListAsync(),
            item => item.EmployeeId == employeeId);
    }

    private static void AssertNullAssignment(List<EvaluationCycleEmployeeSnapshot> rows, Guid employeeId)
    {
        var row = Assert.Single(rows, item => item.EmployeeId == employeeId);
        Assert.Null(row.EmployeeJobAssignmentId);
        Assert.Null(row.JobProfileVersionId);
        Assert.Null(row.EffectiveFrom);
    }

    private async Task<int> CountActivationReadsAsync(string code)
    {
        var created = await _cycles.CreateCycleAsync(Sample(code, code));
        var recorder = new RecordingInterceptor();
        var cycles = new EvaluationCycleService(_store.Factory(recorder));
        var cycle = (await _cycles.ListCyclesAsync(includeInactive: true)).Single(item => item.Id == created.Id);
        recorder.CommandTexts.Clear();
        await cycles.UpdateCycleAsync(ActiveDraft(cycle));
        return recorder.CommandTexts.Count(text => text.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<int> EventCountAsync(Guid cycleId, string? toStatus = null)
    {
        await using var db = _store.Open();
        var query = db.EvaluationCycleEvents.Where(item => item.EvaluationCycleId == cycleId);
        if (toStatus != null)
            query = query.Where(item => item.ToStatus == toStatus);
        return await query.CountAsync();
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        await SeedLookupsOnAsync(db);
    }

    private static async Task SeedLookupsOnAsync(PersonnelDbContext db)
    {
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        await db.SaveChangesAsync();
    }

    private static OfflinePersonnelDbContext OpenFile(string connectionString)
        => new(new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(connectionString).Options);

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

    private async Task SeedEmployeesAsync(int count, string prefix)
    {
        for (var i = 0; i < count; i++)
            await SeedEmployeeAsync(prefix + i);
    }

    private async Task<Employee> SeedEmployeeAsync(
        string lastName,
        bool deleted = false,
        string first = "آوا",
        Guid? managerId = null)
    {
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (1000000000 + n).ToString(),
            $"snap-{n}@example.com");
        employee.FirstName = first;
        employee.LastName = lastName;
        employee.IsDeleted = deleted;
        db.Employees.Add(employee);
        var dept = await EnsureDepartmentAsync(db);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            PersonnelCode = "P" + n.ToString("D6"),
            DepartmentId = dept,
            DirectManagerEmployeeId = managerId
        });
        await db.SaveChangesAsync();
        return employee;
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = title + "-" + (++_seq), IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private static async Task<short> EnsureDepartmentAsync(PersonnelDbContext db)
    {
        var existing = await db.Departments.Select(item => item.DepartmentId).FirstOrDefaultAsync();
        if (existing != 0)
            return existing;
        var dept = new Department { Title = "ستاد آزمون", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> AssignAsync(Guid employeeId, Guid profileId, DateTime from, DateTime? to)
    {
        await using var db = _store.Open();
        var assignment = new EmployeeJobAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            JobProfileId = profileId,
            EffectiveFrom = from,
            EffectiveTo = to,
            IsPrimary = true
        };
        db.EmployeeJobAssignments.Add(assignment);
        await db.SaveChangesAsync();
        return assignment.Id;
    }

    private async Task SeedAttemptAsync(Guid cycleId, Guid employeeId)
    {
        await using var db = _store.Open();
        var assessment = new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = "ASM-" + (++_seq),
            Title = "آزمون",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        };
        db.Assessments.Add(assessment);
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessment.AssessmentId,
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            StartedAt = DateTime.UtcNow,
            Status = "Completed"
        });
        await db.SaveChangesAsync();
    }

    private static EvaluationCycleRecord Sample(string code, string title, Guid? id = null)
        => Sample(code, title, EvaluationCycleStatuses.Planned, id);

    private static EvaluationCycleRecord Sample(string code, string title, string status, Guid? id = null)
        => new()
        {
            Id = id ?? Guid.Empty,
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = status,
            IsActive = true
        };

    private static EvaluationCycleRecord ActiveDraft(EvaluationCycleRecord cycle)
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

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }

    private sealed class ActivateWinnerAfterPeekInterceptor : DbCommandInterceptor
    {
        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly Guid _cycleId;
        private int _cycleReads;

        public ActivateWinnerAfterPeekInterceptor(IDbContextFactory<PersonnelDbContext> factory, Guid cycleId)
        {
            _factory = factory;
            _cycleId = cycleId;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("EvaluationCycle", StringComparison.OrdinalIgnoreCase)
                && !command.CommandText.Contains("EvaluationCycleEvent", StringComparison.OrdinalIgnoreCase)
                && !command.CommandText.Contains("EvaluationCycleSnapshot", StringComparison.OrdinalIgnoreCase)
                && Interlocked.Increment(ref _cycleReads) == 2)
            {
                var winner = new EvaluationCycleService(_factory);
                var current = (await winner.ListCyclesAsync(includeInactive: true)).Single(item => item.Id == _cycleId);
                var draft = ActiveDraft(current);
                draft.Title = "عنوان برنده";
                await winner.UpdateCycleAsync(draft);
            }

            return result;
        }
    }

    private sealed class ThrowRetryableOnceInterceptor : SaveChangesInterceptor
    {
        private int _calls;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            ThrowIfFirst();
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            ThrowIfFirst();
            return ValueTask.FromResult(result);
        }

        private void ThrowIfFirst()
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                throw new DbUpdateException(
                    "retryable",
                    new Exception("UNIQUE constraint failed: JobProfileVersion.VersionNumber"));
            }
        }
    }

    private sealed class ThrowWrappedDatabaseFailureInterceptor : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Throw();
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Throw();
            return ValueTask.FromResult(result);
        }

        private static void Throw()
            => throw new InvalidOperationException(
                "An exception has been raised that is likely due to a transient failure.",
                new SqliteException("database is locked"));
    }

    private sealed class SqliteException : Exception
    {
        public SqliteException(string message) : base(message)
        {
        }
    }

    private sealed class InsertCompetingVersionThenFailOnceInterceptor : SaveChangesInterceptor
    {
        private readonly SqlitePersonnelStore _store;
        private readonly Guid _profileId;
        private bool _done;

        public InsertCompetingVersionThenFailOnceInterceptor(SqlitePersonnelStore store, Guid profileId)
        {
            _store = store;
            _profileId = profileId;
        }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            FailOnce(eventData.Context);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await FailOnceAsync(eventData.Context, cancellationToken);
            return result;
        }

        private void FailOnce(DbContext? context)
            => FailOnceAsync(context, CancellationToken.None).GetAwaiter().GetResult();

        private async Task FailOnceAsync(DbContext? context, CancellationToken cancellationToken)
        {
            if (_done || context == null)
                return;
            if (!context.ChangeTracker.Entries<JobProfileVersion>().Any(entry => entry.State == EntityState.Added))
                return;

            _done = true;
            await using var db = _store.Open();
            await JobProfileVersionWriter.PublishAsync(db, new[] { _profileId }, "رقیب", DateTime.UtcNow, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            throw new DbUpdateException(
                "retryable",
                new Exception("UNIQUE constraint failed: JobProfileVersion.VersionNumber"));
        }
    }

    private sealed class FileDbContextFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly string _connectionString;
        private readonly IInterceptor[] _interceptors;

        public FileDbContextFactory(string connectionString, params IInterceptor[] interceptors)
        {
            _connectionString = connectionString;
            _interceptors = interceptors;
        }

        public PersonnelDbContext CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(_connectionString);
            if (_interceptors.Length > 0)
                builder.AddInterceptors(_interceptors);
            return new OfflinePersonnelDbContext(builder.Options);
        }
    }
}
