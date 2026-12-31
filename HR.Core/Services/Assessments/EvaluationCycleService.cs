using System.Data;
using System.Globalization;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Evaluation cycle catalog. Writes require people management. Reads require a signed-in session.
    /// Each operation opens its own context from <see cref="IDbContextFactory{TContext}"/>.
    /// </summary>
    public sealed class EvaluationCycleService
    {
        public const string MissingCodeMessage = "شناسه چرخه ارزیابی الزامی است.";
        public const string MissingTitleMessage = "عنوان چرخه ارزیابی الزامی است.";
        public const string DuplicateCodeMessage = "این شناسه چرخه ارزیابی قبلاً ثبت شده است.";
        public const string InvalidDatesMessage = "تاریخ پایان نمی‌تواند قبل از تاریخ شروع باشد.";
        public const string InvalidStatusMessage = "وضعیت چرخه ارزیابی معتبر نیست.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string ClosedCycleMessage = "چرخه ارزیابی بسته‌شده قابل ویرایش نیست.";
        public const string AlreadyClosedMessage = "این چرخه ارزیابی همین حالا بسته است.";
        public const string CodeTooLongMessage = "شناسه چرخه ارزیابی بیش از حد طولانی است.";
        public const string ConcurrentActivationMessage = "این چرخه ارزیابی هم‌زمان توسط کاربر دیگری فعال شد. صفحه را تازه کنید.";
        public const string ActivationFailedMessage = "چرخه ارزیابی فعال نشد و هیچ تغییری ذخیره نشد.";
        public const int OverlapNameLimit = 20;
        public const int MissingJobProfileNameLimit = 20;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        internal static Func<Task>? TestHookAfterCycleLoad;
        internal static Func<Task>? TestHookBeforeActivationRetry;

        public EvaluationCycleService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task<EvaluationCycleRecord> CreateCycleAsync(EvaluationCycleRecord draft)
        {
            var context = new Dictionary<string, string>(StringComparer.Ordinal);
            return EncryptedAudit.WatchAsync("Assessments.Cycle", "Create", "EvaluationCycle", () => CreateCycleCoreAsync(draft, context), context: context);
        }

        private async Task<EvaluationCycleRecord> CreateCycleCoreAsync(
            EvaluationCycleRecord draft,
            Dictionary<string, string> context)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            ArgumentNullException.ThrowIfNull(draft);
            var prepared = Normalize(draft);
            Validate(prepared);

            if (!string.Equals(prepared.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                return await CreateCycleOnceAsync(prepared, context, lastAttempt: true);

            return await RunActivationAsync(
                lastAttempt => CreateCycleOnceAsync(prepared, context, lastAttempt),
                cycleId: prepared.Id == Guid.Empty ? null : prepared.Id);
        }

        private async Task<EvaluationCycleRecord> CreateCycleOnceAsync(
            EvaluationCycleRecord prepared,
            Dictionary<string, string> context,
            bool lastAttempt)
        {
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            if (await CodeTakenAsync(db, prepared.Code, excludeId: null))
                throw new InvalidOperationException(DuplicateCodeMessage);

            var entity = new EvaluationCycle
            {
                Id = prepared.Id == Guid.Empty ? Guid.NewGuid() : prepared.Id,
                Code = prepared.Code,
                Title = prepared.Title,
                StartDate = prepared.StartDate,
                EndDate = prepared.EndDate,
                Status = prepared.Status,
                LifecycleStatus = LifecycleFromLegacy(prepared.Status),
                IsActive = prepared.Status != EvaluationCycleStatuses.Closed && prepared.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = AuthSession.ActorName
            };
            db.EvaluationCycles.Add(entity);
            EvaluationCycleEventWriter.Append(db, entity.Id, fromStatus: null, entity.Status);

            if (!string.Equals(entity.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
            {
                await db.SaveChangesAsync();
                return ToRecord(entity);
            }

            EvaluationCycleSnapshotTakeResult snapshot;
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                await db.SaveChangesAsync();
                snapshot = await TakeSnapshotAsync(db, entity);
                await db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch (Exception ex)
            {
                await RollbackQuietlyAsync(tx);
                throw TranslateActivationFailure(ex, lastAttempt);
            }

            return FillActivationResult(entity, snapshot, context);
        }

        public Task<EvaluationCycleRecord> UpdateCycleAsync(EvaluationCycleRecord draft)
        {
            var context = new Dictionary<string, string>(StringComparer.Ordinal);
            return EncryptedAudit.WatchAsync("Assessments.Cycle", "Update", "EvaluationCycle", () => UpdateCycleCoreAsync(draft, context), draft?.Id.ToString(), context);
        }

        private async Task<EvaluationCycleRecord> UpdateCycleCoreAsync(
            EvaluationCycleRecord draft,
            Dictionary<string, string> context)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.Id == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            var prepared = Normalize(draft);
            Validate(prepared);

            if (!string.Equals(prepared.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                return await UpdateCycleOnceAsync(prepared, context, lastAttempt: true, expectActivation: false);

            var currentStatus = await PeekCycleStatusAsync(prepared.Id);
            if (string.Equals(currentStatus, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                return await UpdateCycleOnceAsync(prepared, context, lastAttempt: true, expectActivation: false);

            return await RunActivationAsync(
                lastAttempt => UpdateCycleOnceAsync(prepared, context, lastAttempt, expectActivation: true),
                prepared.Id);
        }

        private async Task<string?> PeekCycleStatusAsync(Guid cycleId)
        {
            await using var db = _factory.CreateDbContext();
            return await db.EvaluationCycles.AsNoTracking()
                .Where(item => item.Id == cycleId)
                .Select(item => item.Status)
                .FirstOrDefaultAsync();
        }

        private async Task<EvaluationCycleRecord> UpdateCycleOnceAsync(
            EvaluationCycleRecord prepared,
            Dictionary<string, string> context,
            bool lastAttempt,
            bool expectActivation)
        {
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            var entity = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == prepared.Id)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            if (TestHookAfterCycleLoad != null)
                await TestHookAfterCycleLoad();
            if (string.Equals(prepared.Status, EvaluationCycleStatuses.Closed, StringComparison.Ordinal))
                return await CloseCycleCoreAsync(prepared.Id);

            var activating = !string.Equals(entity.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal)
                && string.Equals(prepared.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal);
            if (!activating)
            {
                await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, entity.Id, async () =>
                {
                    AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
                    await db.Entry(entity).ReloadAsync();
                    EnsureEditableInsideLock(entity, prepared, expectActivation);
                    if (await CodeTakenAsync(db, prepared.Code, entity.Id))
                        throw new InvalidOperationException(DuplicateCodeMessage);

                    var fromStatus = entity.Status;
                    entity.Code = prepared.Code;
                    entity.Title = prepared.Title;
                    entity.StartDate = prepared.StartDate;
                    entity.EndDate = prepared.EndDate;
                    entity.Status = prepared.Status;
                    entity.LifecycleStatus = LifecycleFromLegacy(prepared.Status, entity.LifecycleStatus);
                    entity.IsActive = prepared.Status != EvaluationCycleStatuses.Closed && prepared.IsActive;
                    if (!string.Equals(fromStatus, entity.Status, StringComparison.Ordinal))
                        EvaluationCycleEventWriter.Append(db, entity.Id, fromStatus, entity.Status);
                    await db.SaveChangesAsync();
                });
                return ToRecord(entity);
            }

            EvaluationCycleSnapshotTakeResult snapshot;
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                // Exclusive lock first so a second activator waits instead of deadlocking on the later write.
                await db.EvaluationCycles.Where(item => item.Id == entity.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, item => item.Status));
                AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
                await db.Entry(entity).ReloadAsync();
                EnsureEditableInsideLock(entity, prepared, expectActivation);
                if (await CodeTakenAsync(db, prepared.Code, entity.Id))
                    throw new InvalidOperationException(DuplicateCodeMessage);

                var fromStatus = entity.Status;
                entity.Code = prepared.Code;
                entity.Title = prepared.Title;
                entity.StartDate = prepared.StartDate;
                entity.EndDate = prepared.EndDate;
                entity.Status = prepared.Status;
                entity.LifecycleStatus = EvaluationCycleLifecycleStatuses.Open;
                entity.IsActive = prepared.Status != EvaluationCycleStatuses.Closed && prepared.IsActive;
                if (!string.Equals(fromStatus, entity.Status, StringComparison.Ordinal))
                    EvaluationCycleEventWriter.Append(db, entity.Id, fromStatus, entity.Status);

                snapshot = await TakeSnapshotAsync(db, entity);
                await db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch (Exception ex)
            {
                await RollbackQuietlyAsync(tx);
                throw TranslateActivationFailure(ex, lastAttempt);
            }

            return FillActivationResult(entity, snapshot, context);
        }

        private static void EnsureEditableInsideLock(
            EvaluationCycle entity,
            EvaluationCycleRecord prepared,
            bool expectActivation)
        {
            if (EvaluationCycleStatuses.IsClosed(entity.Status)
                || EvaluationCycleLifecycle.IsTerminal(EvaluationCycleLifecycle.Resolve(entity)))
                throw new InvalidOperationException(ClosedCycleMessage);
            if (string.Equals(entity.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal)
                && string.Equals(prepared.Status, EvaluationCycleStatuses.Planned, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(EvaluationCycleLifecycleService.IllegalTransitionMessage);
            }
            if (expectActivation
                && string.Equals(entity.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                throw new InvalidOperationException(ConcurrentActivationMessage);
        }

        public Task<EvaluationCycleRecord> CloseCycleAsync(Guid cycleId)
            => EncryptedAudit.WatchAsync("Assessments.Cycle", "Close", "EvaluationCycle", () => CloseCycleCoreAsync(cycleId), cycleId.ToString());

        private async Task<EvaluationCycleRecord> CloseCycleCoreAsync(Guid cycleId)
        {
            var lifecycle = new EvaluationCycleLifecycleService(_factory);
            return await lifecycle.CloseThroughGateAsync(cycleId, CancellationToken.None);
        }

        public async Task<EvaluationCycleMissingJobProfilePreview> PreviewMissingJobProfilesForActivationAsync(Guid cycleId)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            EvaluationCycle cycle;
            if (cycleId == Guid.Empty)
            {
                cycle = new EvaluationCycle { Id = Guid.Empty };
            }
            else
            {
                cycle = await db.EvaluationCycles.AsNoTracking().FirstOrDefaultAsync(item => item.Id == cycleId)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                if (!string.Equals(cycle.Status, EvaluationCycleStatuses.Planned, StringComparison.Ordinal))
                    return EmptyMissingJobProfilePreview();
            }

            var plan = await EvaluationCycleSnapshotWriter.PlanAsync(db, cycle, DateTime.UtcNow);
            if (!plan.TakeNew)
                return EmptyMissingJobProfilePreview();

            var missing = plan.Employees
                .Where(item => item.JobProfileId == null)
                .OrderBy(item => item.LastName, PersianNameComparer)
                .ThenBy(item => item.FirstName, PersianNameComparer)
                .ThenBy(item => item.EmployeeId)
                .ToList();

            var names = new List<string>();
            var hidden = 0;
            foreach (var item in missing)
            {
                if (!CanReadEmployeeName(item.EmployeeId))
                {
                    hidden++;
                    continue;
                }

                var name = (item.FirstName + " " + item.LastName).Trim();
                if (name.Length == 0)
                    hidden++;
                else
                    names.Add(name);
            }

            return new EvaluationCycleMissingJobProfilePreview
            {
                WouldSnapshot = true,
                Count = missing.Count,
                Names = names,
                HiddenCount = hidden
            };
        }

        public async Task<IReadOnlyList<EvaluationCycleRecord>> ListCyclesAsync(
            string? status = null,
            bool includeInactive = false,
            string? searchText = null)
        {
            AccessGuard.RequireAuthenticated();
            if (!string.IsNullOrWhiteSpace(status) && !EvaluationCycleStatuses.IsDefined(status.Trim()))
                throw new InvalidOperationException(InvalidStatusMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var query = db.EvaluationCycles.AsNoTracking().AsQueryable();
            if (!includeInactive)
                query = query.Where(item => item.IsActive);
            if (!string.IsNullOrWhiteSpace(status))
            {
                var statusValue = status.Trim();
                query = query.Where(item => item.Status == statusValue);
            }

            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var term = searchText.Trim().ToUpperInvariant();
                query = query.Where(item =>
                    item.Code.ToUpper().Contains(term) ||
                    item.Title.ToUpper().Contains(term));
            }

            var rows = await query
                .OrderBy(item => item.StartDate)
                .ThenBy(item => item.Code)
                .ToListAsync();
            return rows.Select(item => ToRecord(item)).ToList();
        }

        internal static string LifecycleFromLegacy(string status, string? currentLifecycle = null)
        {
            if (string.Equals(status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
            {
                if (EvaluationCycleLifecycle.IsActiveLifecycle(currentLifecycle))
                    return currentLifecycle!;
                return EvaluationCycleLifecycleStatuses.Open;
            }

            if (string.Equals(status, EvaluationCycleStatuses.Closed, StringComparison.Ordinal))
            {
                if (EvaluationCycleLifecycle.IsTerminal(currentLifecycle))
                    return currentLifecycle!;
                return EvaluationCycleLifecycleStatuses.Finalized;
            }

            return EvaluationCycleLifecycleStatuses.Draft;
        }

        private static EvaluationCycleRecord Normalize(EvaluationCycleRecord draft)
        {
            var status = string.IsNullOrWhiteSpace(draft.Status)
                ? EvaluationCycleStatuses.Planned
                : draft.Status.Trim();
            return new EvaluationCycleRecord
            {
                Id = draft.Id,
                Code = string.IsNullOrWhiteSpace(draft.Code) ? string.Empty : draft.Code.Trim(),
                Title = string.IsNullOrWhiteSpace(draft.Title) ? string.Empty : draft.Title.Trim(),
                StartDate = draft.StartDate.Date,
                EndDate = draft.EndDate.Date,
                Status = status,
                IsActive = draft.IsActive
            };
        }

        private static void Validate(EvaluationCycleRecord cycle)
        {
            if (cycle.Code.Length == 0)
                throw new InvalidOperationException(MissingCodeMessage);
            if (cycle.Code.Length > 64)
                throw new InvalidOperationException(CodeTooLongMessage);
            if (cycle.Title.Length == 0)
                throw new InvalidOperationException(MissingTitleMessage);
            if (cycle.StartDate > cycle.EndDate)
                throw new InvalidOperationException(InvalidDatesMessage);
            if (!EvaluationCycleStatuses.IsDefined(cycle.Status))
                throw new InvalidOperationException(InvalidStatusMessage);
        }

        private static async Task<bool> CodeTakenAsync(PersonnelDbContext db, string code, Guid? excludeId)
        {
            var query = db.EvaluationCycles.AsNoTracking().Where(item => item.Code == code);
            if (excludeId is Guid id)
                query = query.Where(item => item.Id != id);
            return await query.AnyAsync();
        }

        private static EvaluationCycleRecord ToRecord(
            EvaluationCycle entity,
            EvaluationCycleSnapshotTakeResult? snapshot = null)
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
                CreatedBy = entity.CreatedBy,
                OverlappingAssignmentEmployeeIds = snapshot?.OverlappingEmployeeIds ?? Array.Empty<Guid>()
            };

        public static string? FormatOverlapMessage(EvaluationCycleRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);
            var names = record.OverlappingAssignmentNames ?? Array.Empty<string>();
            var hidden = record.OverlappingAssignmentHiddenCount;
            if (names.Count == 0 && hidden == 0 && (record.OverlappingAssignmentEmployeeIds?.Count ?? 0) == 0)
                return null;

            var parts = new List<string>
            {
                "برای برخی کارکنان بیش از یک انتصاب اصلی هم‌زمان معتبر بود. جدیدترین انتصاب در تصویر چرخه ثبت شد."
            };
            if (names.Count > 0)
            {
                var shown = names.Take(OverlapNameLimit).ToList();
                var extra = names.Count - shown.Count;
                var listed = string.Join("، ", shown);
                if (extra > 0)
                    listed += " و " + EvaluationCycleUiLabels.ToPersianDigits(extra) + " نفر دیگر";
                parts.Add(listed + ".");
            }

            if (hidden > 0)
                parts.Add(EvaluationCycleUiLabels.ToPersianDigits(hidden) + " کارمند دیگر به‌خاطر محدودیت دسترسی نام برده نشد.");

            return string.Join(" ", parts);
        }

        public static string? FormatMissingJobProfileWarning(EvaluationCycleMissingJobProfilePreview preview)
        {
            ArgumentNullException.ThrowIfNull(preview);
            if (!preview.WouldSnapshot || preview.Count <= 0)
                return null;

            var names = preview.Names ?? Array.Empty<string>();
            var hidden = preview.HiddenCount;
            var shown = names.Take(MissingJobProfileNameLimit).ToList();
            var extra = names.Count - shown.Count;
            var listed = string.Join("، ", shown);
            if (extra > 0)
                listed += " و " + EvaluationCycleUiLabels.ToPersianDigits(extra) + " نفر دیگر";
            if (hidden > 0)
            {
                var hiddenText = EvaluationCycleUiLabels.ToPersianDigits(hidden)
                    + " کارمند دیگر به‌خاطر محدودیت دسترسی نام برده نشد.";
                listed = listed.Length == 0 ? hiddenText : listed + " " + hiddenText;
            }

            return EvaluationCycleUiLabels.ToPersianDigits(preview.Count)
                + " نفر شناسنامه شغلی ندارند و در اسنپ‌شات این دوره بدون شناسنامه ثبت می‌شوند:"
                + Environment.NewLine
                + listed;
        }

        private static EvaluationCycleMissingJobProfilePreview EmptyMissingJobProfilePreview()
            => new()
            {
                WouldSnapshot = false,
                Count = 0,
                Names = Array.Empty<string>()
            };

        private static readonly StringComparer PersianNameComparer =
            StringComparer.Create(CultureInfo.GetCultureInfo("fa-IR"), ignoreCase: true);

        private static async Task<EvaluationCycleSnapshotTakeResult> TakeSnapshotAsync(
            PersonnelDbContext db,
            EvaluationCycle entity)
        {
            var utcNow = DateTime.UtcNow;
            var plan = await EvaluationCycleSnapshotWriter.PlanAsync(db, entity, utcNow);
            return await EvaluationCycleSnapshotWriter.ApplyAsync(
                db,
                entity,
                plan,
                AuthSession.ActorName,
                utcNow);
        }

        private static EvaluationCycleRecord FillActivationResult(
            EvaluationCycle entity,
            EvaluationCycleSnapshotTakeResult snapshot,
            Dictionary<string, string> context)
        {
            context["activatedBy"] = AuthSession.ActorName;
            context["snapshotTaken"] = snapshot.Taken ? "true" : "false";
            context["snapshotEmployeeCount"] = snapshot.EmployeeCount.ToString();
            context["createdVersions"] = FormatVersionList(snapshot.CreatedVersions);
            context["reusedVersions"] = FormatVersionList(snapshot.ReusedVersions);

            var record = ToRecord(entity, snapshot);
            if (snapshot.OverlappingEmployeeIds.Count == 0)
                return record;

            var names = new List<string>();
            var hidden = 0;
            foreach (var id in snapshot.OverlappingEmployeeIds.Distinct())
            {
                if (!CanReadEmployeeName(id))
                {
                    hidden++;
                    continue;
                }

                snapshot.OverlappingEmployeeNames.TryGetValue(id, out var name);
                name = string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();
                if (name.Length == 0)
                    hidden++;
                else
                    names.Add(name);
            }

            record.OverlappingAssignmentNames = names;
            record.OverlappingAssignmentHiddenCount = hidden;
            return record;
        }

        private static async Task RollbackQuietlyAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx)
        {
            try
            {
                await tx.RollbackAsync();
            }
            catch (Exception)
            {
            }
        }

        private static bool CanReadEmployeeName(Guid employeeId)
        {
            if (EmployeeReadAccess.CanReadDirectory)
                return true;
            return EmployeeReadAccess.IsSelfScoped && AuthSession.Current?.EmployeeId == employeeId;
        }

        private async Task<EvaluationCycleRecord> RunActivationAsync(
            Func<bool, Task<EvaluationCycleRecord>> once,
            Guid? cycleId)
        {
            try
            {
                return await once(false);
            }
            catch (Exception ex) when (IsRetryableActivationFailure(ex))
            {
                try
                {
                    if (TestHookBeforeActivationRetry != null)
                        await TestHookBeforeActivationRetry();
                    return await once(true);
                }
                catch (InvalidOperationException io) when (
                    io.Message == ConcurrentActivationMessage
                    || io.Message == ClosedCycleMessage
                    || io.Message == MissingCycleMessage
                    || io.Message == DuplicateCodeMessage
                    || io.Message == ActivationFailedMessage)
                {
                    throw;
                }
                catch (Exception second)
                {
                    if (cycleId is Guid id && await IsCycleActiveAsync(id))
                        throw new InvalidOperationException(ConcurrentActivationMessage, second);
                    throw new InvalidOperationException(ActivationFailedMessage, second);
                }
            }
        }

        private async Task<bool> IsCycleActiveAsync(Guid cycleId)
        {
            await using var db = _factory.CreateDbContext();
            var status = await db.EvaluationCycles.AsNoTracking()
                .Where(item => item.Id == cycleId)
                .Select(item => item.Status)
                .FirstOrDefaultAsync();
            return string.Equals(status, EvaluationCycleStatuses.Active, StringComparison.Ordinal);
        }

        private static string FormatVersionList(IReadOnlyList<EvaluationCycleCreatedVersion> versions)
            => versions.Count == 0
                ? string.Empty
                : string.Join(", ", versions.Select(item => item.ProfileCode + ":" + item.VersionNumber));

        private static Exception TranslateActivationFailure(Exception exception, bool lastAttempt)
        {
            if (exception is OperationCanceledException
                || exception is UnauthorizedAccessException)
                return exception;

            if (IsRetryableActivationFailure(exception))
            {
                if (!lastAttempt)
                    return exception;
                if (FindDbUpdateException(exception) is DbUpdateException update && IsSnapshotUniqueConflict(update))
                    return new InvalidOperationException(ConcurrentActivationMessage, exception);
                return new InvalidOperationException(ActivationFailedMessage, exception);
            }

            if (exception is DbUpdateException || IsDatabaseFailure(exception))
                return new InvalidOperationException(ActivationFailedMessage, exception);

            if (exception is InvalidOperationException
                || exception is ArgumentException)
                return exception;

            return exception;
        }

        private static bool IsDatabaseFailure(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException)
                    return true;
                if (current.GetType().Name is "SqliteException")
                    return true;
            }

            return false;
        }

        internal static bool IsRetryableActivationFailure(Exception exception)
        {
            if (IsDeadlock(exception))
                return true;

            var update = FindDbUpdateException(exception);
            return update != null
                && (JobProfileVersionService.IsProfileVersionUniqueConflict(update)
                    || IsSnapshotUniqueConflict(update));
        }

        private static DbUpdateException? FindDbUpdateException(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is DbUpdateException update)
                    return update;
            }

            return null;
        }

        private static bool IsDeadlock(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sql && sql.Number == 1205)
                    return true;
            }

            return false;
        }

        internal static bool IsSnapshotUniqueConflict(DbUpdateException exception)
        {
            ArgumentNullException.ThrowIfNull(exception);
            for (var inner = exception.InnerException; inner != null; inner = inner.InnerException)
            {
                if (inner is SqlException sql && (sql.Number == 2601 || sql.Number == 2627)
                    && MentionsSnapshotUniqueIndex(sql.Message))
                    return true;

                if (MentionsSnapshotUniqueIndex(inner.Message)
                    && (inner.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                        || inner.Message.Contains("unique index", StringComparison.OrdinalIgnoreCase)
                        || inner.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            return MentionsSnapshotUniqueIndex(exception.Message)
                && (exception.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                    || exception.Message.Contains("unique index", StringComparison.OrdinalIgnoreCase)
                    || exception.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase));
        }

        private static bool MentionsSnapshotUniqueIndex(string? message)
        {
            if (string.IsNullOrEmpty(message))
                return false;

            return message.Contains("UX_EvaluationCycleSnapshot_EvaluationCycleId", StringComparison.OrdinalIgnoreCase)
                || (message.Contains("EvaluationCycleSnapshot", StringComparison.OrdinalIgnoreCase)
                    && message.Contains("EvaluationCycleId", StringComparison.OrdinalIgnoreCase));
        }
    }
}
