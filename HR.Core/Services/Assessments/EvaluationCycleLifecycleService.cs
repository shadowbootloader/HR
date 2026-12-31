using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// گذار وضعیت چرخه و دروازه نهایی‌سازی.
    /// دروازه فقط دادهٔ ذخیره‌شده را می‌خواند و به دسترسی per-employee فراخوان وابسته نیست.
    /// کارمند حذف‌نرم از دامنهٔ دروازه کنار گذاشته می‌شود.
    /// چرخهٔ Active قدیمی بدون تصویر، کارمند مشمول ندارد؛ اعتراض و پرونده کمیته همچنان بررسی می‌شوند.
    /// </summary>
    public sealed class EvaluationCycleLifecycleService : IEvaluationCycleLifecycleService
    {
        public const string MissingCycleMessage = EvaluationCycleService.MissingCycleMessage;
        public const string InvalidLifecycleMessage = "وضعیت چرخه ارزیابی معتبر نیست.";
        public const string IllegalTransitionMessage = "این گذار وضعیت چرخه مجاز نیست و هیچ تغییری ذخیره نشد.";
        public const string SameLifecycleMessage = "چرخه هم‌اکنون در همین وضعیت است.";
        public const string MissingReasonMessage = "دلیل گذار وضعیت الزامی است.";
        public const string GateFailedMessage = "نهایی‌سازی چرخه انجام نشد. بررسی‌های ناموفق:";
        public const string FinalizeFromDraftMessage = "چرخه پیش‌نویس را نمی‌توان نهایی کرد.";
        public const string AlreadyFinalizedMessage = "این چرخه ارزیابی همین حالا نهایی شده است.";
        public const string ClosedCycleMessage = EvaluationCycleService.ClosedCycleMessage;
        public const string MissingWaiverReasonMessage = "دلیل چشم‌پوشی از الزام مدرک الزامی است.";
        public const string MissingCriterionMessage = EvidenceRequirementService.MissingCriterionMessage;
        public const string SelfWaiverDeniedMessage = "چشم‌پوشی برای پرونده خودتان مجاز نیست.";
        public const string WaiverEmployeeOutOfScopeMessage = "این کارمند در تصویر همین چرخه نیست.";
        public const string WaiverCriterionNotApplicableMessage = "این معیار یا شاخص برای کارمند در این چرخه اعمال نمی‌شود.";
        public const string WaiverAuditFailedMessage = "ثبت ممیزی چشم‌پوشی انجام نشد و هیچ تغییری ذخیره نشد.";
        public const string CancelActiveRequiresFinalizeMessage = "لغو چرخه فعال فقط با مجوز نهایی‌سازی مجاز است.";
        public const string CommitteeSchemaAbsentNote =
            "Committee schema is absent; required committee cases are treated as satisfied.";
        public const string SoftDeletedExcludedNote =
            "Soft-deleted employees are excluded from finalization gate scope.";
        public const string LegacyActiveNoSnapshotNote =
            "A legacy Active cycle with no snapshot has no in-scope employees; appeal and committee checks still run.";
        public const int MaxReasonLength = 1000;

        internal static Action? TestHookBeforeStoredRead;
        internal static Func<Task>? TestHookBeforeTransitionLock;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public EvaluationCycleLifecycleService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanFinalize => PermissionRuntime.Has(PermissionKeys.EvaluationCyclesFinalize);

        public static bool CanWaive
            => PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWaive)
                || PermissionRuntime.Has(PermissionKeys.EvaluationCyclesFinalize);

        public Task TransitionAsync(Guid cycleId, string toLifecycleStatus, string reason, CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Cycle",
                "Transition",
                "EvaluationCycle",
                () => TransitionCoreAsync(cycleId, toLifecycleStatus, reason, ct),
                cycleId.ToString());

        public async Task<FinalizationGateResult> EvaluateGateAsync(Guid cycleId, CancellationToken ct)
        {
            RequireGateRead();
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireGateRead();

            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);

            return await EvaluateGateCoreAsync(db, cycle, ct);
        }

        public Task FinalizeAsync(Guid cycleId, CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Cycle",
                "Finalize",
                "EvaluationCycle",
                () => FinalizeCoreAsync(cycleId, reason: null, ct),
                cycleId.ToString());

        public Task WaiveEvidenceAsync(
            Guid cycleId,
            Guid employeeId,
            string criterionCode,
            string reason,
            CancellationToken ct)
            => RecordGateDecisionAsync(
                cycleId,
                employeeId,
                CycleGateWaiverKinds.Evidence,
                criterionCode,
                CycleGateWaiverDecisions.Waived,
                reason,
                ct);

        public Task DecideKpiMissingAsync(
            Guid cycleId,
            Guid employeeId,
            string kpiCode,
            string reason,
            CancellationToken ct)
            => RecordGateDecisionAsync(
                cycleId,
                employeeId,
                CycleGateWaiverKinds.Kpi,
                kpiCode,
                CycleGateWaiverDecisions.Missing,
                reason,
                ct);

        public Task MarkInsufficientDataAsync(
            Guid cycleId,
            Guid employeeId,
            string reason,
            CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Cycle",
                "MarkInsufficientData",
                "EvaluationAggregate",
                () => MarkInsufficientDataCoreAsync(cycleId, employeeId, reason, ct),
                cycleId.ToString());

        public async Task<IReadOnlyList<CycleGateWaiverScopeRow>> ListWaiverScopeAsync(
            Guid cycleId,
            CancellationToken ct = default)
        {
            RequireWaiverAccess();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireWaiverAccess();

            var employees = await LoadInScopeEmployeesAsync(db, cycleId, ct);
            var rows = new List<CycleGateWaiverScopeRow>();
            foreach (var employee in employees)
            {
                var versionId = employee.JobProfileVersionId;
                var criteria = await LoadCriterionCodesAsync(db, versionId, ct);
                var kpis = versionId is Guid version
                    ? await db.JobProfileVersionKpis.AsNoTracking()
                        .Where(item => item.JobProfileVersionId == version)
                        .Select(item => item.Code)
                        .ToListAsync(ct)
                    : [];
                rows.Add(new CycleGateWaiverScopeRow
                {
                    EmployeeId = employee.EmployeeId,
                    EmployeeName = employee.DisplayName,
                    CriterionCodes = criteria,
                    KpiCodes = kpis
                });
            }

            return rows;
        }

        internal async Task<EvaluationCycleRecord> CloseThroughGateAsync(Guid cycleId, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            return await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
                var entity = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                if (EvaluationCycleStatuses.IsClosed(entity.Status) && !entity.IsActive)
                    throw new InvalidOperationException(EvaluationCycleService.AlreadyClosedMessage);

                var gate = await EvaluateGateCoreAsync(db, entity, ct);
                if (!gate.Passed)
                    throw new InvalidOperationException(gate.FormatFailures());

                var current = EvaluationCycleLifecycle.Resolve(entity);
                if (EvaluationCycleLifecycle.CanFinalizeFrom(current)
                    || string.Equals(entity.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                {
                    AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesFinalize);
                    ApplyLifecycle(db, entity, EvaluationCycleLifecycleStatuses.Finalized, reason: null);
                }
                else
                {
                    ApplyLifecycle(db, entity, EvaluationCycleLifecycleStatuses.Cancelled, reason: null);
                }

                await db.SaveChangesAsync(ct);
                return ToRecord(entity);
            });
        }

        private async Task TransitionCoreAsync(
            Guid cycleId,
            string toLifecycleStatus,
            string reason,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            var target = string.IsNullOrWhiteSpace(toLifecycleStatus) ? string.Empty : toLifecycleStatus.Trim();
            if (!EvaluationCycleLifecycle.IsDefined(target))
                throw new InvalidOperationException(InvalidLifecycleMessage);

            var trimmedReason = RequireReason(reason);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            var preview = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            var previewCurrent = EvaluationCycleLifecycle.Resolve(preview);
            EvaluationCycleLifecycle.EnsureAllowed(previewCurrent, target);

            if (string.Equals(target, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal))
            {
                AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesFinalize);
                await FinalizeCoreAsync(cycleId, trimmedReason, ct);
                return;
            }

            if (TestHookBeforeTransitionLock != null)
                await TestHookBeforeTransitionLock();

            var activating = string.Equals(previewCurrent, EvaluationCycleLifecycleStatuses.Draft, StringComparison.Ordinal)
                && string.Equals(target, EvaluationCycleLifecycleStatuses.Open, StringComparison.Ordinal);
            if (activating)
            {
                await ActivateThenMarkOpenAsync(preview, trimmedReason, ct);
                return;
            }

            await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
                var entity = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                var current = EvaluationCycleLifecycle.Resolve(entity);
                EvaluationCycleLifecycle.EnsureAllowed(current, target);
                if (string.Equals(target, EvaluationCycleLifecycleStatuses.Cancelled, StringComparison.Ordinal)
                    && (EvaluationCycleLifecycle.IsActiveLifecycle(current)
                        || string.Equals(entity.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal)))
                {
                    if (!PermissionRuntime.Has(PermissionKeys.EvaluationCyclesFinalize))
                        throw new UnauthorizedAccessException(CancelActiveRequiresFinalizeMessage);
                }

                ApplyLifecycle(db, entity, target, trimmedReason);
                await db.SaveChangesAsync(ct);
                return true;
            });
        }

        private async Task FinalizeCoreAsync(Guid cycleId, string? reason, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesFinalize);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesFinalize);

            await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesFinalize);
                var entity = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                var current = EvaluationCycleLifecycle.Resolve(entity);
                if (string.Equals(current, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal)
                    || (EvaluationCycleStatuses.IsClosed(entity.Status)
                        && string.Equals(entity.LifecycleStatus, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal)))
                {
                    throw new InvalidOperationException(AlreadyFinalizedMessage);
                }

                if (!EvaluationCycleLifecycle.CanFinalizeFrom(current)
                    && !string.Equals(entity.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(FinalizeFromDraftMessage);
                }

                var gate = await EvaluateGateCoreAsync(db, entity, ct);
                if (!gate.Passed)
                    throw new InvalidOperationException(gate.FormatFailures());

                ApplyLifecycle(
                    db,
                    entity,
                    EvaluationCycleLifecycleStatuses.Finalized,
                    string.IsNullOrWhiteSpace(reason) ? "نهایی‌سازی چرخه" : reason.Trim());
                await db.SaveChangesAsync(ct);
                return true;
            });
        }

        private async Task ActivateThenMarkOpenAsync(EvaluationCycle entity, string reason, CancellationToken ct)
        {
            var cycles = new EvaluationCycleService(_factory);
            await cycles.UpdateCycleAsync(new EvaluationCycleRecord
            {
                Id = entity.Id,
                Code = entity.Code,
                Title = entity.Title,
                StartDate = entity.StartDate,
                EndDate = entity.EndDate,
                Status = EvaluationCycleStatuses.Active,
                IsActive = true
            });

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, entity.Id, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
                var stored = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == entity.Id, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                if (EvaluationCycleLifecycle.IsTerminal(EvaluationCycleLifecycle.Resolve(stored))
                    || EvaluationCycleStatuses.IsClosed(stored.Status))
                {
                    throw new InvalidOperationException(ClosedCycleMessage);
                }

                stored.LifecycleStatus = EvaluationCycleLifecycleStatuses.Open;
                var last = await db.EvaluationCycleEvents
                    .Where(item => item.EvaluationCycleId == entity.Id)
                    .OrderByDescending(item => item.OccurredAt)
                    .ThenByDescending(item => item.Id)
                    .FirstOrDefaultAsync(ct);
                if (last != null && string.IsNullOrWhiteSpace(last.Reason))
                    last.Reason = EvaluationCycleEventWriter.Cut(reason, EvaluationCycleEventWriter.ReasonMaxLength);
                await db.SaveChangesAsync(ct);
            });
        }

        private Task RecordGateDecisionAsync(
            Guid cycleId,
            Guid employeeId,
            string kind,
            string code,
            string decision,
            string reason,
            CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Cycle",
                "GateWaiver",
                "CycleGateWaiverEvent",
                () => RecordGateDecisionCoreAsync(cycleId, employeeId, kind, code, decision, reason, ct),
                cycleId.ToString());

        private async Task RecordGateDecisionCoreAsync(
            Guid cycleId,
            Guid employeeId,
            string kind,
            string code,
            string decision,
            string reason,
            CancellationToken ct)
        {
            RequireWaiverAccess();
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(EvidenceRequirementService.MissingEmployeeMessage);
            if (string.IsNullOrWhiteSpace(code))
                throw new InvalidOperationException(MissingCriterionMessage);
            if (AuthSession.Current?.EmployeeId == employeeId)
                throw new InvalidOperationException(SelfWaiverDeniedMessage);

            var trimmedReason = string.IsNullOrWhiteSpace(reason)
                ? throw new InvalidOperationException(MissingWaiverReasonMessage)
                : reason.Trim();
            if (trimmedReason.Length > MaxReasonLength)
                trimmedReason = trimmedReason[..MaxReasonLength];

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireWaiverAccess();

            await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
            {
                var cycle = await db.EvaluationCycles.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                if (EvaluationCycleLifecycle.IsTerminal(EvaluationCycleLifecycle.Resolve(cycle))
                    || EvaluationCycleStatuses.IsClosed(cycle.Status))
                {
                    throw new InvalidOperationException(ClosedCycleMessage);
                }

                var scope = await LoadInScopeEmployeesAsync(db, cycleId, ct);
                var employee = scope.FirstOrDefault(item => item.EmployeeId == employeeId)
                    ?? throw new InvalidOperationException(WaiverEmployeeOutOfScopeMessage);
                var token = code.Trim();
                if (kind == CycleGateWaiverKinds.Evidence)
                {
                    var criteria = await LoadCriterionCodesAsync(db, employee.JobProfileVersionId, ct);
                    if (!criteria.Contains(token, StringComparer.Ordinal))
                        throw new InvalidOperationException(WaiverCriterionNotApplicableMessage);
                }
                else
                {
                    if (employee.JobProfileVersionId is not Guid version
                        || !await db.JobProfileVersionKpis.AsNoTracking()
                            .AnyAsync(item => item.JobProfileVersionId == version && item.Code == token, ct))
                    {
                        throw new InvalidOperationException(WaiverCriterionNotApplicableMessage);
                    }
                }

                db.CycleGateWaiverEvents.Add(new CycleGateWaiverEvent
                {
                    Id = Guid.NewGuid(),
                    EvaluationCycleId = cycleId,
                    EmployeeId = employeeId,
                    Kind = kind,
                    Code = token,
                    Decision = decision,
                    Reason = trimmedReason,
                    RecordedAt = DateTime.UtcNow,
                    RecordedBy = AuthSession.ActorName
                });

                if (kind == CycleGateWaiverKinds.Evidence)
                {
                    var existing = await db.EvidenceRequirementWaivers
                        .FirstOrDefaultAsync(
                            item => item.EvaluationCycleId == cycleId
                                && item.EmployeeId == employeeId
                                && item.CriterionCode == token,
                            ct);
                    if (existing == null)
                    {
                        db.EvidenceRequirementWaivers.Add(new EvidenceRequirementWaiver
                        {
                            Id = Guid.NewGuid(),
                            EvaluationCycleId = cycleId,
                            EmployeeId = employeeId,
                            CriterionCode = token,
                            Reason = trimmedReason,
                            WaivedAt = DateTime.UtcNow,
                            WaivedBy = AuthSession.ActorName
                        });
                    }
                }

                await db.SaveChangesAsync(ct);
                var confirmed = await EncryptedAudit.WriteAndConfirmAsync(new EncryptedAuditWrite
                {
                    Level = "Information",
                    Category = "Assessments.Cycle",
                    Operation = "GateWaiver",
                    EntityType = "CycleGateWaiverEvent",
                    EntityId = cycleId.ToString(),
                    Outcome = "success",
                    Message = kind + ":" + token + ":" + trimmedReason,
                    ActorUser = AuthSession.Current?.Username,
                    ActorRole = AuthSession.Current?.RoleLabel
                });
                if (!confirmed)
                    throw new InvalidOperationException(WaiverAuditFailedMessage);

                return true;
            });
        }

        private async Task MarkInsufficientDataCoreAsync(
            Guid cycleId,
            Guid employeeId,
            string reason,
            CancellationToken ct)
        {
            RequireWaiverAccess();
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(EvidenceRequirementService.MissingEmployeeMessage);
            if (AuthSession.Current?.EmployeeId == employeeId)
                throw new InvalidOperationException(SelfWaiverDeniedMessage);

            var trimmedReason = RequireReason(reason);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireWaiverAccess();

            await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
            {
                RequireWaiverAccess();
                var cycle = await db.EvaluationCycles.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                if (EvaluationCycleLifecycle.IsTerminal(EvaluationCycleLifecycle.Resolve(cycle))
                    || EvaluationCycleStatuses.IsClosed(cycle.Status))
                {
                    throw new InvalidOperationException(ClosedCycleMessage);
                }

                if (cycle.AggregationPolicyVersionId is not Guid policyId)
                    throw new InvalidOperationException("برای ثبت InsufficientData باید سیاست تجمیع چرخه وصل باشد.");

                var scope = await LoadInScopeEmployeesAsync(db, cycleId, ct);
                if (scope.All(item => item.EmployeeId != employeeId))
                    throw new InvalidOperationException(WaiverEmployeeOutOfScopeMessage);

                db.EvaluationAggregates.Add(new EvaluationAggregate
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employeeId,
                    EvaluationCycleId = cycleId,
                    PolicyVersionId = policyId,
                    Score = null,
                    Status = EvaluationAggregateStatuses.Draft,
                    ResultDecision = EvaluationAggregateResultDecisions.InsufficientData,
                    BreakdownJson = "{\"resultDecision\":\"InsufficientData\",\"reason\":\"" + trimmedReason.Replace("\"", "'") + "\"}",
                    ComputedAt = DateTime.UtcNow,
                    ComputedBy = AuthSession.ActorName
                });
                db.CycleGateWaiverEvents.Add(new CycleGateWaiverEvent
                {
                    Id = Guid.NewGuid(),
                    EvaluationCycleId = cycleId,
                    EmployeeId = employeeId,
                    Kind = CycleGateWaiverKinds.InsufficientData,
                    Code = CycleGateWaiverKinds.InsufficientData,
                    Decision = CycleGateWaiverDecisions.InsufficientData,
                    Reason = trimmedReason,
                    RecordedAt = DateTime.UtcNow,
                    RecordedBy = AuthSession.ActorName
                });
                await db.SaveChangesAsync(ct);
                var confirmed = await EncryptedAudit.WriteAndConfirmAsync(new EncryptedAuditWrite
                {
                    Level = "Information",
                    Category = "Assessments.Cycle",
                    Operation = "MarkInsufficientData",
                    EntityType = "CycleGateWaiverEvent",
                    EntityId = cycleId.ToString(),
                    Outcome = "success",
                    Message = CycleGateWaiverKinds.InsufficientData + ":" + trimmedReason,
                    ActorUser = AuthSession.Current?.Username,
                    ActorRole = AuthSession.Current?.RoleLabel
                });
                if (!confirmed)
                    throw new InvalidOperationException(WaiverAuditFailedMessage);

                return true;
            });
        }

        internal async Task<FinalizationGateResult> EvaluateGateCoreAsync(
            PersonnelDbContext db,
            EvaluationCycle cycle,
            CancellationToken ct)
        {
            var checks = new List<FinalizationGateCheck>();
            List<ScopeEmployee> employees;
            try
            {
                TestHookBeforeStoredRead?.Invoke();
                employees = await LoadInScopeEmployeesAsync(db, cycle.Id, ct);
            }
            catch (Exception ex)
            {
                checks.Add(Fail(FinalizationGateCheckCodes.PublishedAggregate, "نتیجه تجمیع", "خواندن دامنه چرخه ناموفق بود: " + ex.Message));
                return Finish(cycle.Id, checks);
            }

            AggregationPolicyVersion? policy = null;
            try
            {
                policy = await LoadPolicyAsync(db, cycle.AggregationPolicyVersionId, ct);
            }
            catch (Exception ex)
            {
                checks.Add(Fail(FinalizationGateCheckCodes.RequiredSources, "منابع الزامی", "خواندن سیاست تجمیع ناموفق بود: " + ex.Message));
            }

            foreach (var employee in employees)
            {
                await AddAggregateChecksAsync(db, cycle, employee, policy, checks, ct);
                await AddEvidenceChecksAsync(db, cycle.Id, employee, checks, ct);
                await AddKpiChecksAsync(db, cycle.Id, employee, checks, ct);
            }

            if (employees.Count == 0)
            {
                checks.Add(Pass(FinalizationGateCheckCodes.PublishedAggregate, "نتیجه تجمیع", "کارمند مشمولی در تصویر چرخه نیست."));
                checks.Add(Pass(FinalizationGateCheckCodes.RequiredSources, "منابع الزامی", "کارمند مشمولی برای بررسی منبع نیست."));
                checks.Add(Pass(FinalizationGateCheckCodes.EvidenceRequirements, "الزام مدرک", "کارمند مشمولی برای بررسی مدرک نیست."));
                checks.Add(Pass(FinalizationGateCheckCodes.KpiObservations, "مشاهده شاخص", "کارمند مشمولی برای بررسی شاخص نیست."));
            }

            await AddAppealCheckAsync(db, cycle.Id, checks, ct);
            await AddCommitteeCheckAsync(db, cycle.Id, employees.Select(item => item.EmployeeId).ToList(), checks, ct);
            return Finish(cycle.Id, checks);
        }

        private static async Task AddAggregateChecksAsync(
            PersonnelDbContext db,
            EvaluationCycle cycle,
            ScopeEmployee employee,
            AggregationPolicyVersion? policy,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            try
            {
                var latestQuery = db.EvaluationAggregates.AsNoTracking()
                    .Where(item => item.EvaluationCycleId == cycle.Id
                        && item.EmployeeId == employee.EmployeeId
                        && item.Status != EvaluationAggregateStatuses.Superseded);
                if (cycle.AggregationPolicyVersionId is Guid policyId)
                    latestQuery = latestQuery.Where(item => item.PolicyVersionId == policyId);

                var latest = await latestQuery
                    .OrderByDescending(item => item.ComputedAt)
                    .ThenByDescending(item => item.Id)
                    .FirstOrDefaultAsync(ct);

                var published = latest != null
                    && latest.Status == EvaluationAggregateStatuses.Published
                    && latest.Score != null;
                var insufficient = latest != null
                    && string.Equals(
                        latest.ResultDecision,
                        EvaluationAggregateResultDecisions.InsufficientData,
                        StringComparison.Ordinal);

                if (published || insufficient)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.PublishedAggregate,
                        "نتیجه تجمیع",
                        employee.DisplayName + ": " + (published
                            ? "نتیجه منتشرشده ثبت شده است."
                            : "تصمیم صریح InsufficientData ثبت شده است."),
                        employee.EmployeeId));
                }
                else
                {
                    checks.Add(Fail(
                        FinalizationGateCheckCodes.PublishedAggregate,
                        "نتیجه تجمیع",
                        employee.DisplayName + ": نتیجه منتشرشده یا تصمیم صریح InsufficientData برای سیاست جاری ثبت نشده است.",
                        employee.EmployeeId));
                }

                if (policy == null)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.RequiredSources,
                        "منابع الزامی",
                        employee.DisplayName + ": سیاست تجمیع وصل نشده و منبع الزامی تعریف نشده است.",
                        employee.EmployeeId));
                    return;
                }

                var sourceRows = await db.EvaluationSourceResults.AsNoTracking()
                    .Where(item => item.EvaluationCycleId == cycle.Id
                        && item.EmployeeId == employee.EmployeeId
                        && item.PolicyVersionId == policy.Id)
                    .ToListAsync(ct);
                if (sourceRows.Count == 0)
                {
                    checks.Add(Fail(
                        FinalizationGateCheckCodes.RequiredSources,
                        "منابع الزامی",
                        employee.DisplayName + ": هیچ ردیف منبع ذخیره‌شده‌ای برای سیاست جاری نیست.",
                        employee.EmployeeId));
                    return;
                }

                var missingSources = sourceRows.Where(item => item.MissingFlag).Select(item => item.EvaluationType).ToList();
                var failPolicy = string.Equals(policy.MissingSourcePolicy, AggregationMissingSourcePolicies.Fail, StringComparison.Ordinal);
                if (missingSources.Count == 0 || !failPolicy || insufficient)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.RequiredSources,
                        "منابع الزامی",
                        employee.DisplayName + ": " + (missingSources.Count == 0
                            ? "منابع الزامی طبق سیاست حاضر هستند."
                            : "منبع ناقص طبق سیاست نسخه پذیرفته شد."),
                        employee.EmployeeId));
                }
                else
                {
                    checks.Add(Fail(
                        FinalizationGateCheckCodes.RequiredSources,
                        "منابع الزامی",
                        employee.DisplayName + ": منبع الزامی طبق سیاست Fail حاضر نیست: " + string.Join("، ", missingSources),
                        employee.EmployeeId));
                }
            }
            catch (Exception ex)
            {
                checks.Add(Fail(
                    FinalizationGateCheckCodes.PublishedAggregate,
                    "نتیجه تجمیع",
                    employee.DisplayName + ": خواندن نتیجه ذخیره‌شده ناموفق بود: " + ex.Message,
                    employee.EmployeeId));
                checks.Add(Fail(
                    FinalizationGateCheckCodes.RequiredSources,
                    "منابع الزامی",
                    employee.DisplayName + ": خواندن منابع ذخیره‌شده ناموفق بود: " + ex.Message,
                    employee.EmployeeId));
            }
        }

        private static async Task AddEvidenceChecksAsync(
            PersonnelDbContext db,
            Guid cycleId,
            ScopeEmployee employee,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            try
            {
                var criteria = await LoadCriterionCodesAsync(db, employee.JobProfileVersionId, ct);
                if (criteria.Count == 0)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.EvidenceRequirements,
                        "الزام مدرک",
                        employee.DisplayName + ": الزام مدرکی تعریف نشده است.",
                        employee.EmployeeId));
                    return;
                }

                var requirementsQuery = db.EvidenceRequirements.AsNoTracking().AsQueryable();
                if (employee.JobProfileVersionId is Guid version)
                    requirementsQuery = requirementsQuery.Where(item => item.JobProfileVersionId == version);
                else
                    requirementsQuery = requirementsQuery.Where(item => item.JobProfileVersionId == null);
                var requirements = await requirementsQuery.ToListAsync(ct);

                var links = await db.AssessmentEvidenceCriterionLinks.AsNoTracking()
                    .Where(item => item.EmployeeId == employee.EmployeeId && item.EvaluationCycleId == cycleId)
                    .ToListAsync(ct);
                var evidenceIds = links.Select(item => item.EvidenceId).Distinct().ToList();
                var evidence = evidenceIds.Count == 0
                    ? new List<AssessmentEvidence>()
                    : await db.AssessmentEvidences.AsNoTracking()
                        .Where(item => evidenceIds.Contains(item.Id) && item.EmployeeId == employee.EmployeeId)
                        .ToListAsync(ct);

                var waivers = await db.CycleGateWaiverEvents.AsNoTracking()
                    .Where(item => item.EvaluationCycleId == cycleId
                        && item.EmployeeId == employee.EmployeeId
                        && item.Kind == CycleGateWaiverKinds.Evidence)
                    .ToListAsync(ct);

                var now = DateTime.UtcNow;
                foreach (var criterion in criteria)
                {
                    var criterionRequirements = requirements
                        .Where(item => string.Equals(item.CriterionCode, criterion, StringComparison.Ordinal))
                        .ToList();
                    var linkedIds = links
                        .Where(item => string.Equals(item.CriterionCode, criterion, StringComparison.Ordinal))
                        .Select(item => item.EvidenceId)
                        .ToHashSet();
                    var linked = evidence.Where(item => linkedIds.Contains(item.Id)).ToList();
                    var satisfied = criterionRequirements.All(requirement =>
                        linked.Count(item => EvidenceRequirementRules.Qualifies(item, requirement, now)) >= requirement.MinimumCount);
                    if (satisfied)
                    {
                        checks.Add(Pass(
                            FinalizationGateCheckCodes.EvidenceRequirements,
                            "الزام مدرک",
                            employee.DisplayName + " / معیار " + criterion + ": پوشش دارد.",
                            employee.EmployeeId));
                        continue;
                    }

                    var waiver = waivers
                        .Where(item => string.Equals(item.Code, criterion, StringComparison.Ordinal)
                            && !string.IsNullOrWhiteSpace(item.Reason))
                        .OrderByDescending(item => item.RecordedAt)
                        .ThenByDescending(item => item.Id)
                        .FirstOrDefault();
                    if (waiver != null)
                    {
                        checks.Add(Pass(
                            FinalizationGateCheckCodes.EvidenceRequirements,
                            "الزام مدرک",
                            employee.DisplayName + " / معیار " + criterion + ": با دلیل چشم‌پوشی شد.",
                            employee.EmployeeId));
                        continue;
                    }

                    checks.Add(Fail(
                        FinalizationGateCheckCodes.EvidenceRequirements,
                        "الزام مدرک",
                        employee.DisplayName + " / معیار " + criterion + ": مدرک کافی ندارد و چشم‌پوشی با دلیل ثبت نشده است.",
                        employee.EmployeeId));
                }
            }
            catch (Exception ex)
            {
                checks.Add(Fail(
                    FinalizationGateCheckCodes.EvidenceRequirements,
                    "الزام مدرک",
                    employee.DisplayName + ": خواندن مدرک ذخیره‌شده ناموفق بود: " + ex.Message,
                    employee.EmployeeId));
            }
        }

        private static async Task AddKpiChecksAsync(
            PersonnelDbContext db,
            Guid cycleId,
            ScopeEmployee employee,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            try
            {
                if (employee.JobProfileVersionId is not Guid versionId)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.KpiObservations,
                        "مشاهده شاخص",
                        employee.DisplayName + ": نسخه شناسنامه شغل شاخصی ندارد.",
                        employee.EmployeeId));
                    return;
                }

                var kpis = await db.JobProfileVersionKpis.AsNoTracking()
                    .Where(item => item.JobProfileVersionId == versionId)
                    .ToListAsync(ct);
                if (kpis.Count == 0)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.KpiObservations,
                        "مشاهده شاخص",
                        employee.DisplayName + ": شاخصی روی نسخه شناسنامه شغل نیست.",
                        employee.EmployeeId));
                    return;
                }

                var observations = await db.KpiObservations.AsNoTracking()
                    .Where(item => item.EmployeeId == employee.EmployeeId && item.EvaluationCycleId == cycleId)
                    .ToListAsync(ct);
                var decisions = await db.CycleGateWaiverEvents.AsNoTracking()
                    .Where(item => item.EvaluationCycleId == cycleId
                        && item.EmployeeId == employee.EmployeeId
                        && item.Kind == CycleGateWaiverKinds.Kpi)
                    .ToListAsync(ct);

                foreach (var kpi in kpis)
                {
                    var rows = observations
                        .Where(item => string.Equals(item.KpiCode, kpi.Code, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    var verified = rows.Any(item =>
                        string.Equals(item.Status, KpiObservationStatuses.Verified, StringComparison.Ordinal));
                    if (verified)
                    {
                        checks.Add(Pass(
                            FinalizationGateCheckCodes.KpiObservations,
                            "مشاهده شاخص",
                            employee.DisplayName + " / شاخص " + kpi.Code + ": تأیید شده است.",
                            employee.EmployeeId));
                        continue;
                    }

                    var decision = decisions
                        .Where(item => string.Equals(item.Code, kpi.Code, StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(item.Reason))
                        .OrderByDescending(item => item.RecordedAt)
                        .ThenByDescending(item => item.Id)
                        .FirstOrDefault();
                    if (decision != null)
                    {
                        checks.Add(Pass(
                            FinalizationGateCheckCodes.KpiObservations,
                            "مشاهده شاخص",
                            employee.DisplayName + " / شاخص " + kpi.Code + ": تصمیم صریح " + decision.Decision + " ثبت شده است.",
                            employee.EmployeeId));
                        continue;
                    }

                    var markedMissing = rows.Any(item =>
                        string.Equals(item.Status, KpiObservationStatuses.Missing, StringComparison.Ordinal));
                    var pending = rows.Any(item =>
                        item.Status is KpiObservationStatuses.PendingValidation
                            or KpiObservationStatuses.Rejected
                            or KpiObservationStatuses.Disputed);
                    var policy = JobProfileMissingDataPolicies.Normalize(kpi.MissingDataPolicy);
                    if (markedMissing && !pending && policy != JobProfileMissingDataPolicies.Fail)
                    {
                        checks.Add(Pass(
                            FinalizationGateCheckCodes.KpiObservations,
                            "مشاهده شاخص",
                            employee.DisplayName + " / شاخص " + kpi.Code + ": طبق سیاست نسخه ناقص علامت خورده است.",
                            employee.EmployeeId));
                        continue;
                    }

                    checks.Add(Fail(
                        FinalizationGateCheckCodes.KpiObservations,
                        "مشاهده شاخص",
                        pending
                            ? employee.DisplayName + " / شاخص " + kpi.Code + ": هنوز تأیید نشده است."
                            : employee.DisplayName + " / شاخص " + kpi.Code + ": تأیید نشده و تصمیم ناقص یا چشم‌پوشی ثبت نشده است.",
                        employee.EmployeeId));
                }
            }
            catch (Exception ex)
            {
                checks.Add(Fail(
                    FinalizationGateCheckCodes.KpiObservations,
                    "مشاهده شاخص",
                    employee.DisplayName + ": خواندن مشاهده شاخص ناموفق بود: " + ex.Message,
                    employee.EmployeeId));
            }
        }

        private static async Task AddAppealCheckAsync(
            PersonnelDbContext db,
            Guid cycleId,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            try
            {
                var open = await (
                    from appeal in db.AssessmentAppeals.AsNoTracking()
                    join attempt in db.AssessmentAttempts.AsNoTracking()
                        on appeal.AttemptId equals attempt.AttemptId
                    where attempt.EvaluationCycleId == cycleId
                        && (appeal.Status == AppealStatuses.Submitted || appeal.Status == AppealStatuses.UnderReview)
                    select appeal.Id)
                    .AnyAsync(ct);

                checks.Add(open
                    ? Fail(FinalizationGateCheckCodes.OpenAppeals, "اعتراض باز", "اعتراضی در وضعیت Submitted یا UnderReview باز است.")
                    : Pass(FinalizationGateCheckCodes.OpenAppeals, "اعتراض باز", "اعتراض بازی در این چرخه نیست."));
            }
            catch (Exception ex)
            {
                checks.Add(Fail(FinalizationGateCheckCodes.OpenAppeals, "اعتراض باز", "خواندن اعتراض ناموفق بود: " + ex.Message));
            }
        }

        /// <summary>
        /// پرونده Pending با پیوند چرخه، و پرونده Pending بدون CycleId برای کارمند مشمول، دروازه را می‌بندد.
        /// PR #134 بهتر است CycleId را الزامی کند.
        /// </summary>
        private static async Task AddCommitteeCheckAsync(
            PersonnelDbContext db,
            Guid cycleId,
            IReadOnlyCollection<Guid> inScopeEmployeeIds,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            try
            {
                var pending = await db.DecisionCases.AsNoTracking()
                    .AnyAsync(
                        item => item.Status == DecisionCaseStatuses.Pending
                            && (item.EvaluationCycleId == cycleId
                                || (item.EvaluationCycleId == null && inScopeEmployeeIds.Contains(item.EmployeeId))),
                        ct);
                checks.Add(pending
                    ? Fail(
                        FinalizationGateCheckCodes.CommitteeCases,
                        "پرونده کمیته",
                        "پرونده کمیته الزامی هنوز در وضعیت Pending است.")
                    : Pass(
                        FinalizationGateCheckCodes.CommitteeCases,
                        "پرونده کمیته",
                        "پرونده کمیته معلقی برای این چرخه نیست."));
            }
            catch (Exception ex) when (IsMissingCommitteeSchema(ex))
            {
                checks.Add(Pass(
                    FinalizationGateCheckCodes.CommitteeCases,
                    "پرونده کمیته",
                    CommitteeSchemaAbsentNote));
            }
            catch (Exception ex)
            {
                checks.Add(Fail(
                    FinalizationGateCheckCodes.CommitteeCases,
                    "پرونده کمیته",
                    "خواندن پرونده کمیته ناموفق بود: " + ex.Message));
            }
        }

        internal static bool IsMissingCommitteeSchema(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                var message = current.Message ?? string.Empty;
                if (message.Contains("DecisionCase", StringComparison.OrdinalIgnoreCase)
                    && (message.Contains("no such table", StringComparison.OrdinalIgnoreCase)
                        || message.Contains("Invalid object name", StringComparison.OrdinalIgnoreCase)
                        || message.Contains("does not exist", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// دامنه دروازه: کارکنان تصویر چرخه که حذف نرم نشده‌اند.
        /// چرخه Active بدون تصویر دامنه خالی دارد.
        /// </summary>
        private static async Task<List<ScopeEmployee>> LoadInScopeEmployeesAsync(
            PersonnelDbContext db,
            Guid cycleId,
            CancellationToken ct)
        {
            var snapshotId = await db.EvaluationCycleSnapshots.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId)
                .Select(item => (Guid?)item.Id)
                .FirstOrDefaultAsync(ct);
            if (snapshotId is not Guid snapshot)
                return [];

            var rows = await (
                from snap in db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
                join employee in db.Employees.AsNoTracking()
                    on snap.EmployeeId equals employee.EmployeeId
                where snap.CycleSnapshotId == snapshot && !employee.IsDeleted
                select new ScopeEmployee
                {
                    EmployeeId = employee.EmployeeId,
                    DisplayName = (employee.FirstName + " " + employee.LastName).Trim(),
                    JobProfileVersionId = snap.JobProfileVersionId
                })
                .ToListAsync(ct);

            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.DisplayName))
                    row.DisplayName = row.EmployeeId.ToString();
            }

            return rows
                .GroupBy(item => item.EmployeeId)
                .Select(group => group.First())
                .ToList();
        }

        private static async Task<List<string>> LoadCriterionCodesAsync(
            PersonnelDbContext db,
            Guid? versionId,
            CancellationToken ct)
        {
            var query = db.EvidenceRequirements.AsNoTracking().AsQueryable();
            query = versionId is Guid version
                ? query.Where(item => item.JobProfileVersionId == version)
                : query.Where(item => item.JobProfileVersionId == null);
            return await query.Select(item => item.CriterionCode).Distinct().ToListAsync(ct);
        }

        private static async Task<AggregationPolicyVersion?> LoadPolicyAsync(
            PersonnelDbContext db,
            Guid? policyVersionId,
            CancellationToken ct)
        {
            if (policyVersionId is not Guid id)
                return null;
            return await db.AggregationPolicyVersions.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == id, ct);
        }

        private static void ApplyLifecycle(
            PersonnelDbContext db,
            EvaluationCycle entity,
            string lifecycleStatus,
            string? reason)
        {
            var fromLifecycle = EvaluationCycleLifecycle.Resolve(entity);
            var fromLegacy = entity.Status;
            entity.LifecycleStatus = lifecycleStatus;
            entity.Status = EvaluationCycleLifecycle.LegacyStatus(lifecycleStatus);
            entity.IsActive = EvaluationCycleLifecycle.LegacyIsActive(lifecycleStatus);
            var eventFrom = string.Equals(fromLegacy, entity.Status, StringComparison.Ordinal)
                ? fromLifecycle
                : fromLegacy;
            var eventTo = string.Equals(fromLegacy, entity.Status, StringComparison.Ordinal)
                && !string.Equals(fromLifecycle, lifecycleStatus, StringComparison.Ordinal)
                ? lifecycleStatus
                : entity.Status;
            if (string.Equals(lifecycleStatus, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal)
                || string.Equals(lifecycleStatus, EvaluationCycleLifecycleStatuses.Cancelled, StringComparison.Ordinal)
                || string.Equals(lifecycleStatus, EvaluationCycleLifecycleStatuses.Superseded, StringComparison.Ordinal))
            {
                eventFrom = fromLegacy;
                eventTo = entity.Status;
            }

            EvaluationCycleEventWriter.Append(db, entity.Id, eventFrom, eventTo, reason);
        }

        private static void RequireGateRead()
        {
            AccessGuard.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite)
                && !PermissionRuntime.Has(PermissionKeys.EvaluationCyclesFinalize))
            {
                throw new UnauthorizedAccessException(
                    EmployeeReadAccess.IsSelfScoped
                        ? EmployeeReadAccess.SelfScopeDeniedMessage
                        : PermissionService.DeniedMessage);
            }
        }

        private static void RequireWaiverAccess()
        {
            AccessGuard.RequireAuthenticated();
            if (!CanWaive)
                throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
        }

        private static string RequireReason(string? reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException(MissingReasonMessage);
            var trimmed = reason.Trim();
            return trimmed.Length <= MaxReasonLength ? trimmed : trimmed[..MaxReasonLength];
        }

        private static FinalizationGateResult Finish(Guid cycleId, List<FinalizationGateCheck> checks)
            => new()
            {
                CycleId = cycleId,
                Passed = checks.TrueForAll(item => item.Passed),
                Checks = checks
            };

        private static FinalizationGateCheck Pass(string code, string label, string detail, Guid? employeeId = null)
            => new() { Code = code, Passed = true, Label = label, Detail = detail, EmployeeId = employeeId };

        private static FinalizationGateCheck Fail(string code, string label, string detail, Guid? employeeId = null)
            => new() { Code = code, Passed = false, Label = label, Detail = detail, EmployeeId = employeeId };

        private static EvaluationCycleRecord ToRecord(EvaluationCycle entity)
            => new()
            {
                Id = entity.Id,
                Code = entity.Code,
                Title = entity.Title,
                StartDate = entity.StartDate,
                EndDate = entity.EndDate,
                Status = entity.Status,
                LifecycleStatus = entity.LifecycleStatus,
                IsActive = entity.IsActive,
                CreatedAt = entity.CreatedAt,
                CreatedBy = entity.CreatedBy
            };

        private sealed class ScopeEmployee
        {
            public Guid EmployeeId { get; init; }
            public string DisplayName { get; set; } = string.Empty;
            public Guid? JobProfileVersionId { get; init; }
        }
    }

    public sealed class CycleGateWaiverScopeRow
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public IReadOnlyList<string> CriterionCodes { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> KpiCodes { get; init; } = Array.Empty<string>();
    }
}
