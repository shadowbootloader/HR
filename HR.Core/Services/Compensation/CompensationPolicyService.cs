using System.Text.Encodings.Web;
using System.Text.Json;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Compensation
{
    /// <summary>
    /// اعمال قوانین شرکت، محاسبه مجدد حقوق، و ثبت تاریخچه تغییرات خودکار.
    /// خواندن مبالغ به پرونده کامل کارمند نیاز دارد. نوشتن به نقش منابع انسانی یا مدیر نیاز دارد.
    /// </summary>
    public sealed class CompensationPolicyService
    {
        public const string MissingRuleMessage = "قانون محاسبه حقوق یافت نشد.";
        public const string MissingNameMessage = "نام قانون الزامی است.";
        public const string InvalidRuleTypeMessage = "نوع قانون معتبر نیست.";
        public const string InvalidModeMessage = "نحوه محاسبه معتبر نیست.";
        public const string InvalidPriorityMessage = "اولویت قانون باید صفر یا مثبت باشد.";
        public const string InvalidDatesMessage = "تاریخ پایان اثر نمی‌تواند قبل از تاریخ شروع باشد.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string NameTooLongMessage = "نام قانون نباید بیش از ۲۰۰ نویسه باشد.";
        public const string CompensationDeniedMessage = "مشاهده حقوق و مزایا فقط برای منابع انسانی، مدیر یا خود کارمند مجاز است.";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly IDbContextFactory<PersonnelDbContext>? _factory;
        private readonly ICompensationPolicyEngine _engine;

        public CompensationPolicyService(IDbContextFactory<PersonnelDbContext> factory, ICompensationPolicyEngine? engine = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _engine = engine ?? new CompensationPolicyEngine();
        }

        internal CompensationPolicyService(PersonnelDbContext db, ICompensationPolicyEngine? engine = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            _engine = engine ?? new CompensationPolicyEngine();
        }

        public async Task EnsureDefaultRulesAsync(CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            await EnsureDefaultRulesOnContextAsync(db, ct);
        }

        public async Task<IReadOnlyList<CompensationPolicyRuleRecord>> ListRulesAsync(
            bool includeInactive = true,
            CancellationToken ct = default)
        {
            RequireCompensationRead();
            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireCompensationRead();
            await EnsureDefaultRulesOnContextAsync(db, ct);

            var query = db.CompensationPolicyRules.AsNoTracking().AsQueryable();
            if (!includeInactive)
                query = query.Where(item => item.IsActive);

            var rows = await query
                .OrderBy(item => item.Priority)
                .ThenBy(item => item.Name)
                .ToListAsync(ct);
            return rows.Select(ToRecord).ToList();
        }

        public Task<CompensationPolicyRuleRecord> SaveRuleAsync(
            CompensationPolicyRuleRecord draft,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Compensation.Policy", "SaveRule", "CompensationPolicyRule", () => SaveRuleCoreAsync(draft, ct), draft?.Id.ToString());

        private async Task<CompensationPolicyRuleRecord> SaveRuleCoreAsync(
            CompensationPolicyRuleRecord draft,
            CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            ArgumentNullException.ThrowIfNull(draft);
            var prepared = Normalize(draft);
            Validate(prepared);

            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            await EnsureDefaultRulesOnContextAsync(db, ct);

            CompensationPolicyRule entity;
            if (prepared.Id == Guid.Empty)
            {
                entity = new CompensationPolicyRule
                {
                    Id = Guid.NewGuid(),
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = AuthSession.ActorName
                };
                db.CompensationPolicyRules.Add(entity);
            }
            else
            {
                entity = await db.CompensationPolicyRules.FirstOrDefaultAsync(item => item.Id == prepared.Id, ct)
                    ?? throw new InvalidOperationException(MissingRuleMessage);
                entity.UpdatedAt = DateTime.UtcNow;
                entity.UpdatedBy = AuthSession.ActorName;
            }

            Apply(entity, prepared);
            await db.SaveChangesAsync(ct);
            await RecalculateAffectedOnContextAsync(db, CompensationTriggerReasons.PolicyUpdated, ct);
            return ToRecord(entity);
        }

        public Task<CompensationPolicyRuleRecord> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Compensation.Policy", "SetActive", "CompensationPolicyRule", () => SetActiveCoreAsync(id, isActive, ct), id.ToString());

        private async Task<CompensationPolicyRuleRecord> SetActiveCoreAsync(Guid id, bool isActive, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingRuleMessage);

            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);

            var entity = await db.CompensationPolicyRules.FirstOrDefaultAsync(item => item.Id == id, ct)
                ?? throw new InvalidOperationException(MissingRuleMessage);
            entity.IsActive = isActive;
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = AuthSession.ActorName;
            await db.SaveChangesAsync(ct);
            await RecalculateAffectedOnContextAsync(db, CompensationTriggerReasons.PolicyUpdated, ct);
            return ToRecord(entity);
        }

        public Task<bool> DeleteRuleAsync(Guid id, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Compensation.Policy", "DeleteRule", "CompensationPolicyRule", () => DeleteRuleCoreAsync(id, ct), id.ToString());

        private async Task<bool> DeleteRuleCoreAsync(Guid id, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            if (id == Guid.Empty)
                return false;

            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);

            var entity = await db.CompensationPolicyRules.FirstOrDefaultAsync(item => item.Id == id, ct);
            if (entity == null)
                return false;
            db.CompensationPolicyRules.Remove(entity);
            await db.SaveChangesAsync(ct);
            await RecalculateAffectedOnContextAsync(db, CompensationTriggerReasons.PolicyUpdated, ct);
            return true;
        }

        public async Task<CompensationCalculationResult> SimulateAsync(
            Guid employeeId,
            CompensationEmployeeState? overrideState = null,
            CancellationToken ct = default)
        {
            RequireCompensationRead(employeeId);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireCompensationRead(employeeId);
            await EnsureDefaultRulesOnContextAsync(db, ct);

            var state = await LoadStateAsync(db, employeeId, ct);
            if (overrideState != null)
                ApplyOverride(state, overrideState);

            var rules = await db.CompensationPolicyRules.AsNoTracking().ToListAsync(ct);
            return _engine.Evaluate(state, rules, DateTime.UtcNow);
        }

        public Task<CompensationCalculationResult> RecalculateEmployeeAsync(
            Guid employeeId,
            string triggerReason,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Compensation.Policy", "RecalculateEmployee", "Employee", () => RecalculateEmployeeCoreAsync(employeeId, triggerReason, ct), employeeId.ToString());

        private async Task<CompensationCalculationResult> RecalculateEmployeeCoreAsync(
            Guid employeeId,
            string triggerReason,
            CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            return await RecalculateEmployeeOnContextAsync(db, employeeId, triggerReason, forceLog: true, ct);
        }

        public Task<int> ReevaluateAffectedAsync(CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Compensation.Policy", "ReevaluateAffected", "CompensationPolicyRule", () => ReevaluateAffectedCoreAsync(ct));

        private async Task<int> ReevaluateAffectedCoreAsync(CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            await EnsureDefaultRulesOnContextAsync(db, ct);
            return await RecalculateAffectedOnContextAsync(db, CompensationTriggerReasons.ManualReevaluation, ct);
        }

        public async Task<IReadOnlyList<CompensationAdjustmentLogRecord>> ListLogsAsync(
            Guid? employeeId = null,
            int take = 100,
            CancellationToken ct = default)
        {
            RequireCompensationRead(employeeId);
            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireCompensationRead(employeeId);

            var query = db.CompensationAdjustmentLogs.AsNoTracking().AsQueryable();
            if (employeeId is Guid id)
            {
                EmployeeReadAccess.RequireEmployeeRecord(id);
                query = query.Where(item => item.EmployeeId == id);
            }
            else if (!EmployeeReadAccess.CanReadFullEmployeeFile)
            {
                var selfId = AuthSession.Current?.EmployeeId ?? Guid.Empty;
                query = query.Where(item => item.EmployeeId == selfId);
            }

            var rows = await query
                .OrderByDescending(item => item.OccurredAt)
                .Take(Math.Clamp(take, 1, 500))
                .ToListAsync(ct);

            var ids = rows.Select(item => item.EmployeeId).Distinct().ToList();
            var names = await db.Employees.AsNoTracking()
                .Where(item => ids.Contains(item.EmployeeId))
                .Select(item => new { item.EmployeeId, item.FirstName, item.LastName })
                .ToListAsync(ct);
            var map = names.ToDictionary(
                item => item.EmployeeId,
                item => (item.FirstName + " " + item.LastName).Trim());

            return rows.Select(item => new CompensationAdjustmentLogRecord
            {
                Id = item.Id,
                EmployeeId = item.EmployeeId,
                EmployeeName = map.TryGetValue(item.EmployeeId, out var name) ? name : string.Empty,
                TriggerReason = item.TriggerReason,
                PreviousTotal = item.PreviousTotal,
                NewTotal = item.NewTotal,
                Delta = item.Delta,
                NewBreakdownJson = item.NewBreakdownJson,
                Explanation = item.Explanation,
                OccurredAt = item.OccurredAt,
                Actor = item.Actor
            }).ToList();
        }

        public async Task<EmployeeCompensationSnapshot?> GetSnapshotAsync(Guid employeeId, CancellationToken ct = default)
        {
            RequireCompensationRead(employeeId);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await using var db = await CreateAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireCompensationRead(employeeId);
            return await db.EmployeeCompensationSnapshots.AsNoTracking()
                .FirstOrDefaultAsync(item => item.EmployeeId == employeeId, ct);
        }

        internal async Task<CompensationCalculationResult> RecalculateEmployeeOnContextAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string triggerReason,
            bool forceLog,
            CancellationToken ct)
        {
            await EnsureDefaultRulesOnContextAsync(db, ct);
            var employee = await db.Employees
                .Include(item => item.Supplement)
                .FirstOrDefaultAsync(item => item.EmployeeId == employeeId, ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);
            if (employee.IsDeleted)
            {
                return new CompensationCalculationResult
                {
                    EmployeeId = employeeId,
                    PreviousTotal = employee.Supplement?.Salary ?? 0m
                };
            }

            var state = await LoadStateAsync(db, employeeId, ct);
            var rules = await db.CompensationPolicyRules.AsNoTracking().ToListAsync(ct);
            var result = _engine.Evaluate(state, rules, DateTime.UtcNow);
            var snapshot = await db.EmployeeCompensationSnapshots
                .FirstOrDefaultAsync(item => item.EmployeeId == employeeId, ct);

            var previousTotal = snapshot?.TotalPackage ?? state.CurrentSalary;
            var previousSalary = employee.Supplement?.Salary ?? 0m;
            var previousBreakdown = snapshot?.BreakdownJson ?? "[]";
            result.PreviousTotal = previousTotal;
            result.Delta = result.TotalPackage - previousTotal;

            if (!forceLog && snapshot != null && snapshot.StateFingerprint == result.Fingerprint
                && snapshot.TotalPackage == result.TotalPackage)
            {
                return result;
            }

            var breakdownJson = JsonSerializer.Serialize(result.Lines, JsonOptions);
            if (snapshot == null)
            {
                snapshot = new EmployeeCompensationSnapshot { EmployeeId = employeeId };
                db.EmployeeCompensationSnapshots.Add(snapshot);
            }

            snapshot.BaseSalary = result.BaseSalary;
            snapshot.PreviousTotal = previousTotal;
            snapshot.TotalPackage = result.TotalPackage;
            snapshot.BreakdownJson = breakdownJson;
            snapshot.StateFingerprint = result.Fingerprint;
            snapshot.LastTriggerReason = triggerReason;
            snapshot.CalculatedAt = DateTime.UtcNow;
            snapshot.CalculatedBy = AuthSession.ActorName;

            if (employee.Supplement != null)
                employee.Supplement.Salary = result.TotalPackage;

            db.CompensationAdjustmentLogs.Add(new CompensationAdjustmentLog
            {
                Id = Guid.NewGuid(),
                EmployeeId = employeeId,
                TriggerReason = triggerReason,
                PreviousTotal = previousTotal,
                NewTotal = result.TotalPackage,
                Delta = result.TotalPackage - previousTotal,
                PreviousSalary = previousSalary,
                NewSalary = employee.Supplement?.Salary ?? result.TotalPackage,
                PreviousBreakdownJson = previousBreakdown,
                NewBreakdownJson = breakdownJson,
                Explanation = result.BreakdownText,
                OccurredAt = DateTime.UtcNow,
                Actor = AuthSession.ActorName
            });

            await db.SaveChangesAsync(ct);
            return result;
        }

        internal async Task RecalculateForJobProfileOnContextAsync(
            PersonnelDbContext db,
            Guid jobProfileId,
            string triggerReason,
            CancellationToken ct)
        {
            var occupantIds = await db.OrgPositions.AsNoTracking()
                .Where(item => item.JobProfileId == jobProfileId && item.OccupantEmployeeId != null)
                .Select(item => item.OccupantEmployeeId!.Value)
                .ToListAsync(ct);
            var assignedIds = await db.EmployeeJobAssignments.AsNoTracking()
                .Where(item => item.JobProfileId == jobProfileId && item.EffectiveTo == null)
                .Select(item => item.EmployeeId)
                .ToListAsync(ct);

            foreach (var employeeId in occupantIds.Concat(assignedIds).Distinct())
                await RecalculateEmployeeOnContextAsync(db, employeeId, triggerReason, forceLog: false, ct);
        }

        internal static async Task EnsureDefaultRulesOnContextAsync(PersonnelDbContext db, CancellationToken ct)
        {
            if (await db.CompensationPolicyRules.AnyAsync(ct))
                return;

            foreach (var rule in CompensationPolicyCatalog.CreateDefaultRules(DateTime.UtcNow))
                db.CompensationPolicyRules.Add(rule);
            await db.SaveChangesAsync(ct);
        }

        private async Task<int> RecalculateAffectedOnContextAsync(
            PersonnelDbContext db,
            string triggerReason,
            CancellationToken ct)
        {
            var ids = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted)
                .Select(item => item.EmployeeId)
                .ToListAsync(ct);
            var count = 0;
            foreach (var id in ids)
            {
                await RecalculateEmployeeOnContextAsync(db, id, triggerReason, forceLog: false, ct);
                count++;
            }

            return count;
        }

        internal static async Task<CompensationEmployeeState> LoadStateAsync(
            PersonnelDbContext db,
            Guid employeeId,
            CancellationToken ct)
        {
            var employee = await db.Employees.AsNoTracking()
                .Include(item => item.Supplement)
                .Include(item => item.Educations)
                .FirstOrDefaultAsync(item => item.EmployeeId == employeeId, ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);

            var position = await db.OrgPositions.AsNoTracking()
                .Include(item => item.JobProfile)
                .FirstOrDefaultAsync(item => item.OccupantEmployeeId == employeeId, ct);

            JobProfile? profile = position?.JobProfile;
            if (profile == null)
            {
                var assignment = await db.EmployeeJobAssignments.AsNoTracking()
                    .Include(item => item.JobProfile)
                    .Where(item => item.EmployeeId == employeeId && item.IsPrimary && item.EffectiveTo == null)
                    .OrderByDescending(item => item.EffectiveFrom)
                    .FirstOrDefaultAsync(ct);
                profile = assignment?.JobProfile;
            }

            var snapshot = await db.EmployeeCompensationSnapshots.AsNoTracking()
                .FirstOrDefaultAsync(item => item.EmployeeId == employeeId, ct);

            var score = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => item.EmployeeId == employeeId && item.TotalScore != null)
                .OrderByDescending(item => item.SubmittedAt ?? item.StartedAt)
                .Select(item => item.TotalScore)
                .FirstOrDefaultAsync(ct);

            var degreeId = employee.Educations.Count == 0
                ? (byte)0
                : employee.Educations.Max(item => item.DegreeId);
            string? degreeTitle = null;
            if (degreeId > 0)
            {
                degreeTitle = await db.EducationDegrees.AsNoTracking()
                    .Where(item => item.DegreeId == degreeId)
                    .Select(item => item.Title)
                    .FirstOrDefaultAsync(ct);
            }

            var start = employee.Supplement?.StartDate;
            var tenure = 0;
            if (start is DateTime started)
            {
                tenure = DateTime.Today.Year - started.Year;
                if (started.Date > DateTime.Today.AddYears(-tenure))
                    tenure--;
                if (tenure < 0)
                    tenure = 0;
            }

            var ended = employee.Supplement?.EndDate is DateTime end && end.Date < DateTime.Today;
            return new CompensationEmployeeState
            {
                EmployeeId = employee.EmployeeId,
                EmployeeName = (employee.FirstName + " " + employee.LastName).Trim(),
                PositionTitle = position?.Title ?? employee.Supplement?.PositionTitle ?? string.Empty,
                OrgPositionId = position?.Id,
                JobProfileId = profile?.Id,
                JobProfileTitle = profile?.Title,
                JobFamily = profile?.JobFamily,
                CareerTrack = profile?.CareerTrack,
                Grade = profile?.Level ?? 1,
                DepartmentId = position?.DepartmentId ?? employee.Supplement?.DepartmentId,
                CooperationTypeId = employee.Supplement?.CooperationTypeId,
                EmploymentStatus = ended ? CompensationEmploymentStatuses.Ended : CompensationEmploymentStatuses.Active,
                StartDate = start,
                EndDate = employee.Supplement?.EndDate,
                TenureYears = tenure,
                EducationDegreeId = degreeId,
                EducationDegreeTitle = degreeTitle,
                EvaluationScore = score.HasValue ? (decimal)score.Value : 0m,
                CurrentSalary = employee.Supplement?.Salary ?? 0m,
                CurrentBaseSalary = snapshot?.BaseSalary ?? 0m,
                CurrentTotalPackage = snapshot?.TotalPackage ?? employee.Supplement?.Salary ?? 0m
            };
        }

        private async Task<PersonnelDbContext> CreateAsync(CancellationToken ct)
        {
            if (_factory == null)
                throw new InvalidOperationException("کارخانه زمینه برای این سرویس تنظیم نشده است.");
            return await _factory.CreateDbContextAsync(ct);
        }

        private static void RequireCompensationRead(Guid? employeeId = null)
        {
            AccessGuard.RequireAuthenticated();
            if (PermissionRuntime.Has(PermissionKeys.CompensationRead) && EmployeeReadAccess.CanReadDirectory)
                return;
            if (employeeId is Guid id && EmployeeReadAccess.CanReadSensitiveFields(id)
                && (PermissionRuntime.Has(PermissionKeys.CompensationRead) || EmployeeReadAccess.IsSelfScoped))
                return;
            if (employeeId == null && (EmployeeReadAccess.IsSelfScoped || PermissionRuntime.Has(PermissionKeys.CompensationRead)))
                return;
            throw new UnauthorizedAccessException(CompensationDeniedMessage);
        }

        private static CompensationPolicyRuleRecord Normalize(CompensationPolicyRuleRecord draft)
        {
            var name = (draft.Name ?? string.Empty).Trim();
            return new()
            {
                Id = draft.Id,
                Name = name,
                RuleType = (draft.RuleType ?? string.Empty).Trim(),
                CalculationMode = (draft.CalculationMode ?? string.Empty).Trim(),
                ElementCode = string.IsNullOrWhiteSpace(draft.ElementCode) ? CompensationElementCodes.Custom : draft.ElementCode.Trim(),
                ElementTitle = string.IsNullOrWhiteSpace(draft.ElementTitle) ? name : draft.ElementTitle.Trim(),
                Amount = draft.Amount,
                Percentage = draft.Percentage,
                Multiplier = draft.Multiplier == 0m ? 1m : draft.Multiplier,
                TiersJson = string.IsNullOrWhiteSpace(draft.TiersJson) ? null : draft.TiersJson.Trim(),
                Formula = string.IsNullOrWhiteSpace(draft.Formula) ? null : draft.Formula.Trim(),
                FilterJobProfileId = draft.FilterJobProfileId == Guid.Empty ? null : draft.FilterJobProfileId,
                FilterDepartmentId = draft.FilterDepartmentId is > 0 ? draft.FilterDepartmentId : null,
                FilterMinGrade = draft.FilterMinGrade,
                FilterMaxGrade = draft.FilterMaxGrade,
                FilterCooperationTypeId = draft.FilterCooperationTypeId,
                FilterEmploymentStatus = string.IsNullOrWhiteSpace(draft.FilterEmploymentStatus) ? null : draft.FilterEmploymentStatus.Trim(),
                FilterJobFamily = string.IsNullOrWhiteSpace(draft.FilterJobFamily) ? null : draft.FilterJobFamily.Trim(),
                FilterPositionTitleContains = string.IsNullOrWhiteSpace(draft.FilterPositionTitleContains) ? null : draft.FilterPositionTitleContains.Trim(),
                Priority = draft.Priority,
                IsActive = draft.IsActive,
                EffectiveFrom = draft.EffectiveFrom == default ? DateTime.UtcNow.Date : draft.EffectiveFrom,
                EffectiveTo = draft.EffectiveTo,
                Description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim()
            };
        }

        private static void Validate(CompensationPolicyRuleRecord draft)
        {
            if (string.IsNullOrWhiteSpace(draft.Name))
                throw new InvalidOperationException(MissingNameMessage);
            if (draft.Name.Length > 200)
                throw new InvalidOperationException(NameTooLongMessage);
            if (!CompensationRuleTypes.IsDefined(draft.RuleType))
                throw new InvalidOperationException(InvalidRuleTypeMessage);
            if (!CompensationCalculationModes.IsDefined(draft.CalculationMode))
                throw new InvalidOperationException(InvalidModeMessage);
            if (draft.Priority < 0)
                throw new InvalidOperationException(InvalidPriorityMessage);
            if (draft.EffectiveTo is DateTime until && until < draft.EffectiveFrom)
                throw new InvalidOperationException(InvalidDatesMessage);
        }

        private static void Apply(CompensationPolicyRule entity, CompensationPolicyRuleRecord draft)
        {
            entity.Name = draft.Name;
            entity.RuleType = draft.RuleType;
            entity.CalculationMode = draft.CalculationMode;
            entity.ElementCode = draft.ElementCode;
            entity.ElementTitle = draft.ElementTitle;
            entity.Amount = draft.Amount;
            entity.Percentage = draft.Percentage;
            entity.Multiplier = draft.Multiplier;
            entity.TiersJson = draft.TiersJson;
            entity.Formula = draft.Formula;
            entity.FilterJobProfileId = draft.FilterJobProfileId;
            entity.FilterDepartmentId = draft.FilterDepartmentId;
            entity.FilterMinGrade = draft.FilterMinGrade;
            entity.FilterMaxGrade = draft.FilterMaxGrade;
            entity.FilterCooperationTypeId = draft.FilterCooperationTypeId;
            entity.FilterEmploymentStatus = draft.FilterEmploymentStatus;
            entity.FilterJobFamily = draft.FilterJobFamily;
            entity.FilterPositionTitleContains = draft.FilterPositionTitleContains;
            entity.Priority = draft.Priority;
            entity.IsActive = draft.IsActive;
            entity.EffectiveFrom = draft.EffectiveFrom;
            entity.EffectiveTo = draft.EffectiveTo;
            entity.Description = draft.Description;
        }

        private static CompensationPolicyRuleRecord ToRecord(CompensationPolicyRule entity)
            => new()
            {
                Id = entity.Id,
                Name = entity.Name,
                RuleType = entity.RuleType,
                CalculationMode = entity.CalculationMode,
                ElementCode = entity.ElementCode,
                ElementTitle = entity.ElementTitle,
                Amount = entity.Amount,
                Percentage = entity.Percentage,
                Multiplier = entity.Multiplier,
                TiersJson = entity.TiersJson,
                Formula = entity.Formula,
                FilterJobProfileId = entity.FilterJobProfileId,
                FilterDepartmentId = entity.FilterDepartmentId,
                FilterMinGrade = entity.FilterMinGrade,
                FilterMaxGrade = entity.FilterMaxGrade,
                FilterCooperationTypeId = entity.FilterCooperationTypeId,
                FilterEmploymentStatus = entity.FilterEmploymentStatus,
                FilterJobFamily = entity.FilterJobFamily,
                FilterPositionTitleContains = entity.FilterPositionTitleContains,
                Priority = entity.Priority,
                IsActive = entity.IsActive,
                EffectiveFrom = entity.EffectiveFrom,
                EffectiveTo = entity.EffectiveTo,
                Description = entity.Description
            };

        private static void ApplyOverride(CompensationEmployeeState state, CompensationEmployeeState overlay)
        {
            if (!string.IsNullOrWhiteSpace(overlay.PositionTitle))
                state.PositionTitle = overlay.PositionTitle;
            if (overlay.JobProfileId is Guid profileId)
                state.JobProfileId = profileId;
            if (overlay.Grade > 0)
                state.Grade = overlay.Grade;
            if (overlay.DepartmentId is short departmentId)
                state.DepartmentId = departmentId;
            if (!string.IsNullOrWhiteSpace(overlay.JobFamily))
                state.JobFamily = overlay.JobFamily;
            if (overlay.TenureYears > 0)
                state.TenureYears = overlay.TenureYears;
            if (overlay.EducationDegreeId > 0)
                state.EducationDegreeId = overlay.EducationDegreeId;
            if (overlay.EvaluationScore > 0m)
                state.EvaluationScore = overlay.EvaluationScore;
            if (overlay.CooperationTypeId is byte cooperation)
                state.CooperationTypeId = cooperation;
            if (!string.IsNullOrWhiteSpace(overlay.EmploymentStatus))
                state.EmploymentStatus = overlay.EmploymentStatus;
        }
    }
}
