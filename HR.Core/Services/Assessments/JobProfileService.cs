using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// شناسنامه شغل، شاخص‌های بهره‌وری چهاربعدی، الزامات شایستگی و انتصاب کارکنان.
    /// نوشتن به نقش منابع انسانی یا مدیر نیاز دارد. خواندن نشست معتبر می‌خواهد.
    /// </summary>
    public sealed class JobProfileService
    {
        public const string MissingCodeMessage = "شناسه شناسنامه شغل الزامی است.";
        public const string MissingTitleMessage = "عنوان شناسنامه شغل الزامی است.";
        public const string DuplicateCodeMessage = "این شناسه شناسنامه شغل قبلاً ثبت شده است.";
        public const string InvalidJobFamilyMessage = "خانواده شغلی معتبر نیست.";
        public const string InvalidCareerTrackMessage = "مسیر پیشرفت شغلی معتبر نیست.";
        public const string InvalidLevelMessage = "سطح شغل باید بین ۱ تا ۱۰ باشد.";
        public const string MissingDepartmentMessage = "واحد سازمانی یافت نشد.";
        public const string MissingProfileMessage = "شناسنامه شغل یافت نشد.";
        public const string InactiveProfileMessage = "شناسنامه شغل غیرفعال قابل انتصاب نیست.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string DuplicateKpiCodeMessage = "شناسه شاخص در این شناسنامه تکراری است.";
        public const string InvalidDimensionMessage = "بعد شاخص بهره‌وری معتبر نیست.";
        public const string NegativeWeightMessage = "وزن شاخص نمی‌تواند منفی باشد.";
        public const string WeightSumMessage = "جمع وزن شاخص‌ها باید برابر ۱۰۰ باشد.";
        public const string InvalidKpiCodeMessage = "شناسه شاخص الزامی است.";
        public const string InvalidKpiTitleMessage = "عنوان شاخص الزامی است.";
        public const string InvalidMissingDataPolicyMessage = "سیاست داده ناقص معتبر نیست.";
        public const string UnitTooLongMessage = "واحد شاخص بیش از حد طولانی است.";
        public const int MaxUnitLength = 32;
        public const string InvalidRequiredLevelMessage = "سطح شایستگی باید بین ۱ تا ۵ باشد.";
        public const string MissingCompetencyMessage = "شایستگی یافت نشد.";
        public const string DuplicateCompetencyMessage = "این شایستگی قبلاً برای شناسنامه شغل ثبت شده است.";
        public const string InvalidAssignmentDatesMessage = "تاریخ پایان نمی‌تواند قبل از تاریخ شروع باشد.";
        public const string OverlappingPrimaryMessage = "تاریخ شروع انتصاب اصلی باید بعد از شروع انتصاب قبلی باشد.";
        public const string CodeTooLongMessage = "شناسه شناسنامه شغل بیش از حد طولانی است.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public JobProfileService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task<JobProfileRecord> CreateJobProfileAsync(JobProfileRecord draft, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Assessments.JobProfile", "Create", "JobProfile", () => CreateJobProfileCoreAsync(draft, ct));

        private async Task<JobProfileRecord> CreateJobProfileCoreAsync(JobProfileRecord draft, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            ArgumentNullException.ThrowIfNull(draft);
            var prepared = NormalizeProfile(draft);
            ValidateProfile(prepared);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            if (await CodeTakenAsync(db, prepared.Code, excludeId: null, ct))
                throw new InvalidOperationException(DuplicateCodeMessage);
            await EnsureDepartmentExistsAsync(db, prepared.DepartmentId, ct);

            var entity = new JobProfile
            {
                Id = prepared.Id == Guid.Empty ? Guid.NewGuid() : prepared.Id,
                Code = prepared.Code,
                Title = prepared.Title,
                JobFamily = prepared.JobFamily,
                CareerTrack = prepared.CareerTrack,
                Level = prepared.Level,
                Purpose = prepared.Purpose,
                Responsibilities = prepared.Responsibilities,
                AuthorityLimits = prepared.AuthorityLimits,
                DepartmentId = prepared.DepartmentId,
                IsActive = prepared.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = AuthSession.ActorName
            };
            db.JobProfiles.Add(entity);
            await db.SaveChangesAsync(ct);
            return ToRecord(entity);
        }

        public Task<JobProfileRecord> UpdateJobProfileAsync(JobProfileRecord draft, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Assessments.JobProfile", "Update", "JobProfile", () => UpdateJobProfileCoreAsync(draft, ct), draft?.Id.ToString());

        private async Task<JobProfileRecord> UpdateJobProfileCoreAsync(JobProfileRecord draft, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.Id == Guid.Empty)
                throw new InvalidOperationException(MissingProfileMessage);

            var prepared = NormalizeProfile(draft);
            ValidateProfile(prepared);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            var entity = await db.JobProfiles.FirstOrDefaultAsync(item => item.Id == prepared.Id, ct)
                ?? throw new InvalidOperationException(MissingProfileMessage);
            if (await CodeTakenAsync(db, prepared.Code, entity.Id, ct))
                throw new InvalidOperationException(DuplicateCodeMessage);
            await EnsureDepartmentExistsAsync(db, prepared.DepartmentId, ct);

            entity.Code = prepared.Code;
            entity.Title = prepared.Title;
            entity.JobFamily = prepared.JobFamily;
            entity.CareerTrack = prepared.CareerTrack;
            entity.Level = prepared.Level;
            entity.Purpose = prepared.Purpose;
            entity.Responsibilities = prepared.Responsibilities;
            entity.AuthorityLimits = prepared.AuthorityLimits;
            entity.DepartmentId = prepared.DepartmentId;
            entity.IsActive = prepared.IsActive;
            StampUpdated(entity);
            var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(db, ct);
            for (var attempt = 1; attempt <= CompensationAutoRecalc.MaxLockSetAttempts; attempt++)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                try
                {
                    if (compensationReady)
                        await CompensationAutoRecalc.LockForJobProfileChangeAsync(db, entity.Id, ct);
                    await db.SaveChangesAsync(ct);
                    if (compensationReady)
                        await CompensationAutoRecalc.AfterJobProfileChangeAsync(db, entity.Id, CompensationTriggerReasons.JobProfileUpdated, ct);
                    await tx.CommitAsync(ct);
                    break;
                }
                catch (Exception ex) when (CompensationAutoRecalc.IsLockSetChanged(ex))
                {
                    await tx.RollbackAsync(ct);
                    CompensationAutoRecalc.NoteLockSetRerun();
                    if (attempt == CompensationAutoRecalc.MaxLockSetAttempts)
                        throw new InvalidOperationException(CompensationAutoRecalc.LockSetChangedMessage);
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }
            }
            return ToRecord(entity);
        }

        public Task<JobProfileRecord> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Assessments.JobProfile", "SetActive", "JobProfile", () => SetActiveCoreAsync(id, isActive, ct), id.ToString());

        private async Task<JobProfileRecord> SetActiveCoreAsync(Guid id, bool isActive, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingProfileMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            var entity = await db.JobProfiles.FirstOrDefaultAsync(item => item.Id == id, ct)
                ?? throw new InvalidOperationException(MissingProfileMessage);
            entity.IsActive = isActive;
            StampUpdated(entity);
            var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(db, ct);
            for (var attempt = 1; attempt <= CompensationAutoRecalc.MaxLockSetAttempts; attempt++)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                try
                {
                    if (compensationReady)
                        await CompensationAutoRecalc.LockForJobProfileChangeAsync(db, entity.Id, ct);
                    await db.SaveChangesAsync(ct);
                    if (compensationReady)
                        await CompensationAutoRecalc.AfterJobProfileChangeAsync(db, entity.Id, CompensationTriggerReasons.JobProfileUpdated, ct);
                    await tx.CommitAsync(ct);
                    break;
                }
                catch (Exception ex) when (CompensationAutoRecalc.IsLockSetChanged(ex))
                {
                    await tx.RollbackAsync(ct);
                    CompensationAutoRecalc.NoteLockSetRerun();
                    if (attempt == CompensationAutoRecalc.MaxLockSetAttempts)
                        throw new InvalidOperationException(CompensationAutoRecalc.LockSetChangedMessage);
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }
            }
            return ToRecord(entity);
        }

        public async Task<JobProfileRecord?> GetByCodeAsync(string code, CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            var normalized = NormalizeCode(code);
            if (normalized.Length == 0)
                return null;

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var entity = await db.JobProfiles.AsNoTracking()
                .Include(item => item.Kpis)
                .Include(item => item.CompetencyRequirements)
                    .ThenInclude(item => item.Competency)
                .FirstOrDefaultAsync(item => item.Code == normalized, ct);
            return entity == null ? null : ToRecord(entity, includeChildren: true);
        }

        public async Task<IReadOnlyList<JobProfileRecord>> ListAsync(
            bool includeInactive = false,
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var query = db.JobProfiles.AsNoTracking().AsQueryable();
            if (!includeInactive)
                query = query.Where(item => item.IsActive);

            var rows = await query
                .OrderBy(item => item.Title)
                .ThenBy(item => item.Code)
                .ToListAsync(ct);
            return rows.Select(item => ToRecord(item)).ToList();
        }

        public async Task<IReadOnlyList<JobProfileKpiRecord>> SetKpisAsync(
            Guid jobProfileId,
            IReadOnlyList<JobProfileKpiRecord> kpis,
            CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            ArgumentNullException.ThrowIfNull(kpis);
            if (jobProfileId == Guid.Empty)
                throw new InvalidOperationException(MissingProfileMessage);

            var prepared = kpis.Select(NormalizeKpi).ToList();
            ValidateKpis(prepared);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            if (!await db.JobProfiles.AnyAsync(item => item.Id == jobProfileId, ct))
                throw new InvalidOperationException(MissingProfileMessage);

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            try
            {
                var existing = await db.JobProfileKpis.Where(item => item.JobProfileId == jobProfileId).ToListAsync(ct);
                db.JobProfileKpis.RemoveRange(existing);
                await db.SaveChangesAsync(ct);

                foreach (var kpi in prepared)
                {
                    db.JobProfileKpis.Add(new JobProfileKpi
                    {
                        Id = kpi.Id == Guid.Empty ? Guid.NewGuid() : kpi.Id,
                        JobProfileId = jobProfileId,
                        Code = kpi.Code,
                        Title = kpi.Title,
                        Dimension = kpi.Dimension,
                        WeightPercent = kpi.WeightPercent,
                        IsReverseScored = kpi.IsReverseScored,
                        TargetValue = kpi.TargetValue,
                        MinAcceptableValue = kpi.MinAcceptableValue,
                        MaxScoreValue = kpi.MaxScoreValue,
                        DataSource = kpi.DataSource,
                        Unit = kpi.Unit,
                        MissingDataPolicy = kpi.MissingDataPolicy
                    });
                }

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }

            var saved = await db.JobProfileKpis.AsNoTracking()
                .Where(item => item.JobProfileId == jobProfileId)
                .OrderBy(item => item.Code)
                .ToListAsync(ct);
            return saved.Select(ToKpiRecord).ToList();
        }

        /// <summary>
        /// نمره وزنی قطعی <c>P = Σ(w_i × s_i)</c> با نمره نرمال ۰ تا ۱۰۰ برای هر شاخص.
        /// </summary>
        public JobProfileKpiEvaluationResult EvaluateKpiScore(
            IReadOnlyList<JobProfileKpiRecord> kpis,
            IReadOnlyDictionary<string, decimal> actualValues)
        {
            ArgumentNullException.ThrowIfNull(kpis);
            ArgumentNullException.ThrowIfNull(actualValues);

            var actualByCode = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in actualValues)
            {
                if (string.IsNullOrWhiteSpace(pair.Key))
                    continue;
                actualByCode[pair.Key.Trim()] = pair.Value;
            }

            var items = new List<JobProfileKpiScoreItem>(kpis.Count);
            var missing = new List<string>();
            var failOnMissing = false;
            decimal includedWeight = 0m;
            decimal weightedSum = 0m;

            foreach (var kpi in kpis)
            {
                var code = string.IsNullOrWhiteSpace(kpi.Code) ? string.Empty : kpi.Code.Trim();
                var policy = JobProfileMissingDataPolicies.Normalize(kpi.MissingDataPolicy);
                var hasActual = code.Length > 0 && actualByCode.TryGetValue(code, out var actual);
                decimal normalized;
                var included = true;

                if (!hasActual)
                {
                    missing.Add(code);
                    if (policy == JobProfileMissingDataPolicies.Fail)
                    {
                        failOnMissing = true;
                        normalized = 0m;
                    }
                    else if (policy == JobProfileMissingDataPolicies.Skip)
                    {
                        included = false;
                        normalized = 0m;
                    }
                    else
                    {
                        normalized = 0m;
                    }
                }
                else
                {
                    normalized = NormalizeKpiScore(kpi, actualByCode[code]);
                }

                var weightFraction = kpi.WeightPercent / 100m;
                var contribution = included ? weightFraction * normalized : 0m;
                if (included)
                {
                    includedWeight += kpi.WeightPercent;
                    weightedSum += contribution;
                }

                items.Add(new JobProfileKpiScoreItem
                {
                    Code = code,
                    Title = kpi.Title,
                    Dimension = kpi.Dimension,
                    WeightPercent = kpi.WeightPercent,
                    ActualValue = hasActual ? actualByCode[code] : null,
                    NormalizedScore = decimal.Round(normalized, 4, MidpointRounding.AwayFromZero),
                    WeightedContribution = decimal.Round(contribution, 4, MidpointRounding.AwayFromZero),
                    IsMissing = !hasActual,
                    IncludedInTotal = included,
                    MissingDataPolicy = policy
                });
            }

            decimal score;
            if (failOnMissing)
            {
                score = 0m;
            }
            else if (includedWeight <= 0m)
            {
                score = 0m;
            }
            else if (includedWeight == 100m)
            {
                score = weightedSum;
            }
            else
            {
                score = weightedSum * (100m / includedWeight);
            }

            score = Math.Clamp(decimal.Round(score, 4, MidpointRounding.AwayFromZero), 0m, 100m);

            return new JobProfileKpiEvaluationResult
            {
                WeightedScore = score,
                IsComplete = missing.Count == 0 && !failOnMissing,
                MissingKpiCodes = missing,
                Items = items
            };
        }

        public async Task<IReadOnlyList<JobProfileCompetencyRecord>> SetCompetencyRequirementsAsync(
            Guid jobProfileId,
            IReadOnlyList<JobProfileCompetencyRecord> reqs,
            CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            ArgumentNullException.ThrowIfNull(reqs);
            if (jobProfileId == Guid.Empty)
                throw new InvalidOperationException(MissingProfileMessage);

            var prepared = reqs.Select(NormalizeCompetencyRequirement).ToList();
            ValidateCompetencyRequirements(prepared);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            if (!await db.JobProfiles.AnyAsync(item => item.Id == jobProfileId, ct))
                throw new InvalidOperationException(MissingProfileMessage);

            var competencyIds = prepared.Select(item => item.CompetencyId).Distinct().ToList();
            if (competencyIds.Count > 0)
            {
                var existingIds = await db.Competencies.AsNoTracking()
                    .Where(item => competencyIds.Contains(item.Id))
                    .Select(item => item.Id)
                    .ToListAsync(ct);
                if (existingIds.Count != competencyIds.Count)
                    throw new InvalidOperationException(MissingCompetencyMessage);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            try
            {
                var existing = await db.JobProfileCompetencies
                    .Where(item => item.JobProfileId == jobProfileId)
                    .ToListAsync(ct);
                db.JobProfileCompetencies.RemoveRange(existing);
                await db.SaveChangesAsync(ct);

                foreach (var req in prepared)
                {
                    db.JobProfileCompetencies.Add(new JobProfileCompetency
                    {
                        Id = req.Id == Guid.Empty ? Guid.NewGuid() : req.Id,
                        JobProfileId = jobProfileId,
                        CompetencyId = req.CompetencyId,
                        RequiredLevel = req.RequiredLevel,
                        IsCritical = req.IsCritical
                    });
                }

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }

            var saved = await db.JobProfileCompetencies.AsNoTracking()
                .Include(item => item.Competency)
                .Where(item => item.JobProfileId == jobProfileId)
                .OrderBy(item => item.Competency.Code)
                .ToListAsync(ct);
            return saved.Select(ToCompetencyRecord).ToList();
        }

        public async Task<EmployeeJobAssignmentRecord> AssignEmployeeJobProfileAsync(
            Guid employeeId,
            Guid jobProfileId,
            DateTime effectiveFrom,
            bool isPrimary,
            DateTime? effectiveTo = null,
            CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);
            if (jobProfileId == Guid.Empty)
                throw new InvalidOperationException(MissingProfileMessage);
            if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
                throw new InvalidOperationException(InvalidAssignmentDatesMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            var employeeExists = await db.Employees.AsNoTracking()
                .AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct);
            if (!employeeExists)
                throw new InvalidOperationException(MissingEmployeeMessage);

            var profile = await db.JobProfiles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == jobProfileId, ct)
                ?? throw new InvalidOperationException(MissingProfileMessage);
            if (!profile.IsActive)
                throw new InvalidOperationException(InactiveProfileMessage);

            var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(db, ct);
            EmployeeJobAssignment created = null!;
            for (var attempt = 1; attempt <= CompensationAutoRecalc.MaxLockSetAttempts; attempt++)
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                try
                {
                    if (compensationReady)
                        await CompensationAutoRecalc.LockJobProfilesForAssignmentSaveAsync(db, employeeId, jobProfileId, ct);
                    if (isPrimary)
                    {
                        var openPrimary = await db.EmployeeJobAssignments
                            .Where(item => item.EmployeeId == employeeId && item.IsPrimary && item.EffectiveTo == null)
                            .ToListAsync(ct);

                        foreach (var prior in openPrimary)
                        {
                            if (effectiveFrom <= prior.EffectiveFrom)
                                throw new InvalidOperationException(OverlappingPrimaryMessage);
                            prior.EffectiveTo = effectiveFrom;
                        }
                    }

                    created = new EmployeeJobAssignment
                    {
                        Id = Guid.NewGuid(),
                        EmployeeId = employeeId,
                        JobProfileId = jobProfileId,
                        EffectiveFrom = effectiveFrom,
                        EffectiveTo = effectiveTo,
                        IsPrimary = isPrimary
                    };
                    db.EmployeeJobAssignments.Add(created);
                    await db.SaveChangesAsync(ct);
                    if (compensationReady)
                        await CompensationAutoRecalc.AfterEmployeeChangeAsync(db, employeeId, CompensationTriggerReasons.JobProfileAssigned, ct);
                    await transaction.CommitAsync(ct);
                    break;
                }
                catch (Exception ex) when (CompensationAutoRecalc.IsLockSetChanged(ex))
                {
                    await transaction.RollbackAsync(ct);
                    CompensationAutoRecalc.NoteLockSetRerun();
                    if (attempt == CompensationAutoRecalc.MaxLockSetAttempts)
                        throw new InvalidOperationException(CompensationAutoRecalc.LockSetChangedMessage);
                }
                catch
                {
                    await transaction.RollbackAsync(ct);
                    throw;
                }
            }

            return ToAssignmentRecord(created);
        }

        public async Task<EmployeeJobAssignmentRecord?> GetEmployeeActiveJobProfileAsync(
            Guid employeeId,
            DateTime? asOf = null,
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (!await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct))
                throw new InvalidOperationException(MissingEmployeeMessage);

            var when = asOf ?? DateTime.UtcNow;
            var assignment = await db.EmployeeJobAssignments.AsNoTracking()
                .Include(item => item.JobProfile)
                    .ThenInclude(item => item.Kpis)
                .Include(item => item.JobProfile)
                    .ThenInclude(item => item.CompetencyRequirements)
                        .ThenInclude(item => item.Competency)
                .Where(item => item.EmployeeId == employeeId
                    && item.IsPrimary
                    && item.EffectiveFrom <= when
                    && (item.EffectiveTo == null || item.EffectiveTo > when)
                    && item.JobProfile.IsActive)
                .OrderByDescending(item => item.EffectiveFrom)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);

            if (assignment == null)
                return null;

            var record = ToAssignmentRecord(assignment);
            record.JobProfile = ToRecord(assignment.JobProfile, includeChildren: true);
            return record;
        }

        public async Task<IReadOnlyDictionary<Guid, EmployeeJobAssignmentRecord>> GetActiveJobProfilesAsync(
            IReadOnlyCollection<Guid> employeeIds,
            DateTime? asOf = null,
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            ArgumentNullException.ThrowIfNull(employeeIds);
            var ids = employeeIds.Where(id => id != Guid.Empty).Distinct().ToList();
            var result = new Dictionary<Guid, EmployeeJobAssignmentRecord>();
            if (ids.Count == 0)
                return result;

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            foreach (var id in ids)
                EmployeeReadAccess.RequireEmployeeRecord(id);

            var when = asOf ?? DateTime.UtcNow;
            var assignments = await db.EmployeeJobAssignments.AsNoTracking()
                .Include(item => item.JobProfile)
                    .ThenInclude(item => item.Kpis)
                .Include(item => item.JobProfile)
                    .ThenInclude(item => item.CompetencyRequirements)
                        .ThenInclude(item => item.Competency)
                .Where(item => ids.Contains(item.EmployeeId)
                    && item.IsPrimary
                    && item.EffectiveFrom <= when
                    && (item.EffectiveTo == null || item.EffectiveTo > when)
                    && item.JobProfile.IsActive)
                .OrderByDescending(item => item.EffectiveFrom)
                .ThenByDescending(item => item.Id)
                .ToListAsync(ct);

            foreach (var assignment in assignments)
            {
                if (result.ContainsKey(assignment.EmployeeId))
                    continue;
                var record = ToAssignmentRecord(assignment);
                record.JobProfile = ToRecord(assignment.JobProfile, includeChildren: true);
                result[assignment.EmployeeId] = record;
            }

            return result;
        }

        public async Task<JobProfileCoverageStats> GetJobProfileCoverageAsync(CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            if (!EmployeeReadAccess.CanReadDirectory)
                throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var activeEmployeeIds = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted)
                .Select(item => item.EmployeeId)
                .ToListAsync(ct);

            var when = DateTime.UtcNow;
            var coveredIds = activeEmployeeIds.Count == 0
                ? new List<Guid>()
                : await db.EmployeeJobAssignments.AsNoTracking()
                    .Where(item => activeEmployeeIds.Contains(item.EmployeeId)
                        && item.EffectiveFrom <= when
                        && (item.EffectiveTo == null || item.EffectiveTo > when)
                        && item.JobProfile.IsActive)
                    .Select(item => item.EmployeeId)
                    .Distinct()
                    .ToListAsync(ct);

            var activeCount = activeEmployeeIds.Count;
            var coveredCount = coveredIds.Count;
            var percent = activeCount == 0
                ? 0m
                : decimal.Round(coveredCount * 100m / activeCount, 2, MidpointRounding.AwayFromZero);

            return new JobProfileCoverageStats
            {
                ActiveEmployeeCount = activeCount,
                CoveredEmployeeCount = coveredCount,
                UncoveredEmployeeCount = activeCount - coveredCount,
                CoveragePercent = percent
            };
        }

        internal static decimal NormalizeKpiScore(JobProfileKpiRecord kpi, decimal actual)
        {
            ArgumentNullException.ThrowIfNull(kpi);

            var min = kpi.MinAcceptableValue;
            var target = kpi.TargetValue;
            var max = kpi.MaxScoreValue;

            decimal score;
            if (!kpi.IsReverseScored)
            {
                if (actual >= max)
                    score = 100m;
                else if (actual <= min)
                    score = 0m;
                else if (actual <= target)
                    score = Interpolate(actual, min, target, 0m, 100m);
                else
                    score = Interpolate(actual, target, max, 100m, 100m);
            }
            else
            {
                if (actual <= max)
                    score = 100m;
                else if (actual >= min)
                    score = 0m;
                else if (actual <= target)
                    score = Interpolate(actual, max, target, 100m, 100m);
                else
                    score = Interpolate(actual, target, min, 100m, 0m);
            }

            return Math.Clamp(score, 0m, 100m);
        }

        private static decimal Interpolate(decimal x, decimal x0, decimal x1, decimal y0, decimal y1)
        {
            var denom = x1 - x0;
            if (denom == 0m)
                return y1;

            var t = (x - x0) / denom;
            if (t < 0m) t = 0m;
            if (t > 1m) t = 1m;
            return y0 + (t * (y1 - y0));
        }

        private static JobProfileRecord NormalizeProfile(JobProfileRecord draft)
            => new()
            {
                Id = draft.Id,
                Code = NormalizeCode(draft.Code),
                Title = string.IsNullOrWhiteSpace(draft.Title) ? string.Empty : draft.Title.Trim(),
                JobFamily = string.IsNullOrWhiteSpace(draft.JobFamily) ? string.Empty : draft.JobFamily.Trim(),
                CareerTrack = string.IsNullOrWhiteSpace(draft.CareerTrack) ? string.Empty : draft.CareerTrack.Trim(),
                Level = draft.Level,
                Purpose = TrimToNull(draft.Purpose),
                Responsibilities = TrimToNull(draft.Responsibilities),
                AuthorityLimits = TrimToNull(draft.AuthorityLimits),
                DepartmentId = draft.DepartmentId,
                IsActive = draft.IsActive
            };

        private static void ValidateProfile(JobProfileRecord profile)
        {
            if (profile.Code.Length == 0)
                throw new InvalidOperationException(MissingCodeMessage);
            if (profile.Code.Length > 64)
                throw new InvalidOperationException(CodeTooLongMessage);
            if (profile.Title.Length == 0)
                throw new InvalidOperationException(MissingTitleMessage);
            if (!JobFamilies.IsDefined(profile.JobFamily))
                throw new InvalidOperationException(InvalidJobFamilyMessage);
            if (!CareerTracks.IsDefined(profile.CareerTrack))
                throw new InvalidOperationException(InvalidCareerTrackMessage);
            if (profile.Level < 1 || profile.Level > 10)
                throw new InvalidOperationException(InvalidLevelMessage);
        }

        private static JobProfileKpiRecord NormalizeKpi(JobProfileKpiRecord kpi)
        {
            ArgumentNullException.ThrowIfNull(kpi);
            return new JobProfileKpiRecord
            {
                Id = kpi.Id,
                JobProfileId = kpi.JobProfileId,
                Code = string.IsNullOrWhiteSpace(kpi.Code) ? string.Empty : kpi.Code.Trim(),
                Title = string.IsNullOrWhiteSpace(kpi.Title) ? string.Empty : kpi.Title.Trim(),
                Dimension = string.IsNullOrWhiteSpace(kpi.Dimension) ? string.Empty : kpi.Dimension.Trim(),
                WeightPercent = kpi.WeightPercent,
                IsReverseScored = kpi.IsReverseScored,
                TargetValue = kpi.TargetValue,
                MinAcceptableValue = kpi.MinAcceptableValue,
                MaxScoreValue = kpi.MaxScoreValue,
                DataSource = TrimToNull(kpi.DataSource),
                Unit = TrimToNull(kpi.Unit),
                MissingDataPolicy = JobProfileMissingDataPolicies.Normalize(kpi.MissingDataPolicy)
            };
        }

        private static void ValidateKpis(IReadOnlyList<JobProfileKpiRecord> kpis)
        {
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            decimal weightSum = 0m;
            foreach (var kpi in kpis)
            {
                if (kpi.Code.Length == 0)
                    throw new InvalidOperationException(InvalidKpiCodeMessage);
                if (kpi.Title.Length == 0)
                    throw new InvalidOperationException(InvalidKpiTitleMessage);
                if (!codes.Add(kpi.Code))
                    throw new InvalidOperationException(DuplicateKpiCodeMessage);
                if (!JobProfileKpiDimensions.IsDefined(kpi.Dimension))
                    throw new InvalidOperationException(InvalidDimensionMessage);
                if (kpi.WeightPercent < 0m || kpi.WeightPercent > 100m)
                    throw new InvalidOperationException(NegativeWeightMessage);
                if (!JobProfileMissingDataPolicies.IsDefined(kpi.MissingDataPolicy))
                    throw new InvalidOperationException(InvalidMissingDataPolicyMessage);
                if (kpi.Unit != null && kpi.Unit.Length > MaxUnitLength)
                    throw new InvalidOperationException(UnitTooLongMessage);
                weightSum += kpi.WeightPercent;
            }

            if (kpis.Count > 0 && weightSum != 100m)
                throw new InvalidOperationException(WeightSumMessage);
        }

        private static JobProfileCompetencyRecord NormalizeCompetencyRequirement(JobProfileCompetencyRecord req)
        {
            ArgumentNullException.ThrowIfNull(req);
            return new JobProfileCompetencyRecord
            {
                Id = req.Id,
                JobProfileId = req.JobProfileId,
                CompetencyId = req.CompetencyId,
                RequiredLevel = req.RequiredLevel,
                IsCritical = req.IsCritical
            };
        }

        private static void ValidateCompetencyRequirements(IReadOnlyList<JobProfileCompetencyRecord> reqs)
        {
            var ids = new HashSet<Guid>();
            foreach (var req in reqs)
            {
                if (req.CompetencyId == Guid.Empty)
                    throw new InvalidOperationException(MissingCompetencyMessage);
                if (req.RequiredLevel < 1 || req.RequiredLevel > 5)
                    throw new InvalidOperationException(InvalidRequiredLevelMessage);
                if (!ids.Add(req.CompetencyId))
                    throw new InvalidOperationException(DuplicateCompetencyMessage);
            }
        }

        private static async Task<bool> CodeTakenAsync(
            PersonnelDbContext db,
            string code,
            Guid? excludeId,
            CancellationToken ct)
        {
            var query = db.JobProfiles.AsNoTracking().Where(item => item.Code == code);
            if (excludeId is Guid id)
                query = query.Where(item => item.Id != id);
            return await query.AnyAsync(ct);
        }

        private static async Task EnsureDepartmentExistsAsync(
            PersonnelDbContext db,
            short? departmentId,
            CancellationToken ct)
        {
            if (departmentId is not short id)
                return;
            if (!await db.Departments.AsNoTracking().AnyAsync(item => item.DepartmentId == id, ct))
                throw new InvalidOperationException(MissingDepartmentMessage);
        }

        private static void StampUpdated(JobProfile entity)
        {
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = AuthSession.ActorName;
        }

        private static string NormalizeCode(string? code)
            => string.IsNullOrWhiteSpace(code) ? string.Empty : code.Trim();

        private static string? TrimToNull(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static JobProfileRecord ToRecord(JobProfile entity, bool includeChildren = false)
        {
            var record = new JobProfileRecord
            {
                Id = entity.Id,
                Code = entity.Code,
                Title = entity.Title,
                JobFamily = entity.JobFamily,
                CareerTrack = entity.CareerTrack,
                Level = entity.Level,
                Purpose = entity.Purpose,
                Responsibilities = entity.Responsibilities,
                AuthorityLimits = entity.AuthorityLimits,
                DepartmentId = entity.DepartmentId,
                IsActive = entity.IsActive,
                CreatedAt = entity.CreatedAt,
                CreatedBy = entity.CreatedBy,
                UpdatedAt = entity.UpdatedAt,
                UpdatedBy = entity.UpdatedBy
            };

            if (includeChildren)
            {
                record.Kpis = entity.Kpis.OrderBy(item => item.Code).Select(ToKpiRecord).ToList();
                record.CompetencyRequirements = entity.CompetencyRequirements
                    .OrderBy(item => item.Competency?.Code ?? string.Empty)
                    .Select(ToCompetencyRecord)
                    .ToList();
            }

            return record;
        }

        private static JobProfileKpiRecord ToKpiRecord(JobProfileKpi entity)
            => new()
            {
                Id = entity.Id,
                JobProfileId = entity.JobProfileId,
                Code = entity.Code,
                Title = entity.Title,
                Dimension = entity.Dimension,
                WeightPercent = entity.WeightPercent,
                IsReverseScored = entity.IsReverseScored,
                TargetValue = entity.TargetValue,
                MinAcceptableValue = entity.MinAcceptableValue,
                MaxScoreValue = entity.MaxScoreValue,
                DataSource = entity.DataSource,
                Unit = entity.Unit,
                MissingDataPolicy = entity.MissingDataPolicy
            };

        private static JobProfileCompetencyRecord ToCompetencyRecord(JobProfileCompetency entity)
            => new()
            {
                Id = entity.Id,
                JobProfileId = entity.JobProfileId,
                CompetencyId = entity.CompetencyId,
                CompetencyCode = entity.Competency?.Code,
                CompetencyTitle = entity.Competency?.Title,
                RequiredLevel = entity.RequiredLevel,
                IsCritical = entity.IsCritical
            };

        private static EmployeeJobAssignmentRecord ToAssignmentRecord(EmployeeJobAssignment entity)
            => new()
            {
                Id = entity.Id,
                EmployeeId = entity.EmployeeId,
                JobProfileId = entity.JobProfileId,
                EffectiveFrom = entity.EffectiveFrom,
                EffectiveTo = entity.EffectiveTo,
                IsPrimary = entity.IsPrimary
            };
    }
}
