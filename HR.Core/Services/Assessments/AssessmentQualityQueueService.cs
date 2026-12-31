using System.Globalization;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// صف بررسی کیفیت ارزیابی‌ها. پرچم‌ها فقط مشورتی‌اند و هیچ تلاش یا نمره‌ای را تغییر نمی‌دهند.
    /// </summary>
    public sealed class AssessmentQualityQueueService
    {
        public const string RoleDeniedMessage =
            "مشاهده و مدیریت صف بررسی کیفیت ارزیابی فقط برای نقش منابع انسانی یا مدیر مجاز است.";
        public const string MissingFlagMessage = "پرچم کیفیت مورد نظر یافت نشد.";
        public const string MissingEmployeeMessage = "کارمند مورد نظر یافت نشد.";
        public const string MissingAttemptMessage = "نتیجه آزمون مورد نظر یافت نشد.";
        public const string MissingCycleMessage = "چرخه ارزیابی مورد نظر یافت نشد.";
        public const string AttemptEmployeeMismatchMessage = "آزمون انتخاب‌شده متعلق به این کارمند نیست.";
        public const string AttemptCycleMismatchMessage = "آزمون انتخاب‌شده متعلق به این چرخه نیست.";
        public const string InvalidFlagTypeMessage = "نوع پرچم کیفیت نامعتبر است.";
        public const string InvalidStatusMessage = "وضعیت پرچم کیفیت نامعتبر است.";
        public const string InvalidTransitionMessage = "این تغییر وضعیت برای پرچم کیفیت مجاز نیست.";
        public const string MissingResolutionReasonMessage = "برای تأیید، رد یا بازگشایی پرچم، دلیل الزامی است.";
        public const string DetailTooLongMessage = "توضیح پرچم حداکثر ۲۰۰۰ نویسه است.";
        public const string ReasonTooLongMessage = "دلیل رسیدگی حداکثر ۱۰۰۰ نویسه است.";
        public const string FlagTypeTooLongMessage = "نوع پرچم حداکثر ۳۲ نویسه است.";
        public const int MaxDetailLength = 2000;
        public const int MaxResolutionReasonLength = 1000;
        public const int MaxResolvedByLength = 100;
        public const int MaxFlagTypeLength = 32;
        public const int MaxStatusLength = 20;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly AssessmentQualityService _quality;

        public AssessmentQualityQueueService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _quality = new AssessmentQualityService(_factory);
        }

        public static bool CanOpenScreen
            => AppRoles.CanManagePeople(AuthSession.Current?.Roles);

        public Task<AssessmentQualityQueueSnapshot> LoadQueueAsync(
            AssessmentQualityQueueFilter? filter = null,
            CancellationToken ct = default)
            => LoadQueueCoreAsync(filter ?? new AssessmentQualityQueueFilter(), ct);

        public Task<AssessmentQualityQueueItem> LoadFlagAsync(Guid flagId, CancellationToken ct = default)
            => LoadFlagCoreAsync(flagId, ct);

        public Task<IReadOnlyList<AssessmentQualityAttemptOption>> LoadEmployeeAttemptsAsync(
            Guid employeeId,
            Guid? evaluationCycleId = null,
            CancellationToken ct = default)
            => LoadEmployeeAttemptsCoreAsync(employeeId, evaluationCycleId, ct);

        public Task<AssessmentQualityQueueItem> CreateManualFlagAsync(
            CreateManualQualityFlagRequest request,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Quality",
                "CreateManual",
                "AssessmentQualityFlag",
                () => CreateManualFlagCoreAsync(request, ct),
                request?.EmployeeId.ToString());

        public Task<AssessmentQualityScanResult> RunAdvisoryScanAsync(
            Guid? evaluationCycleId = null,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Quality",
                "AdvisoryScan",
                "AssessmentQualityFlag",
                () => RunAdvisoryScanCoreAsync(evaluationCycleId, ct),
                evaluationCycleId?.ToString());

        public Task<AssessmentQualityQueueItem> TransitionAsync(
            AssessmentQualityTransitionRequest request,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Quality",
                "Transition",
                "AssessmentQualityFlag",
                () => TransitionCoreAsync(request, ct),
                request?.FlagId.ToString());

        private async Task<AssessmentQualityQueueSnapshot> LoadQueueCoreAsync(
            AssessmentQualityQueueFilter filter,
            CancellationToken ct)
        {
            await EnsureScreenAccessAsync(ct);
            await using var db = await _factory.CreateDbContextAsync(ct);

            var statusFilter = AssessmentQualityQueueLabels.StatusValue(filter.Status);
            if (statusFilter != null && !AssessmentQualityFlagStatuses.IsDefined(statusFilter))
                throw new InvalidOperationException(InvalidStatusMessage);

            var typeFilter = AssessmentQualityQueueLabels.FlagTypeValue(filter.FlagType);
            if (typeFilter != null && !AssessmentQualityFlagTypes.IsDefined(typeFilter))
                throw new InvalidOperationException(InvalidFlagTypeMessage);

            if (filter.EvaluationCycleId is Guid cycleId && cycleId != Guid.Empty)
            {
                var cycleExists = await db.EvaluationCycles.AsNoTracking().AnyAsync(item => item.Id == cycleId, ct);
                if (!cycleExists)
                    throw new InvalidOperationException(MissingCycleMessage);
            }

            var flags = await db.AssessmentQualityFlags.AsNoTracking().ToListAsync(ct);
            var mapped = await MapItemsAsync(db, flags, ct);
            var scoped = ApplyScopeFilters(mapped, filter, typeFilter).ToList();
            var counts = CountByStatus(scoped);
            var items = statusFilter == null
                ? scoped
                : scoped.Where(item => string.Equals(item.Status, statusFilter, StringComparison.Ordinal)).ToList();

            CycleQualitySummary? cycleQuality = null;
            if (filter.EvaluationCycleId is Guid selectedCycleId && selectedCycleId != Guid.Empty)
                cycleQuality = await _quality.EvaluateCycleAsync(selectedCycleId, ct);

            return new AssessmentQualityQueueSnapshot
            {
                Items = items
                    .OrderByDescending(item => item.CreatedAt)
                    .ThenByDescending(item => item.Id)
                    .ToList(),
                Counts = counts,
                Cycles = await LoadCycleOptionsAsync(db, ct),
                Employees = await LoadEmployeeOptionsAsync(db, ct),
                Statuses = StatusOptions(),
                FlagTypes = FlagTypeOptions(),
                CycleQuality = cycleQuality
            };
        }

        private async Task<AssessmentQualityQueueItem> LoadFlagCoreAsync(Guid flagId, CancellationToken ct)
        {
            await EnsureScreenAccessAsync(ct);
            if (flagId == Guid.Empty)
                throw new InvalidOperationException(MissingFlagMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var flag = await db.AssessmentQualityFlags.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == flagId, ct)
                ?? throw new InvalidOperationException(MissingFlagMessage);
            var mapped = await MapItemsAsync(db, new[] { flag }, ct);
            return mapped[0];
        }

        private async Task<IReadOnlyList<AssessmentQualityAttemptOption>> LoadEmployeeAttemptsCoreAsync(
            Guid employeeId,
            Guid? evaluationCycleId,
            CancellationToken ct)
        {
            await EnsureScreenAccessAsync(ct);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var employeeExists = await db.Employees.AsNoTracking()
                .AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct);
            if (!employeeExists)
                throw new InvalidOperationException(MissingEmployeeMessage);

            var query = db.AssessmentAttempts.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId);
            if (evaluationCycleId is Guid cycleId && cycleId != Guid.Empty)
                query = query.Where(item => item.EvaluationCycleId == cycleId);

            var attempts = await query
                .OrderByDescending(item => item.SubmittedAt ?? item.StartedAt)
                .ThenByDescending(item => item.AttemptId)
                .Select(item => new
                {
                    item.AttemptId,
                    item.AssessmentTitleSnapshot,
                    AssessmentTitle = item.Assessment.Title,
                    item.EvaluationType,
                    item.SubmittedAt,
                    item.StartedAt,
                    item.TotalScore,
                    item.ResponseDisposition
                })
                .ToListAsync(ct);

            return attempts.Select(item =>
            {
                var title = string.IsNullOrWhiteSpace(item.AssessmentTitleSnapshot)
                    ? item.AssessmentTitle
                    : item.AssessmentTitleSnapshot;
                var when = item.SubmittedAt ?? item.StartedAt;
                var disposition = AssessmentAttemptResults.IsCompletedResultRow(new AssessmentAttempt
                {
                    ResponseDisposition = item.ResponseDisposition
                })
                    ? AssessmentQualityQueueLabels.CompletedDisposition
                    : AssessmentResponseDispositions.Label(item.ResponseDisposition);
                return new AssessmentQualityAttemptOption
                {
                    AttemptId = item.AttemptId,
                    DisplayLabel = title
                        + " · "
                        + AssessmentNonResponseUi.EvaluationTypeLabel(item.EvaluationType)
                        + " · "
                        + AssessmentQualityQueueLabels.Timestamp(when)
                        + " · "
                        + AssessmentQualityQueueLabels.Score(item.TotalScore)
                        + " · "
                        + disposition
                };
            }).ToList();
        }

        private async Task<AssessmentQualityQueueItem> CreateManualFlagCoreAsync(
            CreateManualQualityFlagRequest request,
            CancellationToken ct)
        {
            await EnsureScreenAccessAsync(ct);
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (request.EmployeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            var flagType = NormalizeFlagType(request.FlagType, AssessmentQualityFlagTypes.ManualReview);
            var detail = NormalizeOptional(request.Detail, MaxDetailLength, DetailTooLongMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var employee = await db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(item => item.EmployeeId == request.EmployeeId && !item.IsDeleted, ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);

            Guid? cycleId = NormalizeOptionalId(request.EvaluationCycleId);
            Guid? attemptId = NormalizeOptionalId(request.AttemptId);
            AssessmentAttempt? attempt = null;
            if (attemptId is Guid resolvedAttemptId)
            {
                attempt = await db.AssessmentAttempts.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.AttemptId == resolvedAttemptId, ct)
                    ?? throw new InvalidOperationException(MissingAttemptMessage);
                if (attempt.EmployeeId != employee.EmployeeId)
                    throw new InvalidOperationException(AttemptEmployeeMismatchMessage);
                if (cycleId is Guid requestedCycle && attempt.EvaluationCycleId != requestedCycle)
                    throw new InvalidOperationException(AttemptCycleMismatchMessage);
                cycleId ??= attempt.EvaluationCycleId;
            }

            if (cycleId is Guid resolvedCycleId)
            {
                var cycleExists = await db.EvaluationCycles.AsNoTracking()
                    .AnyAsync(item => item.Id == resolvedCycleId, ct);
                if (!cycleExists)
                    throw new InvalidOperationException(MissingCycleMessage);
            }

            var entity = new AssessmentQualityFlag
            {
                Id = Guid.NewGuid(),
                AttemptId = attemptId,
                EmployeeId = employee.EmployeeId,
                EvaluationCycleId = cycleId,
                FlagType = flagType,
                Detail = detail,
                Status = AssessmentQualityFlagStatuses.Open,
                CreatedAt = DateTime.UtcNow
            };
            db.AssessmentQualityFlags.Add(entity);
            await db.SaveChangesAsync(ct);

            EncryptedAudit.Info(
                "Assessments.Quality",
                "CreateManual",
                "پرچم کیفیت دستی برای کارمند ثبت شد.",
                "success");

            var mapped = await MapItemsAsync(db, new[] { entity }, ct);
            return mapped[0];
        }

        private async Task<AssessmentQualityScanResult> RunAdvisoryScanCoreAsync(
            Guid? evaluationCycleId,
            CancellationToken ct)
        {
            await EnsureScreenAccessAsync(ct);
            await using var db = await _factory.CreateDbContextAsync(ct);

            Guid? cycleId = NormalizeOptionalId(evaluationCycleId);
            if (cycleId is Guid resolvedCycleId)
            {
                var cycleExists = await db.EvaluationCycles.AsNoTracking()
                    .AnyAsync(item => item.Id == resolvedCycleId, ct);
                if (!cycleExists)
                    throw new InvalidOperationException(MissingCycleMessage);
            }

            var query = db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Include(item => item.Assessment)
                    .ThenInclude(item => item.Questions)
                        .ThenInclude(item => item.Options)
                .Include(item => item.Answers)
                    .ThenInclude(item => item.Question)
                .Include(item => item.Answers)
                    .ThenInclude(item => item.Option)
                .AsQueryable();
            if (cycleId is Guid scanCycleId)
                query = query.Where(item => item.EvaluationCycleId == scanCycleId);

            var attempts = await query.ToListAsync(ct);
            var attemptIds = attempts.Select(item => item.AttemptId).ToList();
            var existing = attemptIds.Count == 0
                ? new List<AssessmentQualityFlag>()
                : await db.AssessmentQualityFlags.AsNoTracking()
                    .Where(item => item.AttemptId != null && attemptIds.Contains(item.AttemptId.Value))
                    .ToListAsync(ct);

            var existingKeys = existing
                .Where(item => item.AttemptId != null)
                .Select(item => (item.AttemptId!.Value, item.FlagType))
                .ToHashSet();

            var created = new List<AssessmentQualityFlag>();
            var skipped = 0;
            var now = DateTime.UtcNow;
            foreach (var attempt in attempts)
            {
                foreach (var signal in DetectSignals(attempt))
                {
                    if (existingKeys.Contains((attempt.AttemptId, signal.FlagType)))
                    {
                        skipped++;
                        continue;
                    }

                    var flag = new AssessmentQualityFlag
                    {
                        Id = Guid.NewGuid(),
                        AttemptId = attempt.AttemptId,
                        EmployeeId = attempt.EmployeeId,
                        EvaluationCycleId = attempt.EvaluationCycleId,
                        FlagType = signal.FlagType,
                        Detail = Truncate(signal.Detail, MaxDetailLength),
                        Status = AssessmentQualityFlagStatuses.Open,
                        CreatedAt = now
                    };
                    db.AssessmentQualityFlags.Add(flag);
                    created.Add(flag);
                    existingKeys.Add((attempt.AttemptId, signal.FlagType));
                }
            }

            if (created.Count > 0)
                await db.SaveChangesAsync(ct);

            EncryptedAudit.Info(
                "Assessments.Quality",
                "AdvisoryScan",
                "پویش مشورتی کیفیت ارزیابی انجام شد. هیچ تلاش یا نمره‌ای تغییر نکرد.",
                "success");

            return new AssessmentQualityScanResult
            {
                InspectedAttemptCount = attempts.Count,
                CreatedFlagCount = created.Count,
                SkippedDuplicateCount = skipped,
                CreatedFlagIds = created.Select(item => item.Id).ToList(),
                SummaryLabel = "پویش "
                    + AssessmentQualityQueueLabels.Count(attempts.Count)
                    + " تلاش تکمیل‌شده · "
                    + AssessmentQualityQueueLabels.Count(created.Count)
                    + " پرچم تازه · "
                    + AssessmentQualityQueueLabels.Count(skipped)
                    + " مورد تکراری نادیده گرفته شد."
            };
        }

        private async Task<AssessmentQualityQueueItem> TransitionCoreAsync(
            AssessmentQualityTransitionRequest request,
            CancellationToken ct)
        {
            await EnsureScreenAccessAsync(ct);
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (request.FlagId == Guid.Empty)
                throw new InvalidOperationException(MissingFlagMessage);

            var toStatus = (request.ToStatus ?? string.Empty).Trim();
            if (!AssessmentQualityFlagStatuses.IsDefined(toStatus))
                throw new InvalidOperationException(InvalidStatusMessage);
            if (toStatus.Length > MaxStatusLength)
                throw new InvalidOperationException(InvalidStatusMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var flag = await db.AssessmentQualityFlags
                .FirstOrDefaultAsync(item => item.Id == request.FlagId, ct)
                ?? throw new InvalidOperationException(MissingFlagMessage);

            if (!AssessmentQualityFlagStatuses.CanTransition(flag.Status, toStatus))
                throw new InvalidOperationException(InvalidTransitionMessage);

            var reasonRequired = AssessmentQualityFlagStatuses.RequiresResolutionReason(toStatus)
                || string.Equals(toStatus, AssessmentQualityFlagStatuses.Open, StringComparison.Ordinal);
            var reason = reasonRequired
                ? NormalizeRequired(request.ResolutionReason, MissingResolutionReasonMessage, MaxResolutionReasonLength, ReasonTooLongMessage)
                : NormalizeOptional(request.ResolutionReason, MaxResolutionReasonLength, ReasonTooLongMessage);

            var fromStatus = flag.Status;
            flag.Status = toStatus;
            if (AssessmentQualityFlagStatuses.IsResolved(toStatus))
            {
                flag.ResolvedAt = DateTime.UtcNow;
                flag.ResolvedBy = Truncate(AuthSession.ActorName, MaxResolvedByLength);
                flag.ResolutionReason = reason;
            }
            else if (string.Equals(toStatus, AssessmentQualityFlagStatuses.Open, StringComparison.Ordinal))
            {
                flag.ResolvedAt = null;
                flag.ResolvedBy = null;
                flag.ResolutionReason = null;
            }
            else
            {
                flag.ResolvedAt = null;
                flag.ResolvedBy = null;
                flag.ResolutionReason = null;
            }

            await db.SaveChangesAsync(ct);

            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = "Assessments.Quality",
                Operation = "Transition",
                EntityType = "AssessmentQualityFlag",
                EntityId = flag.Id.ToString(),
                Outcome = "success",
                Message = "وضعیت پرچم کیفیت از «"
                    + AssessmentQualityQueueLabels.Status(fromStatus)
                    + "» به «"
                    + AssessmentQualityQueueLabels.Status(toStatus)
                    + "» تغییر کرد.",
                Context = new Dictionary<string, string>
                {
                    ["FromStatus"] = fromStatus,
                    ["ToStatus"] = toStatus,
                    ["Reason"] = reason ?? string.Empty
                }
            });

            var mapped = await MapItemsAsync(db, new[] { flag }, ct);
            return mapped[0];
        }

        private async Task EnsureScreenAccessAsync(CancellationToken ct)
        {
            AccessGuard.RequireAuthenticated();
            RequireHrAdminRole();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireHrAdminRole();
        }

        private static void RequireHrAdminRole()
        {
            if (AppRoles.CanManagePeople(AuthSession.Current?.Roles))
                return;

            var denied = new UnauthorizedAccessException(RoleDeniedMessage);
            EncryptedAudit.AccessDenied("AssessmentQualityQueueService.RequireHrAdminRole", denied);
            throw denied;
        }

        private static IEnumerable<AssessmentQualityQueueItem> ApplyScopeFilters(
            IReadOnlyList<AssessmentQualityQueueItem> items,
            AssessmentQualityQueueFilter filter,
            string? typeFilter)
        {
            IEnumerable<AssessmentQualityQueueItem> query = items;
            if (filter.EvaluationCycleId is Guid cycleId && cycleId != Guid.Empty)
                query = query.Where(item => item.EvaluationCycleId == cycleId);
            if (typeFilter != null)
                query = query.Where(item => string.Equals(item.FlagType, typeFilter, StringComparison.Ordinal));

            var search = filter.SearchText?.Trim();
            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(item =>
                    Contains(item.EmployeeName, search)
                    || Contains(item.EmployeeCode, search)
                    || Contains(item.CycleTitle, search)
                    || Contains(item.AssessmentName, search)
                    || Contains(item.Detail, search)
                    || Contains(item.FlagType, search)
                    || Contains(item.FlagTypeLabel, search)
                    || Contains(item.StatusLabel, search)
                    || Contains(item.ResolvedBy, search)
                    || Contains(item.ResolutionReason, search));
            }

            return query;
        }

        private static AssessmentQualityStatusCounts CountByStatus(IReadOnlyList<AssessmentQualityQueueItem> items)
            => new()
            {
                Total = items.Count,
                Open = items.Count(item => item.Status == AssessmentQualityFlagStatuses.Open),
                InReview = items.Count(item => item.Status == AssessmentQualityFlagStatuses.InReview),
                Confirmed = items.Count(item => item.Status == AssessmentQualityFlagStatuses.Confirmed),
                Dismissed = items.Count(item => item.Status == AssessmentQualityFlagStatuses.Dismissed)
            };

        private static async Task<IReadOnlyList<AssessmentQualityQueueItem>> MapItemsAsync(
            PersonnelDbContext db,
            IReadOnlyList<AssessmentQualityFlag> flags,
            CancellationToken ct)
        {
            if (flags.Count == 0)
                return Array.Empty<AssessmentQualityQueueItem>();

            var employeeIds = flags.Select(item => item.EmployeeId).Distinct().ToList();
            var cycleIds = flags.Where(item => item.EvaluationCycleId != null)
                .Select(item => item.EvaluationCycleId!.Value)
                .Distinct()
                .ToList();
            var attemptIds = flags.Where(item => item.AttemptId != null)
                .Select(item => item.AttemptId!.Value)
                .Distinct()
                .ToList();

            var employees = await db.Employees.AsNoTracking()
                .Where(item => employeeIds.Contains(item.EmployeeId))
                .Select(item => new
                {
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.NationalCode,
                    PersonnelCode = item.Supplement != null ? item.Supplement.PersonnelCode : null
                })
                .ToListAsync(ct);
            var employeeById = employees.ToDictionary(item => item.EmployeeId);

            var cycles = cycleIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await db.EvaluationCycles.AsNoTracking()
                    .Where(item => cycleIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, item => item.Title, ct);

            var attempts = attemptIds.Count == 0
                ? new Dictionary<Guid, AttemptSummaryRow>()
                : (await db.AssessmentAttempts.AsNoTracking()
                    .Where(item => attemptIds.Contains(item.AttemptId))
                    .Select(item => new AttemptSummaryRow
                    {
                        AttemptId = item.AttemptId,
                        AssessmentTitleSnapshot = item.AssessmentTitleSnapshot,
                        AssessmentTitle = item.Assessment.Title,
                        EvaluationType = item.EvaluationType,
                        SubmittedAt = item.SubmittedAt,
                        StartedAt = item.StartedAt,
                        TotalScore = item.TotalScore,
                        ResponseDisposition = item.ResponseDisposition
                    })
                    .ToListAsync(ct))
                    .ToDictionary(item => item.AttemptId);

            var mapped = new List<AssessmentQualityQueueItem>(flags.Count);
            foreach (var flag in flags)
            {
                employeeById.TryGetValue(flag.EmployeeId, out var employee);
                var employeeName = employee == null
                    ? AssessmentQualityQueueLabels.Unassigned
                    : (employee.FirstName + " " + employee.LastName).Trim();
                var employeeCode = FirstNonEmpty(employee?.PersonnelCode, employee?.NationalCode)
                    ?? AssessmentQualityQueueLabels.Unassigned;
                var cycleTitle = flag.EvaluationCycleId is Guid cycleId && cycles.TryGetValue(cycleId, out var title)
                    ? title
                    : AssessmentQualityQueueLabels.Unassigned;

                AttemptSummaryRow? attempt = null;
                if (flag.AttemptId is Guid attemptId)
                    attempts.TryGetValue(attemptId, out attempt);

                var assessmentName = attempt == null
                    ? AssessmentQualityQueueLabels.Unassigned
                    : FirstNonEmpty(attempt.AssessmentTitleSnapshot, attempt.AssessmentTitle)
                        ?? AssessmentQualityQueueLabels.Unassigned;
                var completedAt = attempt?.SubmittedAt ?? attempt?.StartedAt;
                var dispositionLabel = attempt == null
                    ? AssessmentQualityQueueLabels.Unassigned
                    : AssessmentAttemptResults.IsCompletedResultRow(new AssessmentAttempt
                    {
                        ResponseDisposition = attempt.ResponseDisposition
                    })
                        ? AssessmentQualityQueueLabels.CompletedDisposition
                        : AssessmentResponseDispositions.Label(attempt.ResponseDisposition);
                var evaluationTypeLabel = attempt == null
                    ? AssessmentQualityQueueLabels.Unassigned
                    : AssessmentNonResponseUi.EvaluationTypeLabel(attempt.EvaluationType);
                var attemptSummary = attempt == null
                    ? AssessmentQualityQueueLabels.Unassigned
                    : assessmentName
                        + " · "
                        + evaluationTypeLabel
                        + " · "
                        + AssessmentQualityQueueLabels.Timestamp(completedAt)
                        + " · "
                        + AssessmentQualityQueueLabels.Score(attempt.TotalScore)
                        + " · "
                        + dispositionLabel;

                mapped.Add(new AssessmentQualityQueueItem
                {
                    Id = flag.Id,
                    EmployeeId = flag.EmployeeId,
                    EmployeeName = string.IsNullOrWhiteSpace(employeeName)
                        ? AssessmentQualityQueueLabels.Unassigned
                        : employeeName,
                    EmployeeCode = employeeCode,
                    EvaluationCycleId = flag.EvaluationCycleId,
                    CycleTitle = cycleTitle,
                    AttemptId = flag.AttemptId,
                    AssessmentName = assessmentName,
                    EvaluationType = attempt?.EvaluationType ?? string.Empty,
                    EvaluationTypeLabel = evaluationTypeLabel,
                    CompletedAt = completedAt,
                    CompletedAtLabel = AssessmentQualityQueueLabels.Timestamp(completedAt),
                    Score = attempt?.TotalScore,
                    ScoreLabel = AssessmentQualityQueueLabels.Score(attempt?.TotalScore),
                    ResponseDisposition = attempt?.ResponseDisposition,
                    DispositionLabel = dispositionLabel,
                    Status = flag.Status,
                    StatusLabel = AssessmentQualityQueueLabels.Status(flag.Status),
                    FlagType = flag.FlagType,
                    FlagTypeLabel = AssessmentQualityQueueLabels.FlagType(flag.FlagType),
                    Detail = flag.Detail,
                    CreatedAt = flag.CreatedAt,
                    CreatedAtLabel = AssessmentQualityQueueLabels.Timestamp(flag.CreatedAt),
                    ResolvedAt = flag.ResolvedAt,
                    ResolvedAtLabel = AssessmentQualityQueueLabels.Timestamp(flag.ResolvedAt),
                    ResolvedBy = flag.ResolvedBy,
                    ResolutionReason = flag.ResolutionReason,
                    CanStartReview = AssessmentQualityFlagStatuses.CanTransition(
                        flag.Status, AssessmentQualityFlagStatuses.InReview),
                    CanConfirm = AssessmentQualityFlagStatuses.CanTransition(
                        flag.Status, AssessmentQualityFlagStatuses.Confirmed),
                    CanDismiss = AssessmentQualityFlagStatuses.CanTransition(
                        flag.Status, AssessmentQualityFlagStatuses.Dismissed),
                    CanReopen = AssessmentQualityFlagStatuses.CanTransition(
                        flag.Status, AssessmentQualityFlagStatuses.Open),
                    AttemptSummary = attemptSummary
                });
            }

            return mapped;
        }

        private static async Task<IReadOnlyList<AssessmentQualityCycleOption>> LoadCycleOptionsAsync(
            PersonnelDbContext db,
            CancellationToken ct)
        {
            var cycles = await db.EvaluationCycles.AsNoTracking()
                .OrderByDescending(item => item.StartDate)
                .ThenBy(item => item.Title)
                .Select(item => new { item.Id, item.Code, item.Title })
                .ToListAsync(ct);
            return cycles.Select(item => new AssessmentQualityCycleOption
            {
                Id = item.Id,
                Title = item.Title,
                DisplayLabel = item.Code + " · " + item.Title
            }).ToList();
        }

        private static async Task<IReadOnlyList<AssessmentQualityEmployeeOption>> LoadEmployeeOptionsAsync(
            PersonnelDbContext db,
            CancellationToken ct)
        {
            var employees = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted)
                .Select(item => new
                {
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.NationalCode,
                    PersonnelCode = item.Supplement != null ? item.Supplement.PersonnelCode : null
                })
                .ToListAsync(ct);

            return employees
                .OrderBy(item => item.LastName)
                .ThenBy(item => item.FirstName)
                .ThenBy(item => item.EmployeeId)
                .Select(item =>
                {
                    var name = (item.FirstName + " " + item.LastName).Trim();
                    var code = FirstNonEmpty(item.PersonnelCode, item.NationalCode) ?? string.Empty;
                    return new AssessmentQualityEmployeeOption
                    {
                        EmployeeId = item.EmployeeId,
                        DisplayName = name,
                        Code = code,
                        DisplayLabel = string.IsNullOrWhiteSpace(code) ? name : name + " — " + code
                    };
                })
                .ToList();
        }

        private static IReadOnlyList<AssessmentQualityOption> StatusOptions()
        {
            var options = new List<AssessmentQualityOption>
            {
                new() { Value = string.Empty, Label = AssessmentQualityQueueLabels.AllFilter }
            };
            options.AddRange(AssessmentQualityFlagStatuses.All.Select(item => new AssessmentQualityOption
            {
                Value = item,
                Label = AssessmentQualityQueueLabels.Status(item)
            }));
            return options;
        }

        private static IReadOnlyList<AssessmentQualityOption> FlagTypeOptions()
        {
            var options = new List<AssessmentQualityOption>
            {
                new() { Value = string.Empty, Label = AssessmentQualityQueueLabels.AllFilter }
            };
            options.AddRange(AssessmentQualityFlagTypes.All.Select(item => new AssessmentQualityOption
            {
                Value = item,
                Label = AssessmentQualityQueueLabels.FlagType(item)
            }));
            return options;
        }

        private static IEnumerable<(string FlagType, string Detail)> DetectSignals(AssessmentAttempt attempt)
        {
            var questions = attempt.Assessment?.Questions?.ToList() ?? new List<AssessmentQuestion>();
            var answers = attempt.Answers?.ToList() ?? new List<AssessmentAnswer>();
            var scoredQuestions = questions.Where(IsScoredQuestion).ToList();
            var scoredAnswers = answers
                .Where(answer => answer.Question != null && IsScoredQuestion(answer.Question))
                .ToList();

            if (IsFlatResponse(scoredAnswers))
            {
                yield return (
                    AssessmentQualityFlagTypes.FlatResponse,
                    "همه پاسخ‌های نمره‌دار این تلاش یکسان هستند.");
            }

            if (IsExtremeScore(attempt, scoredQuestions, scoredAnswers))
            {
                yield return (
                    AssessmentQualityFlagTypes.ExtremeScore,
                    "نمره کل یا همه پاسخ‌های نمره‌دار در مرز پایین یا بالای مقیاس قرار دارند.");
            }

            if (IsLowResponseCoverage(questions, answers))
            {
                yield return (
                    AssessmentQualityFlagTypes.LowResponseCoverage,
                    "کمتر از نیمی از سؤال‌های آزمون در این تلاش پاسخ داده شده است.");
            }
        }

        private static bool IsFlatResponse(IReadOnlyList<AssessmentAnswer> scoredAnswers)
        {
            if (scoredAnswers.Count < 2)
                return false;

            var fingerprints = scoredAnswers.Select(AnswerFingerprint).Distinct(StringComparer.Ordinal).ToList();
            return fingerprints.Count == 1 && !string.IsNullOrEmpty(fingerprints[0]);
        }

        private static bool IsExtremeScore(
            AssessmentAttempt attempt,
            IReadOnlyList<AssessmentQuestion> scoredQuestions,
            IReadOnlyList<AssessmentAnswer> scoredAnswers)
        {
            var normalize = attempt.Assessment?.NormalizeTo100 != false;
            if (attempt.TotalScore is double total)
            {
                if (normalize && (total <= 0 || total >= 100))
                    return true;
                if (!normalize && scoredQuestions.Count > 0)
                {
                    var min = scoredQuestions.Min(QuestionMin);
                    var max = scoredQuestions.Max(QuestionMax);
                    if (total <= min || total >= max)
                        return true;
                }
            }

            if (scoredAnswers.Count < 2)
                return false;

            var allMin = scoredAnswers.All(answer => IsAtBoundary(answer, min: true));
            var allMax = scoredAnswers.All(answer => IsAtBoundary(answer, min: false));
            return allMin || allMax;
        }

        private static bool IsLowResponseCoverage(
            IReadOnlyList<AssessmentQuestion> questions,
            IReadOnlyList<AssessmentAnswer> answers)
        {
            if (questions.Count < 2)
                return false;

            var answered = answers.Count(HasPayload);
            return answered * 2 < questions.Count;
        }

        private static bool IsScoredQuestion(AssessmentQuestion question)
        {
            var type = question.QuestionType?.Trim() ?? string.Empty;
            return question.CountsTowardTotal
                && question.Weight > 0
                && !IsText(type);
        }

        private static bool HasPayload(AssessmentAnswer answer)
            => answer.OptionId != null
                || answer.NumericValue != null
                || !string.IsNullOrWhiteSpace(answer.TextValue);

        private static string AnswerFingerprint(AssessmentAnswer answer)
        {
            if (answer.OptionId is Guid optionId)
                return "o:" + optionId.ToString("N");
            if (answer.NumericValue is double numeric)
                return "n:" + numeric.ToString("G17", CultureInfo.InvariantCulture);
            return "s:" + answer.Score.ToString("G17", CultureInfo.InvariantCulture);
        }

        private static bool IsAtBoundary(AssessmentAnswer answer, bool min)
        {
            var question = answer.Question;
            if (question == null)
                return false;

            var type = question.QuestionType?.Trim() ?? string.Empty;
            if (IsChoice(type) && question.Options.Count > 0)
            {
                var bound = min
                    ? question.Options.Min(item => item.Score)
                    : question.Options.Max(item => item.Score);
                var score = answer.Option?.Score
                    ?? question.Options.FirstOrDefault(item => item.OptionId == answer.OptionId)?.Score;
                return score != null && Math.Abs(score.Value - bound) < 0.0000001;
            }

            if (answer.NumericValue is double numeric)
            {
                var bound = min ? QuestionMin(question) : QuestionMax(question);
                return Math.Abs(numeric - bound) < 0.0000001;
            }

            return false;
        }

        private static double QuestionMin(AssessmentQuestion question)
        {
            var type = question.QuestionType?.Trim() ?? string.Empty;
            if (IsChoice(type) && question.Options.Count > 0)
                return question.Options.Min(item => item.Score);
            if (question.MinValue != null)
                return question.MinValue.Value;
            return type.Equals("Likert", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        private static double QuestionMax(AssessmentQuestion question)
        {
            var type = question.QuestionType?.Trim() ?? string.Empty;
            if (IsChoice(type) && question.Options.Count > 0)
                return question.Options.Max(item => item.Score);
            if (question.MaxValue != null)
                return question.MaxValue.Value;
            if (type.Equals("Likert", StringComparison.OrdinalIgnoreCase))
                return 5;
            if (type.Equals("Scale", StringComparison.OrdinalIgnoreCase))
                return 10;
            return 0;
        }

        private static bool IsChoice(string type) =>
            type.Equals("SingleChoice", StringComparison.OrdinalIgnoreCase) ||
            type.Equals("MultiChoice", StringComparison.OrdinalIgnoreCase);

        private static bool IsText(string type) =>
            type.Equals("TextShort", StringComparison.OrdinalIgnoreCase) ||
            type.Equals("TextLong", StringComparison.OrdinalIgnoreCase);

        private static string NormalizeFlagType(string? flagType, string fallback)
        {
            var value = string.IsNullOrWhiteSpace(flagType) ? fallback : flagType.Trim();
            if (value.Length > MaxFlagTypeLength)
                throw new InvalidOperationException(FlagTypeTooLongMessage);
            if (!AssessmentQualityFlagTypes.IsDefined(value))
                throw new InvalidOperationException(InvalidFlagTypeMessage);
            return value;
        }

        private static Guid? NormalizeOptionalId(Guid? value)
            => value is Guid id && id != Guid.Empty ? id : null;

        private static string? NormalizeOptional(string? value, int maxLength, string tooLongMessage)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var trimmed = value.Trim();
            if (trimmed.Length > maxLength)
                throw new InvalidOperationException(tooLongMessage);
            return trimmed;
        }

        private static string NormalizeRequired(
            string? value,
            string missingMessage,
            int maxLength,
            string tooLongMessage)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(missingMessage);
            var trimmed = value.Trim();
            if (trimmed.Length > maxLength)
                throw new InvalidOperationException(tooLongMessage);
            return trimmed;
        }

        private static string Truncate(string? value, int maxLength)
        {
            var text = value?.Trim() ?? string.Empty;
            return text.Length <= maxLength ? text : text[..maxLength];
        }

        private static bool Contains(string? value, string search)
            => !string.IsNullOrWhiteSpace(value)
                && value.Contains(search, StringComparison.OrdinalIgnoreCase);

        private static string? FirstNonEmpty(params string?[] values)
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }

            return null;
        }

        private sealed class AttemptSummaryRow
        {
            public Guid AttemptId { get; init; }
            public string? AssessmentTitleSnapshot { get; init; }
            public string AssessmentTitle { get; init; } = string.Empty;
            public string EvaluationType { get; init; } = string.Empty;
            public DateTime? SubmittedAt { get; init; }
            public DateTime StartedAt { get; init; }
            public double? TotalScore { get; init; }
            public string? ResponseDisposition { get; init; }
        }
    }
}
