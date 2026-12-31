using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// منطق صفحه مدیریت چرخه‌های ارزیابی: فهرست، فیلتر، اعتبارسنجی فرم و اتصال به <see cref="EvaluationCycleService"/>.
    /// هر عملیات زمینه را از <see cref="IDbContextFactory{TContext}"/> می‌سازد.
    /// </summary>
    public sealed class EvaluationCyclesWorkspaceService
    {
        public const string MissingCodeMessage = EvaluationCycleService.MissingCodeMessage;
        public const string CodeTooLongMessage = EvaluationCycleService.CodeTooLongMessage;
        public const string MissingTitleMessage = EvaluationCycleService.MissingTitleMessage;
        public const string MissingStartDateMessage = "تاریخ شروع الزامی است.";
        public const string MissingEndDateMessage = "تاریخ پایان الزامی است.";
        public const string InvalidDatesMessage = EvaluationCycleService.InvalidDatesMessage;
        public const string InvalidStatusMessage = EvaluationCycleService.InvalidStatusMessage;
        public const string MissingIdMessage = EvaluationCycleService.MissingCycleMessage;
        public const string ClosedCycleMessage = EvaluationCycleService.ClosedCycleMessage;
        public const string AlreadyActiveMessage = "این چرخه ارزیابی همین حالا فعال است.";
        public const string ClosedActivateMessage = "چرخه بسته‌شده را نمی‌توان دوباره فعال کرد.";
        public const int MaxCodeLength = 64;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public EvaluationCyclesWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite);

        public static bool CanFinalize => PermissionRuntime.Has(PermissionKeys.EvaluationCyclesFinalize);

        public static string? ValidateDraft(EvaluationCycleFormDraft? draft)
        {
            if (draft == null)
                return MissingCodeMessage;
            if (string.IsNullOrWhiteSpace(draft.Code))
                return MissingCodeMessage;
            if (draft.Code.Trim().Length > MaxCodeLength)
                return CodeTooLongMessage;
            if (string.IsNullOrWhiteSpace(draft.Title))
                return MissingTitleMessage;
            if (draft.StartDate == null)
                return MissingStartDateMessage;
            if (draft.EndDate == null)
                return MissingEndDateMessage;
            if (draft.StartDate.Value.Date > draft.EndDate.Value.Date)
                return InvalidDatesMessage;

            var status = NormalizeFormStatus(draft.Status);
            if (status == EvaluationCycleStatuses.Closed)
                return ClosedCycleMessage;
            if (!EvaluationCycleStatuses.IsDefined(status) || status == EvaluationCycleStatuses.Closed)
                return InvalidStatusMessage;
            return null;
        }

        public async Task<EvaluationCyclesListSnapshot> LoadListAsync(EvaluationCycleListFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new EvaluationCycleListFilter();

            var cycles = new EvaluationCycleService(_factory);
            var all = await cycles.ListCyclesAsync(includeInactive: true);
            var filtered = ApplyFilter(all, filter).ToList();
            var canManage = CanManage;

            return new EvaluationCyclesListSnapshot
            {
                CanManage = canManage,
                CatalogIsEmpty = all.Count == 0,
                Metrics = BuildMetrics(all),
                Cycles = filtered.Select(item => ToRow(item, canManage)).ToList(),
                FormStatuses = FormStatusOptions()
            };
        }

        public async Task<EvaluationCycleRecord> CreateAsync(EvaluationCycleFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            var error = ValidateDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            var cycles = new EvaluationCycleService(_factory);
            return await cycles.CreateCycleAsync(ToRecord(draft, Guid.Empty));
        }

        public async Task<EvaluationCycleRecord> UpdateAsync(EvaluationCycleFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            var error = ValidateDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);
            if (draft.Id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            var cycles = new EvaluationCycleService(_factory);
            return await cycles.UpdateCycleAsync(ToRecord(draft, draft.Id));
        }

        public async Task<EvaluationCycleMissingJobProfilePreview> PreviewMissingJobProfilesForActivationAsync(Guid id)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            var cycles = new EvaluationCycleService(_factory);
            return await cycles.PreviewMissingJobProfilesForActivationAsync(id);
        }

        public async Task<EvaluationCycleRecord> ActivateAsync(Guid id)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            var current = await FindAsync(id);
            if (EvaluationCycleStatuses.IsClosed(current.Status))
                throw new InvalidOperationException(ClosedActivateMessage);
            if (string.Equals(current.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                throw new InvalidOperationException(AlreadyActiveMessage);

            var cycles = new EvaluationCycleService(_factory);
            return await cycles.UpdateCycleAsync(new EvaluationCycleRecord
            {
                Id = current.Id,
                Code = current.Code,
                Title = current.Title,
                StartDate = current.StartDate,
                EndDate = current.EndDate,
                Status = EvaluationCycleStatuses.Active,
                IsActive = true
            });
        }

        public async Task<EvaluationCycleRecord> CloseAsync(Guid id)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            var cycles = new EvaluationCycleService(_factory);
            return await cycles.CloseCycleAsync(id);
        }

        public Task<FinalizationGateResult> EvaluateGateAsync(Guid id, CancellationToken ct = default)
        {
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);
            return new EvaluationCycleLifecycleService(_factory).EvaluateGateAsync(id, ct);
        }

        public async Task FinalizeAsync(Guid id, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesFinalize);
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);
            await new EvaluationCycleLifecycleService(_factory).FinalizeAsync(id, ct);
        }

        public Task TransitionAsync(Guid id, string toLifecycleStatus, string reason, CancellationToken ct = default)
        {
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);
            return new EvaluationCycleLifecycleService(_factory).TransitionAsync(id, toLifecycleStatus, reason, ct);
        }

        public async Task<EvaluationCycleRecord> TransitionAsync(Guid id, string nextStatus)
        {
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesWrite);
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            var target = EvaluationCycleUiLabels.StatusValue(nextStatus) ?? nextStatus?.Trim();
            if (!EvaluationCycleStatuses.IsDefined(target))
                throw new InvalidOperationException(InvalidStatusMessage);

            var current = await FindAsync(id);
            if (!EvaluationCycleUiLabels.AllowedNextStatuses(current.Status).Contains(target))
                throw new InvalidOperationException(InvalidStatusMessage);

            if (target == EvaluationCycleStatuses.Closed)
                return await CloseAsync(id);
            if (target == EvaluationCycleStatuses.Active)
                return await ActivateAsync(id);

            var cycles = new EvaluationCycleService(_factory);
            return await cycles.UpdateCycleAsync(new EvaluationCycleRecord
            {
                Id = current.Id,
                Code = current.Code,
                Title = current.Title,
                StartDate = current.StartDate,
                EndDate = current.EndDate,
                Status = EvaluationCycleStatuses.Planned,
                IsActive = true
            });
        }

        private async Task<EvaluationCycleRecord> FindAsync(Guid id)
        {
            var cycles = new EvaluationCycleService(_factory);
            var all = await cycles.ListCyclesAsync(includeInactive: true);
            return all.FirstOrDefault(item => item.Id == id)
                ?? throw new InvalidOperationException(MissingIdMessage);
        }

        private static IEnumerable<EvaluationCycleRecord> ApplyFilter(
            IReadOnlyList<EvaluationCycleRecord> rows,
            EvaluationCycleListFilter filter)
        {
            IEnumerable<EvaluationCycleRecord> query = rows;
            var status = EvaluationCycleUiLabels.StatusValue(filter.Status);
            if (status != null)
            {
                if (!EvaluationCycleStatuses.IsDefined(status))
                    throw new InvalidOperationException(InvalidStatusMessage);
                query = query.Where(item => string.Equals(item.Status, status, StringComparison.Ordinal));
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim();
                query = query.Where(item =>
                    Contains(item.Code, term) ||
                    Contains(item.Title, term) ||
                    Contains(EvaluationCycleUiLabels.Status(item.Status), term) ||
                    Contains(EvaluationCycleUiLabels.DateRange(item.StartDate, item.EndDate), term) ||
                    Contains(EvaluationCycleUiLabels.PeriodKind(item.StartDate, item.EndDate), term) ||
                    Contains(item.CreatedBy, term));
            }

            return query
                .OrderBy(item => StatusRank(item.Status))
                .ThenByDescending(item => item.StartDate)
                .ThenBy(item => item.Code, StringComparer.OrdinalIgnoreCase);
        }

        private static EvaluationCycleListMetrics BuildMetrics(IReadOnlyList<EvaluationCycleRecord> rows)
            => new()
            {
                Total = rows.Count,
                Active = rows.Count(item => item.Status == EvaluationCycleStatuses.Active),
                Planned = rows.Count(item => item.Status == EvaluationCycleStatuses.Planned),
                Closed = rows.Count(item => item.Status == EvaluationCycleStatuses.Closed)
            };

        private static EvaluationCycleListRow ToRow(EvaluationCycleRecord item, bool canManage)
        {
            var tone = EvaluationCycleUiLabels.StatusTone(item.Status);
            var closed = EvaluationCycleStatuses.IsClosed(item.Status);
            var planned = string.Equals(item.Status, EvaluationCycleStatuses.Planned, StringComparison.Ordinal);
            return new EvaluationCycleListRow
            {
                Id = item.Id,
                Code = item.Code,
                Title = item.Title,
                StartDate = item.StartDate,
                EndDate = item.EndDate,
                Status = item.Status,
                LifecycleStatus = EvaluationCycleLifecycle.Resolve(item.LifecycleStatus, item.Status),
                IsActive = item.IsActive,
                StatusLabel = EvaluationCycleUiLabels.Status(item.Status),
                LifecycleLabel = EvaluationCycleLifecycle.Persian(
                    EvaluationCycleLifecycle.Resolve(item.LifecycleStatus, item.Status)),
                StatusForeground = tone.Foreground,
                StatusBackground = tone.Background,
                StatusBorder = tone.Border,
                DateRangeLabel = EvaluationCycleUiLabels.DateRange(item.StartDate, item.EndDate),
                PeriodKindLabel = EvaluationCycleUiLabels.PeriodKind(item.StartDate, item.EndDate),
                PeriodPreview = EvaluationCycleUiLabels.PeriodPreview(item.StartDate, item.EndDate, item.CreatedBy),
                DurationLabel = EvaluationCycleUiLabels.ToPersianDigits(EvaluationCycleUiLabels.DurationDays(item.StartDate, item.EndDate)) + " روز",
                CanManage = canManage,
                CanEdit = canManage && !closed,
                CanActivate = canManage && planned,
                CanClose = !closed && (planned ? canManage : CanFinalize),
                ActivateActionLabel = planned ? "فعال‌سازی" : "فعال"
            };
        }

        private static EvaluationCycleRecord ToRecord(EvaluationCycleFormDraft draft, Guid id)
            => new()
            {
                Id = id,
                Code = draft.Code,
                Title = draft.Title,
                StartDate = draft.StartDate!.Value.Date,
                EndDate = draft.EndDate!.Value.Date,
                Status = NormalizeFormStatus(draft.Status),
                IsActive = true
            };

        private static IReadOnlyList<EvaluationCycleStatusOption> FormStatusOptions()
            =>
            [
                new() { Value = EvaluationCycleStatuses.Planned, Label = EvaluationCycleUiLabels.PlannedFilter },
                new() { Value = EvaluationCycleStatuses.Active, Label = EvaluationCycleUiLabels.ActiveFilter }
            ];

        private static string NormalizeFormStatus(string? status)
        {
            var mapped = EvaluationCycleUiLabels.StatusValue(status);
            if (string.IsNullOrWhiteSpace(mapped))
                return EvaluationCycleStatuses.Planned;
            return mapped;
        }

        private static int StatusRank(string status) => status switch
        {
            EvaluationCycleStatuses.Active => 0,
            EvaluationCycleStatuses.Planned => 1,
            EvaluationCycleStatuses.Closed => 2,
            _ => 3
        };

        private static bool Contains(string? value, string term)
            => !string.IsNullOrWhiteSpace(value) &&
               value.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
