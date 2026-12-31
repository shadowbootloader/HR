using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-L06 cycle lifecycle, finalization gate, and legacy Planned/Active/Closed readers.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationCycleLifecycleServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private EvaluationCycleService _cycles = null!;
    private EvaluationCyclesWorkspaceService _workspace = null!;
    private EvaluationCycleLifecycleService _lifecycle = null!;
    private JobProfileService _profiles = null!;
    private KpiObservationService _kpis = null!;
    private EvidenceRequirementService _requirements = null!;
    private AssessmentEvidenceService _evidence = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        EncryptedAudit.ResetForTests();
        EncryptedAudit.Current = new ConfirmingAuditLogger(true);
        _store = await SqlitePersonnelStore.CreateAsync();
        await SeedLookupsAsync();
        var factory = _store.Factory();
        _cycles = new EvaluationCycleService(factory);
        _workspace = new EvaluationCyclesWorkspaceService(factory);
        _lifecycle = new EvaluationCycleLifecycleService(factory);
        _profiles = new JobProfileService(factory);
        _kpis = new KpiObservationService(factory);
        _requirements = new EvidenceRequirementService(factory);
        _evidence = new AssessmentEvidenceService(factory);
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData(EvaluationCycleLifecycleStatuses.Draft, EvaluationCycleLifecycleStatuses.Submitted)]
    [InlineData(EvaluationCycleLifecycleStatuses.Draft, EvaluationCycleLifecycleStatuses.UnderReview)]
    [InlineData(EvaluationCycleLifecycleStatuses.Draft, EvaluationCycleLifecycleStatuses.Calibrating)]
    [InlineData(EvaluationCycleLifecycleStatuses.Draft, EvaluationCycleLifecycleStatuses.Appealed)]
    [InlineData(EvaluationCycleLifecycleStatuses.Draft, EvaluationCycleLifecycleStatuses.Finalized)]
    [InlineData(EvaluationCycleLifecycleStatuses.Draft, EvaluationCycleLifecycleStatuses.Superseded)]
    [InlineData(EvaluationCycleLifecycleStatuses.Open, EvaluationCycleLifecycleStatuses.Draft)]
    [InlineData(EvaluationCycleLifecycleStatuses.Open, EvaluationCycleLifecycleStatuses.Calibrating)]
    [InlineData(EvaluationCycleLifecycleStatuses.Open, EvaluationCycleLifecycleStatuses.Appealed)]
    [InlineData(EvaluationCycleLifecycleStatuses.Open, EvaluationCycleLifecycleStatuses.Superseded)]
    [InlineData(EvaluationCycleLifecycleStatuses.Submitted, EvaluationCycleLifecycleStatuses.Draft)]
    [InlineData(EvaluationCycleLifecycleStatuses.Submitted, EvaluationCycleLifecycleStatuses.Calibrating)]
    [InlineData(EvaluationCycleLifecycleStatuses.UnderReview, EvaluationCycleLifecycleStatuses.Draft)]
    [InlineData(EvaluationCycleLifecycleStatuses.UnderReview, EvaluationCycleLifecycleStatuses.Open)]
    [InlineData(EvaluationCycleLifecycleStatuses.Calibrating, EvaluationCycleLifecycleStatuses.Open)]
    [InlineData(EvaluationCycleLifecycleStatuses.Calibrating, EvaluationCycleLifecycleStatuses.Submitted)]
    [InlineData(EvaluationCycleLifecycleStatuses.Appealed, EvaluationCycleLifecycleStatuses.Open)]
    [InlineData(EvaluationCycleLifecycleStatuses.Appealed, EvaluationCycleLifecycleStatuses.Submitted)]
    [InlineData(EvaluationCycleLifecycleStatuses.Finalized, EvaluationCycleLifecycleStatuses.Open)]
    [InlineData(EvaluationCycleLifecycleStatuses.Finalized, EvaluationCycleLifecycleStatuses.Cancelled)]
    [InlineData(EvaluationCycleLifecycleStatuses.Superseded, EvaluationCycleLifecycleStatuses.Finalized)]
    [InlineData(EvaluationCycleLifecycleStatuses.Cancelled, EvaluationCycleLifecycleStatuses.Open)]
    public async Task IllegalTransition_ThrowsAndWritesNothing(string from, string to)
    {
        var cycle = await SeedLifecycleAsync(from);
        await using var before = _store.Open();
        var eventsBefore = await before.EvaluationCycleEvents.CountAsync(item => item.EvaluationCycleId == cycle.Id);
        var storedBefore = await before.EvaluationCycles.AsNoTracking().SingleAsync(item => item.Id == cycle.Id);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _lifecycle.TransitionAsync(cycle.Id, to, "پرش غیرمجاز", CancellationToken.None));
        Assert.Equal(EvaluationCycleLifecycleService.IllegalTransitionMessage, error.Message);

        await using var after = _store.Open();
        var stored = await after.EvaluationCycles.AsNoTracking().SingleAsync(item => item.Id == cycle.Id);
        Assert.Equal(storedBefore.Status, stored.Status);
        Assert.Equal(storedBefore.LifecycleStatus, stored.LifecycleStatus);
        Assert.Equal(storedBefore.IsActive, stored.IsActive);
        Assert.Equal(eventsBefore, await after.EvaluationCycleEvents.CountAsync(item => item.EvaluationCycleId == cycle.Id));
    }

    [Fact]
    public async Task AllowedTransition_AppendsEventAndKeepsLegacyStatus()
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-OPEN", "گذار مجاز"));
        Assert.Equal(EvaluationCycleStatuses.Planned, created.Status);
        Assert.Equal(EvaluationCycleLifecycleStatuses.Draft, created.LifecycleStatus);

        await _lifecycle.TransitionAsync(
            created.Id,
            EvaluationCycleLifecycleStatuses.Open,
            "شروع دوره",
            CancellationToken.None);

        var listed = Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Active));
        Assert.Equal(created.Id, listed.Id);
        Assert.Equal(EvaluationCycleStatuses.Active, listed.Status);
        Assert.Equal(EvaluationCycleLifecycleStatuses.Open, listed.LifecycleStatus);

        await _lifecycle.TransitionAsync(
            created.Id,
            EvaluationCycleLifecycleStatuses.Submitted,
            "ارسال شد",
            CancellationToken.None);
        await _lifecycle.TransitionAsync(
            created.Id,
            EvaluationCycleLifecycleStatuses.UnderReview,
            "بررسی",
            CancellationToken.None);

        await using var db = _store.Open();
        var stored = await db.EvaluationCycles.AsNoTracking().SingleAsync(item => item.Id == created.Id);
        Assert.Equal(EvaluationCycleStatuses.Active, stored.Status);
        Assert.Equal(EvaluationCycleLifecycleStatuses.UnderReview, stored.LifecycleStatus);
        Assert.Contains(
            await db.EvaluationCycleEvents.AsNoTracking().Where(item => item.EvaluationCycleId == created.Id).ToListAsync(),
            item => item.Reason == "بررسی");
    }

    [Fact]
    public async Task Gate_FailsWhenPublishedAggregateIsMissing()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("AGG");
        var gate = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.False(gate.Passed);
        Assert.Contains(gate.Failures, item => item.Code == FinalizationGateCheckCodes.PublishedAggregate);

        var close = await Assert.ThrowsAsync<InvalidOperationException>(() => _cycles.CloseCycleAsync(seeded.CycleId));
        Assert.Contains(EvaluationCycleLifecycleService.GateFailedMessage, close.Message, StringComparison.Ordinal);
        await using var db = _store.Open();
        var stored = await db.EvaluationCycles.AsNoTracking().SingleAsync(item => item.Id == seeded.CycleId);
        Assert.Equal(EvaluationCycleStatuses.Active, stored.Status);
        Assert.True(stored.IsActive);
    }

    [Fact]
    public async Task Gate_AcceptsInsufficientDataAndSkipPolicySources()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("INS");
        await SeedPolicyAndAggregateAsync(seeded, score: null, missingSource: true, missingPolicy: AggregationMissingSourcePolicies.Fail);
        var gate = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.DoesNotContain(gate.Failures, item => item.Code == FinalizationGateCheckCodes.PublishedAggregate);
        Assert.DoesNotContain(gate.Failures, item => item.Code == FinalizationGateCheckCodes.RequiredSources);
    }

    [Fact]
    public async Task Gate_FailsWhenRequiredSourcesAreMissingUnderFailPolicy()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("SRC");
        await SeedPolicyAndAggregateAsync(seeded, score: 80, missingSource: true, missingPolicy: AggregationMissingSourcePolicies.Fail);
        var gate = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.Contains(gate.Failures, item => item.Code == FinalizationGateCheckCodes.RequiredSources);
    }

    [Fact]
    public async Task Gate_FailsWhenEvidenceIsInsufficient_AndPassesWhenWaived()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("EVD");
        await SeedPolicyAndAggregateAsync(seeded, score: 75, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await _requirements.ReplaceForProfileVersionAsync(seeded.VersionId, new[]
        {
            new EvidenceRequirementDraft { CriterionCode = "LEAD", MinimumCount = 1, RequiresVerification = true }
        }, CancellationToken.None);

        var failed = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.Contains(failed.Failures, item => item.Code == FinalizationGateCheckCodes.EvidenceRequirements);

        await _lifecycle.WaiveEvidenceAsync(seeded.CycleId, seeded.EmployeeId, "LEAD", "مدرک در دسترس نیست", CancellationToken.None);
        var waived = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.DoesNotContain(waived.Failures, item => item.Code == FinalizationGateCheckCodes.EvidenceRequirements);
    }

    [Fact]
    public async Task Gate_FailsWhenKpiIsUnverifiedUnderFailPolicy()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("KPI", JobProfileMissingDataPolicies.Fail);
        await SeedPolicyAndAggregateAsync(seeded, score: 70, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        var gate = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.Contains(gate.Failures, item => item.Code == FinalizationGateCheckCodes.KpiObservations);
    }

    [Fact]
    public async Task Gate_FailsWhenAppealIsOpen()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("APL");
        await SeedPolicyAndAggregateAsync(seeded, score: 70, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await SeedOpenAppealAsync(seeded);
        var gate = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.Contains(gate.Failures, item => item.Code == FinalizationGateCheckCodes.OpenAppeals);
    }

    [Fact]
    public async Task Gate_FailsWhenRequiredCommitteeCaseIsPending()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("COM");
        await SeedPolicyAndAggregateAsync(seeded, score: 70, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await SeedPendingCommitteeCaseAsync(seeded);
        var gate = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.Contains(gate.Failures, item => item.Code == FinalizationGateCheckCodes.CommitteeCases);
    }

    [Fact]
    public async Task Gate_TreatsMissingCommitteeRequirementAsSatisfied()
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-NOCOM", "بدون کمیته"));
        await _workspace.ActivateAsync(created.Id);
        var gate = await _lifecycle.EvaluateGateAsync(created.Id, CancellationToken.None);
        Assert.DoesNotContain(gate.Failures, item => item.Code == FinalizationGateCheckCodes.CommitteeCases);
        Assert.True(EvaluationCycleLifecycleService.IsMissingCommitteeSchema(
            new InvalidOperationException("Invalid object name 'dbo.DecisionCase'.")));
    }

    [Fact]
    public async Task Finalize_SucceedsWhenGatePasses_AndLegacyReadersStillWork()
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-FIN", "نهایی"));
        await _workspace.ActivateAsync(created.Id);
        var gate = await _lifecycle.EvaluateGateAsync(created.Id, CancellationToken.None);
        Assert.True(gate.Passed);

        await _lifecycle.FinalizeAsync(created.Id, CancellationToken.None);

        Assert.Empty(await _cycles.ListCyclesAsync());
        var closed = Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Closed, includeInactive: true));
        Assert.Equal(EvaluationCycleStatuses.Closed, closed.Status);
        Assert.Equal(EvaluationCycleLifecycleStatuses.Finalized, closed.LifecycleStatus);
        Assert.False(closed.IsActive);
        Assert.Equal(created.Id, Assert.Single(await _cycles.ListCyclesAsync(includeInactive: true, searchText: "نهایی")).Id);

        var planned = await _cycles.CreateCycleAsync(Cycle("L06-PLN", "پیش‌نویس مانده"));
        Assert.Equal(planned.Id, Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Planned)).Id);
        var active = await _cycles.CreateCycleAsync(Cycle("L06-ACT", "فعال مانده"));
        await _workspace.ActivateAsync(active.Id);
        Assert.Equal(active.Id, Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Active)).Id);
    }

    [Fact]
    public async Task CloseCycle_OnFailedGate_StaysActive()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("CLS");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _workspace.CloseAsync(seeded.CycleId));
        Assert.Contains("نتیجه تجمیع", error.Message, StringComparison.Ordinal);
        var listed = Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Active));
        Assert.Equal(seeded.CycleId, listed.Id);
    }

    [Fact]
    public async Task PostFinalize_RefusesSubmitVerifyCorrectAndAdjust()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("POST", JobProfileMissingDataPolicies.Zero);
        await SeedPolicyAndAggregateAsync(seeded, score: 88, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        var evidence = await _evidence.RecordEvidenceAsync(
            seeded.EmployeeId,
            EvidenceTypes.Document,
            "مدرک پس از نهایی",
            evaluationCycleId: seeded.CycleId);
        var observation = await _kpis.RecordAsync(new KpiObservationDraft
        {
            EmployeeId = seeded.EmployeeId,
            EvaluationCycleId = seeded.CycleId,
            JobProfileVersionId = seeded.VersionId,
            KpiCode = "QTY",
            PeriodStart = seeded.Start,
            PeriodEnd = seeded.End,
            RawValue = 80m,
            Unit = "عدد",
            SourceKind = KpiObservationSourceKinds.Manual
        });
        await _kpis.VerifyAsync(observation.Id, KpiObservationStatuses.Verified, "تأیید");

        var attemptId = await SeedAttemptAsync(seeded);
        await _lifecycle.FinalizeAsync(seeded.CycleId, CancellationToken.None);

        await using var db = _store.Open();
        var submit = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(seeded)));
        Assert.Equal(AssessmentAttemptPersistence.ClosedCycleMessage, submit.Message);

        var verify = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _evidence.VerifyEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, verify.Message);

        var correct = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _kpis.CorrectAsync(observation.Id, 90m, "اصلاح پس از نهایی"));
        Assert.Equal(KpiObservationService.ClosedCycleWriteMessage, correct.Message);

        var adjust = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GovernanceAndIdpService(_store.Factory()).RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
            {
                AttemptId = attemptId,
                NewScore = 9,
                Reason = "تعدیل پس از نهایی",
                ApprovedBy = "ناظر"
            }));
        Assert.Equal(GovernanceAndIdpService.ClosedCycleCalibrationRefusedMessage, adjust.Message);
    }

    [Fact]
    public async Task Gate_RequiresExplicitInsufficientData_AndFailsOnZeroSourceRows()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("EXPL");
        await SeedPolicyAndAggregateAsync(seeded, score: null, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await using (var db = _store.Open())
        {
            var aggregate = await db.EvaluationAggregates.SingleAsync(item => item.EvaluationCycleId == seeded.CycleId);
            aggregate.ResultDecision = null;
            await db.SaveChangesAsync();
        }

        var implicitNull = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.Contains(implicitNull.Failures, item => item.Code == FinalizationGateCheckCodes.PublishedAggregate);

        await _lifecycle.MarkInsufficientDataAsync(seeded.CycleId, seeded.EmployeeId, "داده کافی نیست", CancellationToken.None);
        await using (var db = _store.Open())
        {
            db.EvaluationSourceResults.RemoveRange(db.EvaluationSourceResults.Where(item => item.EvaluationCycleId == seeded.CycleId));
            await db.SaveChangesAsync();
        }

        var zeroSources = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.DoesNotContain(zeroSources.Failures, item => item.Code == FinalizationGateCheckCodes.PublishedAggregate);
        Assert.Contains(zeroSources.Failures, item => item.Code == FinalizationGateCheckCodes.RequiredSources);
    }

    [Fact]
    public async Task Gate_ReadsStoredData_ForSoftDeletedDelegateAndReadError()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("STOR");
        await SeedPolicyAndAggregateAsync(seeded, score: 81, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await RecordAndVerifyKpisAsync(seeded);

        await using (var db = _store.Open())
        {
            var employee = await db.Employees.SingleAsync(item => item.EmployeeId == seeded.EmployeeId);
            employee.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var deleted = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.True(deleted.Passed);
        Assert.DoesNotContain(deleted.Failures, item => item.Detail.Contains("ثبت نشده", StringComparison.Ordinal));

        await using (var db = _store.Open())
        {
            var employee = await db.Employees.SingleAsync(item => item.EmployeeId == seeded.EmployeeId);
            employee.IsDeleted = false;
            await db.SaveChangesAsync();
        }

        PermissionRuntime.Replace(
            Guid.NewGuid(),
            new[] { PermissionKeys.EvaluationCyclesFinalize },
            lastAdminSafety: false);
        var delegated = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.True(delegated.Passed);

        PermissionRuntime.Clear();
        SignIn(AppRoles.Hr);
        EvaluationCycleLifecycleService.TestHookBeforeStoredRead = () => throw new InvalidOperationException("read failed");
        try
        {
            var failed = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
            Assert.False(failed.Passed);
            Assert.Contains(failed.Failures, item => item.Detail.Contains("read failed", StringComparison.Ordinal));
        }
        finally
        {
            EvaluationCycleLifecycleService.TestHookBeforeStoredRead = null;
        }
    }

    [Fact]
    public async Task Waiver_RequiresPermission_RefusesSelf_AndAppendsHistory()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("WAV");
        await SeedPolicyAndAggregateAsync(seeded, score: 70, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await _requirements.ReplaceForProfileVersionAsync(seeded.VersionId, new[]
        {
            new EvidenceRequirementDraft { CriterionCode = "LEAD", MinimumCount = 1, RequiresVerification = true }
        }, CancellationToken.None);

        PermissionRuntime.Replace(
            Guid.NewGuid(),
            PermissionKeys.All.Where(key =>
                key != PermissionKeys.EvaluationCyclesWaive && key != PermissionKeys.EvaluationCyclesFinalize),
            lastAdminSafety: false);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _lifecycle.WaiveEvidenceAsync(seeded.CycleId, seeded.EmployeeId, "LEAD", "بدون مجوز", CancellationToken.None));

        PermissionRuntime.Clear();
        SignIn(AppRoles.Hr);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "HR",
            EmployeeId = seeded.EmployeeId,
            Roles = new[] { AppRoles.Hr }
        });
        var self = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _lifecycle.WaiveEvidenceAsync(seeded.CycleId, seeded.EmployeeId, "LEAD", "خودم", CancellationToken.None));
        Assert.Equal(EvaluationCycleLifecycleService.SelfWaiverDeniedMessage, self.Message);

        SignIn(AppRoles.Hr);
        await _lifecycle.WaiveEvidenceAsync(seeded.CycleId, seeded.EmployeeId, "LEAD", "دلیل اول", CancellationToken.None);
        await _lifecycle.WaiveEvidenceAsync(seeded.CycleId, seeded.EmployeeId, "LEAD", "دلیل دوم", CancellationToken.None);
        await using var check = _store.Open();
        Assert.Equal(2, await check.CycleGateWaiverEvents.CountAsync(item => item.EvaluationCycleId == seeded.CycleId));
        var first = await check.EvidenceRequirementWaivers.SingleAsync(item => item.EvaluationCycleId == seeded.CycleId);
        Assert.Equal("دلیل اول", first.Reason);
    }

    [Fact]
    public async Task CloseFinalizeAndTransition_TakeCycleLock()
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-LOCK", "قفل"));
        var seen = new List<Guid>();
        EvaluationCycleAggregationCoordinator.AfterLockProbe = id =>
        {
            seen.Add(id);
            return Task.CompletedTask;
        };
        try
        {
            await _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.Open, "باز", CancellationToken.None);
            await _lifecycle.FinalizeAsync(created.Id, CancellationToken.None);
        }
        finally
        {
            EvaluationCycleAggregationCoordinator.AfterLockProbe = null;
        }

        Assert.Contains(created.Id, seen);
    }

    [Fact]
    public async Task LegacyEdit_CannotReopenActive_AndCancelActiveRequiresFinalize()
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-LEG2", "میراث"));
        await _workspace.ActivateAsync(created.Id);
        var reopen = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.UpdateCycleAsync(new EvaluationCycleRecord
            {
                Id = created.Id,
                Code = created.Code,
                Title = created.Title,
                StartDate = created.StartDate,
                EndDate = created.EndDate,
                Status = EvaluationCycleStatuses.Planned,
                IsActive = true
            }));
        Assert.Equal(EvaluationCycleLifecycleService.IllegalTransitionMessage, reopen.Message);

        PermissionRuntime.Replace(
            Guid.NewGuid(),
            PermissionKeys.All.Where(key => key != PermissionKeys.EvaluationCyclesFinalize),
            lastAdminSafety: false);
        var cancel = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.Cancelled, "لغو", CancellationToken.None));
        Assert.Equal(EvaluationCycleLifecycleService.CancelActiveRequiresFinalizeMessage, cancel.Message);
    }

    [Fact]
    public async Task UpdateCycle_RechecksStateInsideLock_AfterFinalizeLands()
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-RACE-U", "قبل از نهایی"));
        await _workspace.ActivateAsync(created.Id);
        EvaluationCycleService.TestHookAfterCycleLoad = async () =>
        {
            await using var race = _store.Open();
            var cycle = await race.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
            cycle.Status = EvaluationCycleStatuses.Closed;
            cycle.LifecycleStatus = EvaluationCycleLifecycleStatuses.Finalized;
            cycle.IsActive = false;
            await race.SaveChangesAsync();
        };
        try
        {
            var title = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _cycles.UpdateCycleAsync(new EvaluationCycleRecord
                {
                    Id = created.Id,
                    Code = created.Code,
                    Title = "عنوان پس از نهایی",
                    StartDate = created.StartDate,
                    EndDate = created.EndDate,
                    Status = EvaluationCycleStatuses.Active,
                    IsActive = true
                }));
            Assert.Equal(EvaluationCycleService.ClosedCycleMessage, title.Message);
        }
        finally
        {
            EvaluationCycleService.TestHookAfterCycleLoad = null;
        }

        var reopen = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.UpdateCycleAsync(new EvaluationCycleRecord
            {
                Id = created.Id,
                Code = created.Code,
                Title = created.Title,
                StartDate = created.StartDate,
                EndDate = created.EndDate,
                Status = EvaluationCycleStatuses.Active,
                LifecycleStatus = EvaluationCycleLifecycleStatuses.Open,
                IsActive = true
            }));
        Assert.Equal(EvaluationCycleService.ClosedCycleMessage, reopen.Message);

        await using var db = _store.Open();
        var stored = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
        Assert.Equal("قبل از نهایی", stored.Title);
        Assert.Equal(EvaluationCycleStatuses.Closed, stored.Status);
        Assert.Equal(EvaluationCycleLifecycleStatuses.Finalized, stored.LifecycleStatus);
        Assert.False(stored.IsActive);
    }

    [Fact]
    public async Task Cancel_RechecksFinalizePermissionInsideLock_AfterDraftActivates()
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-RACE-C", "پیش‌نویس لغو"));
        PermissionRuntime.Replace(
            Guid.NewGuid(),
            PermissionKeys.All.Where(key => key != PermissionKeys.EvaluationCyclesFinalize),
            lastAdminSafety: false);
        EvaluationCycleLifecycleService.TestHookBeforeTransitionLock = async () =>
        {
            PermissionRuntime.Clear();
            SignIn(AppRoles.Hr);
            await _workspace.ActivateAsync(created.Id);
            PermissionRuntime.Replace(
                Guid.NewGuid(),
                PermissionKeys.All.Where(key => key != PermissionKeys.EvaluationCyclesFinalize),
                lastAdminSafety: false);
        };
        try
        {
            var cancel = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.Cancelled, "لغو", CancellationToken.None));
            Assert.Equal(EvaluationCycleLifecycleService.CancelActiveRequiresFinalizeMessage, cancel.Message);
        }
        finally
        {
            EvaluationCycleLifecycleService.TestHookBeforeTransitionLock = null;
            PermissionRuntime.Clear();
            SignIn(AppRoles.Hr);
        }

        await using var db = _store.Open();
        var stored = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
        Assert.Equal(EvaluationCycleStatuses.Active, stored.Status);
        Assert.Equal(EvaluationCycleLifecycleStatuses.Open, stored.LifecycleStatus);
    }

    [Fact]
    public async Task EvidenceWriters_LockAllRelatedCyclesInIdOrder_AndRefuseAfterFinalize()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("EVL");
        var other = await _cycles.CreateCycleAsync(Cycle("CY-L06-EVL2", "چرخه دوم مدرک"));
        await _workspace.ActivateAsync(other.Id);
        var attemptId = await SeedAttemptAsync(seeded);
        var seen = new List<Guid>();
        EvaluationCycleAggregationCoordinator.AfterLockProbe = id =>
        {
            seen.Add(id);
            return Task.CompletedTask;
        };
        AssessmentEvidence recorded;
        try
        {
            recorded = await _evidence.RecordEvidenceAsync(
                seeded.EmployeeId,
                EvidenceTypes.Document,
                "مدرک چندچرخه",
                attemptId: attemptId,
                evaluationCycleId: other.Id);
        }
        finally
        {
            EvaluationCycleAggregationCoordinator.AfterLockProbe = null;
        }

        var expected = new[] { seeded.CycleId, other.Id }.OrderBy(id => id).ToArray();
        Assert.Equal(expected, seen.Distinct().OrderBy(id => id).ToArray());
        Assert.Equal(expected, seen.Take(expected.Length).ToArray());

        await SeedPolicyAndAggregateAsync(seeded, score: 80, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await RecordAndVerifyKpisAsync(seeded);
        await using (var db = _store.Open())
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == other.Id);
            cycle.Status = EvaluationCycleStatuses.Closed;
            cycle.LifecycleStatus = EvaluationCycleLifecycleStatuses.Finalized;
            cycle.IsActive = false;
            await db.SaveChangesAsync();
        }

        var recordDenied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _evidence.RecordEvidenceAsync(
                seeded.EmployeeId,
                EvidenceTypes.Document,
                "پس از نهایی",
                evaluationCycleId: other.Id));
        Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, recordDenied.Message);

        var linkDenied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _evidence.LinkEvidenceToCriterionAsync(recorded.Id, "LEAD", other.Id));
        Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, linkDenied.Message);

        var rejectDenied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _evidence.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "رد پس از نهایی"));
        Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, rejectDenied.Message);
    }

    [Fact]
    public async Task MarkInsufficientData_UsesWaiverRules_AndRefusesFinalizedCycle()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("INS");
        await SeedPolicyAndAggregateAsync(seeded, score: 70, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);

        PermissionRuntime.Replace(
            Guid.NewGuid(),
            PermissionKeys.All.Where(key =>
                key != PermissionKeys.EvaluationCyclesWaive && key != PermissionKeys.EvaluationCyclesFinalize),
            lastAdminSafety: false);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _lifecycle.MarkInsufficientDataAsync(seeded.CycleId, seeded.EmployeeId, "بدون مجوز", CancellationToken.None));

        PermissionRuntime.Clear();
        SignIn(AppRoles.Hr);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "HR",
            EmployeeId = seeded.EmployeeId,
            Roles = new[] { AppRoles.Hr }
        });
        var self = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _lifecycle.MarkInsufficientDataAsync(seeded.CycleId, seeded.EmployeeId, "خودم", CancellationToken.None));
        Assert.Equal(EvaluationCycleLifecycleService.SelfWaiverDeniedMessage, self.Message);

        SignIn(AppRoles.Hr);
        var outsider = await SeedEmployeeAsync("خارج");
        var scope = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _lifecycle.MarkInsufficientDataAsync(seeded.CycleId, outsider.EmployeeId, "خارج از دامنه", CancellationToken.None));
        Assert.Equal(EvaluationCycleLifecycleService.WaiverEmployeeOutOfScopeMessage, scope.Message);

        EncryptedAudit.Current = new ConfirmingAuditLogger(false);
        var audit = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _lifecycle.MarkInsufficientDataAsync(seeded.CycleId, seeded.EmployeeId, "ممیزی ناموفق", CancellationToken.None));
        Assert.Equal(EvaluationCycleLifecycleService.WaiverAuditFailedMessage, audit.Message);
        await using (var failed = _store.Open())
        {
            Assert.Equal(0, await failed.CycleGateWaiverEvents.CountAsync(item =>
                item.EvaluationCycleId == seeded.CycleId && item.Kind == CycleGateWaiverKinds.InsufficientData));
        }

        EncryptedAudit.Current = new ConfirmingAuditLogger(true);
        await _lifecycle.MarkInsufficientDataAsync(seeded.CycleId, seeded.EmployeeId, "داده کافی نیست", CancellationToken.None);
        await _lifecycle.MarkInsufficientDataAsync(seeded.CycleId, seeded.EmployeeId, "داده هنوز کافی نیست", CancellationToken.None);
        await using (var check = _store.Open())
        {
            Assert.Equal(2, await check.CycleGateWaiverEvents.CountAsync(item =>
                item.EvaluationCycleId == seeded.CycleId && item.Kind == CycleGateWaiverKinds.InsufficientData));
        }

        await RecordAndVerifyKpisAsync(seeded);
        await _lifecycle.FinalizeAsync(seeded.CycleId, CancellationToken.None);
        var closed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _lifecycle.MarkInsufficientDataAsync(seeded.CycleId, seeded.EmployeeId, "پس از نهایی", CancellationToken.None));
        Assert.Equal(EvaluationCycleLifecycleService.ClosedCycleMessage, closed.Message);
    }

    [Fact]
    public async Task SubmitAppeal_RefusedOnFinalizedCycle()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("APL", JobProfileMissingDataPolicies.Zero);
        await SeedPolicyAndAggregateAsync(seeded, score: 88, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await RecordAndVerifyKpisAsync(seeded);
        var attemptId = await SeedAttemptAsync(seeded);
        await _lifecycle.FinalizeAsync(seeded.CycleId, CancellationToken.None);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GovernanceAndIdpService(_store.Factory()).SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = seeded.EmployeeId,
                AttemptId = attemptId,
                Reason = "اعتراض پس از نهایی"
            }));
        Assert.Equal(GovernanceAndIdpService.FinalizedCycleAppealRefusedMessage, refused.Message);
        await using var db = _store.Open();
        Assert.False(await db.AssessmentAppeals.AnyAsync(item => item.AttemptId == attemptId));
    }

    [Fact]
    public void DbUpgrade_BackfillLifecycleStatus_IsIdempotentAndDocumented()
    {
        var upgrade = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "DB", "DbUpgrade.sql"));
        Assert.Contains("WP-L06 idempotent LifecycleStatus backfill", upgrade, StringComparison.Ordinal);
        Assert.Contains("[LifecycleStatus] IS NULL AND [Status] = N''Planned''", upgrade, StringComparison.Ordinal);
        Assert.Contains("[LifecycleStatus] IS NULL AND [Status] = N''Active''", upgrade, StringComparison.Ordinal);
        Assert.Contains("[LifecycleStatus] IS NULL AND [Status] = N''Closed''", upgrade, StringComparison.Ordinal);
        Assert.Contains("Legacy Active cycles with no snapshot", upgrade, StringComparison.Ordinal);
        Assert.Contains(EvaluationCycleLifecycleService.LegacyActiveNoSnapshotNote, EvaluationCycleLifecycleService.LegacyActiveNoSnapshotNote);
    }

    [Fact]
    public async Task Gate_CatchesUnlinkedPendingCommitteeCaseForInScopeEmployee()
    {
        var seeded = await SeedActiveEmployeeCycleAsync("UNL");
        await SeedPolicyAndAggregateAsync(seeded, score: 70, missingSource: false, missingPolicy: AggregationMissingSourcePolicies.Skip);
        await RecordAndVerifyKpisAsync(seeded);
        await using (var db = _store.Open())
        {
            var committeeId = Guid.NewGuid();
            db.DecisionCommittees.Add(new DecisionCommittee
            {
                Id = committeeId,
                Code = "CMT-UNL",
                Title = "کمیته بدون چرخه",
                Quorum = 3,
                MinApproveVotes = 2,
                IsActive = true
            });
            db.DecisionCases.Add(new DecisionCase
            {
                Id = Guid.NewGuid(),
                CommitteeId = committeeId,
                EmployeeId = seeded.EmployeeId,
                EvaluationCycleId = null,
                CaseType = DecisionCaseTypes.Other,
                Status = DecisionCaseStatuses.Pending,
                OpenedAt = DateTime.UtcNow,
                OpenedBy = "test"
            });
            await db.SaveChangesAsync();
        }

        var gate = await _lifecycle.EvaluateGateAsync(seeded.CycleId, CancellationToken.None);
        Assert.Contains(gate.Failures, item => item.Code == FinalizationGateCheckCodes.CommitteeCases);
    }

    [Fact]
    public async Task Finalize_RequiresFinalizePermission()
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-PERM", "مجوز"));
        await _workspace.ActivateAsync(created.Id);
        PermissionRuntime.Replace(
            Guid.NewGuid(),
            PermissionKeys.All.Where(key => key != PermissionKeys.EvaluationCyclesFinalize),
            lastAdminSafety: false);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _lifecycle.FinalizeAsync(created.Id, CancellationToken.None));
        await using var db = _store.Open();
        Assert.Equal(EvaluationCycleStatuses.Active, (await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).Status);
    }

    [Fact]
    public async Task LegacyNullLifecycle_MapsFromPlannedActiveClosed()
    {
        await using (var db = _store.Open())
        {
            db.EvaluationCycles.Add(new EvaluationCycle
            {
                Id = Guid.NewGuid(),
                Code = "L06-LEG-P",
                Title = "قدیمی پیش‌نویس",
                StartDate = new DateTime(2026, 1, 1),
                EndDate = new DateTime(2026, 3, 1),
                Status = EvaluationCycleStatuses.Planned,
                LifecycleStatus = null,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            db.EvaluationCycles.Add(new EvaluationCycle
            {
                Id = Guid.NewGuid(),
                Code = "L06-LEG-A",
                Title = "قدیمی فعال",
                StartDate = new DateTime(2026, 1, 1),
                EndDate = new DateTime(2026, 3, 1),
                Status = EvaluationCycleStatuses.Active,
                LifecycleStatus = null,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            db.EvaluationCycles.Add(new EvaluationCycle
            {
                Id = Guid.NewGuid(),
                Code = "L06-LEG-C",
                Title = "قدیمی بسته",
                StartDate = new DateTime(2025, 1, 1),
                EndDate = new DateTime(2025, 3, 1),
                Status = EvaluationCycleStatuses.Closed,
                LifecycleStatus = null,
                IsActive = false,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal("L06-LEG-P", Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Planned)).Code);
        Assert.Equal("L06-LEG-A", Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Active)).Code);
        Assert.Equal("L06-LEG-C", Assert.Single(await _cycles.ListCyclesAsync(status: EvaluationCycleStatuses.Closed, includeInactive: true)).Code);

        var snapshot = await _workspace.LoadListAsync();
        Assert.Equal(EvaluationCycleLifecycleStatuses.Draft, snapshot.Cycles.Single(item => item.Code == "L06-LEG-P").LifecycleStatus);
        Assert.Equal(EvaluationCycleLifecycleStatuses.Open, snapshot.Cycles.Single(item => item.Code == "L06-LEG-A").LifecycleStatus);
        Assert.Equal(EvaluationCycleLifecycleStatuses.Finalized, snapshot.Cycles.Single(item => item.Code == "L06-LEG-C").LifecycleStatus);
    }

    private async Task<EvaluationCycleRecord> SeedLifecycleAsync(string lifecycle)
    {
        var created = await _cycles.CreateCycleAsync(Cycle("L06-" + lifecycle + "-" + (++_seq), "وضعیت " + lifecycle));
        if (lifecycle == EvaluationCycleLifecycleStatuses.Draft)
            return created;

        if (lifecycle != EvaluationCycleLifecycleStatuses.Cancelled)
            await _workspace.ActivateAsync(created.Id);

        if (lifecycle is EvaluationCycleLifecycleStatuses.Submitted
            or EvaluationCycleLifecycleStatuses.UnderReview
            or EvaluationCycleLifecycleStatuses.Calibrating
            or EvaluationCycleLifecycleStatuses.Appealed)
        {
            await _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.Submitted, "ارسال", CancellationToken.None);
        }

        if (lifecycle is EvaluationCycleLifecycleStatuses.UnderReview
            or EvaluationCycleLifecycleStatuses.Calibrating
            or EvaluationCycleLifecycleStatuses.Appealed)
        {
            await _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.UnderReview, "بررسی", CancellationToken.None);
        }

        if (lifecycle is EvaluationCycleLifecycleStatuses.Calibrating)
            await _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.Calibrating, "کالیبره", CancellationToken.None);
        if (lifecycle is EvaluationCycleLifecycleStatuses.Appealed)
            await _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.Appealed, "اعتراض", CancellationToken.None);

        if (lifecycle is EvaluationCycleLifecycleStatuses.Finalized or EvaluationCycleLifecycleStatuses.Superseded)
            await _lifecycle.FinalizeAsync(created.Id, CancellationToken.None);
        if (lifecycle == EvaluationCycleLifecycleStatuses.Superseded)
            await _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.Superseded, "جایگزین", CancellationToken.None);
        if (lifecycle == EvaluationCycleLifecycleStatuses.Cancelled)
            await _lifecycle.TransitionAsync(created.Id, EvaluationCycleLifecycleStatuses.Cancelled, "لغو", CancellationToken.None);

        return created;
    }

    private async Task<Seeded> SeedActiveEmployeeCycleAsync(
        string suffix,
        string missingPolicy = JobProfileMissingDataPolicies.Zero)
    {
        var employee = await SeedEmployeeAsync("چرخه-" + suffix);
        var profile = await _profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-L06-" + suffix,
            Title = "شناسنامه " + suffix,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        });
        await _profiles.SetKpisAsync(profile.Id, new[]
        {
            new JobProfileKpiRecord
            {
                Code = "QTY",
                Title = "کمیت",
                Dimension = JobProfileKpiDimensions.Quantity,
                WeightPercent = 100,
                TargetValue = 80,
                MinAcceptableValue = 50,
                MaxScoreValue = 100,
                MissingDataPolicy = missingPolicy,
                Unit = "عدد"
            }
        });
        await _profiles.AssignEmployeeJobProfileAsync(employee.EmployeeId, profile.Id, new DateTime(2025, 12, 1), isPrimary: true);

        var cycle = await _cycles.CreateCycleAsync(Cycle("CY-L06-" + suffix, "چرخه " + suffix));
        await _workspace.ActivateAsync(cycle.Id);
        await using var db = _store.Open();
        var snapshot = await db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        return new Seeded(employee.EmployeeId, cycle.Id, snapshot.JobProfileVersionId!.Value, cycle.StartDate, cycle.EndDate);
    }

    private async Task SeedPolicyAndAggregateAsync(
        Seeded seeded,
        double? score,
        bool missingSource,
        string missingPolicy)
    {
        await using var db = _store.Open();
        var policyId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        db.AggregationPolicies.Add(new AggregationPolicy
        {
            Id = policyId,
            Code = "POL-L06-" + (++_seq),
            Title = "سیاست دروازه",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.AggregationPolicyVersions.Add(new AggregationPolicyVersion
        {
            Id = versionId,
            PolicyId = policyId,
            VersionNumber = 1,
            MinPeerCount = 0,
            MinCoveragePercent = 0,
            MissingSourcePolicy = missingPolicy,
            LateResponsePolicy = AggregationLateResponsePolicies.Reject,
            IsImmutable = true,
            PublishedAt = DateTime.UtcNow
        });
        db.AggregationPolicySourceWeights.Add(new AggregationPolicySourceWeight
        {
            Id = Guid.NewGuid(),
            PolicyVersionId = versionId,
            EvaluationType = EvaluationTypes.Self,
            WeightPercent = 100
        });
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == seeded.CycleId);
        cycle.AggregationPolicyVersionId = versionId;
        db.EvaluationAggregates.Add(new EvaluationAggregate
        {
            Id = Guid.NewGuid(),
            EmployeeId = seeded.EmployeeId,
            EvaluationCycleId = seeded.CycleId,
            PolicyVersionId = versionId,
            JobProfileVersionId = seeded.VersionId,
            Score = score,
            Status = score == null ? EvaluationAggregateStatuses.Draft : EvaluationAggregateStatuses.Published,
            ResultDecision = score == null
                ? EvaluationAggregateResultDecisions.InsufficientData
                : EvaluationAggregateResultDecisions.Scored,
            ComputedAt = DateTime.UtcNow,
            ComputedBy = "test"
        });
        db.EvaluationSourceResults.Add(new EvaluationSourceResult
        {
            Id = Guid.NewGuid(),
            EmployeeId = seeded.EmployeeId,
            EvaluationCycleId = seeded.CycleId,
            PolicyVersionId = versionId,
            EvaluationType = EvaluationTypes.Self,
            Score = missingSource ? null : score,
            ValidResponseCount = missingSource ? 0 : 1,
            ExpectedResponseCount = 1,
            CoveragePercent = missingSource ? 0 : 100,
            MissingFlag = missingSource,
            ComputedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private async Task RecordAndVerifyKpisAsync(Seeded seeded)
    {
        var recorded = await _kpis.RecordAsync(new KpiObservationDraft
        {
            EmployeeId = seeded.EmployeeId,
            EvaluationCycleId = seeded.CycleId,
            JobProfileVersionId = seeded.VersionId,
            KpiCode = "QTY",
            PeriodStart = seeded.Start,
            PeriodEnd = seeded.End,
            RawValue = 80m,
            Unit = "عدد",
            SourceKind = KpiObservationSourceKinds.Manual
        });
        await _kpis.VerifyAsync(recorded.Id, KpiObservationStatuses.Verified, "تأیید");
    }

    private async Task SeedOpenAppealAsync(Seeded seeded)
    {
        var attemptId = await SeedAttemptAsync(seeded);
        await using var db = _store.Open();
        db.AssessmentAppeals.Add(new AssessmentAppeal
        {
            EmployeeId = seeded.EmployeeId,
            AttemptId = attemptId,
            Reason = "اعتراض باز",
            Status = AppealStatuses.Submitted,
            SubmittedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedPendingCommitteeCaseAsync(Seeded seeded)
    {
        await using var db = _store.Open();
        var committeeId = Guid.NewGuid();
        db.DecisionCommittees.Add(new DecisionCommittee
        {
            Id = committeeId,
            Code = "CMT-" + (++_seq),
            Title = "کمیته آزمون",
            Quorum = 3,
            MinApproveVotes = 2,
            IsActive = true
        });
        db.DecisionCases.Add(new DecisionCase
        {
            Id = Guid.NewGuid(),
            CommitteeId = committeeId,
            EmployeeId = seeded.EmployeeId,
            EvaluationCycleId = seeded.CycleId,
            CaseType = DecisionCaseTypes.Other,
            Status = DecisionCaseStatuses.Pending,
            OpenedAt = DateTime.UtcNow,
            OpenedBy = "test"
        });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedAttemptAsync(Seeded seeded)
    {
        await SeedScaleAssessmentAsync();
        await using var db = _store.Open();
        return await new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(seeded));
    }

    private static AttemptSave ScaleAttempt(Seeded seeded)
        => new()
        {
            EmployeeId = seeded.EmployeeId,
            AssessmentCode = "l06-scale",
            EvaluationCycleId = seeded.CycleId,
            EvaluationType = EvaluationTypes.Self,
            SubmittedAt = DateTime.UtcNow,
            Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = 4 } }
        };

    private async Task SeedScaleAssessmentAsync()
    {
        await using var db = _store.Open();
        if (await db.Assessments.AnyAsync(item => item.Code == "l06-scale"))
            return;
        db.Assessments.Add(AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = "l06-scale",
            Title = "مقیاس چرخه",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Questions =
            {
                new QuestionRecord
                {
                    Code = "q1",
                    SortOrder = 1,
                    QuestionType = "Scale",
                    Text = "نمره مقیاس",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = 0,
                    MaxValue = 10
                }
            }
        }, "seed"));
        await db.SaveChangesAsync();
    }

    private static EvaluationCycleRecord Cycle(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2027, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        };

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        await db.SaveChangesAsync();
    }

    private async Task<Employee> SeedEmployeeAsync(string lastName)
    {
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee((2100000000 + n).ToString(), $"l06-{n}@example.com");
        employee.LastName = lastName;
        db.Employees.Add(employee);
        var dept = new Department { Title = "چرخه-" + n, IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            DepartmentId = dept.DepartmentId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "L06-" + n.ToString("D5")
        });
        await db.SaveChangesAsync();
        return employee;
    }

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

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private sealed record Seeded(Guid EmployeeId, Guid CycleId, Guid VersionId, DateTime Start, DateTime End);

    private sealed class ConfirmingAuditLogger : IEncryptedAuditLogger
    {
        private readonly bool _confirm;
        public ConfirmingAuditLogger(bool confirm) => _confirm = confirm;
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) { }
        public Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
            => Task.FromResult(_confirm);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }
}
