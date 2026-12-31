using System.Globalization;
using System.Security.Cryptography;
using System.Text;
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
    /// شبیه‌سازی سایه حقوق روی جداول سناریو. حقوق پرونده، تصویر حقوق و تاریخچه تعدیل هرگز نوشته نمی‌شوند.
    /// مبنای حقوق فعلی همان قاعده CompensationPolicyService است:
    /// <c>snapshot?.TotalPackage ?? state.CurrentSalary</c>.
    /// </summary>
    public sealed class ShadowPaySimulationService : IShadowPaySimulationService
    {
        public const string ReadDeniedMessage =
            "مشاهده شبیه‌سازی حقوق سایه فقط با مجوز مشاهده حقوق و پرونده کامل کارمند مجاز است.";
        public const string WriteDeniedMessage =
            "اجرای شبیه‌سازی حقوق سایه فقط با مجوز ویرایش حقوق و پرونده کامل کارمند مجاز است.";
        public const string MissingDraftMessage = "مشخصات سناریوی شبیه‌سازی الزامی است.";
        public const string MissingTitleMessage = "عنوان سناریو الزامی است.";
        public const string TitleTooLongMessage = "عنوان سناریو نباید بیش از ۲۰۰ نویسه باشد.";
        public const string CodeTooLongMessage = "کد سناریو نباید بیش از ۶۴ نویسه باشد.";
        public const string DuplicateCodeMessage = "کد سناریو تکراری است.";
        public const string MissingScenarioMessage = "سناریوی شبیه‌سازی یافت نشد.";
        public const string MissingCycleMessage = "چرخه ارزیابی مورد نظر یافت نشد.";
        public const string MissingDepartmentMessage = "دپارتمان مورد نظر یافت نشد.";
        public const string InvalidBudgetCapMessage = "سقف بودجه باید نامنفی باشد.";
        public const string SameScenarioCompareMessage = "برای مقایسه دو سناریوی متفاوت انتخاب کنید.";
        public const int MaxCodeLength = 64;
        public const int MaxTitleLength = 200;
        public const int MaxCreatedByLength = 100;
        public const int MaxFingerprintLength = 128;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true
        };

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly ICompensationPolicyEngine _engine;

        public ShadowPaySimulationService(
            IDbContextFactory<PersonnelDbContext> factory,
            ICompensationPolicyEngine? engine = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _engine = engine ?? new CompensationPolicyEngine();
        }

        public static bool CanOpenScreen
            => PermissionRuntime.Has(PermissionKeys.CompensationRead)
               && EmployeeReadAccess.CanReadFullEmployeeFile;

        public static bool CanRun
            => PermissionRuntime.Has(PermissionKeys.CompensationWrite)
               && EmployeeReadAccess.CanReadFullEmployeeFile;

        public Task<ShadowPayScenarioRecord> RunAsync(ShadowPayScenarioDraft draft, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Compensation.Shadow",
                "RunScenario",
                "ShadowPayScenario",
                () => RunCoreAsync(draft, ct),
                draft?.Code);

        public async Task<ShadowPayScenarioRecord> GetAsync(Guid scenarioId, CancellationToken ct = default)
        {
            await RequireReadAsync(ct);
            if (scenarioId == Guid.Empty)
                throw new InvalidOperationException(MissingScenarioMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireRead();
            return await LoadRecordAsync(db, scenarioId, ct);
        }

        public async Task<IReadOnlyList<ShadowPayScenarioSummary>> ListAsync(
            Guid? evaluationCycleId = null,
            short? targetDepartmentId = null,
            CancellationToken ct = default)
        {
            await RequireReadAsync(ct);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireRead();
            return await ListOnContextAsync(db, evaluationCycleId, targetDepartmentId, ct);
        }

        public async Task<ShadowPayScenarioComparison> CompareAsync(
            Guid baseScenarioId,
            Guid compareScenarioId,
            CancellationToken ct = default)
        {
            await RequireReadAsync(ct);
            if (baseScenarioId == Guid.Empty || compareScenarioId == Guid.Empty)
                throw new InvalidOperationException(MissingScenarioMessage);
            if (baseScenarioId == compareScenarioId)
                throw new InvalidOperationException(SameScenarioCompareMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireRead();

            var baseline = await LoadRecordAsync(db, baseScenarioId, ct);
            var other = await LoadRecordAsync(db, compareScenarioId, ct);
            return BuildComparison(baseline, other);
        }

        public async Task<ShadowPayLookups> LoadLookupsAsync(CancellationToken ct = default)
        {
            await RequireReadAsync(ct);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireRead();

            var cycles = await db.EvaluationCycles.AsNoTracking()
                .OrderByDescending(item => item.StartDate)
                .ThenBy(item => item.Title)
                .Select(item => new ShadowPayCycleOption
                {
                    Id = item.Id,
                    Label = item.Title + " (" + item.Code + ")"
                })
                .ToListAsync(ct);

            var departments = await db.Departments.AsNoTracking()
                .Where(item => item.IsActive)
                .OrderBy(item => item.Title)
                .Select(item => new ShadowPayDepartmentOption
                {
                    Id = item.DepartmentId,
                    Label = item.Title
                })
                .ToListAsync(ct);

            return new ShadowPayLookups
            {
                Cycles = cycles,
                Departments = departments,
                Scenarios = await ListOnContextAsync(db, null, null, ct),
                CanRun = CanRun
            };
        }

        private async Task<ShadowPayScenarioRecord> RunCoreAsync(ShadowPayScenarioDraft draft, CancellationToken ct)
        {
            RequireWrite();
            ArgumentNullException.ThrowIfNull(draft);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireWrite();

            var prepared = NormalizeDraft(draft);
            await ValidateDraftAsync(db, prepared, ct);

            var asOf = prepared.AsOfDateUtc ?? DateTime.UtcNow;
            var batch = await LoadBatchAsync(db, prepared.EvaluationCycleId, prepared.TargetDepartmentId, ct);
            var fingerprint = FingerprintRules(batch.Rules);

            var employeeRows = new List<ShadowPayScenarioEmployee>(batch.Employees.Count);
            var publishedCount = 0;
            var latestCount = 0;
            var noScoreCount = 0;
            decimal totalCurrent = 0m;
            decimal totalSimulated = 0m;

            foreach (var employee in batch.Employees.OrderBy(item => item.LastName).ThenBy(item => item.FirstName).ThenBy(item => item.EmployeeId))
            {
                var resolved = ResolveScore(employee.EmployeeId, prepared.EvaluationCycleId, batch);
                if (resolved.Source == ShadowPayInputScoreSources.PublishedAggregate)
                    publishedCount++;
                else if (resolved.Source == ShadowPayInputScoreSources.LatestAttempt)
                    latestCount++;
                else
                    noScoreCount++;

                var state = BuildState(employee, batch, resolved.Score, asOf);
                var result = _engine.Evaluate(state, batch.Rules, asOf);
                var snapshot = batch.Snapshots.GetValueOrDefault(employee.EmployeeId);
                var currentSalary = snapshot?.TotalPackage ?? state.CurrentSalary;
                var currentSource = snapshot != null
                    ? ShadowPayCurrentSalarySources.SnapshotTotalPackage
                    : ShadowPayCurrentSalarySources.SupplementSalary;
                var simulated = result.TotalPackage;
                var delta = simulated - currentSalary;

                totalCurrent += currentSalary;
                totalSimulated += simulated;

                employeeRows.Add(new ShadowPayScenarioEmployee
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employee.EmployeeId,
                    InputScore = resolved.Score,
                    InputScoreSource = resolved.Source,
                    CurrentSalary = currentSalary,
                    SimulatedTotal = simulated,
                    Delta = delta,
                    BreakdownJson = SerializeBreakdown(result, resolved, currentSalary, currentSource, simulated, delta)
                });
            }

            var totalDelta = totalSimulated - totalCurrent;
            var scenario = new ShadowPayScenario
            {
                Id = Guid.NewGuid(),
                Code = prepared.Code!,
                Title = prepared.Title,
                PolicyFingerprint = fingerprint,
                EvaluationCycleId = prepared.EvaluationCycleId,
                TargetDepartmentId = prepared.TargetDepartmentId,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = Cut(AuthSession.ActorName, MaxCreatedByLength),
                AssumptionsJson = JsonSerializer.Serialize(new ShadowPayAssumptions
                {
                    AsOfDateUtc = asOf,
                    BudgetCap = prepared.BudgetCap,
                    PublishedAggregateCount = publishedCount,
                    LatestAttemptCount = latestCount,
                    NoScoreCount = noScoreCount,
                    EmployeeCount = employeeRows.Count,
                    TotalCurrentSalary = totalCurrent,
                    TotalSimulated = totalSimulated,
                    TotalDelta = totalDelta
                }, JsonOptions)
            };

            db.ShadowPayScenarios.Add(scenario);
            foreach (var row in employeeRows)
            {
                row.ScenarioId = scenario.Id;
                db.ShadowPayScenarioEmployees.Add(row);
            }

            await db.SaveChangesAsync(ct);
            return await LoadRecordAsync(db, scenario.Id, ct);
        }

        private async Task RequireReadAsync(CancellationToken ct)
        {
            RequireRead();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireRead();
        }

        private static void RequireRead()
        {
            AccessGuard.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.CompensationRead) || !EmployeeReadAccess.CanReadFullEmployeeFile)
                throw new UnauthorizedAccessException(ReadDeniedMessage);
        }

        private static void RequireWrite()
        {
            AccessGuard.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.CompensationWrite) || !EmployeeReadAccess.CanReadFullEmployeeFile)
                throw new UnauthorizedAccessException(WriteDeniedMessage);
        }

        private static ShadowPayScenarioDraft NormalizeDraft(ShadowPayScenarioDraft draft)
        {
            var title = (draft.Title ?? string.Empty).Trim();
            var code = string.IsNullOrWhiteSpace(draft.Code) ? null : draft.Code.Trim();
            return new ShadowPayScenarioDraft
            {
                Code = code,
                Title = title,
                EvaluationCycleId = draft.EvaluationCycleId == Guid.Empty ? null : draft.EvaluationCycleId,
                TargetDepartmentId = draft.TargetDepartmentId is > 0 ? draft.TargetDepartmentId : null,
                AsOfDateUtc = draft.AsOfDateUtc,
                BudgetCap = draft.BudgetCap
            };
        }

        private static async Task ValidateDraftAsync(
            PersonnelDbContext db,
            ShadowPayScenarioDraft draft,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(draft.Title))
                throw new InvalidOperationException(MissingTitleMessage);
            if (draft.Title.Length > MaxTitleLength)
                throw new InvalidOperationException(TitleTooLongMessage);
            if (draft.BudgetCap is decimal cap && cap < 0m)
                throw new InvalidOperationException(InvalidBudgetCapMessage);

            if (draft.Code != null)
            {
                if (draft.Code.Length > MaxCodeLength)
                    throw new InvalidOperationException(CodeTooLongMessage);
                var exists = await db.ShadowPayScenarios.AsNoTracking().AnyAsync(item => item.Code == draft.Code, ct);
                if (exists)
                    throw new InvalidOperationException(DuplicateCodeMessage);
            }
            else
            {
                draft.Code = await AllocateCodeAsync(db, ct);
            }

            if (draft.EvaluationCycleId is Guid cycleId)
            {
                var cycleExists = await db.EvaluationCycles.AsNoTracking().AnyAsync(item => item.Id == cycleId, ct);
                if (!cycleExists)
                    throw new InvalidOperationException(MissingCycleMessage);
            }

            if (draft.TargetDepartmentId is short departmentId)
            {
                var departmentExists = await db.Departments.AsNoTracking()
                    .AnyAsync(item => item.DepartmentId == departmentId, ct);
                if (!departmentExists)
                    throw new InvalidOperationException(MissingDepartmentMessage);
            }
        }

        private static async Task<string> AllocateCodeAsync(PersonnelDbContext db, CancellationToken ct)
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var code = "SHD-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                    + "-" + Guid.NewGuid().ToString("N")[..8];
                if (code.Length > MaxCodeLength)
                    code = code[..MaxCodeLength];
                var exists = await db.ShadowPayScenarios.AsNoTracking().AnyAsync(item => item.Code == code, ct);
                if (!exists)
                    return code;
            }

            return "SHD-" + Guid.NewGuid().ToString("N");
        }

        private static async Task<ShadowPayBatch> LoadBatchAsync(
            PersonnelDbContext db,
            Guid? evaluationCycleId,
            short? targetDepartmentId,
            CancellationToken ct)
        {
            var employees = await db.Employees.AsNoTracking()
                .Include(item => item.Supplement)
                .Include(item => item.Educations)
                .Where(item => !item.IsDeleted)
                .ToListAsync(ct);

            var employeeIds = employees.Select(item => item.EmployeeId).ToList();

            var positions = employeeIds.Count == 0
                ? new List<OrgPosition>()
                : await db.OrgPositions.AsNoTracking()
                    .Include(item => item.JobProfile)
                    .Where(item => item.OccupantEmployeeId != null && employeeIds.Contains(item.OccupantEmployeeId.Value))
                    .ToListAsync(ct);

            var assignments = employeeIds.Count == 0
                ? new List<EmployeeJobAssignment>()
                : await db.EmployeeJobAssignments.AsNoTracking()
                    .Include(item => item.JobProfile)
                    .Where(item => employeeIds.Contains(item.EmployeeId) && item.IsPrimary && item.EffectiveTo == null)
                    .ToListAsync(ct);

            var degrees = await db.EducationDegrees.AsNoTracking().ToListAsync(ct);
            var snapshots = employeeIds.Count == 0
                ? new List<EmployeeCompensationSnapshot>()
                : await db.EmployeeCompensationSnapshots.AsNoTracking()
                    .Where(item => employeeIds.Contains(item.EmployeeId))
                    .ToListAsync(ct);
            var rules = await db.CompensationPolicyRules.AsNoTracking().ToListAsync(ct);

            var published = new List<PublishedScoreRow>();
            if (evaluationCycleId is Guid cycleId && employeeIds.Count > 0)
            {
                published = await db.EvaluationAggregates.AsNoTracking()
                    .Where(item => employeeIds.Contains(item.EmployeeId)
                        && item.EvaluationCycleId == cycleId
                        && item.Status == EvaluationAggregateStatuses.Published
                        && item.Score != null)
                    .Select(item => new PublishedScoreRow(
                        item.Id,
                        item.EmployeeId,
                        item.Score!.Value,
                        item.ComputedAt))
                    .ToListAsync(ct);
            }

            var attempts = employeeIds.Count == 0
                ? new List<AttemptScoreRow>()
                : await db.AssessmentAttempts.AsNoTracking()
                    .WhereCompletedResult()
                    .Where(item => employeeIds.Contains(item.EmployeeId) && item.TotalScore != null)
                    .Select(item => new AttemptScoreRow(
                        item.AttemptId,
                        item.EmployeeId,
                        item.TotalScore!.Value,
                        item.SubmittedAt,
                        item.StartedAt))
                    .ToListAsync(ct);

            var positionByEmployee = positions
                .GroupBy(item => item.OccupantEmployeeId!.Value)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderBy(item => item.Id).First());

            var assignmentByEmployee = assignments
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderByDescending(item => item.EffectiveFrom).ThenByDescending(item => item.Id).First());

            var scoped = employees
                .Where(employee =>
                {
                    if (targetDepartmentId is not short departmentId)
                        return true;
                    positionByEmployee.TryGetValue(employee.EmployeeId, out var position);
                    var resolved = position?.DepartmentId ?? employee.Supplement?.DepartmentId;
                    return resolved == departmentId;
                })
                .ToList();

            var scopedIds = scoped.Select(item => item.EmployeeId).ToHashSet();

            return new ShadowPayBatch(
                scoped,
                positionByEmployee,
                assignmentByEmployee,
                degrees.ToDictionary(item => item.DegreeId, item => item.Title),
                snapshots.Where(item => scopedIds.Contains(item.EmployeeId)).ToDictionary(item => item.EmployeeId),
                rules,
                published
                    .Where(item => scopedIds.Contains(item.EmployeeId))
                    .GroupBy(item => item.EmployeeId)
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .OrderByDescending(item => item.ComputedAt)
                            .ThenByDescending(item => item.Id)
                            .First()),
                attempts
                    .Where(item => scopedIds.Contains(item.EmployeeId))
                    .GroupBy(item => item.EmployeeId)
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .OrderByDescending(item => item.SubmittedAt ?? item.StartedAt)
                            .ThenByDescending(item => item.AttemptId)
                            .First()));
        }

        private static ResolvedScore ResolveScore(Guid employeeId, Guid? evaluationCycleId, ShadowPayBatch batch)
        {
            if (evaluationCycleId != null
                && batch.PublishedByEmployee.TryGetValue(employeeId, out var published))
            {
                return new ResolvedScore(published.Score, ShadowPayInputScoreSources.PublishedAggregate);
            }

            if (batch.LatestAttemptByEmployee.TryGetValue(employeeId, out var attempt))
                return new ResolvedScore(attempt.Score, ShadowPayInputScoreSources.LatestAttempt);

            return new ResolvedScore(null, null);
        }

        private static CompensationEmployeeState BuildState(
            Employee employee,
            ShadowPayBatch batch,
            double? inputScore,
            DateTime asOf)
        {
            batch.Positions.TryGetValue(employee.EmployeeId, out var position);
            JobProfile? profile = position?.JobProfile;
            if (profile == null && batch.Assignments.TryGetValue(employee.EmployeeId, out var assignment))
                profile = assignment.JobProfile;

            batch.Snapshots.TryGetValue(employee.EmployeeId, out var snapshot);

            var degreeId = employee.Educations.Count == 0
                ? (byte)0
                : employee.Educations.Max(item => item.DegreeId);
            string? degreeTitle = null;
            if (degreeId > 0)
                batch.DegreeTitles.TryGetValue(degreeId, out degreeTitle);

            var start = employee.Supplement?.StartDate;
            var tenure = 0;
            if (start is DateTime started)
            {
                tenure = asOf.Year - started.Year;
                if (started.Date > asOf.Date.AddYears(-tenure))
                    tenure--;
                if (tenure < 0)
                    tenure = 0;
            }

            var ended = employee.Supplement?.EndDate is DateTime end && end.Date < asOf.Date;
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
                EvaluationScore = inputScore.HasValue ? (decimal)inputScore.Value : 0m,
                CurrentSalary = employee.Supplement?.Salary ?? 0m,
                CurrentBaseSalary = snapshot?.BaseSalary ?? 0m,
                CurrentTotalPackage = snapshot?.TotalPackage ?? employee.Supplement?.Salary ?? 0m
            };
        }

        private static string FingerprintRules(IReadOnlyList<CompensationPolicyRule> rules)
        {
            var builder = new StringBuilder();
            foreach (var rule in rules.OrderBy(item => item.Id))
            {
                builder.Append(rule.Id).Append('|')
                    .Append(rule.Name).Append('|')
                    .Append(rule.RuleType).Append('|')
                    .Append(rule.CalculationMode).Append('|')
                    .Append(rule.ElementCode).Append('|')
                    .Append(rule.ElementTitle).Append('|')
                    .Append(rule.Amount.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(rule.Percentage.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(rule.Multiplier.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(rule.TiersJson).Append('|')
                    .Append(rule.Formula).Append('|')
                    .Append(rule.FilterJobProfileId).Append('|')
                    .Append(rule.FilterDepartmentId).Append('|')
                    .Append(rule.FilterMinGrade).Append('|')
                    .Append(rule.FilterMaxGrade).Append('|')
                    .Append(rule.FilterCooperationTypeId).Append('|')
                    .Append(rule.FilterEmploymentStatus).Append('|')
                    .Append(rule.FilterJobFamily).Append('|')
                    .Append(rule.FilterPositionTitleContains).Append('|')
                    .Append(rule.Priority).Append('|')
                    .Append(rule.IsActive).Append('|')
                    .Append(rule.EffectiveFrom.Ticks).Append('|')
                    .Append(rule.EffectiveTo?.Ticks).Append(';');
            }

            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
            return hash.Length <= MaxFingerprintLength ? hash : hash[..MaxFingerprintLength];
        }

        private static string SerializeBreakdown(
            CompensationCalculationResult result,
            ResolvedScore resolved,
            decimal currentSalary,
            string currentSource,
            decimal simulated,
            decimal delta)
        {
            var payload = new ShadowPayBreakdownPayload
            {
                CurrentSalary = currentSalary,
                CurrentSalarySource = currentSource,
                CurrentSalaryNote =
                    "مبنای حقوق فعلی همان قاعده CompensationPolicyService است: snapshot?.TotalPackage ?? state.CurrentSalary.",
                SimulatedTotal = simulated,
                Delta = delta,
                InputScore = resolved.Score,
                InputScoreSource = resolved.Source,
                Lines = result.Lines.Select(line => new ShadowPayBreakdownLinePayload
                {
                    ElementCode = line.ElementCode,
                    ElementTitle = line.ElementTitle,
                    Amount = line.Amount,
                    RuleName = line.RuleName,
                    Explanation = line.Explanation
                }).ToList()
            };
            return JsonSerializer.Serialize(payload, JsonOptions);
        }

        private static async Task<ShadowPayScenarioRecord> LoadRecordAsync(
            PersonnelDbContext db,
            Guid scenarioId,
            CancellationToken ct)
        {
            var scenario = await db.ShadowPayScenarios.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == scenarioId, ct)
                ?? throw new InvalidOperationException(MissingScenarioMessage);

            var rows = await db.ShadowPayScenarioEmployees.AsNoTracking()
                .Where(item => item.ScenarioId == scenarioId)
                .ToListAsync(ct);

            var employeeIds = rows.Select(item => item.EmployeeId).Distinct().ToList();
            var names = employeeIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await db.Employees.AsNoTracking()
                    .Where(item => employeeIds.Contains(item.EmployeeId))
                    .Select(item => new { item.EmployeeId, item.FirstName, item.LastName })
                    .ToDictionaryAsync(
                        item => item.EmployeeId,
                        item => (item.FirstName + " " + item.LastName).Trim(),
                        ct);

            string? cycleTitle = null;
            if (scenario.EvaluationCycleId is Guid cycleId)
            {
                cycleTitle = await db.EvaluationCycles.AsNoTracking()
                    .Where(item => item.Id == cycleId)
                    .Select(item => item.Title)
                    .FirstOrDefaultAsync(ct);
            }

            string? departmentTitle = null;
            if (scenario.TargetDepartmentId is short departmentId)
            {
                departmentTitle = await db.Departments.AsNoTracking()
                    .Where(item => item.DepartmentId == departmentId)
                    .Select(item => item.Title)
                    .FirstOrDefaultAsync(ct);
            }

            return ToRecord(scenario, rows, names, cycleTitle, departmentTitle);
        }

        private static async Task<IReadOnlyList<ShadowPayScenarioSummary>> ListOnContextAsync(
            PersonnelDbContext db,
            Guid? evaluationCycleId,
            short? targetDepartmentId,
            CancellationToken ct)
        {
            var query = db.ShadowPayScenarios.AsNoTracking().AsQueryable();
            if (evaluationCycleId is Guid cycleId && cycleId != Guid.Empty)
                query = query.Where(item => item.EvaluationCycleId == cycleId);
            if (targetDepartmentId is short departmentId && departmentId > 0)
                query = query.Where(item => item.TargetDepartmentId == departmentId);

            var scenarios = await query
                .OrderByDescending(item => item.CreatedAt)
                .ThenByDescending(item => item.Id)
                .ToListAsync(ct);
            if (scenarios.Count == 0)
                return Array.Empty<ShadowPayScenarioSummary>();

            var scenarioIds = scenarios.Select(item => item.Id).ToList();
            var employeeRows = await db.ShadowPayScenarioEmployees.AsNoTracking()
                .Where(item => scenarioIds.Contains(item.ScenarioId))
                .Select(item => new { item.ScenarioId, item.CurrentSalary, item.SimulatedTotal, item.Delta })
                .ToListAsync(ct);
            var totals = employeeRows
                .GroupBy(item => item.ScenarioId)
                .ToDictionary(
                    group => group.Key,
                    group => (
                        Count: group.Count(),
                        Current: group.Sum(item => item.CurrentSalary ?? 0m),
                        Simulated: group.Sum(item => item.SimulatedTotal ?? 0m),
                        Delta: group.Sum(item => item.Delta ?? 0m)));

            var cycleIds = scenarios.Where(item => item.EvaluationCycleId.HasValue)
                .Select(item => item.EvaluationCycleId!.Value)
                .Distinct()
                .ToList();
            var cycleTitles = cycleIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await db.EvaluationCycles.AsNoTracking()
                    .Where(item => cycleIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, item => item.Title, ct);

            var departmentIds = scenarios.Where(item => item.TargetDepartmentId.HasValue)
                .Select(item => item.TargetDepartmentId!.Value)
                .Distinct()
                .ToList();
            var departmentTitles = departmentIds.Count == 0
                ? new Dictionary<short, string>()
                : await db.Departments.AsNoTracking()
                    .Where(item => departmentIds.Contains(item.DepartmentId))
                    .ToDictionaryAsync(item => item.DepartmentId, item => item.Title, ct);

            return scenarios.Select(item =>
            {
                totals.TryGetValue(item.Id, out var total);
                var assumptions = ParseAssumptions(item.AssumptionsJson);
                cycleTitles.TryGetValue(item.EvaluationCycleId ?? Guid.Empty, out var cycleTitle);
                departmentTitles.TryGetValue(item.TargetDepartmentId ?? 0, out var departmentTitle);
                var employeeCount = total.Count != 0 ? total.Count : assumptions.EmployeeCount;
                var totalDelta = total.Count != 0 ? total.Delta : assumptions.TotalDelta;
                return new ShadowPayScenarioSummary
                {
                    Id = item.Id,
                    Code = item.Code,
                    Title = item.Title,
                    PolicyFingerprint = item.PolicyFingerprint,
                    EvaluationCycleId = item.EvaluationCycleId,
                    EvaluationCycleTitle = cycleTitle,
                    TargetDepartmentId = item.TargetDepartmentId,
                    TargetDepartmentTitle = departmentTitle,
                    CreatedAt = item.CreatedAt,
                    CreatedBy = item.CreatedBy,
                    EmployeeCount = employeeCount,
                    TotalCurrentSalary = total.Count != 0 ? total.Current : assumptions.TotalCurrentSalary,
                    TotalSimulated = total.Count != 0 ? total.Simulated : assumptions.TotalSimulated,
                    TotalDelta = totalDelta,
                    BudgetCap = assumptions.BudgetCap,
                    DisplayLabel = item.Title + " · " + item.Code,
                    TotalsLabel = employeeCount.ToString(CultureInfo.InvariantCulture) + " کارمند · تغییر "
                        + CompensationUiLabels.Money(totalDelta)
                };
            }).ToList();
        }

        private static ShadowPayScenarioRecord ToRecord(
            ShadowPayScenario scenario,
            IReadOnlyList<ShadowPayScenarioEmployee> rows,
            IReadOnlyDictionary<Guid, string> names,
            string? cycleTitle,
            string? departmentTitle)
        {
            var assumptions = ParseAssumptions(scenario.AssumptionsJson);
            var employees = rows
                .Select(row => ToEmployeeRecord(row, names))
                .OrderBy(item => item.EmployeeName)
                .ThenBy(item => item.EmployeeId)
                .ToList();

            var totalCurrent = employees.Sum(item => item.CurrentSalary);
            var totalSimulated = employees.Sum(item => item.SimulatedTotal);
            var totalDelta = employees.Sum(item => item.Delta);
            var published = employees.Count(item => item.InputScoreSource == ShadowPayInputScoreSources.PublishedAggregate);
            var latest = employees.Count(item => item.InputScoreSource == ShadowPayInputScoreSources.LatestAttempt);
            var none = employees.Count(item => item.InputScoreSource == null);

            return new ShadowPayScenarioRecord
            {
                Id = scenario.Id,
                Code = scenario.Code,
                Title = scenario.Title,
                PolicyFingerprint = scenario.PolicyFingerprint,
                EvaluationCycleId = scenario.EvaluationCycleId,
                EvaluationCycleTitle = cycleTitle,
                TargetDepartmentId = scenario.TargetDepartmentId,
                TargetDepartmentTitle = departmentTitle,
                CreatedAt = scenario.CreatedAt,
                CreatedBy = scenario.CreatedBy,
                AsOfDateUtc = assumptions.AsOfDateUtc == default ? scenario.CreatedAt : assumptions.AsOfDateUtc,
                BudgetCap = assumptions.BudgetCap,
                PublishedAggregateCount = employees.Count == 0 ? assumptions.PublishedAggregateCount : published,
                LatestAttemptCount = employees.Count == 0 ? assumptions.LatestAttemptCount : latest,
                NoScoreCount = employees.Count == 0 ? assumptions.NoScoreCount : none,
                EmployeeCount = employees.Count,
                TotalCurrentSalary = totalCurrent,
                TotalSimulated = totalSimulated,
                TotalDelta = totalDelta,
                BudgetVariance = assumptions.BudgetCap is decimal cap ? cap - totalDelta : null,
                IsOverBudget = assumptions.BudgetCap is decimal budget ? totalDelta > budget : null,
                BudgetStatusLabel = ShadowPaySimulationLabels.BudgetStatus(assumptions.BudgetCap, totalDelta),
                ScoreSourceSummaryLabel =
                    published + " " + ShadowPaySimulationLabels.PublishedAggregate
                    + " · " + latest + " " + ShadowPaySimulationLabels.LatestAttempt
                    + " · " + none + " " + ShadowPaySimulationLabels.NoScore,
                Employees = employees
            };
        }

        private static ShadowPayScenarioEmployeeRecord ToEmployeeRecord(
            ShadowPayScenarioEmployee row,
            IReadOnlyDictionary<Guid, string> names)
        {
            var breakdown = ParseBreakdown(row.BreakdownJson);
            names.TryGetValue(row.EmployeeId, out var name);
            var current = row.CurrentSalary ?? 0m;
            var simulated = row.SimulatedTotal ?? 0m;
            var delta = row.Delta ?? (simulated - current);
            return new ShadowPayScenarioEmployeeRecord
            {
                Id = row.Id,
                EmployeeId = row.EmployeeId,
                EmployeeName = string.IsNullOrWhiteSpace(name) ? row.EmployeeId.ToString() : name,
                InputScore = row.InputScore,
                InputScoreSource = row.InputScoreSource,
                InputScoreSourceLabel = ShadowPaySimulationLabels.InputScoreSource(row.InputScoreSource),
                InputScoreLabel = row.InputScore.HasValue
                    ? row.InputScore.Value.ToString("0.##", CultureInfo.InvariantCulture)
                    : "—",
                CurrentSalary = current,
                CurrentSalarySource = breakdown.CurrentSalarySource ?? ShadowPayCurrentSalarySources.SupplementSalary,
                CurrentSalarySourceLabel = ShadowPaySimulationLabels.CurrentSalarySource(breakdown.CurrentSalarySource),
                SimulatedTotal = simulated,
                Delta = delta,
                CurrentSalaryLabel = CompensationUiLabels.Money(current),
                SimulatedTotalLabel = CompensationUiLabels.Money(simulated),
                DeltaLabel = CompensationUiLabels.Money(delta),
                Lines = (breakdown.Lines ?? new List<ShadowPayBreakdownLinePayload>())
                    .Select(line => new ShadowPayBreakdownLine
                    {
                        ElementCode = line.ElementCode ?? string.Empty,
                        ElementTitle = line.ElementTitle ?? string.Empty,
                        Amount = line.Amount,
                        AmountLabel = CompensationUiLabels.Money(line.Amount),
                        RuleName = line.RuleName ?? string.Empty,
                        Explanation = line.Explanation ?? string.Empty
                    })
                    .ToList()
            };
        }

        private static ShadowPayScenarioComparison BuildComparison(
            ShadowPayScenarioRecord baseline,
            ShadowPayScenarioRecord other)
        {
            var baseMap = baseline.Employees.ToDictionary(item => item.EmployeeId);
            var otherMap = other.Employees.ToDictionary(item => item.EmployeeId);
            var ids = baseMap.Keys.Union(otherMap.Keys).ToList();
            var employees = ids.Select(id =>
            {
                baseMap.TryGetValue(id, out var left);
                otherMap.TryGetValue(id, out var right);
                var name = left?.EmployeeName ?? right?.EmployeeName ?? id.ToString();
                var difference = (right?.Delta ?? 0m) - (left?.Delta ?? 0m);
                return new ShadowPayEmployeeComparison
                {
                    EmployeeId = id,
                    EmployeeName = name,
                    BaseDelta = left?.Delta,
                    CompareDelta = right?.Delta,
                    DeltaDifference = difference,
                    BaseInputScoreSource = left?.InputScoreSource,
                    CompareInputScoreSource = right?.InputScoreSource,
                    BaseInputScoreSourceLabel = left == null
                        ? "—"
                        : ShadowPaySimulationLabels.InputScoreSource(left.InputScoreSource),
                    CompareInputScoreSourceLabel = right == null
                        ? "—"
                        : ShadowPaySimulationLabels.InputScoreSource(right.InputScoreSource),
                    DeltaDifferenceLabel = CompensationUiLabels.Money(difference)
                };
            })
            .OrderBy(item => item.EmployeeName)
            .ThenBy(item => item.EmployeeId)
            .ToList();

            var simulatedDelta = other.TotalSimulated - baseline.TotalSimulated;
            var totalDeltaDifference = other.TotalDelta - baseline.TotalDelta;
            return new ShadowPayScenarioComparison
            {
                BaseScenarioId = baseline.Id,
                CompareScenarioId = other.Id,
                BaseTitle = baseline.Title,
                CompareTitle = other.Title,
                BaseEmployeeCount = baseline.EmployeeCount,
                CompareEmployeeCount = other.EmployeeCount,
                EmployeeCountDelta = other.EmployeeCount - baseline.EmployeeCount,
                BaseTotalCurrentSalary = baseline.TotalCurrentSalary,
                CompareTotalCurrentSalary = other.TotalCurrentSalary,
                BaseTotalSimulated = baseline.TotalSimulated,
                CompareTotalSimulated = other.TotalSimulated,
                SimulatedTotalDelta = simulatedDelta,
                BaseTotalDelta = baseline.TotalDelta,
                CompareTotalDelta = other.TotalDelta,
                TotalDeltaDifference = totalDeltaDifference,
                SummaryLabel = "اختلاف جمع شبیه‌سازی: " + CompensationUiLabels.Money(simulatedDelta)
                    + " · اختلاف مجموع تغییر: " + CompensationUiLabels.Money(totalDeltaDifference)
                    + " · اختلاف تعداد کارمند: " + (other.EmployeeCount - baseline.EmployeeCount)
                        .ToString(CultureInfo.InvariantCulture),
                Employees = employees
            };
        }

        private static ShadowPayAssumptions ParseAssumptions(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new ShadowPayAssumptions();
            try
            {
                return JsonSerializer.Deserialize<ShadowPayAssumptions>(json, JsonOptions) ?? new ShadowPayAssumptions();
            }
            catch (JsonException)
            {
                return new ShadowPayAssumptions();
            }
        }

        private static ShadowPayBreakdownPayload ParseBreakdown(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new ShadowPayBreakdownPayload();
            try
            {
                return JsonSerializer.Deserialize<ShadowPayBreakdownPayload>(json, JsonOptions)
                    ?? new ShadowPayBreakdownPayload();
            }
            catch (JsonException)
            {
                return new ShadowPayBreakdownPayload();
            }
        }

        private static string Cut(string? value, int max)
        {
            var text = string.IsNullOrWhiteSpace(value) ? "کاربر سامانه" : value.Trim();
            return text.Length <= max ? text : text[..max];
        }

        private sealed class ShadowPayAssumptions
        {
            public DateTime AsOfDateUtc { get; set; }
            public decimal? BudgetCap { get; set; }
            public int PublishedAggregateCount { get; set; }
            public int LatestAttemptCount { get; set; }
            public int NoScoreCount { get; set; }
            public int EmployeeCount { get; set; }
            public decimal TotalCurrentSalary { get; set; }
            public decimal TotalSimulated { get; set; }
            public decimal TotalDelta { get; set; }
        }

        private sealed class ShadowPayBreakdownPayload
        {
            public decimal CurrentSalary { get; set; }
            public string? CurrentSalarySource { get; set; }
            public string? CurrentSalaryNote { get; set; }
            public decimal SimulatedTotal { get; set; }
            public decimal Delta { get; set; }
            public double? InputScore { get; set; }
            public string? InputScoreSource { get; set; }
            public List<ShadowPayBreakdownLinePayload>? Lines { get; set; }
        }

        private sealed class ShadowPayBreakdownLinePayload
        {
            public string? ElementCode { get; set; }
            public string? ElementTitle { get; set; }
            public decimal Amount { get; set; }
            public string? RuleName { get; set; }
            public string? Explanation { get; set; }
        }

        private sealed record PublishedScoreRow(Guid Id, Guid EmployeeId, double Score, DateTime ComputedAt);

        private sealed record AttemptScoreRow(
            Guid AttemptId,
            Guid EmployeeId,
            double Score,
            DateTime? SubmittedAt,
            DateTime StartedAt);

        private sealed record ResolvedScore(double? Score, string? Source);

        private sealed record ShadowPayBatch(
            IReadOnlyList<Employee> Employees,
            IReadOnlyDictionary<Guid, OrgPosition> Positions,
            IReadOnlyDictionary<Guid, EmployeeJobAssignment> Assignments,
            IReadOnlyDictionary<byte, string> DegreeTitles,
            IReadOnlyDictionary<Guid, EmployeeCompensationSnapshot> Snapshots,
            IReadOnlyList<CompensationPolicyRule> Rules,
            IReadOnlyDictionary<Guid, PublishedScoreRow> PublishedByEmployee,
            IReadOnlyDictionary<Guid, AttemptScoreRow> LatestAttemptByEmployee);
    }
}
