using System.Text.Json;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Compute, publish, attach, audience reads, and readiness. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationAggregationServiceTests : IAsyncLifetime
{
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";
    private const string PermissionDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";

    private SqlitePersonnelStore _store = null!;
    private AggregationPolicyService _policies = null!;
    private EvaluationCycleAggregationPolicyService _attach = null!;
    private EvaluationAggregationService _aggregation = null!;
    private EvaluationCycleService _cycles = null!;
    private EvaluationCycleEventReader _history = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _policies = new AggregationPolicyService(factory);
        _attach = new EvaluationCycleAggregationPolicyService(factory);
        _aggregation = new EvaluationAggregationService(factory);
        _cycles = new EvaluationCycleService(factory);
        _history = new EvaluationCycleEventReader(factory);
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EvaluationCycleAggregationCoordinator.AfterLockProbe = null;
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task ComputePublishAndRead_SelfManagerThreePeers()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.Equal(EvaluationAggregateStatuses.Draft, draft.Status);
        Assert.Equal(80.5m, draft.TotalScore);
        Assert.NotNull(draft.JobProfileVersionId);

        var published = await _aggregation.PublishAsync(draft.AggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Published, published.Aggregate.Status);
        Assert.Equal(draft.AggregateId, published.Aggregate.AggregateId);

        var hr = Assert.IsType<EvaluationAggregateHrView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(80.5m, hr.TotalScore);
        Assert.Equal(3, hr.Sources.Count);
        Assert.NotEmpty(hr.Components);
        Assert.False(hr.SourceChangedSincePublish);

        SignIn(AppRoles.Employee, world.EmployeeId);
        var employee = Assert.IsType<EvaluationAggregateEmployeeView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(80.5m, employee.TotalScore);
        Assert.NotNull(employee.Sources);
        Assert.Equal(3, employee.Sources!.Count);
        Assert.Null(employee.DetailsHiddenNote);

        SignIn(AppRoles.DepartmentManager);
        var manager = Assert.IsType<EvaluationAggregateManagerView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(80.5m, manager.TotalScore);
        Assert.Equal(3, manager.Sources.Count);
        Assert.DoesNotContain("ValidResponseCount", JsonSerializer.Serialize(manager), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EmployeeAndSelfHr_HidePeerDetails_WhenFewerThanThreePeers(int peerCount)
    {
        var world = await SeedWorldAsync(peerCount, minPeers: 1, confirmLowPeers: true);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        await _aggregation.PublishAsync(draft.AggregateId);

        SignIn(AppRoles.Employee, world.EmployeeId);
        var employee = Assert.IsType<EvaluationAggregateEmployeeView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.NotNull(employee.TotalScore);
        Assert.Null(employee.Sources);
        Assert.Equal(EvaluationAggregationService.FewPeersNote, employee.DetailsHiddenNote);

        SignIn(AppRoles.Hr, world.EmployeeId);
        var selfHr = Assert.IsType<EvaluationAggregateEmployeeView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.Null(selfHr.Sources);
        Assert.Equal(EvaluationAggregationService.FewPeersNote, selfHr.DetailsHiddenNote);
    }

    [Fact]
    public async Task TwoPeers_SelfManager_HidesDetails_ThreePeersShowsThem()
    {
        var two = await SeedWorldAsync(peerCount: 2, minPeers: 2, confirmLowPeers: true);
        var draft = await _aggregation.ComputeAsync(two.CycleId, two.EmployeeId);
        await _aggregation.PublishAsync(draft.AggregateId);
        SignIn(AppRoles.Employee, two.EmployeeId);
        var hidden = Assert.IsType<EvaluationAggregateEmployeeView>(
            await _aggregation.GetPublishedAsync(two.CycleId, two.EmployeeId));
        Assert.Null(hidden.Sources);

        SignIn(AppRoles.Hr);
        var three = await SeedWorldAsync(peerCount: 3, minPeers: 3, codeSuffix: "B");
        var draft3 = await _aggregation.ComputeAsync(three.CycleId, three.EmployeeId);
        await _aggregation.PublishAsync(draft3.AggregateId);
        SignIn(AppRoles.Employee, three.EmployeeId);
        var shown = Assert.IsType<EvaluationAggregateEmployeeView>(
            await _aggregation.GetPublishedAsync(three.CycleId, three.EmployeeId));
        Assert.NotNull(shown.Sources);
    }

    [Fact]
    public async Task SelfRecorderRules_AndSpecificMissingMessage()
    {
        var world = await SeedWorldAsync(peerCount: 0, minPeers: 0, includePeer: false, selfOnly: true);
        await using (var db = _store.Open())
        {
            var attempts = await db.AssessmentAttempts.Where(item => item.EmployeeId == world.EmployeeId).ToListAsync();
            db.AssessmentAttempts.RemoveRange(attempts);
            await db.SaveChangesAsync();
        }

        var ownAccount = await SeedAccountAsync("self-own", AppRoles.Employee, world.EmployeeId);
        await AddAttemptAsync(world, EvaluationTypes.Self, 80, evaluator: null, recorder: ownAccount);
        var own = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.Equal(80m, own.TotalScore);

        await MarkSelfAttemptsUnknownAsync(world);
        var hrAccount = await SeedAccountAsync("hr-self", AppRoles.Hr, employeeId: null);
        await AddAttemptAsync(world, EvaluationTypes.Self, 70, evaluator: world.ManagerId, recorder: hrAccount);
        var byOther = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.Null(byOther.TotalScore);
        Assert.Contains(EvaluationAggregationCalculator.SelfEnteredBySomeoneElseCode,
            byOther.Sources.Single(item => item.EvaluationType == EvaluationTypes.Self).MissingReasonCodes);

        await MarkSelfAttemptsUnknownAsync(world);
        await AddAttemptAsync(world, EvaluationTypes.Self, 60, evaluator: null, recorder: null);
        var old = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.Null(old.TotalScore);
        Assert.Contains(EvaluationAggregationCalculator.SelfNoRecordedAssessorLabel,
            old.Sources.Single(item => item.EvaluationType == EvaluationTypes.Self).MissingReasonLabels);
        var publish = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _aggregation.PublishAsync(old.AggregateId));
        Assert.Contains(EvaluationAggregationCalculator.SelfNoRecordedAssessorLabel, publish.Message);

        await AddAttemptAsync(world, EvaluationTypes.Self, 88, evaluator: world.EmployeeId, recorder: hrAccount);
        var genuine = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.Equal(88m, genuine.TotalScore);
        Assert.DoesNotContain(EvaluationAggregationCalculator.SelfNoRecordedAssessorCode, genuine.WarningCodes);
    }

    [Fact]
    public async Task Redistribute_WarnsWhenSelfHasNoRecordedAssessor()
    {
        var world = await SeedWorldAsync(peerCount: 0, minPeers: 0, includePeer: false, redistribute: true);
        await MarkSelfAttemptsUnknownAsync(world);
        await AddAttemptAsync(world, EvaluationTypes.Self, 80, evaluator: null, recorder: null);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.NotNull(draft.TotalScore);
        Assert.Contains(EvaluationAggregationCalculator.SelfNoRecordedAssessorCode, draft.WarningCodes);
    }

    [Fact]
    public async Task Publish_RefusesAfterInputChange_AndAppealsDoNotRewritePublished()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        await using (var db = _store.Open())
        {
            var attempt = await db.AssessmentAttempts.FirstAsync(item =>
                item.EmployeeId == world.EmployeeId && item.EvaluationType == EvaluationTypes.Manager);
            attempt.TotalScore = 10;
            await db.SaveChangesAsync();
        }

        var changed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _aggregation.PublishAsync(draft.AggregateId));
        Assert.Equal(EvaluationAggregationService.InputsChangedMessage, changed.Message);

        var fresh = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var published = await _aggregation.PublishAsync(fresh.AggregateId);
        var publishedScore = published.Aggregate.TotalScore;
        Guid includedAttempt;
        await using (var db = _store.Open())
        {
            includedAttempt = published.Aggregate.Components.First(item => item.Included).AttemptId;
            db.AssessmentAppeals.Add(new AssessmentAppeal
            {
                EmployeeId = world.EmployeeId,
                AttemptId = includedAttempt,
                Reason = "اعتراض",
                Status = AppealStatuses.Submitted,
                SubmittedAt = DateTime.UtcNow
            });
            var attempt = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == includedAttempt);
            attempt.TotalScore = 1;
            await db.SaveChangesAsync();
        }

        await using (var db = _store.Open())
        {
            var row = await db.EvaluationAggregates.SingleAsync(item => item.Id == published.Aggregate.AggregateId);
            Assert.Equal(EvaluationAggregateStatuses.Published, row.Status);
            Assert.Equal((double)publishedScore!, row.Score);
        }

        var hr = Assert.IsType<EvaluationAggregateHrView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.True(hr.SourceChangedSincePublish);
        Assert.Equal(publishedScore, hr.TotalScore);
    }

    [Fact]
    public async Task Attach_EachStatus_AndHistoryShowsSameStatusReason()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3, attach: false, cycleStatus: EvaluationCycleStatuses.Planned);
        await _attach.SetAsync(world.CycleId, world.PolicyVersionId);
        await _attach.SetAsync(world.CycleId, world.PolicyVersionId);
        await using (var db = _store.Open())
        {
            Assert.Equal(world.PolicyVersionId, (await db.EvaluationCycles.SingleAsync(item => item.Id == world.CycleId)).AggregationPolicyVersionId);
            Assert.Equal(1, await db.EvaluationCycleEvents.CountAsync(item =>
                item.EvaluationCycleId == world.CycleId && item.FromStatus == item.ToStatus && item.Reason != null));
        }

        var history = await _history.LoadHistoryAsync(world.CycleId);
        var attachEvent = Assert.Single(history.Events, item => item.Reason != null);
        Assert.Equal(attachEvent.FromStatus, attachEvent.ToStatus);
        Assert.Contains("سیاست تجمیع چرخه", attachEvent.ReasonLabel);
        Assert.Contains("←", attachEvent.TransitionLabel);

        await SetCycleStatusAsync(world.CycleId, EvaluationCycleStatuses.Active);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        await _aggregation.PublishAsync(draft.AggregateId);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _attach.SetAsync(world.CycleId, null));
        Assert.Equal(EvaluationCycleAggregationPolicyService.PublishedResultsMessage, refused.Message);

        await SetCycleStatusAsync(world.CycleId, EvaluationCycleStatuses.Closed);
        var closed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _attach.SetAsync(world.CycleId, null));
        Assert.Equal(EvaluationCycleAggregationPolicyService.ClosedCycleMessage, closed.Message);
    }

    [Fact]
    public async Task Attach_ActiveWithoutPublish_SupersedesDrafts()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var other = await PublishPolicyAsync("AGG-OTHER", minPeers: 3);
        await _attach.SetAsync(world.CycleId, other);
        await using var db = _store.Open();
        Assert.Equal(EvaluationAggregateStatuses.Superseded,
            (await db.EvaluationAggregates.SingleAsync(item => item.Id == draft.AggregateId)).Status);
        Assert.Equal(other, (await db.EvaluationCycles.SingleAsync(item => item.Id == world.CycleId)).AggregationPolicyVersionId);
    }

    [Fact]
    public async Task ComputeTwice_SupersedesEarlierDraft_AndPublishChains()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var first = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var second = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.NotEqual(first.AggregateId, second.AggregateId);
        await using (var db = _store.Open())
        {
            Assert.Equal(EvaluationAggregateStatuses.Superseded,
                (await db.EvaluationAggregates.SingleAsync(item => item.Id == first.AggregateId)).Status);
        }

        var published = await _aggregation.PublishAsync(second.AggregateId);
        await using (var db = _store.Open())
        {
            var manager = await db.AssessmentAttempts.FirstAsync(item =>
                item.EmployeeId == world.EmployeeId && item.EvaluationType == EvaluationTypes.Manager);
            manager.TotalScore = 100;
            await db.SaveChangesAsync();
        }

        var third = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var republished = await _aggregation.PublishAsync(third.AggregateId);
        Assert.Equal(published.Aggregate.AggregateId, republished.Aggregate.PreviousAggregateId);
        await using var fresh = _store.Open();
        Assert.Equal(1, await fresh.EvaluationAggregates.CountAsync(item =>
            item.EmployeeId == world.EmployeeId && item.Status == EvaluationAggregateStatuses.Published));
        Assert.Equal(EvaluationAggregateStatuses.Superseded,
            (await fresh.EvaluationAggregates.SingleAsync(item => item.Id == published.Aggregate.AggregateId)).Status);
    }

    [Fact]
    public async Task Compute_RefusesPlannedMissingPolicyDeletedEmployeeAndBlankTypeStaysOutOfComponents()
    {
        var planned = await SeedWorldAsync(peerCount: 3, minPeers: 3, cycleStatus: EvaluationCycleStatuses.Planned);
        var plannedError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _aggregation.ComputeAsync(planned.CycleId, planned.EmployeeId));
        Assert.Equal(EvaluationAggregationService.PlannedComputeMessage, plannedError.Message);

        var noPolicy = await SeedWorldAsync(peerCount: 3, minPeers: 3, attach: false);
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _aggregation.ComputeAsync(noPolicy.CycleId, noPolicy.EmployeeId));
        Assert.Equal(EvaluationAggregationService.NoPolicyMessage, missing.Message);

        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        await using (var db = _store.Open())
        {
            var employee = await db.Employees.SingleAsync(item => item.EmployeeId == world.EmployeeId);
            employee.IsDeleted = true;
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                AssessmentId = world.SelfAssessmentId,
                EmployeeId = world.EmployeeId,
                Status = "Completed",
                StartedAt = DateTime.UtcNow,
                SubmittedAt = new DateTime(2026, 6, 10),
                TotalScore = 50,
                EvaluationType = "",
                EvaluationCycleId = world.CycleId,
                EvaluatorEmployeeId = world.EmployeeId
            });
            await db.SaveChangesAsync();
        }

        var deleted = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _aggregation.ComputeAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(EvaluationAggregationService.MissingEmployeeMessage, deleted.Message);

        await using (var db = _store.Open())
        {
            var employee = await db.Employees.SingleAsync(item => item.EmployeeId == world.EmployeeId);
            employee.IsDeleted = false;
            await db.SaveChangesAsync();
        }

        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.Contains(draft.Components, item => item.ReasonCode == EvaluationAggregationCalculator.BlankTypeCode);
        await using var fresh = _store.Open();
        Assert.DoesNotContain(await fresh.EvaluationAggregateComponents.Where(item => item.AggregateId == draft.AggregateId).ToListAsync(),
            item => string.IsNullOrWhiteSpace(item.EvaluationType));
        var json = await fresh.EvaluationAggregates.Where(item => item.Id == draft.AggregateId).Select(item => item.BreakdownJson).SingleAsync();
        Assert.DoesNotContain(world.ManagerId.ToString(), json, StringComparison.OrdinalIgnoreCase);
        foreach (var peer in world.PeerIds)
            Assert.DoesNotContain(peer.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("RecordedBy", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FailedSave_LeavesNothingHalfWritten()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var failing = new EvaluationAggregationService(_store.Factory(new FailOnceSaveChangesInterceptor()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failing.ComputeAsync(world.CycleId, world.EmployeeId));
        await using var db = _store.Open();
        Assert.Equal(0, await db.EvaluationAggregates.CountAsync());
        Assert.Equal(0, await db.EvaluationAggregateComponents.CountAsync());
        Assert.Equal(0, await db.EvaluationSourceResults.CountAsync());
    }

    [Fact]
    public async Task Readiness_AgreesWithCompute_WritesNothing_OmitsCaller_AndRefusesOthers()
    {
        var world = await SeedWorldAsync(peerCount: 1, minPeers: 3);
        var other = await SeedEmployeeAsync("دیگر", "کارمند");
        await AddAttemptAsync(world, EvaluationTypes.Self, 40, evaluator: other, recorder: null, employeeId: other);

        var before = await CountAggregateRowsAsync();
        var readiness = await _aggregation.GetReadinessAsync(world.CycleId);
        Assert.Equal(before, await CountAggregateRowsAsync());
        Assert.Contains(readiness.Employees, item => item.EmployeeId == world.EmployeeId);
        var computed = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var row = readiness.Employees.Single(item => item.EmployeeId == world.EmployeeId);
        Assert.Equal(computed.TotalScore != null, row.TotalPossible);
        Assert.Contains(row.ReasonCodes, code => code.Contains(EvaluationAggregationCalculator.MissingPeerMinimumCode));
        var json = JsonSerializer.Serialize(readiness);
        Assert.DoesNotContain(world.ManagerId.ToString(), json, StringComparison.OrdinalIgnoreCase);
        foreach (var component in computed.Components)
            Assert.DoesNotContain(component.AttemptId.ToString(), json, StringComparison.OrdinalIgnoreCase);

        var hrEmployee = world.EmployeeId;
        await LinkAccountEmployeeAsync("hr", hrEmployee);
        SignIn(AppRoles.Hr, hrEmployee);
        var omitted = await _aggregation.GetReadinessAsync(world.CycleId);
        Assert.True(omitted.OwnRowOmitted);
        Assert.DoesNotContain(omitted.Employees, item => item.EmployeeId == hrEmployee);

        SignIn(AppRoles.DepartmentManager);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.GetReadinessAsync(world.CycleId));
        Assert.Equal(EvaluationAggregationService.RoleDeniedMessage, denied.Message);
    }

    [Theory]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Employee)]
    [InlineData(AppRoles.Viewer)]
    public async Task NonHr_CannotComputePublishAttachOrReadiness(string role)
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        SignIn(role, world.EmployeeId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.ComputeAsync(world.CycleId, world.EmployeeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _attach.SetAsync(world.CycleId, world.PolicyVersionId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.GetReadinessAsync(world.CycleId));
    }

    [Fact]
    public async Task SignedOut_IsRejected_ForEachWriteAndRead()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        AuthSession.SignOut();
        var compute = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.ComputeAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(SignInRequired, compute.Message);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _attach.SetAsync(world.CycleId, null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.GetReadinessAsync(world.CycleId));
    }

    [Fact]
    public async Task Viewer_CannotReadAnotherEmployeesPublishedResult()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        await _aggregation.PublishAsync(draft.AggregateId);
        SignIn(AppRoles.Viewer);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(EvaluationAggregationService.ReadDeniedMessage, denied.Message);

        SignIn(AppRoles.Employee, world.EmployeeId);
        var other = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.GetPublishedAsync(world.CycleId, world.ManagerId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, other.Message);
    }

    [Fact]
    public async Task LiveSession_LoweredRole_IsRefused()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var userId = await SeedAccountAsync("hr-live", AppRoles.Hr, employeeId: null);
        await EnsurePermissionSchemaAsync();
        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "hr-live",
            DisplayName = "hr-live",
            Roles = new[] { AppRoles.Hr }
        });
        await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);

        await using (var db = _store.Open())
        {
            var link = await db.UserRoles.SingleAsync(item => item.AppUserId == userId);
            var viewer = await db.Roles.SingleAsync(item => item.Name == AppRoles.Viewer);
            db.UserRoles.Remove(link);
            await db.SaveChangesAsync();
            db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = viewer.RoleId });
            await db.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.ComputeAsync(world.CycleId, world.EmployeeId));
    }

    [Fact]
    public async Task HrWithoutPermission_IsRejected()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        PermissionRuntime.Replace(
            Guid.Empty,
            PermissionKeys.All.Where(key => key != PermissionKeys.CareerDevelopmentWrite),
            lastAdminSafety: false);
        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.ComputeAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(PermissionDenied, error.Message);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task HrRead_RestoresPersianLabels_ForSelfProblems(bool redistribute, bool enteredBySomeoneElse)
    {
        var world = await SeedWorldAsync(
            peerCount: 0,
            minPeers: 0,
            includePeer: false,
            redistribute: redistribute);
        await MarkSelfAttemptsUnknownAsync(world);
        if (enteredBySomeoneElse)
            await AddAttemptAsync(world, EvaluationTypes.Self, 70, evaluator: world.ManagerId, recorder: null);
        else
            await AddAttemptAsync(world, EvaluationTypes.Self, 70, evaluator: null, recorder: null);

        var computed = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var read = Assert.IsType<EvaluationAggregateHrView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(computed.AggregateId, read.CurrentDraft?.AggregateId ?? read.AggregateId);
        var draft = read.Status == EvaluationAggregateStatuses.Draft ? read : read.CurrentDraft!;
        Assert.Equal(
            computed.Sources.SelectMany(item => item.MissingReasonLabels).ToArray(),
            draft.Sources.SelectMany(item => item.MissingReasonLabels).ToArray());
        Assert.Equal(
            computed.Components.Select(item => item.ReasonLabel).ToArray(),
            draft.Components.Select(item => item.ReasonLabel).ToArray());
        Assert.Equal(computed.WarningLabels, draft.WarningLabels);
        Assert.All(draft.Sources.SelectMany(item => item.MissingReasonLabels), label => Assert.False(string.IsNullOrWhiteSpace(label)));
        Assert.DoesNotContain(draft.Sources.SelectMany(item => item.MissingReasonCodes), code =>
            draft.Sources.SelectMany(item => item.MissingReasonLabels).Contains(code));
        if (enteredBySomeoneElse)
            Assert.Contains(EvaluationAggregationCalculator.SelfEnteredBySomeoneElseLabel, draft.Sources.SelectMany(item => item.MissingReasonLabels).Concat(draft.WarningLabels));
        else
            Assert.Contains(EvaluationAggregationCalculator.SelfNoRecordedAssessorLabel, draft.Sources.SelectMany(item => item.MissingReasonLabels).Concat(draft.WarningLabels));
    }

    [Fact]
    public async Task Publish_OpenAppealAfterCompute_WarnsAndRecords_ResolvedAppealDoesNotWarn_ScoreChangeStillRefuses()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var attemptId = draft.Components.First(item => item.Included).AttemptId;
        int appealId;
        await using (var db = _store.Open())
        {
            var appeal = new AssessmentAppeal
            {
                EmployeeId = world.EmployeeId,
                AttemptId = attemptId,
                Reason = "اعتراض",
                Status = AppealStatuses.Submitted,
                SubmittedAt = DateTime.UtcNow
            };
            db.AssessmentAppeals.Add(appeal);
            await db.SaveChangesAsync();
            appealId = appeal.Id;
        }

        var published = await _aggregation.PublishAsync(draft.AggregateId);
        Assert.Contains(EvaluationAggregationLabels.OpenAppealCode, published.WarningCodes);
        Assert.Contains(EvaluationAggregationLabels.OpenAppealLabel, published.WarningLabels);
        Assert.Contains(attemptId, published.Aggregate.OpenAppealAttemptIds);

        var secondWorld = await SeedWorldAsync(peerCount: 3, minPeers: 3, codeSuffix: "R");
        var secondDraft = await _aggregation.ComputeAsync(secondWorld.CycleId, secondWorld.EmployeeId);
        var secondAttempt = secondDraft.Components.First(item => item.Included).AttemptId;
        await using (var db = _store.Open())
        {
            db.AssessmentAppeals.Add(new AssessmentAppeal
            {
                EmployeeId = secondWorld.EmployeeId,
                AttemptId = secondAttempt,
                Reason = "اعتراض",
                Status = AppealStatuses.Submitted,
                SubmittedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var recomputed = await _aggregation.ComputeAsync(secondWorld.CycleId, secondWorld.EmployeeId);
        await using (var db = _store.Open())
        {
            var appeal = await db.AssessmentAppeals.SingleAsync(item => item.AttemptId == secondAttempt);
            appeal.Status = AppealStatuses.Rejected;
            await db.SaveChangesAsync();
        }

        var resolved = await _aggregation.PublishAsync(recomputed.AggregateId);
        Assert.DoesNotContain(EvaluationAggregationLabels.OpenAppealCode, resolved.WarningCodes);

        var third = await SeedWorldAsync(peerCount: 3, minPeers: 3, codeSuffix: "S");
        var thirdDraft = await _aggregation.ComputeAsync(third.CycleId, third.EmployeeId);
        await using (var db = _store.Open())
        {
            var attempt = await db.AssessmentAttempts.FirstAsync(item =>
                item.EmployeeId == third.EmployeeId && item.EvaluationType == EvaluationTypes.Manager);
            attempt.TotalScore = 11;
            await db.SaveChangesAsync();
        }

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _aggregation.PublishAsync(thirdDraft.AggregateId));
        Assert.Equal(EvaluationAggregationService.InputsChangedMessage, refused.Message);
        _ = appealId;
    }

    [Fact]
    public async Task Readiness_OmitsCallerInBothStates_AndUsesPersianSourceNames()
    {
        var problem = await SeedWorldAsync(peerCount: 1, minPeers: 3);
        var healthy = await SeedWorldAsync(peerCount: 3, minPeers: 3, codeSuffix: "H");
        await LinkAccountEmployeeAsync("hr", problem.EmployeeId);
        SignIn(AppRoles.Hr, problem.EmployeeId);
        var problemReady = await _aggregation.GetReadinessAsync(problem.CycleId);
        Assert.True(problemReady.OwnRowOmitted);
        Assert.DoesNotContain(problemReady.Employees, item => item.EmployeeId == problem.EmployeeId);

        SignIn(AppRoles.Hr);
        var listed = await _aggregation.GetReadinessAsync(problem.CycleId);
        var row = Assert.Single(listed.Employees, item => item.EmployeeId == problem.EmployeeId);
        Assert.Contains(row.ReasonLabels, label => label.StartsWith(AssessmentNonResponseUi.PeerLabel, StringComparison.Ordinal));
        Assert.DoesNotContain(row.ReasonLabels, label => label.Contains("Peer", StringComparison.Ordinal));
        Assert.DoesNotContain(row.ReasonLabels, label => label.Contains("Self", StringComparison.Ordinal));

        await LinkAccountEmployeeAsync("hr", healthy.EmployeeId);
        SignIn(AppRoles.Hr, healthy.EmployeeId);
        var healthyReady = await _aggregation.GetReadinessAsync(healthy.CycleId);
        Assert.True(healthyReady.OwnRowOmitted);
        Assert.DoesNotContain(healthyReady.Employees, item => item.EmployeeId == healthy.EmployeeId);
    }

    [Fact]
    public async Task SelfPublish_OtherHrWithoutEmployeesRead_IsRefused_AndStaysDraft()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var selfHr = await SeedAccountAsync("hr-self-read", AppRoles.Hr, world.EmployeeId);
        var otherHr = await SeedAccountAsync("hr-other-read", AppRoles.Hr, employeeId: null);
        await DenyPermissionAsync(otherHr, PermissionKeys.EmployeesRead);
        SignInAccount(selfHr, "hr-self-read", AppRoles.Hr, world.EmployeeId);

        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _aggregation.PublishAsync(draft.AggregateId));
        Assert.Equal(EvaluationAggregationService.SelfPublishDeniedMessage, error.Message);

        await using var db = _store.Open();
        Assert.Equal(EvaluationAggregateStatuses.Draft,
            (await db.EvaluationAggregates.SingleAsync(item => item.Id == draft.AggregateId)).Status);
    }

    [Fact]
    public async Task SelfPublish_OtherHrWithoutAssessmentsWrite_IsRefused_AndThatAccountCanPublish()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var selfHr = await SeedAccountAsync("hr-self-assess", AppRoles.Hr, world.EmployeeId);
        var otherHr = await SeedAccountAsync("hr-other-assess", AppRoles.Hr, employeeId: null);
        await DenyPermissionAsync(otherHr, PermissionKeys.AssessmentsWrite);
        SignInAccount(selfHr, "hr-self-assess", AppRoles.Hr, world.EmployeeId);

        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _aggregation.PublishAsync(draft.AggregateId));
        Assert.Equal(EvaluationAggregationService.SelfPublishDeniedMessage, error.Message);

        SignInAccount(otherHr, "hr-other-assess", AppRoles.Hr, employeeId: null);
        var published = await _aggregation.PublishAsync(draft.AggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Published, published.Aggregate.Status);
        Assert.Null(published.Notice);
    }

    [Fact]
    public async Task SelfPublish_InactiveOrSameEmployeeHr_DoesNotCount()
    {
        var inactiveWorld = await SeedWorldAsync(peerCount: 3, minPeers: 3, codeSuffix: "I");
        var inactiveSelf = await SeedAccountAsync("hr-self-inact", AppRoles.Hr, inactiveWorld.EmployeeId);
        var inactiveOther = await SeedAccountAsync("hr-other-inact", AppRoles.Hr, employeeId: null);
        await using (var db = _store.Open())
        {
            var user = await db.AppUsers.SingleAsync(item => item.AppUserId == inactiveOther);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        SignInAccount(inactiveSelf, "hr-self-inact", AppRoles.Hr, inactiveWorld.EmployeeId);
        var inactiveDraft = await _aggregation.ComputeAsync(inactiveWorld.CycleId, inactiveWorld.EmployeeId);
        var inactivePublished = await _aggregation.PublishAsync(inactiveDraft.AggregateId);
        Assert.Equal(EvaluationAggregationService.SelfPublishNotice, inactivePublished.Notice);

        await using (var db = _store.Open())
        {
            foreach (var user in await db.AppUsers.ToListAsync())
                user.IsActive = false;
            await db.SaveChangesAsync();
        }

        var linkedWorld = await SeedWorldAsync(peerCount: 3, minPeers: 3, codeSuffix: "L");
        var linkedSelf = await SeedAccountAsync("hr-self-link", AppRoles.Hr, linkedWorld.EmployeeId);
        await SeedAccountAsync("hr-other-link", AppRoles.Hr, linkedWorld.EmployeeId);
        SignInAccount(linkedSelf, "hr-self-link", AppRoles.Hr, linkedWorld.EmployeeId);
        var linkedDraft = await _aggregation.ComputeAsync(linkedWorld.CycleId, linkedWorld.EmployeeId);
        var linkedPublished = await _aggregation.PublishAsync(linkedDraft.AggregateId);
        Assert.Equal(EvaluationAggregationService.SelfPublishNotice, linkedPublished.Notice);
    }

    [Fact]
    public async Task DepartmentManagerView_HidesPeerIdentityAndAttemptIds()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        await _aggregation.PublishAsync(draft.AggregateId);
        await using (var db = _store.Open())
        {
            db.AssessmentAppeals.Add(new AssessmentAppeal
            {
                EmployeeId = world.EmployeeId,
                AttemptId = draft.Components.First(item => item.Included).AttemptId,
                Reason = "اعتراض",
                Status = AppealStatuses.Submitted,
                SubmittedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        SignIn(AppRoles.DepartmentManager);
        var manager = Assert.IsType<EvaluationAggregateManagerView>(
            await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
        var json = JsonSerializer.Serialize(manager);
        Assert.DoesNotContain("همتا", json, StringComparison.Ordinal);
        foreach (var peerId in world.PeerIds)
            Assert.DoesNotContain(peerId.ToString(), json, StringComparison.OrdinalIgnoreCase);
        foreach (var component in draft.Components)
            Assert.DoesNotContain(component.AttemptId.ToString(), json, StringComparison.OrdinalIgnoreCase);

        var compute = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.ComputeAsync(world.CycleId, world.EmployeeId));
        var publish = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.PublishAsync(draft.AggregateId));
        var readiness = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _aggregation.GetReadinessAsync(world.CycleId));
        foreach (var message in new[] { compute.Message, publish.Message, readiness.Message })
        {
            Assert.DoesNotContain("همتا", message, StringComparison.Ordinal);
            foreach (var peerId in world.PeerIds)
                Assert.DoesNotContain(peerId.ToString(), message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task SelfPublish_OtherHrWithoutCareerWrite_DoesNotBlock()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var selfHr = await SeedAccountAsync("hr-self-pub", AppRoles.Hr, world.EmployeeId);
        var otherHr = await SeedAccountAsync("hr-other-pub", AppRoles.Hr, employeeId: null);
        await EnsurePermissionSchemaAsync();
        await using (var db = _store.Open())
        {
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                Id = Guid.NewGuid(),
                AppUserId = otherHr,
                PermissionKey = PermissionKeys.CareerDevelopmentWrite,
                Effect = PermissionOverrideEffects.Deny,
                UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        AuthSession.SignIn(new CurrentUser
        {
            UserId = selfHr,
            Username = "hr-self-pub",
            DisplayName = "hr-self-pub",
            EmployeeId = world.EmployeeId,
            Roles = new[] { AppRoles.Hr }
        });
        PermissionRuntime.Clear();
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var published = await _aggregation.PublishAsync(draft.AggregateId);
        Assert.Equal(EvaluationAggregationService.SelfPublishNotice, published.Notice);
    }

    [Fact]
    public async Task HardDelete_EmployeeWithComputedResult_IsRefused_AndRowsRemain()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        var storageRoot = Path.Combine(Path.GetTempPath(), "hr-agg-del-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        try
        {
            await using var db = _store.Open();
            var error = await Assert.ThrowsAsync<HR.Services.Data.EmployeeHardDeleteBlockedException>(() =>
                new HR.Services.Data.EmployeeService(db, storage: new HR.Services.Files.FileStorageService(storageRoot))
                    .HardDeleteAsync(world.EmployeeId));
            Assert.Contains("حذف دائمی", error.Message);
        }
        finally
        {
            try { Directory.Delete(storageRoot, recursive: true); } catch (IOException) { }
        }

        await using var fresh = _store.Open();
        Assert.True(await fresh.Employees.AnyAsync(item => item.EmployeeId == world.EmployeeId));
        Assert.True(await fresh.EvaluationAggregates.AnyAsync(item => item.Id == draft.AggregateId));
        Assert.True(await fresh.EvaluationAggregateComponents.AnyAsync(item => item.AggregateId == draft.AggregateId));
        Assert.True(await fresh.EvaluationSourceResults.AnyAsync(item =>
            item.EmployeeId == world.EmployeeId && item.EvaluationCycleId == world.CycleId));
        Assert.True(await fresh.AssessmentAttempts.AnyAsync(item => item.EmployeeId == world.EmployeeId));
    }

    [Fact]
    public async Task NothingPublished_IsNullForNonHr()
    {
        var world = await SeedWorldAsync(peerCount: 3, minPeers: 3);
        SignIn(AppRoles.Employee, world.EmployeeId);
        Assert.Null(await _aggregation.GetPublishedAsync(world.CycleId, world.EmployeeId));
    }

    private async Task<World> SeedWorldAsync(
        int peerCount,
        int minPeers,
        bool confirmLowPeers = false,
        bool includePeer = true,
        bool selfOnly = false,
        bool redistribute = false,
        bool attach = true,
        string cycleStatus = EvaluationCycleStatuses.Active,
        string codeSuffix = "")
    {
        SignIn(AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync("آوا", "ارزیابی" + codeSuffix);
        var managerId = await SeedEmployeeAsync("مدیر", "مستقیم" + codeSuffix);
        var peers = new List<Guid>();
        for (var i = 0; i < Math.Max(peerCount, 3); i++)
            peers.Add(await SeedEmployeeAsync("همتا", i + codeSuffix));

        var selfAssessment = await SeedAssessmentAsync("self-" + (++_seq) + codeSuffix);
        var managerAssessment = await SeedAssessmentAsync("mgr-" + _seq + codeSuffix);
        var peerAssessment = await SeedAssessmentAsync("peer-" + _seq + codeSuffix);

        var cycle = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CY-" + _seq + codeSuffix,
            Title = "چرخه تجمیع",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        if (cycleStatus != EvaluationCycleStatuses.Planned)
            await SetCycleStatusAsync(cycle.Id, cycleStatus);

        var draft = AggregationPolicyDraft.CreateStartingDraft("AGG-" + _seq + codeSuffix, "سیاست " + _seq);
        draft.MinPeerCount = includePeer ? minPeers : 0;
        draft.ConfirmLowPeerCount = confirmLowPeers || minPeers >= 3;
        if (redistribute)
            draft.MissingSourcePolicy = AggregationMissingSourcePolicies.Redistribute;
        if (!includePeer || selfOnly)
        {
            draft.Sources = selfOnly
                ? new[] { new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 100m } }
                : new[]
                {
                    new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 50m },
                    new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Manager, WeightPercent = 50m }
                };
            draft.MinPeerCount = 0;
        }

        var policy = await _policies.PublishVersionAsync(draft);
        if (attach)
            await _attach.SetAsync(cycle.Id, policy.VersionId);

        var profileId = await SeedSnapshotAsync(cycle.Id, employeeId);
        var world = new World(cycle.Id, employeeId, managerId, peers.Take(peerCount).ToList(), policy.VersionId,
            selfAssessment, managerAssessment, peerAssessment, profileId);

        await AddAttemptAsync(world, EvaluationTypes.Self, 80, evaluator: employeeId, assessmentId: selfAssessment);
        if (!selfOnly)
            await AddAttemptAsync(world, EvaluationTypes.Manager, 90, evaluator: managerId, assessmentId: managerAssessment);
        if (includePeer && !selfOnly)
        {
            var scores = new[] { 70d, 60d, 65d };
            for (var i = 0; i < peerCount; i++)
                await AddAttemptAsync(world, EvaluationTypes.Peer, scores[i], evaluator: peers[i], assessmentId: peerAssessment);
        }

        return world;
    }

    private async Task<Guid> PublishPolicyAsync(string code, int minPeers)
    {
        var draft = AggregationPolicyDraft.CreateStartingDraft(code, code);
        draft.MinPeerCount = minPeers;
        draft.ConfirmLowPeerCount = minPeers < 3;
        return (await _policies.PublishVersionAsync(draft)).VersionId;
    }

    private async Task AddAttemptAsync(
        World world,
        string type,
        double score,
        Guid? evaluator,
        Guid? recorder = null,
        Guid? assessmentId = null,
        Guid? employeeId = null)
    {
        await using var db = _store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId ?? type switch
            {
                EvaluationTypes.Manager => world.ManagerAssessmentId,
                EvaluationTypes.Peer => world.PeerAssessmentId,
                _ => world.SelfAssessmentId
            },
            EmployeeId = employeeId ?? world.EmployeeId,
            Status = "Completed",
            StartedAt = new DateTime(2026, 6, 1),
            SubmittedAt = new DateTime(2026, 6, 15, 12, 0, 0),
            TotalScore = score,
            EvaluationType = type,
            EvaluationCycleId = world.CycleId,
            EvaluatorEmployeeId = evaluator,
            RecordedByUserId = recorder
        });
        await db.SaveChangesAsync();
    }

    private async Task MarkSelfAttemptsUnknownAsync(World world)
    {
        await using var db = _store.Open();
        var rows = await db.AssessmentAttempts
            .Where(item => item.EmployeeId == world.EmployeeId && item.EvaluationType == EvaluationTypes.Self)
            .ToListAsync();
        foreach (var row in rows)
            row.EvaluationType = EvaluationTypes.TechnicalExam;
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedSnapshotAsync(Guid cycleId, Guid employeeId)
    {
        await using var db = _store.Open();
        var profile = new JobProfileVersion
        {
            Id = Guid.NewGuid(),
            JobProfileId = Guid.NewGuid(),
            VersionNumber = 1,
            Code = "JP-" + (++_seq),
            Title = "شغل",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 1,
            PublishedAt = DateTime.UtcNow,
            PublishedBy = "test"
        };
        // JobProfileVersion requires JobProfile FK.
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
        return profile.Id;
    }

    private async Task SetCycleStatusAsync(Guid cycleId, string status)
    {
        await using var db = _store.Open();
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == cycleId);
        cycle.Status = status;
        cycle.IsActive = status != EvaluationCycleStatuses.Closed;
        await db.SaveChangesAsync();
    }

    private async Task<int> CountAggregateRowsAsync()
    {
        await using var db = _store.Open();
        return await db.EvaluationAggregates.CountAsync()
            + await db.EvaluationAggregateComponents.CountAsync()
            + await db.EvaluationSourceResults.CountAsync();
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
            (3300000000 + n).ToString("0000000000"),
            "agg-" + n + "@example.com");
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

    private async Task<Guid> SeedAccountAsync(string username, string role, Guid? employeeId)
    {
        await using var db = _store.Open();
        if (!await db.Roles.AnyAsync())
        {
            db.Roles.AddRange(
                new Role { RoleId = 1, Name = AppRoles.Admin },
                new Role { RoleId = 2, Name = AppRoles.Hr },
                new Role { RoleId = 3, Name = AppRoles.Viewer },
                new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
                new Role { RoleId = 5, Name = AppRoles.Employee });
            await db.SaveChangesAsync();
        }

        var roleId = await db.Roles.Where(item => item.Name == role).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = username,
            EmployeeId = employeeId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private async Task LinkAccountEmployeeAsync(string username, Guid employeeId)
    {
        await using var db = _store.Open();
        var user = await db.AppUsers.FirstOrDefaultAsync(item => item.Username == username);
        if (user == null)
        {
            await SeedAccountAsync(username, AppRoles.Hr, employeeId);
            return;
        }

        user.EmployeeId = employeeId;
        await db.SaveChangesAsync();
    }

    private async Task DenyPermissionAsync(Guid userId, string permissionKey)
    {
        await EnsurePermissionSchemaAsync();
        await using var db = _store.Open();
        db.UserPermissionOverrides.Add(new UserPermissionOverride
        {
            Id = Guid.NewGuid(),
            AppUserId = userId,
            PermissionKey = permissionKey,
            Effect = PermissionOverrideEffects.Deny,
            UpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private static void SignInAccount(Guid userId, string username, string role, Guid? employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = username,
            DisplayName = username,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
    }

    private async Task EnsurePermissionSchemaAsync()
    {
        await using var db = _store.Open();
        await PermissionSchema.EnsureAsync(db);
    }

    private static void SignIn(string role, Guid? employeeId = null)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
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
        Guid PeerAssessmentId,
        Guid JobProfileVersionId);
}
