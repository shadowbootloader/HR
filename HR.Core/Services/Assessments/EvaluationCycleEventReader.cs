using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Reads cycle status events. Requires a signed-in live session and <see cref="PermissionKeys.EvaluationCyclesRead"/>.
    /// Actor names are returned only when the caller also has <see cref="PermissionKeys.EvaluationCyclesWrite"/>.
    /// </summary>
    public sealed class EvaluationCycleEventReader
    {
        public const int HistoryLimit = 50;
        public const int NoticeLimit = 20;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public EvaluationCycleEventReader(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<EvaluationCycleHistorySnapshot> LoadHistoryAsync(Guid cycleId)
        {
            AccessGuard.RequireAuthenticated();
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesRead);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(EvaluationCycleService.MissingCycleMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesRead);
            var includeActor = PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite);

            var rows = await db.EvaluationCycleEvents.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId)
                .OrderByDescending(item => item.OccurredAt)
                .ThenByDescending(item => item.Id)
                .Take(HistoryLimit)
                .ToListAsync();

            return new EvaluationCycleHistorySnapshot
            {
                CycleId = cycleId,
                HistoryRecorded = rows.Count > 0,
                EmptyLabel = EvaluationCycleEventLabels.NoHistoryRecorded,
                Events = rows.Select(item => ToRow(item, cycleTitle: null, includeActor)).ToList()
            };
        }

        public async Task<EvaluationCycleNoticeSnapshot> LoadRecentChangesAsync()
        {
            AccessGuard.RequireAuthenticated();
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesRead);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.EvaluationCyclesRead);
            var includeActor = PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite);

            var rows = await (
                from item in db.EvaluationCycleEvents.AsNoTracking()
                join cycle in db.EvaluationCycles.AsNoTracking()
                    on item.EvaluationCycleId equals cycle.Id
                orderby item.OccurredAt descending, item.Id descending
                select new { Event = item, cycle.Title }
            ).Take(NoticeLimit).ToListAsync();

            return new EvaluationCycleNoticeSnapshot
            {
                Notices = rows.Select(item => ToRow(item.Event, item.Title, includeActor)).ToList(),
                EmptyLabel = EvaluationCycleEventLabels.NoRecentChanges
            };
        }

        private static EvaluationCycleEventRow ToRow(EvaluationCycleEvent item, string? cycleTitle, bool includeActor)
        {
            var actor = includeActor ? item.Actor : null;
            return new EvaluationCycleEventRow
            {
                Id = item.Id,
                EvaluationCycleId = item.EvaluationCycleId,
                CycleTitle = string.IsNullOrWhiteSpace(cycleTitle)
                    ? EvaluationCycleEventLabels.Unknown
                    : cycleTitle.Trim(),
                FromStatus = item.FromStatus,
                ToStatus = item.ToStatus,
                Reason = item.Reason,
                Actor = actor,
                OccurredAt = item.OccurredAt,
                FromStatusLabel = string.IsNullOrWhiteSpace(item.FromStatus)
                    ? EvaluationCycleEventLabels.NotRecorded
                    : EvaluationCycleEventLabels.StatusOrUnknown(item.FromStatus),
                ToStatusLabel = EvaluationCycleEventLabels.StatusOrUnknown(item.ToStatus),
                TransitionLabel = EvaluationCycleEventLabels.TransitionLabel(item.FromStatus, item.ToStatus),
                ReasonLabel = EvaluationCycleEventLabels.ReasonOrNotRecorded(item.Reason),
                ActorLabel = includeActor ? EvaluationCycleEventLabels.ActorOrNotRecorded(item.Actor) : null,
                OccurredAtLabel = EvaluationCycleEventLabels.FormatOccurredAt(item.OccurredAt),
                ShowActor = includeActor
            };
        }
    }
}
