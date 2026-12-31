using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// ثبت، تأیید، اصلاح و ارزیابی مشاهده شاخص با ردپای نسخه شناسنامه شغل.
    /// فرمول نمره همان <see cref="JobProfileService.EvaluateKpiScore"/> است.
    /// </summary>
    public sealed class KpiObservationService : IKpiObservationService
    {
        public const string MissingDraftMessage = "پیش‌نویس مشاهده شاخص الزامی است.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string MissingObservationMessage = "مشاهده شاخص یافت نشد.";
        public const string MissingVersionMessage = "نسخه شناسنامه شغل برای این کارمند در چرخه یافت نشد.";
        public const string MissingKpiMessage = "شاخص نسخه شناسنامه شغل یافت نشد.";
        public const string WrongCycleMessage = "چرخه مشاهده شاخص با تصویر چرخه کارمند یکی نیست.";
        public const string WrongVersionMessage = "نسخه شناسنامه شغل با تصویر چرخه کارمند یکی نیست.";
        public const string WrongUnitMessage = "واحد مشاهده با واحد شاخص یکی نیست.";
        public const string MissingUnitMessage = "واحد مشاهده شاخص الزامی است.";
        public const string DuplicatePeriodMessage = "برای این شاخص در همین دوره مشاهده ثبت شده است.";
        public const string InvalidPeriodMessage = "بازه دوره مشاهده معتبر نیست.";
        public const string PeriodOutsideCycleMessage = "دوره مشاهده باید داخل بازه چرخه ارزیابی باشد.";
        public const string InvalidSourceKindMessage = "منبع مشاهده شاخص معتبر نیست.";
        public const string InvalidStatusMessage = "وضعیت مشاهده شاخص معتبر نیست.";
        public const string MissingReasonMessage = "دلیل تغییر وضعیت یا اصلاح الزامی است.";
        public const string ClosedCycleWriteMessage = "چرخه بسته‌شده مشاهده شاخص را نمی‌پذیرد.";
        public const string PlannedCycleWriteMessage = "ثبت مشاهده شاخص فقط برای چرخه فعال مجاز است.";
        public const string PublishedAggregateDeleteMessage =
            "حذف فیزیکی مشاهده‌ای که در نتیجه منتشرشده به کار رفته مجاز نیست.";
        public const string MissingRawMessage = "مقدار خام مشاهده شاخص الزامی است.";
        public const string KpiCodeMismatchMessage = "شناسه شاخص با ردیف نسخه یکی نیست.";
        public const string ReadDeniedMessage = "مشاهده ردپای شاخص این کارمند مجاز نیست.";
        public const string AuditFailedMessage = "ثبت دلیل تأیید مشاهده شاخص انجام نشد و تغییر وضعیت برگشت.";
        public const string VersionReadDeniedMessage = "خواندن نسخه شناسنامه شغل برای بازتولید نمره مجاز نیست.";
        public const string ObservationSetMismatchMessage = "فهرست مشاهده با نسخه شناسنامه شغل یکی نیست.";
        public const int MaxUnitLength = 32;
        public const int MaxSourceRefLength = 200;
        public const int MaxReasonLength = 1000;

        private static readonly HashSet<string> VerifyStatuses = new(StringComparer.Ordinal)
        {
            KpiObservationStatuses.Verified,
            KpiObservationStatuses.Rejected,
            KpiObservationStatuses.Disputed,
            KpiObservationStatuses.Excluded
        };

        private static readonly HashSet<string> SourceKinds = new(StringComparer.Ordinal)
        {
            KpiObservationSourceKinds.Manual,
            KpiObservationSourceKinds.Import,
            KpiObservationSourceKinds.System
        };

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly JobProfileService _profiles;

        public KpiObservationService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _profiles = new JobProfileService(factory);
        }

        public static bool CanOpenScreen
            => PermissionRuntime.Has(PermissionKeys.KpiReadSelf)
                || PermissionRuntime.Has(PermissionKeys.KpiReadUnit)
                || PermissionRuntime.Has(PermissionKeys.KpiRecord)
                || PermissionRuntime.Has(PermissionKeys.KpiVerify);

        public Task<KpiObservationRecord> RecordAsync(KpiObservationDraft draft, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.KpiObservation",
                "Record",
                "KpiObservation",
                () => RecordCoreAsync(draft, ct),
                draft?.EmployeeId.ToString());

        public Task<KpiObservationRecord> VerifyAsync(
            Guid observationId,
            string status,
            string reason,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.KpiObservation",
                "Verify",
                "KpiObservation",
                () => VerifyCoreAsync(observationId, status, reason, ct),
                observationId.ToString());

        public Task<KpiObservationRecord> CorrectAsync(
            Guid observationId,
            decimal newRaw,
            string reason,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.KpiObservation",
                "Correct",
                "KpiObservation",
                () => CorrectCoreAsync(observationId, newRaw, reason, ct),
                observationId.ToString());

        public Task DeleteAsync(Guid observationId, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.KpiObservation",
                "Delete",
                "KpiObservation",
                () => DeleteCoreAsync(observationId, ct),
                observationId.ToString());

        public async Task<JobProfileKpiEvaluationResult> EvaluateCycleAsync(
            Guid employeeId,
            Guid cycleId,
            CancellationToken ct = default)
        {
            var provenance = await LoadProvenanceAsync(employeeId, cycleId, evaluate: true, ct);
            return provenance.Evaluation
                ?? throw new InvalidOperationException(MissingVersionMessage);
        }

        public Task<KpiObservationProvenance> GetProvenanceAsync(
            Guid employeeId,
            Guid cycleId,
            CancellationToken ct = default)
            => LoadProvenanceAsync(employeeId, cycleId, evaluate: true, ct);

        public async Task<IReadOnlyList<KpiObservationCycleOption>> ListCyclesAsync(
            Guid employeeId,
            CancellationToken ct = default)
        {
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            await RequireReadAsync(db, employeeId, ct);

            var snapshotCycleIds = await (
                from row in db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
                join snapshot in db.EvaluationCycleSnapshots.AsNoTracking()
                    on row.CycleSnapshotId equals snapshot.Id
                where row.EmployeeId == employeeId
                select snapshot.EvaluationCycleId)
                .Distinct()
                .ToListAsync(ct);

            var cycles = await db.EvaluationCycles.AsNoTracking()
                .Where(item => snapshotCycleIds.Contains(item.Id))
                .OrderByDescending(item => item.StartDate)
                .ThenBy(item => item.Title)
                .Select(item => new KpiObservationCycleOption
                {
                    CycleId = item.Id,
                    Title = item.Title,
                    Status = item.Status
                })
                .ToListAsync(ct);
            return cycles;
        }

        public async Task<IReadOnlyList<KpiObservationEmployeeOption>> ListEmployeesAsync(
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (HasCrossEmployeeWrite())
            {
                var rows = await db.Employees.AsNoTracking()
                    .Where(item => !item.IsDeleted)
                    .OrderBy(item => item.LastName)
                    .ThenBy(item => item.FirstName)
                    .Select(item => new KpiObservationEmployeeOption
                    {
                        EmployeeId = item.EmployeeId,
                        DisplayName = item.FirstName + " " + item.LastName
                    })
                    .ToListAsync(ct);
                return rows;
            }

            if (PermissionRuntime.Has(PermissionKeys.KpiReadUnit))
            {
                var managed = await LoadManagedDepartmentIdsAsync(db, ct);
                var unitIds = await db.EmployeeSupplements.AsNoTracking()
                    .Where(item => item.DepartmentId != null && managed.Contains(item.DepartmentId.Value))
                    .Select(item => item.EmployeeId)
                    .ToListAsync(ct);
                var selfId = AuthSession.Current?.EmployeeId;
                if (selfId is Guid self && PermissionRuntime.Has(PermissionKeys.KpiReadSelf) && !unitIds.Contains(self))
                    unitIds.Add(self);

                return await db.Employees.AsNoTracking()
                    .Where(item => !item.IsDeleted && unitIds.Contains(item.EmployeeId))
                    .OrderBy(item => item.LastName)
                    .ThenBy(item => item.FirstName)
                    .Select(item => new KpiObservationEmployeeOption
                    {
                        EmployeeId = item.EmployeeId,
                        DisplayName = item.FirstName + " " + item.LastName
                    })
                    .ToListAsync(ct);
            }

            if (!PermissionRuntime.Has(PermissionKeys.KpiReadSelf))
                throw new UnauthorizedAccessException(ReadDeniedMessage);

            var ownId = AuthSession.Current?.EmployeeId
                ?? throw new UnauthorizedAccessException(ReadDeniedMessage);
            var own = await db.Employees.AsNoTracking()
                .Where(item => item.EmployeeId == ownId && !item.IsDeleted)
                .Select(item => new KpiObservationEmployeeOption
                {
                    EmployeeId = item.EmployeeId,
                    DisplayName = item.FirstName + " " + item.LastName
                })
                .FirstOrDefaultAsync(ct);
            return own == null
                ? Array.Empty<KpiObservationEmployeeOption>()
                : new[] { own };
        }

        public async Task<JobProfileKpiEvaluationResult> ReproduceAsync(
            Guid jobProfileVersionId,
            IReadOnlyList<Guid> observationIds,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(observationIds);
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var observations = observationIds.Count == 0
                ? new List<KpiObservation>()
                : await db.KpiObservations.AsNoTracking()
                    .Where(item => observationIds.Contains(item.Id))
                    .ToListAsync(ct);
            if (observations.Count != observationIds.Distinct().Count())
                throw new InvalidOperationException(MissingObservationMessage);

            foreach (var observation in observations)
            {
                await RequireReadAsync(db, observation.EmployeeId, ct);
                if (observation.JobProfileVersionId != jobProfileVersionId)
                    throw new InvalidOperationException(ObservationSetMismatchMessage);
            }

            await RequireVersionReadAsync(db, jobProfileVersionId, ct);
            var kpis = await LoadVersionKpiRecordsAsync(db, jobProfileVersionId, ct);
            if (kpis.Count == 0
                && !await db.JobProfileVersions.AsNoTracking().AnyAsync(item => item.Id == jobProfileVersionId, ct))
                throw new InvalidOperationException(MissingVersionMessage);

            var actuals = BuildVerifiedDictionary(observations);
            return _profiles.EvaluateKpiScore(kpis, actuals);
        }

        private async Task<KpiObservationRecord> RecordCoreAsync(KpiObservationDraft draft, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.KpiRecord);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.EmployeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);
            if (draft.EvaluationCycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            var sourceKind = NormalizeToken(draft.SourceKind);
            if (!SourceKinds.Contains(sourceKind))
                throw new InvalidOperationException(InvalidSourceKindMessage);
            if (draft.PeriodStart > draft.PeriodEnd)
                throw new InvalidOperationException(InvalidPeriodMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.KpiRecord);

            var employee = await db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(item => item.EmployeeId == draft.EmployeeId && !item.IsDeleted, ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);
            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == draft.EvaluationCycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            EnsureWritableCycle(cycle);
            EnsurePeriodInsideCycle(draft.PeriodStart, draft.PeriodEnd, cycle);

            var versionId = await RequireSnapshotVersionAsync(db, cycle.Id, employee.EmployeeId, ct);
            if (draft.JobProfileVersionId != Guid.Empty && draft.JobProfileVersionId != versionId)
                throw new InvalidOperationException(WrongVersionMessage);
            if (draft.EvaluationCycleId != cycle.Id)
                throw new InvalidOperationException(WrongCycleMessage);

            var kpi = await ResolveVersionKpiAsync(db, versionId, draft, ct);
            var unit = NormalizeUnit(draft.Unit);
            EnsureUnitMatches(kpi, unit, draft.RawValue);

            var duplicate = await db.KpiObservations.AsNoTracking()
                .AnyAsync(item => item.EmployeeId == employee.EmployeeId
                    && item.EvaluationCycleId == cycle.Id
                    && item.JobProfileVersionKpiId == kpi.Id
                    && item.PeriodStart == draft.PeriodStart
                    && item.PeriodEnd == draft.PeriodEnd
                    && item.Status != KpiObservationStatuses.Rejected
                    && item.Status != KpiObservationStatuses.Excluded, ct);
            if (duplicate)
                throw new InvalidOperationException(DuplicatePeriodMessage);

            var status = ResolveRecordStatus(draft);
            var normalized = ComputeNormalized(kpi, draft.RawValue);
            var entity = new KpiObservation
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.EmployeeId,
                EvaluationCycleId = cycle.Id,
                JobProfileVersionId = versionId,
                JobProfileVersionKpiId = kpi.Id,
                KpiCode = kpi.Code,
                PeriodStart = draft.PeriodStart,
                PeriodEnd = draft.PeriodEnd,
                RawValue = draft.RawValue,
                Unit = unit,
                NormalizedValue = normalized,
                SourceKind = sourceKind,
                SourceRef = TrimToLength(draft.SourceRef, MaxSourceRefLength),
                ObservedAt = draft.ObservedAt,
                RecordedAt = DateTime.UtcNow,
                RecordedBy = AuthSession.ActorName,
                Status = status
            };
            db.KpiObservations.Add(entity);
            await db.SaveChangesAsync(ct);
            return ToRecord(entity, Array.Empty<KpiObservationCorrection>());
        }

        private async Task<KpiObservationRecord> VerifyCoreAsync(
            Guid observationId,
            string status,
            string reason,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.KpiVerify);
            if (observationId == Guid.Empty)
                throw new InvalidOperationException(MissingObservationMessage);
            var nextStatus = NormalizeToken(status);
            if (!VerifyStatuses.Contains(nextStatus))
                throw new InvalidOperationException(InvalidStatusMessage);
            var trimmedReason = RequireReason(reason);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.KpiVerify);

            var entity = await db.KpiObservations.FirstOrDefaultAsync(item => item.Id == observationId, ct)
                ?? throw new InvalidOperationException(MissingObservationMessage);
            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == entity.EvaluationCycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            EnsureWritableCycle(cycle);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            entity.Status = nextStatus;
            entity.VerifiedBy = AuthSession.ActorName;
            entity.VerifiedAt = DateTime.UtcNow;
            if (nextStatus == KpiObservationStatuses.Verified && entity.RawValue is decimal raw)
            {
                var kpi = await db.JobProfileVersionKpis.AsNoTracking()
                    .FirstAsync(item => item.Id == entity.JobProfileVersionKpiId, ct);
                entity.NormalizedValue = ComputeNormalized(kpi, raw);
            }

            await db.SaveChangesAsync(ct);
            var confirmed = await EncryptedAudit.WriteAndConfirmAsync(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = "Assessments.KpiObservation",
                Operation = "VerifyReason",
                EntityType = "KpiObservation",
                EntityId = entity.Id.ToString(),
                Outcome = "success",
                Message = trimmedReason,
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel
            });
            if (!confirmed)
            {
                await tx.RollbackAsync(ct);
                throw new InvalidOperationException(AuditFailedMessage);
            }

            await tx.CommitAsync(ct);
            return await LoadRecordAsync(db, entity.Id, ct);
        }

        private async Task<KpiObservationRecord> CorrectCoreAsync(
            Guid observationId,
            decimal newRaw,
            string reason,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.KpiVerify);
            if (observationId == Guid.Empty)
                throw new InvalidOperationException(MissingObservationMessage);
            var trimmedReason = RequireReason(reason);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.KpiVerify);

            var entity = await db.KpiObservations.FirstOrDefaultAsync(item => item.Id == observationId, ct)
                ?? throw new InvalidOperationException(MissingObservationMessage);
            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == entity.EvaluationCycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            EnsureWritableCycle(cycle);

            var kpi = await db.JobProfileVersionKpis.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == entity.JobProfileVersionKpiId, ct)
                ?? throw new InvalidOperationException(MissingKpiMessage);

            var previous = entity.RawValue;
            var correction = new KpiObservationCorrection
            {
                Id = Guid.NewGuid(),
                ObservationId = entity.Id,
                PreviousRawValue = previous,
                NewRawValue = newRaw,
                Reason = trimmedReason,
                ApprovedBy = AuthSession.ActorName,
                CorrectedAt = DateTime.UtcNow,
                CorrectedBy = AuthSession.ActorName
            };
            db.KpiObservationCorrections.Add(correction);
            entity.RawValue = newRaw;
            entity.NormalizedValue = ComputeNormalized(kpi, newRaw);
            if (entity.Status == KpiObservationStatuses.Missing)
                entity.Status = KpiObservationStatuses.PendingValidation;
            await db.SaveChangesAsync(ct);
            return await LoadRecordAsync(db, entity.Id, ct);
        }

        private async Task DeleteCoreAsync(Guid observationId, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.KpiVerify);
            if (observationId == Guid.Empty)
                throw new InvalidOperationException(MissingObservationMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.KpiVerify);

            var entity = await db.KpiObservations.FirstOrDefaultAsync(item => item.Id == observationId, ct)
                ?? throw new InvalidOperationException(MissingObservationMessage);

            var usedByPublished = await db.EvaluationAggregates.AsNoTracking()
                .AnyAsync(item => item.EmployeeId == entity.EmployeeId
                    && item.EvaluationCycleId == entity.EvaluationCycleId
                    && item.Status == EvaluationAggregateStatuses.Published, ct);
            if (usedByPublished)
                throw new InvalidOperationException(PublishedAggregateDeleteMessage);

            var corrections = await db.KpiObservationCorrections
                .Where(item => item.ObservationId == entity.Id)
                .ToListAsync(ct);
            db.KpiObservationCorrections.RemoveRange(corrections);
            db.KpiObservations.Remove(entity);
            await db.SaveChangesAsync(ct);
        }

        private async Task<KpiObservationProvenance> LoadProvenanceAsync(
            Guid employeeId,
            Guid cycleId,
            bool evaluate,
            CancellationToken ct)
        {
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            await RequireReadAsync(db, employeeId, ct);

            var employee = await db.Employees.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && !item.IsDeleted)
                .Select(item => new { item.EmployeeId, item.FirstName, item.LastName })
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);
            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);

            var versionId = await RequireSnapshotVersionAsync(db, cycle.Id, employee.EmployeeId, ct);
            var version = await db.JobProfileVersions.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == versionId, ct)
                ?? throw new InvalidOperationException(MissingVersionMessage);

            var observations = await db.KpiObservations.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && item.EvaluationCycleId == cycleId)
                .OrderBy(item => item.KpiCode)
                .ThenBy(item => item.PeriodStart)
                .ThenBy(item => item.RecordedAt)
                .ThenBy(item => item.Id)
                .ToListAsync(ct);
            var observationIds = observations.Select(item => item.Id).ToList();
            var corrections = observationIds.Count == 0
                ? new List<KpiObservationCorrection>()
                : await db.KpiObservationCorrections.AsNoTracking()
                    .Where(item => observationIds.Contains(item.ObservationId))
                    .OrderBy(item => item.CorrectedAt)
                    .ThenBy(item => item.Id)
                    .ToListAsync(ct);
            var correctionsByObservation = corrections
                .GroupBy(item => item.ObservationId)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<KpiObservationCorrection>)group.ToList());

            JobProfileKpiEvaluationResult? evaluation = null;
            if (evaluate)
            {
                var kpis = await LoadVersionKpiRecordsAsync(db, versionId, ct);
                evaluation = _profiles.EvaluateKpiScore(kpis, BuildVerifiedDictionary(observations));
            }

            return new KpiObservationProvenance
            {
                EmployeeId = employee.EmployeeId,
                EmployeeName = employee.FirstName + " " + employee.LastName,
                EvaluationCycleId = cycle.Id,
                CycleTitle = cycle.Title,
                JobProfileVersionId = version.Id,
                VersionNumber = version.VersionNumber,
                ProfileCode = version.Code,
                ProfileTitle = version.Title,
                ObservationIds = observationIds,
                Observations = observations
                    .Select(item => ToRecord(
                        item,
                        correctionsByObservation.TryGetValue(item.Id, out var rows)
                            ? rows
                            : Array.Empty<KpiObservationCorrection>()))
                    .ToList(),
                Evaluation = evaluation,
                CanRecord = PermissionRuntime.Has(PermissionKeys.KpiRecord)
                    && cycle.Status == EvaluationCycleStatuses.Active,
                CanVerify = PermissionRuntime.Has(PermissionKeys.KpiVerify)
                    && cycle.Status == EvaluationCycleStatuses.Active
            };
        }

        private static bool HasCrossEmployeeWrite()
            => PermissionRuntime.Has(PermissionKeys.KpiRecord)
                || PermissionRuntime.Has(PermissionKeys.KpiVerify);

        private static async Task RequireReadAsync(PersonnelDbContext db, Guid employeeId, CancellationToken ct)
        {
            AccessGuard.RequireAuthenticated();
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            if (HasCrossEmployeeWrite())
                return;

            if (PermissionRuntime.Has(PermissionKeys.KpiReadUnit)
                && await IsInManagedUnitAsync(db, employeeId, ct))
                return;

            if (PermissionRuntime.Has(PermissionKeys.KpiReadSelf)
                && AuthSession.Current?.EmployeeId == employeeId)
                return;

            if (PermissionRuntime.Has(PermissionKeys.KpiReadSelf)
                || PermissionRuntime.Has(PermissionKeys.KpiReadUnit))
                throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);

            throw new UnauthorizedAccessException(ReadDeniedMessage);
        }

        private static async Task RequireVersionReadAsync(
            PersonnelDbContext db,
            Guid jobProfileVersionId,
            CancellationToken ct)
        {
            if (jobProfileVersionId == Guid.Empty)
                throw new InvalidOperationException(MissingVersionMessage);
            if (!await db.JobProfileVersions.AsNoTracking().AnyAsync(item => item.Id == jobProfileVersionId, ct))
                throw new InvalidOperationException(MissingVersionMessage);

            if (HasCrossEmployeeWrite())
                return;

            var employeeIds = await (
                from row in db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
                where row.JobProfileVersionId == jobProfileVersionId
                select row.EmployeeId)
                .Distinct()
                .ToListAsync(ct);

            foreach (var employeeId in employeeIds)
            {
                try
                {
                    await RequireReadAsync(db, employeeId, ct);
                    return;
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            throw new UnauthorizedAccessException(VersionReadDeniedMessage);
        }

        private static async Task<bool> IsInManagedUnitAsync(
            PersonnelDbContext db,
            Guid employeeId,
            CancellationToken ct)
        {
            var managed = await LoadManagedDepartmentIdsAsync(db, ct);
            if (managed.Count == 0)
                return false;
            var departmentId = await db.EmployeeSupplements.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId)
                .Select(item => item.DepartmentId)
                .FirstOrDefaultAsync(ct);
            return departmentId is short id && managed.Contains(id);
        }

        private static async Task<HashSet<short>> LoadManagedDepartmentIdsAsync(
            PersonnelDbContext db,
            CancellationToken ct)
        {
            var managerId = AuthSession.Current?.EmployeeId;
            if (managerId is not Guid linked)
                return new HashSet<short>();

            var departments = await db.Departments.AsNoTracking()
                .Select(item => new { item.DepartmentId, item.ParentDepartmentId, item.ManagerEmployeeId })
                .ToListAsync(ct);
            var managed = departments
                .Where(item => item.ManagerEmployeeId == linked)
                .Select(item => item.DepartmentId)
                .ToHashSet();
            var changed = true;
            while (changed)
            {
                changed = false;
                foreach (var department in departments)
                {
                    if (department.ParentDepartmentId is short parent
                        && managed.Contains(parent)
                        && managed.Add(department.DepartmentId))
                        changed = true;
                }
            }

            return managed;
        }

        private static async Task<Guid> RequireSnapshotVersionAsync(
            PersonnelDbContext db,
            Guid cycleId,
            Guid employeeId,
            CancellationToken ct)
        {
            var loaded = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
                db,
                cycleId,
                new[] { employeeId },
                ct);
            if (!loaded.HasSnapshot
                || !loaded.Employees.TryGetValue(employeeId, out var row)
                || row.Kind != EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile
                || row.JobProfileVersionId is not Guid versionId)
            {
                throw new InvalidOperationException(WrongCycleMessage);
            }

            return versionId;
        }

        private static async Task<JobProfileVersionKpi> ResolveVersionKpiAsync(
            PersonnelDbContext db,
            Guid versionId,
            KpiObservationDraft draft,
            CancellationToken ct)
        {
            JobProfileVersionKpi? kpi = null;
            if (draft.JobProfileVersionKpiId != Guid.Empty)
            {
                kpi = await db.JobProfileVersionKpis.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == draft.JobProfileVersionKpiId, ct);
                if (kpi == null || kpi.JobProfileVersionId != versionId)
                    throw new InvalidOperationException(MissingKpiMessage);
            }

            var code = NormalizeToken(draft.KpiCode);
            if (kpi == null)
            {
                if (code.Length == 0)
                    throw new InvalidOperationException(MissingKpiMessage);
                kpi = await db.JobProfileVersionKpis.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.JobProfileVersionId == versionId && item.Code == code, ct)
                    ?? throw new InvalidOperationException(MissingKpiMessage);
            }
            else if (code.Length > 0 && !string.Equals(kpi.Code, code, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(KpiCodeMismatchMessage);
            }

            return kpi;
        }

        private static async Task<IReadOnlyList<JobProfileKpiRecord>> LoadVersionKpiRecordsAsync(
            PersonnelDbContext db,
            Guid versionId,
            CancellationToken ct)
        {
            var rows = await db.JobProfileVersionKpis.AsNoTracking()
                .Where(item => item.JobProfileVersionId == versionId)
                .OrderBy(item => item.Code)
                .ToListAsync(ct);
            return rows.Select(ToKpiRecord).ToList();
        }

        internal static Dictionary<string, decimal> BuildVerifiedDictionary(
            IEnumerable<KpiObservation> observations)
        {
            var chosen = new Dictionary<string, KpiObservation>(StringComparer.OrdinalIgnoreCase);
            foreach (var observation in observations)
            {
                if (!string.Equals(observation.Status, KpiObservationStatuses.Verified, StringComparison.Ordinal))
                    continue;
                if (observation.RawValue is not decimal)
                    continue;
                var code = NormalizeToken(observation.KpiCode);
                if (code.Length == 0)
                    continue;
                if (!chosen.TryGetValue(code, out var current) || IsLater(observation, current))
                    chosen[code] = observation;
            }

            var actuals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in chosen)
                actuals[pair.Key] = pair.Value.RawValue!.Value;
            return actuals;
        }

        private static bool IsLater(KpiObservation candidate, KpiObservation current)
        {
            var period = candidate.PeriodEnd.CompareTo(current.PeriodEnd);
            if (period != 0)
                return period > 0;
            var recorded = candidate.RecordedAt.CompareTo(current.RecordedAt);
            if (recorded != 0)
                return recorded > 0;
            return candidate.Id.CompareTo(current.Id) > 0;
        }

        private static void EnsureWritableCycle(EvaluationCycle cycle)
        {
            if (EvaluationCycleStatuses.IsClosed(cycle.Status))
                throw new InvalidOperationException(ClosedCycleWriteMessage);
            if (!string.Equals(cycle.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                throw new InvalidOperationException(PlannedCycleWriteMessage);
        }

        private static void EnsurePeriodInsideCycle(DateTime periodStart, DateTime periodEnd, EvaluationCycle cycle)
        {
            if (periodStart.Date < cycle.StartDate.Date || periodEnd.Date > cycle.EndDate.Date)
                throw new InvalidOperationException(PeriodOutsideCycleMessage);
        }

        private static void EnsureUnitMatches(JobProfileVersionKpi kpi, string? unit, decimal? rawValue)
        {
            var expected = ExpectedUnit(kpi);
            if (rawValue is null && string.IsNullOrWhiteSpace(unit))
                return;
            if (string.IsNullOrWhiteSpace(unit))
                throw new InvalidOperationException(MissingUnitMessage);
            if (unit.Length > MaxUnitLength)
                throw new InvalidOperationException(WrongUnitMessage);
            if (!string.IsNullOrWhiteSpace(expected)
                && !string.Equals(unit, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(WrongUnitMessage);
        }

        internal static string? ExpectedUnit(JobProfileVersionKpi kpi)
            => string.IsNullOrWhiteSpace(kpi.Unit) ? null : kpi.Unit.Trim();

        private static string ResolveRecordStatus(KpiObservationDraft draft)
        {
            var requested = NormalizeToken(draft.Status);
            if (requested.Length == 0)
                return draft.RawValue is null ? KpiObservationStatuses.Missing : KpiObservationStatuses.PendingValidation;
            if (requested == KpiObservationStatuses.Missing)
            {
                if (draft.RawValue is not null)
                    throw new InvalidOperationException(InvalidStatusMessage);
                return KpiObservationStatuses.Missing;
            }

            if (requested != KpiObservationStatuses.PendingValidation)
                throw new InvalidOperationException(InvalidStatusMessage);
            if (draft.RawValue is null)
                throw new InvalidOperationException(MissingRawMessage);
            return KpiObservationStatuses.PendingValidation;
        }

        private static decimal? ComputeNormalized(JobProfileVersionKpi kpi, decimal? raw)
        {
            if (raw is not decimal value)
                return null;
            return decimal.Round(
                JobProfileService.NormalizeKpiScore(ToKpiRecord(kpi), value),
                4,
                MidpointRounding.AwayFromZero);
        }

        private static JobProfileKpiRecord ToKpiRecord(JobProfileVersionKpi kpi)
            => new()
            {
                Id = kpi.Id,
                Code = kpi.Code,
                Title = kpi.Title,
                Dimension = kpi.Dimension,
                WeightPercent = kpi.WeightPercent,
                IsReverseScored = kpi.IsReverseScored,
                TargetValue = kpi.TargetValue,
                MinAcceptableValue = kpi.MinAcceptableValue,
                MaxScoreValue = kpi.MaxScoreValue,
                DataSource = kpi.DataSource,
                MissingDataPolicy = kpi.MissingDataPolicy
            };

        private static async Task<KpiObservationRecord> LoadRecordAsync(
            PersonnelDbContext db,
            Guid observationId,
            CancellationToken ct)
        {
            var entity = await db.KpiObservations.AsNoTracking()
                .FirstAsync(item => item.Id == observationId, ct);
            var corrections = await db.KpiObservationCorrections.AsNoTracking()
                .Where(item => item.ObservationId == observationId)
                .OrderBy(item => item.CorrectedAt)
                .ThenBy(item => item.Id)
                .ToListAsync(ct);
            return ToRecord(entity, corrections);
        }

        private static KpiObservationRecord ToRecord(
            KpiObservation entity,
            IReadOnlyList<KpiObservationCorrection> corrections)
            => new()
            {
                Id = entity.Id,
                EmployeeId = entity.EmployeeId,
                EvaluationCycleId = entity.EvaluationCycleId,
                JobProfileVersionId = entity.JobProfileVersionId,
                JobProfileVersionKpiId = entity.JobProfileVersionKpiId,
                KpiCode = entity.KpiCode,
                PeriodStart = entity.PeriodStart,
                PeriodEnd = entity.PeriodEnd,
                RawValue = entity.RawValue,
                Unit = entity.Unit,
                NormalizedValue = entity.NormalizedValue,
                SourceKind = entity.SourceKind,
                SourceRef = entity.SourceRef,
                ObservedAt = entity.ObservedAt,
                RecordedAt = entity.RecordedAt,
                RecordedBy = entity.RecordedBy,
                Status = entity.Status,
                VerifiedBy = entity.VerifiedBy,
                VerifiedAt = entity.VerifiedAt,
                Corrections = corrections.Select(item => new KpiObservationCorrectionRecord
                {
                    Id = item.Id,
                    ObservationId = item.ObservationId,
                    PreviousRawValue = item.PreviousRawValue,
                    NewRawValue = item.NewRawValue,
                    Reason = item.Reason,
                    ApprovedBy = item.ApprovedBy,
                    CorrectedAt = item.CorrectedAt,
                    CorrectedBy = item.CorrectedBy
                }).ToList()
            };

        private static string RequireReason(string? reason)
        {
            var trimmed = string.IsNullOrWhiteSpace(reason) ? string.Empty : reason.Trim();
            if (trimmed.Length == 0)
                throw new InvalidOperationException(MissingReasonMessage);
            if (trimmed.Length > MaxReasonLength)
                trimmed = trimmed[..MaxReasonLength];
            return trimmed;
        }

        private static string? NormalizeUnit(string? unit)
            => string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();

        private static string NormalizeToken(string? value)
            => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

        private static string? TrimToLength(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var trimmed = value.Trim();
            return trimmed.Length <= max ? trimmed : trimmed[..max];
        }
    }
}
