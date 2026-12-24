using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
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

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public EvaluationCycleService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task<EvaluationCycleRecord> CreateCycleAsync(EvaluationCycleRecord draft)
            => EncryptedAudit.WatchAsync("Assessments.Cycle", "Create", "EvaluationCycle", () => CreateCycleCoreAsync(draft));

        private async Task<EvaluationCycleRecord> CreateCycleCoreAsync(EvaluationCycleRecord draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            ArgumentNullException.ThrowIfNull(draft);
            var prepared = Normalize(draft);
            Validate(prepared);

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
                IsActive = prepared.Status != EvaluationCycleStatuses.Closed && prepared.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = AuthSession.ActorName
            };
            db.EvaluationCycles.Add(entity);
            EvaluationCycleEventWriter.Append(db, entity.Id, fromStatus: null, entity.Status);
            await db.SaveChangesAsync();
            return ToRecord(entity);
        }

        public Task<EvaluationCycleRecord> UpdateCycleAsync(EvaluationCycleRecord draft)
            => EncryptedAudit.WatchAsync("Assessments.Cycle", "Update", "EvaluationCycle", () => UpdateCycleCoreAsync(draft), draft?.Id.ToString());

        private async Task<EvaluationCycleRecord> UpdateCycleCoreAsync(EvaluationCycleRecord draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.Id == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            var prepared = Normalize(draft);
            Validate(prepared);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            var entity = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == prepared.Id)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            if (EvaluationCycleStatuses.IsClosed(entity.Status))
                throw new InvalidOperationException(ClosedCycleMessage);
            if (await CodeTakenAsync(db, prepared.Code, entity.Id))
                throw new InvalidOperationException(DuplicateCodeMessage);

            var fromStatus = entity.Status;
            entity.Code = prepared.Code;
            entity.Title = prepared.Title;
            entity.StartDate = prepared.StartDate;
            entity.EndDate = prepared.EndDate;
            entity.Status = prepared.Status;
            entity.IsActive = prepared.Status != EvaluationCycleStatuses.Closed && prepared.IsActive;
            if (!string.Equals(fromStatus, entity.Status, StringComparison.Ordinal))
                EvaluationCycleEventWriter.Append(db, entity.Id, fromStatus, entity.Status);
            await db.SaveChangesAsync();
            return ToRecord(entity);
        }

        public Task<EvaluationCycleRecord> CloseCycleAsync(Guid cycleId)
            => EncryptedAudit.WatchAsync("Assessments.Cycle", "Close", "EvaluationCycle", () => CloseCycleCoreAsync(cycleId), cycleId.ToString());

        private async Task<EvaluationCycleRecord> CloseCycleCoreAsync(Guid cycleId)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);

            var entity = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == cycleId)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            if (EvaluationCycleStatuses.IsClosed(entity.Status) && !entity.IsActive)
                throw new InvalidOperationException(AlreadyClosedMessage);

            var fromStatus = entity.Status;
            entity.Status = EvaluationCycleStatuses.Closed;
            entity.IsActive = false;
            if (!string.Equals(fromStatus, entity.Status, StringComparison.Ordinal))
                EvaluationCycleEventWriter.Append(db, entity.Id, fromStatus, entity.Status);
            await db.SaveChangesAsync();
            return ToRecord(entity);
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
            return rows.Select(ToRecord).ToList();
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

        private static EvaluationCycleRecord ToRecord(EvaluationCycle entity)
            => new()
            {
                Id = entity.Id,
                Code = entity.Code,
                Title = entity.Title,
                StartDate = entity.StartDate,
                EndDate = entity.EndDate,
                Status = entity.Status,
                IsActive = entity.IsActive,
                CreatedAt = entity.CreatedAt,
                CreatedBy = entity.CreatedBy
            };
    }
}
