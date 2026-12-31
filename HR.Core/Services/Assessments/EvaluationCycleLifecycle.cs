using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// ماشین وضعیت چرخه ارزیابی. پرش غیرمجاز استثنا می‌دهد و چیزی نمی‌نویسد.
    /// <see cref="EvaluationCycle.Status"/> همان Planned / Active / Closed می‌ماند.
    /// </summary>
    public static class EvaluationCycleLifecycle
    {
        public static readonly string[] All =
        {
            EvaluationCycleLifecycleStatuses.Draft,
            EvaluationCycleLifecycleStatuses.Open,
            EvaluationCycleLifecycleStatuses.Submitted,
            EvaluationCycleLifecycleStatuses.UnderReview,
            EvaluationCycleLifecycleStatuses.Calibrating,
            EvaluationCycleLifecycleStatuses.Appealed,
            EvaluationCycleLifecycleStatuses.Finalized,
            EvaluationCycleLifecycleStatuses.Superseded,
            EvaluationCycleLifecycleStatuses.Cancelled
        };

        private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
        {
            [EvaluationCycleLifecycleStatuses.Draft] =
            [
                EvaluationCycleLifecycleStatuses.Open,
                EvaluationCycleLifecycleStatuses.Cancelled
            ],
            [EvaluationCycleLifecycleStatuses.Open] =
            [
                EvaluationCycleLifecycleStatuses.Submitted,
                EvaluationCycleLifecycleStatuses.UnderReview,
                EvaluationCycleLifecycleStatuses.Cancelled
            ],
            [EvaluationCycleLifecycleStatuses.Submitted] =
            [
                EvaluationCycleLifecycleStatuses.Open,
                EvaluationCycleLifecycleStatuses.UnderReview,
                EvaluationCycleLifecycleStatuses.Cancelled
            ],
            [EvaluationCycleLifecycleStatuses.UnderReview] =
            [
                EvaluationCycleLifecycleStatuses.Submitted,
                EvaluationCycleLifecycleStatuses.Calibrating,
                EvaluationCycleLifecycleStatuses.Appealed,
                EvaluationCycleLifecycleStatuses.Cancelled
            ],
            [EvaluationCycleLifecycleStatuses.Calibrating] =
            [
                EvaluationCycleLifecycleStatuses.UnderReview,
                EvaluationCycleLifecycleStatuses.Appealed,
                EvaluationCycleLifecycleStatuses.Cancelled
            ],
            [EvaluationCycleLifecycleStatuses.Appealed] =
            [
                EvaluationCycleLifecycleStatuses.UnderReview,
                EvaluationCycleLifecycleStatuses.Calibrating,
                EvaluationCycleLifecycleStatuses.Cancelled
            ],
            [EvaluationCycleLifecycleStatuses.Finalized] =
            [
                EvaluationCycleLifecycleStatuses.Superseded
            ],
            [EvaluationCycleLifecycleStatuses.Superseded] = [],
            [EvaluationCycleLifecycleStatuses.Cancelled] = []
        };

        public static bool IsDefined(string? status)
            => !string.IsNullOrWhiteSpace(status) && All.Contains(status.Trim(), StringComparer.Ordinal);

        public static string Resolve(string? lifecycleStatus, string? legacyStatus)
        {
            if (IsDefined(lifecycleStatus))
                return lifecycleStatus!.Trim();

            if (string.Equals(legacyStatus, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                return EvaluationCycleLifecycleStatuses.Open;
            if (string.Equals(legacyStatus, EvaluationCycleStatuses.Closed, StringComparison.Ordinal))
                return EvaluationCycleLifecycleStatuses.Finalized;
            return EvaluationCycleLifecycleStatuses.Draft;
        }

        public static string Resolve(EvaluationCycle cycle)
        {
            ArgumentNullException.ThrowIfNull(cycle);
            return Resolve(cycle.LifecycleStatus, cycle.Status);
        }

        public static bool IsActiveLifecycle(string? lifecycleStatus)
            => lifecycleStatus is EvaluationCycleLifecycleStatuses.Open
                or EvaluationCycleLifecycleStatuses.Submitted
                or EvaluationCycleLifecycleStatuses.UnderReview
                or EvaluationCycleLifecycleStatuses.Calibrating
                or EvaluationCycleLifecycleStatuses.Appealed;

        public static bool IsTerminal(string? lifecycleStatus)
            => lifecycleStatus is EvaluationCycleLifecycleStatuses.Finalized
                or EvaluationCycleLifecycleStatuses.Superseded
                or EvaluationCycleLifecycleStatuses.Cancelled;

        public static bool CanFinalizeFrom(string? lifecycleStatus)
            => IsActiveLifecycle(lifecycleStatus);

        public static IReadOnlyList<string> AllowedNext(string? fromLifecycleStatus)
        {
            var from = IsDefined(fromLifecycleStatus) ? fromLifecycleStatus!.Trim() : EvaluationCycleLifecycleStatuses.Draft;
            return Allowed.TryGetValue(from, out var next) ? next : Array.Empty<string>();
        }

        public static bool IsAllowed(string? fromLifecycleStatus, string? toLifecycleStatus)
        {
            if (!IsDefined(toLifecycleStatus))
                return false;
            var to = toLifecycleStatus!.Trim();
            if (string.Equals(to, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal))
                return CanFinalizeFrom(fromLifecycleStatus);
            return AllowedNext(fromLifecycleStatus).Contains(to, StringComparer.Ordinal);
        }

        public static void EnsureAllowed(string fromLifecycleStatus, string toLifecycleStatus)
        {
            if (!IsDefined(toLifecycleStatus))
                throw new InvalidOperationException(EvaluationCycleLifecycleService.InvalidLifecycleMessage);
            if (string.Equals(fromLifecycleStatus, toLifecycleStatus, StringComparison.Ordinal))
                throw new InvalidOperationException(EvaluationCycleLifecycleService.SameLifecycleMessage);
            if (string.Equals(toLifecycleStatus, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal))
            {
                if (!CanFinalizeFrom(fromLifecycleStatus))
                    throw new InvalidOperationException(EvaluationCycleLifecycleService.IllegalTransitionMessage);
                return;
            }

            if (!AllowedNext(fromLifecycleStatus).Contains(toLifecycleStatus, StringComparer.Ordinal))
                throw new InvalidOperationException(EvaluationCycleLifecycleService.IllegalTransitionMessage);
        }

        public static string LegacyStatus(string lifecycleStatus) => lifecycleStatus switch
        {
            EvaluationCycleLifecycleStatuses.Draft => EvaluationCycleStatuses.Planned,
            EvaluationCycleLifecycleStatuses.Open
                or EvaluationCycleLifecycleStatuses.Submitted
                or EvaluationCycleLifecycleStatuses.UnderReview
                or EvaluationCycleLifecycleStatuses.Calibrating
                or EvaluationCycleLifecycleStatuses.Appealed => EvaluationCycleStatuses.Active,
            EvaluationCycleLifecycleStatuses.Finalized
                or EvaluationCycleLifecycleStatuses.Superseded
                or EvaluationCycleLifecycleStatuses.Cancelled => EvaluationCycleStatuses.Closed,
            _ => EvaluationCycleStatuses.Planned
        };

        public static bool LegacyIsActive(string lifecycleStatus)
            => lifecycleStatus is not EvaluationCycleLifecycleStatuses.Finalized
                and not EvaluationCycleLifecycleStatuses.Superseded
                and not EvaluationCycleLifecycleStatuses.Cancelled;

        public static string Persian(string? lifecycleStatus) => lifecycleStatus switch
        {
            EvaluationCycleLifecycleStatuses.Draft => "پیش‌نویس",
            EvaluationCycleLifecycleStatuses.Open => "باز",
            EvaluationCycleLifecycleStatuses.Submitted => "ارسال‌شده",
            EvaluationCycleLifecycleStatuses.UnderReview => "در حال بررسی",
            EvaluationCycleLifecycleStatuses.Calibrating => "کالیبراسیون",
            EvaluationCycleLifecycleStatuses.Appealed => "اعتراض",
            EvaluationCycleLifecycleStatuses.Finalized => "نهایی‌شده",
            EvaluationCycleLifecycleStatuses.Superseded => "جایگزین‌شده",
            EvaluationCycleLifecycleStatuses.Cancelled => "لغوشده",
            _ => string.IsNullOrWhiteSpace(lifecycleStatus) ? EvaluationCycleUiLabels.Unassigned : lifecycleStatus
        };
    }
}
