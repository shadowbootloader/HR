using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// الزام مدرک برای معیار نسخه شناسنامه شغل و ارزیابی پوشش.
    /// کمبود مدرک نمره صفر نیست و این بسته چرخه را نمی‌بندد.
    /// </summary>
    public sealed class EvidenceRequirementService : IEvidenceRequirementService
    {
        public const string MissingVersionMessage = "نسخه شناسنامه شغل یافت نشد.";
        public const string MissingEmployeeMessage = AssessmentEvidenceService.MissingEmployeeMessage;
        public const string MissingCycleMessage = AssessmentEvidenceService.MissingCycleMessage;
        public const string MissingCriterionMessage = "کد معیار الزامی است.";
        public const string InvalidEvidenceTypeMessage = AssessmentEvidenceService.InvalidEvidenceTypeMessage;
        public const string InvalidMinimumCountMessage = "حداقل تعداد مدارک لازم باید بزرگ‌تر یا مساوی صفر باشد.";
        public const string InvalidMaxAgeMessage = "حداکثر عمر مدرک باید بزرگ‌تر یا مساوی صفر باشد.";
        public const string CriterionTooLongMessage = "کد معیار نمی‌تواند بیش از ۶۴ کاراکتر باشد.";
        public const string MissingCompetencyMessage = AssessmentEvidenceService.MissingCompetencyMessage;
        public const string FinalizedCycleMessage =
            "پس از نهایی‌شدن چرخه، الزام مدرک و پیوند معیار قابل تغییر نیست.";
        public const string AmbiguousCriterionRequirementMessage =
            "این معیار چند الزام مدرک دارد و ذخیره از این فرم ردیف مشخصی را به‌روز نمی‌کند. هیچ تغییری اعمال نشد.";
        public const int MaxCriterionCodeLength = 64;
        public const int MaxKpiCodeLength = 64;
        public const int MaxSensitivityLength = 32;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public EvidenceRequirementService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task ReplaceForProfileVersionAsync(
            Guid jobProfileVersionId,
            IReadOnlyList<EvidenceRequirementDraft> rows,
            CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Evidence",
                "ReplaceRequirements",
                "EvidenceRequirement",
                () => ReplaceForProfileVersionCoreAsync(jobProfileVersionId, rows, ct),
                jobProfileVersionId.ToString());

        /// <summary>
        /// یک معیار را درج یا به‌روز می‌کند و بقیه الزام‌های همان نسخه را نگه می‌دارد.
        /// </summary>
        public Task UpsertForCriterionAsync(
            Guid jobProfileVersionId,
            EvidenceRequirementDraft row,
            CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Evidence",
                "UpsertRequirement",
                "EvidenceRequirement",
                () => UpsertForCriterionCoreAsync(jobProfileVersionId, row, ct),
                jobProfileVersionId.ToString());

        public async Task<CriterionEvidenceStatus> EvaluateCriterionAsync(
            Guid employeeId,
            Guid cycleId,
            string criterionCode,
            CancellationToken ct)
        {
            RequireEvaluateAccess(employeeId);
            var code = NormalizeCriterion(criterionCode);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireEvaluateAccess(employeeId);

            await EnsureEmployeeAsync(db, employeeId, ct);
            await EnsureCycleAsync(db, cycleId, ct);

            var snapshot = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
                db, cycleId, new[] { employeeId }, ct);
            Guid? versionId = null;
            if (snapshot.HasSnapshot
                && snapshot.Employees.TryGetValue(employeeId, out var employeeSnapshot))
            {
                versionId = employeeSnapshot.JobProfileVersionId;
            }

            var requirementsQuery = db.EvidenceRequirements.AsNoTracking()
                .Where(item => item.CriterionCode == code);
            if (versionId is Guid version)
                requirementsQuery = requirementsQuery.Where(item => item.JobProfileVersionId == version);
            else
                requirementsQuery = requirementsQuery.Where(item => item.JobProfileVersionId == null);

            var requirements = await requirementsQuery.ToListAsync(ct);
            if (requirements.Count == 0)
                return CriterionEvidenceStatus.NotRequired;

            var links = await db.AssessmentEvidenceCriterionLinks.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId
                    && item.EvaluationCycleId == cycleId
                    && item.CriterionCode == code)
                .Select(item => item.EvidenceId)
                .ToListAsync(ct);

            var evidence = links.Count == 0
                ? new List<AssessmentEvidence>()
                : await db.AssessmentEvidences.AsNoTracking()
                    .Where(item => links.Contains(item.Id) && item.EmployeeId == employeeId)
                    .ToListAsync(ct);

            var now = DateTime.UtcNow;
            foreach (var requirement in requirements)
            {
                var count = evidence.Count(item => EvidenceRequirementRules.Qualifies(item, requirement, now));
                if (count < requirement.MinimumCount)
                    return CriterionEvidenceStatus.InsufficientEvidence;
            }

            return CriterionEvidenceStatus.Satisfied;
        }

        public async Task<IReadOnlyList<EvidenceRequirementRecord>> ListForProfileVersionAsync(
            Guid jobProfileVersionId,
            CancellationToken ct = default)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.JobProfilesRead)
                && !PermissionRuntime.Has(PermissionKeys.AssessmentsRead)
                && !EmployeeReadAccess.IsSelfScoped)
            {
                throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
            }

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var rows = await db.EvidenceRequirements.AsNoTracking()
                .Where(item => item.JobProfileVersionId == jobProfileVersionId)
                .OrderBy(item => item.CriterionCode)
                .ThenBy(item => item.EvidenceType)
                .ThenBy(item => item.Id)
                .ToListAsync(ct);

            return rows.Select(ToRecord).ToList();
        }

        private async Task ReplaceForProfileVersionCoreAsync(
            Guid jobProfileVersionId,
            IReadOnlyList<EvidenceRequirementDraft> rows,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            if (jobProfileVersionId == Guid.Empty)
                throw new InvalidOperationException(MissingVersionMessage);

            var drafts = NormalizeDrafts(rows);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            if (!await db.JobProfileVersions.AsNoTracking().AnyAsync(item => item.Id == jobProfileVersionId, ct))
                throw new InvalidOperationException(MissingVersionMessage);

            await EnsureVersionNotOnFinalizedCycleAsync(db, jobProfileVersionId, ct);

            foreach (var draft in drafts)
            {
                if (draft.CompetencyId is Guid competencyId
                    && !await db.Competencies.AsNoTracking().AnyAsync(item => item.Id == competencyId, ct))
                {
                    throw new InvalidOperationException(MissingCompetencyMessage);
                }
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var existing = await db.EvidenceRequirements
                .Where(item => item.JobProfileVersionId == jobProfileVersionId)
                .ToListAsync(ct);
            db.EvidenceRequirements.RemoveRange(existing);

            foreach (var draft in drafts)
                db.EvidenceRequirements.Add(ToEntity(jobProfileVersionId, draft));

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        private async Task UpsertForCriterionCoreAsync(
            Guid jobProfileVersionId,
            EvidenceRequirementDraft row,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            if (jobProfileVersionId == Guid.Empty)
                throw new InvalidOperationException(MissingVersionMessage);
            if (row == null)
                throw new InvalidOperationException(MissingCriterionMessage);

            var criterion = NormalizeCriterion(row.CriterionCode);
            if (row.MinimumCount < 0)
                throw new InvalidOperationException(InvalidMinimumCountMessage);
            if (row.MaxAgeDays is int age && age < 0)
                throw new InvalidOperationException(InvalidMaxAgeMessage);

            string? evidenceType = null;
            if (!string.IsNullOrWhiteSpace(row.EvidenceType))
            {
                evidenceType = row.EvidenceType.Trim();
                if (!EvidenceTypes.IsDefined(evidenceType))
                    throw new InvalidOperationException(InvalidEvidenceTypeMessage);
            }

            var competencyId = row.CompetencyId is Guid id && id != Guid.Empty ? id : (Guid?)null;
            var kpiCode = string.IsNullOrWhiteSpace(row.KpiCode) ? null : row.KpiCode.Trim();
            if (kpiCode != null && kpiCode.Length > MaxKpiCodeLength)
                throw new InvalidOperationException(CriterionTooLongMessage);
            var sensitivity = string.IsNullOrWhiteSpace(row.Sensitivity) ? null : row.Sensitivity.Trim();
            if (sensitivity != null && sensitivity.Length > MaxSensitivityLength)
                sensitivity = sensitivity[..MaxSensitivityLength];

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            if (!await db.JobProfileVersions.AsNoTracking().AnyAsync(item => item.Id == jobProfileVersionId, ct))
                throw new InvalidOperationException(MissingVersionMessage);

            await EnsureVersionNotOnFinalizedCycleAsync(db, jobProfileVersionId, ct);

            if (competencyId is Guid requiredCompetency
                && !await db.Competencies.AsNoTracking().AnyAsync(item => item.Id == requiredCompetency, ct))
            {
                throw new InvalidOperationException(MissingCompetencyMessage);
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var existing = await db.EvidenceRequirements
                .Where(item => item.JobProfileVersionId == jobProfileVersionId
                    && item.CriterionCode == criterion)
                .ToListAsync(ct);

            var identifiesRow = evidenceType != null || competencyId != null || kpiCode != null;
            if (existing.Count == 0)
            {
                db.EvidenceRequirements.Add(ToEntity(jobProfileVersionId, new EvidenceRequirementDraft
                {
                    CompetencyId = competencyId,
                    KpiCode = kpiCode,
                    CriterionCode = criterion,
                    EvidenceType = evidenceType,
                    MinimumCount = row.MinimumCount,
                    MaxAgeDays = row.MaxAgeDays,
                    RequiresVerification = row.RequiresVerification,
                    Sensitivity = sensitivity
                }));
            }
            else if (identifiesRow)
            {
                var match = existing.FirstOrDefault(item =>
                    string.Equals(item.EvidenceType, evidenceType, StringComparison.Ordinal)
                    && item.CompetencyId == competencyId
                    && string.Equals(item.KpiCode, kpiCode, StringComparison.Ordinal));
                if (match == null)
                {
                    db.EvidenceRequirements.Add(ToEntity(jobProfileVersionId, new EvidenceRequirementDraft
                    {
                        CompetencyId = competencyId,
                        KpiCode = kpiCode,
                        CriterionCode = criterion,
                        EvidenceType = evidenceType,
                        MinimumCount = row.MinimumCount,
                        MaxAgeDays = row.MaxAgeDays,
                        RequiresVerification = row.RequiresVerification,
                        Sensitivity = sensitivity
                    }));
                }
                else
                {
                    PatchExistingRequirement(match, row.MinimumCount, evidenceType, competencyId, kpiCode, row.MaxAgeDays, sensitivity);
                }
            }
            else if (existing.Count == 1)
            {
                PatchExistingRequirement(
                    existing[0],
                    row.MinimumCount,
                    evidenceType,
                    competencyId,
                    kpiCode,
                    row.MaxAgeDays,
                    sensitivity);
            }
            else
            {
                throw new InvalidOperationException(AmbiguousCriterionRequirementMessage);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        /// <summary>
        /// فیلدهایی که فراخوان نفرستاده حفظ می‌شوند. ردیف‌های متمایز همان معیار حذف نمی‌شوند.
        /// </summary>
        private static void PatchExistingRequirement(
            EvidenceRequirement existing,
            int minimumCount,
            string? evidenceType,
            Guid? competencyId,
            string? kpiCode,
            int? maxAgeDays,
            string? sensitivity)
        {
            existing.MinimumCount = minimumCount;
            if (evidenceType != null)
                existing.EvidenceType = evidenceType;
            if (competencyId != null)
                existing.CompetencyId = competencyId;
            if (kpiCode != null)
                existing.KpiCode = kpiCode;
            if (maxAgeDays != null)
                existing.MaxAgeDays = maxAgeDays;
            if (sensitivity != null)
                existing.Sensitivity = sensitivity;
        }

        internal static bool IsCycleFinalized(EvaluationCycle cycle)
        {
            if (EvaluationCycleStatuses.IsClosed(cycle.Status))
                return true;
            return cycle.LifecycleStatus is EvaluationCycleLifecycleStatuses.Finalized
                or EvaluationCycleLifecycleStatuses.Superseded
                or EvaluationCycleLifecycleStatuses.Cancelled;
        }

        internal static async Task EnsureCycleOpenForEvidenceChangeAsync(
            PersonnelDbContext db,
            Guid? cycleId,
            CancellationToken ct)
            => await EnsureCyclesOpenForEvidenceChangeAsync(
                db,
                cycleId is Guid id ? new[] { id } : Array.Empty<Guid>(),
                ct);

        internal static async Task EnsureCyclesOpenForEvidenceChangeAsync(
            PersonnelDbContext db,
            IReadOnlyCollection<Guid> cycleIds,
            CancellationToken ct)
        {
            var ids = cycleIds.Where(id => id != Guid.Empty).Distinct().ToArray();
            if (ids.Length == 0)
                return;

            var cycles = await db.EvaluationCycles.AsNoTracking()
                .Where(item => ids.Contains(item.Id))
                .ToListAsync(ct);
            if (cycles.Any(IsCycleFinalized))
                throw new InvalidOperationException(FinalizedCycleMessage);
        }

        private static async Task EnsureVersionNotOnFinalizedCycleAsync(
            PersonnelDbContext db,
            Guid jobProfileVersionId,
            CancellationToken ct)
        {
            var snapshotIds = await db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
                .Where(item => item.JobProfileVersionId == jobProfileVersionId)
                .Select(item => item.CycleSnapshotId)
                .Distinct()
                .ToListAsync(ct);
            if (snapshotIds.Count == 0)
                return;

            var cycleIds = await db.EvaluationCycleSnapshots.AsNoTracking()
                .Where(item => snapshotIds.Contains(item.Id))
                .Select(item => item.EvaluationCycleId)
                .ToListAsync(ct);
            if (cycleIds.Count == 0)
                return;

            var cycles = await db.EvaluationCycles.AsNoTracking()
                .Where(item => cycleIds.Contains(item.Id))
                .ToListAsync(ct);
            if (cycles.Any(IsCycleFinalized))
                throw new InvalidOperationException(FinalizedCycleMessage);
        }

        private static List<EvidenceRequirementDraft> NormalizeDrafts(IReadOnlyList<EvidenceRequirementDraft>? rows)
        {
            var source = rows ?? Array.Empty<EvidenceRequirementDraft>();
            var normalized = new List<EvidenceRequirementDraft>(source.Count);
            foreach (var row in source)
            {
                if (row == null)
                    continue;
                var criterion = NormalizeCriterion(row.CriterionCode);
                if (row.MinimumCount < 0)
                    throw new InvalidOperationException(InvalidMinimumCountMessage);
                if (row.MaxAgeDays is int age && age < 0)
                    throw new InvalidOperationException(InvalidMaxAgeMessage);

                string? type = null;
                if (!string.IsNullOrWhiteSpace(row.EvidenceType))
                {
                    type = row.EvidenceType.Trim();
                    if (!EvidenceTypes.IsDefined(type))
                        throw new InvalidOperationException(InvalidEvidenceTypeMessage);
                }

                var kpi = string.IsNullOrWhiteSpace(row.KpiCode) ? null : row.KpiCode.Trim();
                if (kpi != null && kpi.Length > MaxKpiCodeLength)
                    throw new InvalidOperationException(CriterionTooLongMessage);

                var sensitivity = string.IsNullOrWhiteSpace(row.Sensitivity) ? null : row.Sensitivity.Trim();
                if (sensitivity != null && sensitivity.Length > MaxSensitivityLength)
                    sensitivity = sensitivity[..MaxSensitivityLength];

                normalized.Add(new EvidenceRequirementDraft
                {
                    CompetencyId = row.CompetencyId is Guid id && id != Guid.Empty ? id : null,
                    KpiCode = kpi,
                    CriterionCode = criterion,
                    EvidenceType = type,
                    MinimumCount = row.MinimumCount,
                    MaxAgeDays = row.MaxAgeDays,
                    RequiresVerification = row.RequiresVerification,
                    Sensitivity = sensitivity
                });
            }

            return normalized;
        }

        private static string NormalizeCriterion(string? criterionCode)
        {
            if (string.IsNullOrWhiteSpace(criterionCode))
                throw new InvalidOperationException(MissingCriterionMessage);
            var code = criterionCode.Trim();
            if (code.Length > MaxCriterionCodeLength)
                throw new InvalidOperationException(CriterionTooLongMessage);
            return code;
        }

        private static void RequireEvaluateAccess(Guid employeeId)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (PermissionRuntime.Has(PermissionKeys.AssessmentsRead) && !EmployeeReadAccess.IsSelfScoped)
            {
                EmployeeReadAccess.RequireEmployeeRecord(employeeId);
                return;
            }

            var selfEmployeeId = AuthSession.Current?.EmployeeId;
            if (selfEmployeeId is Guid self && self != Guid.Empty && self == employeeId)
                return;

            if (EmployeeReadAccess.IsSelfScoped)
                throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);

            throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
        }

        private static async Task EnsureEmployeeAsync(PersonnelDbContext db, Guid employeeId, CancellationToken ct)
        {
            if (employeeId == Guid.Empty
                || !await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct))
            {
                throw new InvalidOperationException(MissingEmployeeMessage);
            }
        }

        private static async Task EnsureCycleAsync(PersonnelDbContext db, Guid cycleId, CancellationToken ct)
        {
            if (cycleId == Guid.Empty
                || !await db.EvaluationCycles.AsNoTracking().AnyAsync(item => item.Id == cycleId, ct))
            {
                throw new InvalidOperationException(MissingCycleMessage);
            }
        }

        private static EvidenceRequirement ToEntity(Guid jobProfileVersionId, EvidenceRequirementDraft draft)
            => new()
            {
                Id = Guid.NewGuid(),
                JobProfileVersionId = jobProfileVersionId,
                CompetencyId = draft.CompetencyId,
                KpiCode = draft.KpiCode,
                CriterionCode = draft.CriterionCode,
                EvidenceType = draft.EvidenceType,
                MinimumCount = draft.MinimumCount,
                MaxAgeDays = draft.MaxAgeDays,
                RequiresVerification = draft.RequiresVerification,
                Sensitivity = draft.Sensitivity
            };

        private static EvidenceRequirementRecord ToRecord(EvidenceRequirement entity)
            => new()
            {
                Id = entity.Id,
                JobProfileVersionId = entity.JobProfileVersionId,
                CompetencyId = entity.CompetencyId,
                KpiCode = entity.KpiCode,
                CriterionCode = entity.CriterionCode,
                EvidenceType = entity.EvidenceType,
                MinimumCount = entity.MinimumCount,
                MaxAgeDays = entity.MaxAgeDays,
                RequiresVerification = entity.RequiresVerification,
                Sensitivity = entity.Sensitivity
            };
    }
}
