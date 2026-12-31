using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// گذار وضعیت چرخه و دروازه نهایی‌سازی. خواندن‌ها بدون ردیابی هستند.
    /// پرونده کمیته فقط وقتی جدول WP-L05 در دسترس باشد خوانده می‌شود.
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
        public const string CommitteeSchemaAbsentNote =
            "Committee schema is absent; required committee cases are treated as satisfied.";
        public const int MaxReasonLength = 1000;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly IEvaluationAggregationService _aggregation;
        private readonly IEvidenceRequirementService _evidence;
        private readonly KpiObservationService _kpis;

        public EvaluationCycleLifecycleService(IDbContextFactory<PersonnelDbContext> factory)
            : this(
                factory,
                new EvaluationAggregationService(factory),
                new EvidenceRequirementService(factory),
                new KpiObservationService(factory))
        {
        }

        public EvaluationCycleLifecycleService(
            IDbContextFactory<PersonnelDbContext> factory,
            IEvaluationAggregationService aggregation,
            IEvidenceRequirementService evidence,
            KpiObservationService kpis)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _aggregation = aggregation ?? throw new ArgumentNullException(nameof(aggregation));
            _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
            _kpis = kpis ?? throw new ArgumentNullException(nameof(kpis));
        }

        public static bool CanFinalize => PermissionRuntime.Has(PermissionKeys.EvaluationCyclesFinalize);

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
            => EncryptedAudit.WatchAsync(
                "Assessments.Cycle",
                "WaiveEvidence",
                "EvidenceRequirementWaiver",
                () => WaiveEvidenceCoreAsync(cycleId, employeeId, criterionCode, reason, ct),
                cycleId.ToString());

        internal async Task<EvaluationCycleRecord> CloseThroughGateAsync(Guid cycleId, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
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

            var entity = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            var current = EvaluationCycleLifecycle.Resolve(entity);
            EvaluationCycleLifecycle.EnsureAllowed(current, target);
            if (string.Equals(target, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal))
            {
                AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesFinalize);
                await FinalizeCoreAsync(cycleId, trimmedReason, ct);
                return;
            }

            var activating = string.Equals(current, EvaluationCycleLifecycleStatuses.Draft, StringComparison.Ordinal)
                && string.Equals(target, EvaluationCycleLifecycleStatuses.Open, StringComparison.Ordinal);
            if (activating)
            {
                await ActivateThenMarkOpenAsync(entity, trimmedReason, ct);
                return;
            }

            ApplyLifecycle(db, entity, target, trimmedReason);
            await db.SaveChangesAsync(ct);
        }

        private async Task FinalizeCoreAsync(Guid cycleId, string? reason, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesFinalize);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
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
            var stored = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == entity.Id, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            stored.LifecycleStatus = EvaluationCycleLifecycleStatuses.Open;
            var last = await db.EvaluationCycleEvents
                .Where(item => item.EvaluationCycleId == entity.Id)
                .OrderByDescending(item => item.OccurredAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);
            if (last != null && string.IsNullOrWhiteSpace(last.Reason))
                last.Reason = EvaluationCycleEventWriter.Cut(reason, EvaluationCycleEventWriter.ReasonMaxLength);
            await db.SaveChangesAsync(ct);
        }

        private async Task WaiveEvidenceCoreAsync(
            Guid cycleId,
            Guid employeeId,
            string criterionCode,
            string reason,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(EvidenceRequirementService.MissingEmployeeMessage);
            if (string.IsNullOrWhiteSpace(criterionCode))
                throw new InvalidOperationException(MissingCriterionMessage);
            var trimmedReason = string.IsNullOrWhiteSpace(reason)
                ? throw new InvalidOperationException(MissingWaiverReasonMessage)
                : reason.Trim();
            if (trimmedReason.Length > MaxReasonLength)
                trimmedReason = trimmedReason[..MaxReasonLength];

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            if (EvaluationCycleLifecycle.IsTerminal(EvaluationCycleLifecycle.Resolve(cycle))
                || EvaluationCycleStatuses.IsClosed(cycle.Status))
            {
                throw new InvalidOperationException(ClosedCycleMessage);
            }

            var code = criterionCode.Trim();
            var existing = await db.EvidenceRequirementWaivers
                .FirstOrDefaultAsync(
                    item => item.EvaluationCycleId == cycleId
                        && item.EmployeeId == employeeId
                        && item.CriterionCode == code,
                    ct);
            if (existing == null)
            {
                db.EvidenceRequirementWaivers.Add(new EvidenceRequirementWaiver
                {
                    Id = Guid.NewGuid(),
                    EvaluationCycleId = cycleId,
                    EmployeeId = employeeId,
                    CriterionCode = code,
                    Reason = trimmedReason,
                    WaivedAt = DateTime.UtcNow,
                    WaivedBy = AuthSession.ActorName
                });
            }
            else
            {
                existing.Reason = trimmedReason;
                existing.WaivedAt = DateTime.UtcNow;
                existing.WaivedBy = AuthSession.ActorName;
            }

            await db.SaveChangesAsync(ct);
        }

        private async Task<FinalizationGateResult> EvaluateGateCoreAsync(
            PersonnelDbContext db,
            EvaluationCycle cycle,
            CancellationToken ct)
        {
            var checks = new List<FinalizationGateCheck>();
            var employees = await LoadInScopeEmployeeIdsAsync(db, cycle.Id, ct);
            var policy = await LoadPolicyAsync(db, cycle.AggregationPolicyVersionId, ct);

            foreach (var employeeId in employees)
            {
                await AddAggregateChecksAsync(db, cycle, employeeId, policy, checks, ct);
                await AddEvidenceChecksAsync(db, cycle.Id, employeeId, checks, ct);
                await AddKpiChecksAsync(db, cycle.Id, employeeId, checks, ct);
            }

            if (employees.Count == 0)
            {
                checks.Add(Pass(FinalizationGateCheckCodes.PublishedAggregate, "نتیجه تجمیع", "کارمند مشمولی در تصویر چرخه نیست."));
                checks.Add(Pass(FinalizationGateCheckCodes.RequiredSources, "منابع الزامی", "کارمند مشمولی برای بررسی منبع نیست."));
                checks.Add(Pass(FinalizationGateCheckCodes.EvidenceRequirements, "الزام مدرک", "کارمند مشمولی برای بررسی مدرک نیست."));
                checks.Add(Pass(FinalizationGateCheckCodes.KpiObservations, "مشاهده شاخص", "کارمند مشمولی برای بررسی شاخص نیست."));
            }

            await AddAppealCheckAsync(db, cycle.Id, checks, ct);
            await AddCommitteeCheckAsync(db, cycle.Id, checks, ct);

            return new FinalizationGateResult
            {
                CycleId = cycle.Id,
                Passed = checks.TrueForAll(item => item.Passed),
                Checks = checks
            };
        }

        private async Task AddAggregateChecksAsync(
            PersonnelDbContext db,
            EvaluationCycle cycle,
            Guid employeeId,
            AggregationPolicyVersion? policy,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            EvaluationAggregateAudienceView? published = null;
            try
            {
                published = await _aggregation.GetPublishedAsync(cycle.Id, employeeId, ct);
            }
            catch (InvalidOperationException)
            {
                published = null;
            }

            var insufficient = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id
                    && item.EmployeeId == employeeId
                    && item.Score == null
                    && item.Status != EvaluationAggregateStatuses.Superseded)
                .OrderByDescending(item => item.ComputedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);

            var hasPublished = published != null && published.TotalScore != null;
            var hasInsufficient = insufficient != null;
            if (hasPublished || hasInsufficient)
            {
                checks.Add(Pass(
                    FinalizationGateCheckCodes.PublishedAggregate,
                    "نتیجه تجمیع",
                    hasPublished
                        ? "نتیجه منتشرشده برای کارمند مشمول ثبت شده است."
                        : "نتیجه InsufficientData برای کارمند مشمول ثبت شده است.",
                    employeeId));
            }
            else
            {
                checks.Add(Fail(
                    FinalizationGateCheckCodes.PublishedAggregate,
                    "نتیجه تجمیع",
                    "برای کارمند مشمول نتیجه منتشرشده یا InsufficientData ثبت نشده است.",
                    employeeId));
            }

            if (policy == null)
            {
                checks.Add(Pass(
                    FinalizationGateCheckCodes.RequiredSources,
                    "منابع الزامی",
                    "سیاست تجمیع وصل نشده و منبع الزامی تعریف نشده است.",
                    employeeId));
                return;
            }

            try
            {
                await _aggregation.GetReadinessAsync(cycle.Id, ct);
            }
            catch (InvalidOperationException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            var missingSources = await db.EvaluationSourceResults.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id
                    && item.EmployeeId == employeeId
                    && item.PolicyVersionId == policy.Id
                    && item.MissingFlag)
                .Select(item => item.EvaluationType)
                .ToListAsync(ct);

            var failPolicy = string.Equals(policy.MissingSourcePolicy, AggregationMissingSourcePolicies.Fail, StringComparison.Ordinal);
            if (missingSources.Count == 0 || !failPolicy || hasInsufficient)
            {
                checks.Add(Pass(
                    FinalizationGateCheckCodes.RequiredSources,
                    "منابع الزامی",
                    missingSources.Count == 0
                        ? "منابع الزامی طبق سیاست حاضر هستند."
                        : "منبع ناقص طبق سیاست نسخه پذیرفته شد.",
                    employeeId));
            }
            else
            {
                checks.Add(Fail(
                    FinalizationGateCheckCodes.RequiredSources,
                    "منابع الزامی",
                    "منبع الزامی طبق سیاست Fail حاضر نیست: " + string.Join("، ", missingSources),
                    employeeId));
            }
        }

        private async Task AddEvidenceChecksAsync(
            PersonnelDbContext db,
            Guid cycleId,
            Guid employeeId,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            var snapshot = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
                db, cycleId, new[] { employeeId }, ct);
            Guid? versionId = null;
            if (snapshot.HasSnapshot && snapshot.Employees.TryGetValue(employeeId, out var row))
                versionId = row.JobProfileVersionId;

            var requirementsQuery = db.EvidenceRequirements.AsNoTracking().AsQueryable();
            if (versionId is Guid version)
                requirementsQuery = requirementsQuery.Where(item => item.JobProfileVersionId == version);
            else
                requirementsQuery = requirementsQuery.Where(item => item.JobProfileVersionId == null);

            var criteria = await requirementsQuery
                .Select(item => item.CriterionCode)
                .Distinct()
                .ToListAsync(ct);
            if (criteria.Count == 0)
            {
                checks.Add(Pass(
                    FinalizationGateCheckCodes.EvidenceRequirements,
                    "الزام مدرک",
                    "الزام مدرکی برای این کارمند تعریف نشده است.",
                    employeeId));
                return;
            }

            var waivers = await db.EvidenceRequirementWaivers.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId && item.EmployeeId == employeeId)
                .ToListAsync(ct);

            foreach (var criterion in criteria)
            {
                CriterionEvidenceStatus status;
                try
                {
                    status = await _evidence.EvaluateCriterionAsync(employeeId, cycleId, criterion, ct);
                }
                catch (InvalidOperationException ex)
                {
                    checks.Add(Fail(
                        FinalizationGateCheckCodes.EvidenceRequirements,
                        "الزام مدرک",
                        ex.Message,
                        employeeId));
                    continue;
                }

                if (status is CriterionEvidenceStatus.Satisfied or CriterionEvidenceStatus.NotRequired)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.EvidenceRequirements,
                        "الزام مدرک",
                        "معیار " + criterion + " پوشش دارد.",
                        employeeId));
                    continue;
                }

                var waiver = waivers.FirstOrDefault(item =>
                    string.Equals(item.CriterionCode, criterion, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(item.Reason));
                if (waiver != null)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.EvidenceRequirements,
                        "الزام مدرک",
                        "معیار " + criterion + " با دلیل چشم‌پوشی شد.",
                        employeeId));
                    continue;
                }

                checks.Add(Fail(
                    FinalizationGateCheckCodes.EvidenceRequirements,
                    "الزام مدرک",
                    "معیار " + criterion + " مدرک کافی ندارد و چشم‌پوشی با دلیل ثبت نشده است.",
                    employeeId));
            }
        }

        private async Task AddKpiChecksAsync(
            PersonnelDbContext db,
            Guid cycleId,
            Guid employeeId,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            KpiObservationProvenance? provenance = null;
            try
            {
                provenance = await _kpis.GetProvenanceAsync(employeeId, cycleId, ct);
            }
            catch (InvalidOperationException)
            {
                checks.Add(Pass(
                    FinalizationGateCheckCodes.KpiObservations,
                    "مشاهده شاخص",
                    "نسخه شناسنامه شغل برای این کارمند شاخصی ندارد.",
                    employeeId));
                return;
            }

            var kpis = await db.JobProfileVersionKpis.AsNoTracking()
                .Where(item => item.JobProfileVersionId == provenance.JobProfileVersionId)
                .ToListAsync(ct);
            if (kpis.Count == 0)
            {
                checks.Add(Pass(
                    FinalizationGateCheckCodes.KpiObservations,
                    "مشاهده شاخص",
                    "شاخصی روی نسخه شناسنامه شغل نیست.",
                    employeeId));
                return;
            }

            foreach (var kpi in kpis)
            {
                var rows = provenance.Observations
                    .Where(item => string.Equals(item.KpiCode, kpi.Code, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var verified = rows.Any(item =>
                    string.Equals(item.Status, KpiObservationStatuses.Verified, StringComparison.Ordinal));
                if (verified)
                {
                    checks.Add(Pass(
                        FinalizationGateCheckCodes.KpiObservations,
                        "مشاهده شاخص",
                        "شاخص " + kpi.Code + " تأیید شده است.",
                        employeeId));
                    continue;
                }

                var markedMissing = rows.Count == 0
                    || rows.Any(item => string.Equals(item.Status, KpiObservationStatuses.Missing, StringComparison.Ordinal));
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
                        "شاخص " + kpi.Code + " طبق سیاست نسخه ناقص علامت خورده است.",
                        employeeId));
                    continue;
                }

                checks.Add(Fail(
                    FinalizationGateCheckCodes.KpiObservations,
                    "مشاهده شاخص",
                    pending
                        ? "شاخص " + kpi.Code + " هنوز تأیید نشده است."
                        : "شاخص " + kpi.Code + " تأیید نشده و سیاست نسخه مقدار ناقص را نمی‌پذیرد.",
                    employeeId));
            }
        }

        private static async Task AddAppealCheckAsync(
            PersonnelDbContext db,
            Guid cycleId,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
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

        /// <summary>
        /// WP-L05 هنوز سرویس کمیته ندارد. اگر جدول پرونده در این نوک نباشد، بررسی برقرار فرض می‌شود.
        /// پرونده Pending فقط وقتی ردیف پرونده برای همین چرخه وجود داشته باشد دروازه را می‌بندد.
        /// نبود پرونده یعنی الزام کمیته پیکربندی نشده است.
        /// </summary>
        private static async Task AddCommitteeCheckAsync(
            PersonnelDbContext db,
            Guid cycleId,
            List<FinalizationGateCheck> checks,
            CancellationToken ct)
        {
            try
            {
                var pending = await db.DecisionCases.AsNoTracking()
                    .AnyAsync(
                        item => item.EvaluationCycleId == cycleId
                            && item.Status == DecisionCaseStatuses.Pending,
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

        private static async Task<List<Guid>> LoadInScopeEmployeeIdsAsync(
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

            return await db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
                .Where(item => item.CycleSnapshotId == snapshot)
                .Select(item => item.EmployeeId)
                .Distinct()
                .ToListAsync(ct);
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
            if (EmployeeReadAccess.IsSelfScoped)
                throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
            if (!PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite)
                && !PermissionRuntime.Has(PermissionKeys.EvaluationCyclesFinalize))
            {
                throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
            }
        }

        private static string RequireReason(string? reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException(MissingReasonMessage);
            var trimmed = reason.Trim();
            return trimmed.Length <= MaxReasonLength ? trimmed : trimmed[..MaxReasonLength];
        }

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
    }
}
