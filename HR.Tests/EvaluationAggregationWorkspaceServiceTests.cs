using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// HR workspace for aggregation policy publish, cycle attach, compute, and publish.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationAggregationWorkspaceServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private EvaluationAggregationWorkspaceService _workspace = null!;
    private EvaluationCycleService _cycles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _workspace = new EvaluationAggregationWorkspaceService(factory);
        _cycles = new EvaluationCycleService(factory);
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData(AppRoles.Employee)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Viewer)]
    public async Task NonHrAdmin_IsDeniedAccess(string role)
    {
        SignIn(role);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadWorkspaceAsync());
        Assert.Equal(EvaluationAggregationWorkspaceService.RoleDeniedMessage, denied.Message);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.PublishPolicyVersionAsync(AggregationPolicyDraft.CreateStartingDraft("AGG-DENY", "رد")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.AttachPolicyToCycleAsync(Guid.NewGuid(), Guid.NewGuid()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.ComputeAggregateAsync(Guid.NewGuid(), Guid.NewGuid()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.PublishAggregateAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.LoadCycleReadinessAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.LoadHrBreakdownAsync(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task HrAdmin_CanPublishAttachComputePublishAndReadBreakdown()
    {
        var starting = EvaluationAggregationWorkspaceService.CreateStartingDraft("AGG-WS", "سیاست فضای کار");
        Assert.Equal(20m, starting.Sources.Single(item => item.EvaluationType == EvaluationTypes.Self).WeightPercent);
        Assert.Equal(50m, starting.Sources.Single(item => item.EvaluationType == EvaluationTypes.Manager).WeightPercent);
        Assert.Equal(30m, starting.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer).WeightPercent);
        Assert.Equal(AggregationMissingSourcePolicies.Fail, starting.MissingSourcePolicy);

        var publishedPolicy = await _workspace.PublishPolicyVersionAsync(starting);
        Assert.Equal(1, publishedPolicy.VersionNumber);

        var secondDraft = AggregationPolicyDraft.CreateStartingDraft("AGG-WS", "سیاست فضای کار");
        var secondPolicy = await _workspace.PublishPolicyVersionAsync(secondDraft);
        Assert.Equal(2, secondPolicy.VersionNumber);

        var workspace = await _workspace.LoadWorkspaceAsync();
        Assert.True(workspace.CanManagePolicies);
        Assert.True(workspace.CanComputeAndPublish);
        Assert.Equal(2, workspace.Policies.Count);
        Assert.Equal("AGG-WS", workspace.Policies[0].Code);
        Assert.Equal(2, workspace.Policies[0].VersionNumber);
        Assert.Equal(1, workspace.Policies[1].VersionNumber);
        Assert.Contains("۲۰", workspace.Policies[0].WeightsLabel);

        var world = await SeedWorldAsync(attach: false, cycleStatus: EvaluationCycleStatuses.Planned);
        await _workspace.AttachPolicyToCycleAsync(world.CycleId, publishedPolicy.VersionId);
        var afterAttach = await _workspace.LoadWorkspaceAsync();
        var planned = Assert.Single(afterAttach.Cycles, item => item.Id == world.CycleId);
        Assert.Equal(publishedPolicy.VersionId, planned.AggregationPolicyVersionId);
        Assert.Equal("برنامه‌ریزی‌شده", planned.StatusLabel);
        Assert.True(planned.CanAttachPolicy);
        Assert.False(planned.HasPublishedAggregate);

        await _workspace.AttachPolicyToCycleAsync(world.CycleId, secondPolicy.VersionId);
        var changed = Assert.Single((await _workspace.LoadWorkspaceAsync()).Cycles, item => item.Id == world.CycleId);
        Assert.Equal(secondPolicy.VersionId, changed.AggregationPolicyVersionId);

        await _workspace.AttachPolicyToCycleAsync(world.CycleId, null);
        var removed = Assert.Single((await _workspace.LoadWorkspaceAsync()).Cycles, item => item.Id == world.CycleId);
        Assert.Null(removed.AggregationPolicyVersionId);

        await _workspace.AttachPolicyToCycleAsync(world.CycleId, publishedPolicy.VersionId);
        await SetCycleStatusAsync(world.CycleId, EvaluationCycleStatuses.Active);

        var readiness = await _workspace.LoadCycleReadinessAsync(world.CycleId);
        var employeeRow = Assert.Single(readiness.Employees, item => item.EmployeeId == world.EmployeeId);
        Assert.Equal("بدون نتیجه", employeeRow.StatusLabel);
        Assert.True(employeeRow.CanCompute);
        Assert.False(employeeRow.CanPublish);

        var draft = await _workspace.ComputeAggregateAsync(world.CycleId, world.EmployeeId);
        Assert.Equal(EvaluationAggregateStatuses.Draft, draft.Status);
        Assert.Equal(80.5m, draft.TotalScore);

        var afterCompute = await _workspace.LoadCycleReadinessAsync(world.CycleId);
        var draftRow = Assert.Single(afterCompute.Employees, item => item.EmployeeId == world.EmployeeId);
        Assert.Equal(draft.AggregateId, draftRow.DraftAggregateId);
        Assert.Equal(80.5m, draftRow.DraftScore);
        Assert.True(draftRow.CanPublish);
        Assert.Contains("پیش‌نویس", draftRow.StatusLabel);

        var published = await _workspace.PublishAggregateAsync(draft.AggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Published, published.Aggregate.Status);

        var locked = Assert.Single((await _workspace.LoadWorkspaceAsync()).Cycles, item => item.Id == world.CycleId);
        Assert.True(locked.HasPublishedAggregate);
        Assert.True(locked.PolicyLocked);
        Assert.False(locked.CanAttachPolicy);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.AttachPolicyToCycleAsync(world.CycleId, secondPolicy.VersionId));
        Assert.Equal(EvaluationCycleAggregationPolicyService.PublishedResultsMessage, refused.Message);

        var publishedReady = await _workspace.LoadCycleReadinessAsync(world.CycleId);
        var publishedRow = Assert.Single(publishedReady.Employees, item => item.EmployeeId == world.EmployeeId);
        Assert.Equal(80.5m, publishedRow.PublishedScore);
        Assert.Contains("منتشرشده", publishedRow.StatusLabel);

        var breakdown = await _workspace.LoadHrBreakdownAsync(world.CycleId, world.EmployeeId);
        Assert.Equal(80.5m, breakdown.TotalScore);
        Assert.Equal(EvaluationAggregateStatuses.Published, breakdown.Status);
        Assert.NotEmpty(breakdown.Sources);
        Assert.NotEmpty(breakdown.EffectiveWeights);
        Assert.DoesNotContain("BreakdownJson", breakdown.GetType().GetProperties().Select(item => item.Name));
    }

    [Fact]
    public async Task Breakdown_ShowsOpenAppealWarningAndExcludedAttemptReason()
    {
        var world = await SeedWorldAsync(attach: true, cycleStatus: EvaluationCycleStatuses.Active);
        await AddAttemptAsync(world, EvaluationTypes.Self, 60, evaluator: world.EmployeeId);

        var draft = await _workspace.ComputeAggregateAsync(world.CycleId, world.EmployeeId);
        var excluded = Assert.Single(draft.Components, item => !item.Included && item.EvaluationType == EvaluationTypes.Self);
        Assert.Equal(EvaluationAggregationCalculator.ReplacedByNewerCode, excluded.ReasonCode);

        var includedAttempt = draft.Components.First(item => item.Included).AttemptId;
        await using (var db = _store.Open())
        {
            db.AssessmentAppeals.Add(new AssessmentAppeal
            {
                EmployeeId = world.EmployeeId,
                AttemptId = includedAttempt,
                Reason = "اعتراض آزمون",
                Status = AppealStatuses.Submitted,
                SubmittedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var recomputed = await _workspace.ComputeAggregateAsync(world.CycleId, world.EmployeeId);
        var breakdown = await _workspace.LoadHrBreakdownAsync(world.CycleId, world.EmployeeId);
        Assert.True(breakdown.HasOpenAppeal);
        Assert.Equal(EvaluationAggregationLabels.OpenAppealLabel, breakdown.OpenAppealNotice);
        Assert.Contains(breakdown.ExcludedAttempts, item =>
            item.ReasonCode == EvaluationAggregationCalculator.ReplacedByNewerCode
            && item.ReasonLabel == EvaluationAggregationCalculator.ReplacedByNewerLabel);

        var published = await _workspace.PublishAggregateAsync(recomputed.AggregateId);
        Assert.Contains(EvaluationAggregationLabels.OpenAppealCode, published.WarningCodes);
        Assert.Contains(EvaluationAggregationLabels.OpenAppealLabel, published.WarningLabels);

        var afterPublish = await _workspace.LoadHrBreakdownAsync(world.CycleId, world.EmployeeId);
        Assert.True(afterPublish.HasOpenAppeal);
        Assert.Contains(EvaluationAggregationLabels.OpenAppealLabel, afterPublish.WarningLabels);

        var ready = await _workspace.LoadCycleReadinessAsync(world.CycleId);
        var row = Assert.Single(ready.Employees, item => item.EmployeeId == world.EmployeeId);
        Assert.True(row.HasOpenAppeal);
        Assert.Contains(EvaluationAggregationUiLabels.OpenAppeal, row.StatusLabel);
    }

    [Fact]
    public async Task ClosedCycle_RefusesPolicyChange_AndAdminCanOpenWorkspace()
    {
        var world = await SeedWorldAsync(attach: true, cycleStatus: EvaluationCycleStatuses.Active);
        await SetCycleStatusAsync(world.CycleId, EvaluationCycleStatuses.Closed);
        var closed = Assert.Single((await _workspace.LoadWorkspaceAsync()).Cycles, item => item.Id == world.CycleId);
        Assert.Equal("بسته‌شده", closed.StatusLabel);
        Assert.False(closed.CanAttachPolicy);
        Assert.Equal(EvaluationCycleAggregationPolicyService.ClosedCycleMessage, closed.AttachBlockedReason);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.AttachPolicyToCycleAsync(world.CycleId, null));
        Assert.Equal(EvaluationCycleAggregationPolicyService.ClosedCycleMessage, refused.Message);

        SignIn(AppRoles.Admin);
        var admin = await _workspace.LoadWorkspaceAsync();
        Assert.True(admin.CanManagePolicies);
        Assert.True(admin.CanComputeAndPublish);
    }

    private async Task<World> SeedWorldAsync(bool attach, string cycleStatus)
    {
        SignIn(AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync("آوا", "ارزیابی");
        var managerId = await SeedEmployeeAsync("مدیر", "مستقیم");
        var peers = new List<Guid>
        {
            await SeedEmployeeAsync("همتا", "یک"),
            await SeedEmployeeAsync("همتا", "دو"),
            await SeedEmployeeAsync("همتا", "سه")
        };
        var selfAssessment = await SeedAssessmentAsync("self-" + (++_seq));
        var managerAssessment = await SeedAssessmentAsync("mgr-" + _seq);
        var peerAssessment = await SeedAssessmentAsync("peer-" + _seq);

        var cycle = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CY-WS-" + _seq,
            Title = "چرخه تجمیع فضای کار",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });

        var policy = await _workspace.PublishPolicyVersionAsync(
            AggregationPolicyDraft.CreateStartingDraft("AGG-WORLD-" + _seq, "سیاست جهان " + _seq));
        if (attach)
            await _workspace.AttachPolicyToCycleAsync(cycle.Id, policy.VersionId);
        if (cycleStatus != EvaluationCycleStatuses.Planned)
            await SetCycleStatusAsync(cycle.Id, cycleStatus);

        await SeedSnapshotAsync(cycle.Id, employeeId);
        var world = new World(cycle.Id, employeeId, managerId, peers, policy.VersionId,
            selfAssessment, managerAssessment, peerAssessment);
        await AddAttemptAsync(world, EvaluationTypes.Self, 80, evaluator: employeeId);
        await AddAttemptAsync(world, EvaluationTypes.Manager, 90, evaluator: managerId);
        await AddAttemptAsync(world, EvaluationTypes.Peer, 70, evaluator: peers[0]);
        await AddAttemptAsync(world, EvaluationTypes.Peer, 60, evaluator: peers[1]);
        await AddAttemptAsync(world, EvaluationTypes.Peer, 65, evaluator: peers[2]);
        return world;
    }

    private async Task AddAttemptAsync(World world, string type, double score, Guid evaluator)
    {
        await using var db = _store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = type switch
            {
                EvaluationTypes.Manager => world.ManagerAssessmentId,
                EvaluationTypes.Peer => world.PeerAssessmentId,
                _ => world.SelfAssessmentId
            },
            EmployeeId = world.EmployeeId,
            Status = "Completed",
            StartedAt = new DateTime(2026, 6, 1),
            SubmittedAt = new DateTime(2026, 6, 15, 12, 0, 0),
            TotalScore = score,
            EvaluationType = type,
            EvaluationCycleId = world.CycleId,
            EvaluatorEmployeeId = evaluator
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedSnapshotAsync(Guid cycleId, Guid employeeId)
    {
        await using var db = _store.Open();
        var profile = new JobProfileVersion
        {
            Id = Guid.NewGuid(),
            JobProfileId = Guid.NewGuid(),
            VersionNumber = 1,
            Code = "JP-WS-" + (++_seq),
            Title = "شغل",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 1,
            PublishedAt = DateTime.UtcNow,
            PublishedBy = "test"
        };
        db.JobProfiles.Add(new JobProfile
        {
            Id = profile.JobProfileId,
            Code = profile.Code,
            Title = profile.Title,
            JobFamily = profile.JobFamily,
            CareerTrack = profile.CareerTrack,
            Level = profile.Level,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.JobProfileVersions.Add(profile);
        var snapshot = new EvaluationCycleSnapshot
        {
            Id = Guid.NewGuid(),
            EvaluationCycleId = cycleId,
            TakenAt = DateTime.UtcNow,
            TakenBy = "test"
        };
        db.EvaluationCycleSnapshots.Add(snapshot);
        db.EvaluationCycleEmployeeSnapshots.Add(new EvaluationCycleEmployeeSnapshot
        {
            Id = Guid.NewGuid(),
            CycleSnapshotId = snapshot.Id,
            EmployeeId = employeeId,
            JobProfileVersionId = profile.Id
        });
        await db.SaveChangesAsync();
    }

    private async Task SetCycleStatusAsync(Guid cycleId, string status)
    {
        await using var db = _store.Open();
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == cycleId);
        cycle.Status = status;
        cycle.IsActive = status != EvaluationCycleStatuses.Closed;
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedEmployeeAsync(string first, string last)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (3400000000 + n).ToString("0000000000"),
            "agg-ws-" + n + "@example.com");
        employee.FirstName = first;
        employee.LastName = last;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        var assessment = new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = code,
            Title = code,
            Category = "عملکرد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            EvaluationAxis = EvaluationAxes.Performance,
            IsActive = true,
            Version = 1,
            Status = AssessmentStatuses.Published
        };
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.AssessmentId;
    }

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private sealed record World(
        Guid CycleId,
        Guid EmployeeId,
        Guid ManagerId,
        IReadOnlyList<Guid> PeerIds,
        Guid PolicyVersionId,
        Guid SelfAssessmentId,
        Guid ManagerAssessmentId,
        Guid PeerAssessmentId);
}
