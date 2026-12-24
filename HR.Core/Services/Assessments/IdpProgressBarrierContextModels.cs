using HR.Data.Entities;
using HR.Services.Auth;

namespace HR.Services.Assessments
{
    public static class IdpProgressBarrierLabels
    {
        public const string ContextOnly =
            "این بخش فقط زمینه است و روی نمره، جایگاه نه‌خانه‌ای، آمادگی، ارتقا یا پیشنهاد اثر ندارد.";
        public const string SelectPlanOrEmployee = "یک برنامه یا کارمند را انتخاب کنید.";
        public const string PlanBelongsToEarlierCycle =
            "این برنامه متعلق به چرخه قبلی است و فقط زمینه چرخه بعد است.";
        public const string PlanHasNoCycle = "برای این برنامه چرخه‌ای ثبت نشده است.";
        public const string NoNextCycle = "چرخه بعدی پس از پایان چرخه این برنامه یافت نشد.";
        public const string PlanCycleEndUnknown = "تاریخ پایان چرخه این برنامه نامشخص است.";
        public const string NoPlanSelected = "برنامه‌ای انتخاب نشده است.";
        public const string NoActionRecorded = "اقدامی ثبت نشده است.";
        public const string NoCountingAction = "اقدام قابل شمارشی ثبت نشده است.";
        public const string DueDateUnknown = "تاریخ سررسید نامشخص";
        public const string OverdueOpen = "اقدام باز با سررسید گذشته";
        public const string OnTimeOpen = "اقدام باز در مهلت";
        public const string NoBarrierRecorded = "مانعی ثبت نشده است.";
        public const string NoBarrierForPlanCycle = "برای چرخه این برنامه مانعی ثبت نشده است.";
        public const string CycleUnknown = "نامشخص";
        public const string BarrierInPlanCycle = "مانع چرخه همین برنامه";
        public const string BarrierWithoutCycle = "مانع بدون چرخه";
        public const string BarrierOtherCycle = "مانع چرخه دیگر";
        public const string BarrierPlanCycleRelationUnknown =
            "ارتباط این مانع با چرخه برنامه نامشخص است";
        public const string BarriersHidden =
            "نمایش موانع برای این حساب در صفحه شواهد و موانع امروز ممکن نیست.";
        public const string PlanCycleUnknownForBarriers =
            "چرخه برنامه نامشخص است؛ موانع ثبت‌شده این کارمند نمایش داده می‌شود.";
        public const string NoPlanSelectedForBarriers =
            "برنامه‌ای انتخاب نشده است؛ موانع ثبت‌شده این کارمند نمایش داده می‌شود.";
        public const string LoadingKeep = "در حال به‌روزرسانی زمینه برنامه و موانع...";
        public const string LoadFailed = "بارگذاری زمینه برنامه و موانع انجام نشد.";
        public const string Resolved = "برطرف‌شده";
        public const string StillOpen = "فعال";

        public static string CountingSummary(int completed, int counting)
            => CareerDevelopmentUiLabels.ToPersianDigits(completed)
                + " از "
                + CareerDevelopmentUiLabels.ToPersianDigits(counting)
                + " اقدام تکمیل‌شده";

        public static string CancelledSummary(int cancelled)
            => CareerDevelopmentUiLabels.ToPersianDigits(cancelled) + " اقدام لغوشده";

        public static string OverdueSummary(int overdue)
            => CareerDevelopmentUiLabels.ToPersianDigits(overdue) + " " + OverdueOpen;

        public static string UnknownDueSummary(int unknownDue)
            => CareerDevelopmentUiLabels.ToPersianDigits(unknownDue) + " اقدام باز با " + DueDateUnknown;

        public static string Severity(int severity)
            => "شدت " + CareerDevelopmentUiLabels.ToPersianDigits(severity) + " از ۵";

        public static string OtherCycleBarriersExist(int count)
            => CareerDevelopmentUiLabels.ToPersianDigits(count)
                + " مانع در چرخه‌های دیگر ثبت شده است.";
    }

    public sealed class IdpProgressActionInput
    {
        public string Status { get; init; } = IdpActionStatuses.Planned;
        public DateTime? DueDate { get; init; }
    }

    public sealed class IdpProgressBarrierCycleInput
    {
        public Guid Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public DateTime StartDate { get; init; }
        public DateTime EndDate { get; init; }
    }

    public sealed class IdpProgressBarrierFactorInput
    {
        public int Id { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public string? EvaluationCycleTitle { get; init; }
        public string Category { get; init; } = string.Empty;
        public int Severity { get; init; }
        public string Description { get; init; } = string.Empty;
        public DateTime RecordedAt { get; init; }
        public DateTime? ResolvedAt { get; init; }
    }

    public sealed class IdpProgressBarrierBuildRequest
    {
        public int? PlanId { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string? PlanStatus { get; init; }
        public Guid? PlanCycleId { get; init; }
        public string? PlanCycleTitle { get; init; }
        public DateTime? PlanCycleEndDate { get; init; }
        public IReadOnlyList<IdpProgressActionInput> Actions { get; init; } = Array.Empty<IdpProgressActionInput>();
        public IReadOnlyList<IdpProgressBarrierCycleInput> Cycles { get; init; } = Array.Empty<IdpProgressBarrierCycleInput>();
        public IReadOnlyList<IdpProgressBarrierFactorInput> Barriers { get; init; } = Array.Empty<IdpProgressBarrierFactorInput>();
        public bool CanViewBarriers { get; init; }
        public DateTime Today { get; init; }
    }

    public sealed class IdpProgressActionDueRow
    {
        public string StatusLabel { get; init; } = string.Empty;
        public string DueLabel { get; init; } = string.Empty;
    }

    public sealed class IdpBarrierContextRow
    {
        public int Id { get; init; }
        public string CategoryLabel { get; init; } = string.Empty;
        public string SeverityText { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string RecordedAtLabel { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public bool IsResolved { get; init; }
        public string CycleLabel { get; init; } = IdpProgressBarrierLabels.CycleUnknown;
        public string CycleScopeLabel { get; init; } = string.Empty;
    }

    public sealed class IdpProgressBarrierContextSnapshot
    {
        public int? PlanId { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string ContextOnlyLabel { get; init; } = IdpProgressBarrierLabels.ContextOnly;
        public string PlanStatusLabel { get; init; } = CareerDevelopmentUiLabels.Unassigned;
        public string PlanCycleLabel { get; init; } = IdpProgressBarrierLabels.CycleUnknown;
        public string NextCycleLabel { get; init; } = IdpProgressBarrierLabels.CycleUnknown;
        public string CycleContextLabel { get; init; } = string.Empty;
        public bool HasPlan { get; init; }
        public bool PlanHasCycle { get; init; }
        public bool HasNextCycle { get; init; }
        public Guid? NextCycleId { get; init; }
        public int CountingActionCount { get; init; }
        public int CompletedActionCount { get; init; }
        public int CancelledActionCount { get; init; }
        public int OverdueOpenActionCount { get; init; }
        public int UnknownDueOpenActionCount { get; init; }
        public string ProgressSummaryLabel { get; init; } = IdpProgressBarrierLabels.NoActionRecorded;
        public string CancelledSummaryLabel { get; init; } = string.Empty;
        public string OverdueSummaryLabel { get; init; } = string.Empty;
        public string UnknownDueSummaryLabel { get; init; } = string.Empty;
        public IReadOnlyList<IdpProgressActionDueRow> OpenActionDueRows { get; init; } = Array.Empty<IdpProgressActionDueRow>();
        public bool CanViewBarriers { get; init; }
        public string BarrierSectionLabel { get; init; } = string.Empty;
        public string BarrierEmptyLabel { get; init; } = string.Empty;
        public IReadOnlyList<IdpBarrierContextRow> Barriers { get; init; } = Array.Empty<IdpBarrierContextRow>();
    }

    public static class IdpProgressBarrierContext
    {
        public static bool CanViewBarriersToday
            => PermissionRuntime.Has(PermissionKeys.AssessmentsRead);

        public static IdpProgressBarrierCycleInput? FindNextCycle(
            DateTime planCycleEndDate,
            IReadOnlyList<IdpProgressBarrierCycleInput> cycles)
        {
            return cycles
                .Where(item => item.StartDate > planCycleEndDate)
                .OrderBy(item => item.StartDate)
                .ThenBy(item => item.EndDate)
                .ThenBy(item => item.Id)
                .FirstOrDefault();
        }

        public static IdpProgressBarrierContextSnapshot Build(IdpProgressBarrierBuildRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            var hasPlan = request.PlanId is > 0;
            var planHasCycle = hasPlan && request.PlanCycleId.HasValue;
            IdpProgressBarrierCycleInput? nextCycle = null;
            string cycleContext;
            string nextCycleLabel;
            if (!hasPlan)
            {
                cycleContext = IdpProgressBarrierLabels.NoPlanSelected;
                nextCycleLabel = IdpProgressBarrierLabels.CycleUnknown;
            }
            else if (!planHasCycle)
            {
                cycleContext = IdpProgressBarrierLabels.PlanHasNoCycle;
                nextCycleLabel = IdpProgressBarrierLabels.CycleUnknown;
            }
            else if (request.PlanCycleEndDate is not DateTime planCycleEnd)
            {
                cycleContext = IdpProgressBarrierLabels.PlanCycleEndUnknown;
                nextCycleLabel = IdpProgressBarrierLabels.CycleUnknown;
            }
            else
            {
                nextCycle = FindNextCycle(planCycleEnd, request.Cycles);
                if (nextCycle == null)
                {
                    cycleContext = IdpProgressBarrierLabels.NoNextCycle;
                    nextCycleLabel = IdpProgressBarrierLabels.NoNextCycle;
                }
                else
                {
                    cycleContext = IdpProgressBarrierLabels.PlanBelongsToEarlierCycle;
                    nextCycleLabel = string.IsNullOrWhiteSpace(nextCycle.Title)
                        ? IdpProgressBarrierLabels.CycleUnknown
                        : nextCycle.Title;
                }
            }

            var progress = BuildProgress(hasPlan, request.Actions, request.Today);
            var barriers = BuildBarriers(request, hasPlan, planHasCycle);

            return new IdpProgressBarrierContextSnapshot
            {
                PlanId = request.PlanId,
                EmployeeId = request.EmployeeId,
                EmployeeName = request.EmployeeName,
                ContextOnlyLabel = IdpProgressBarrierLabels.ContextOnly,
                PlanStatusLabel = hasPlan
                    ? CareerDevelopmentUiLabels.IdpStatus(request.PlanStatus)
                    : IdpProgressBarrierLabels.NoPlanSelected,
                PlanCycleLabel = !hasPlan || !planHasCycle
                    ? IdpProgressBarrierLabels.CycleUnknown
                    : (string.IsNullOrWhiteSpace(request.PlanCycleTitle)
                        ? IdpProgressBarrierLabels.CycleUnknown
                        : request.PlanCycleTitle),
                NextCycleLabel = nextCycleLabel,
                CycleContextLabel = cycleContext,
                HasPlan = hasPlan,
                PlanHasCycle = planHasCycle,
                HasNextCycle = nextCycle != null,
                NextCycleId = nextCycle?.Id,
                CountingActionCount = progress.Counting,
                CompletedActionCount = progress.Completed,
                CancelledActionCount = progress.Cancelled,
                OverdueOpenActionCount = progress.Overdue,
                UnknownDueOpenActionCount = progress.UnknownDue,
                ProgressSummaryLabel = progress.Summary,
                CancelledSummaryLabel = progress.CancelledLabel,
                OverdueSummaryLabel = progress.OverdueLabel,
                UnknownDueSummaryLabel = progress.UnknownDueLabel,
                OpenActionDueRows = progress.OpenRows,
                CanViewBarriers = request.CanViewBarriers,
                BarrierSectionLabel = barriers.Section,
                BarrierEmptyLabel = barriers.Empty,
                Barriers = barriers.Rows
            };
        }

        private static (
            int Counting,
            int Completed,
            int Cancelled,
            int Overdue,
            int UnknownDue,
            string Summary,
            string CancelledLabel,
            string OverdueLabel,
            string UnknownDueLabel,
            IReadOnlyList<IdpProgressActionDueRow> OpenRows) BuildProgress(
            bool hasPlan,
            IReadOnlyList<IdpProgressActionInput> actions,
            DateTime today)
        {
            if (!hasPlan)
            {
                return (0, 0, 0, 0, 0,
                    IdpProgressBarrierLabels.NoPlanSelected,
                    string.Empty, string.Empty, string.Empty,
                    Array.Empty<IdpProgressActionDueRow>());
            }

            if (actions.Count == 0)
            {
                return (0, 0, 0, 0, 0,
                    IdpProgressBarrierLabels.NoActionRecorded,
                    string.Empty, string.Empty, string.Empty,
                    Array.Empty<IdpProgressActionDueRow>());
            }

            var counting = 0;
            var completed = 0;
            var cancelled = 0;
            var overdue = 0;
            var unknownDue = 0;
            var openRows = new List<IdpProgressActionDueRow>();
            var day = today.Date;

            foreach (var action in actions)
            {
                var status = IdpActionStatuses.Normalize(action.Status);
                if (status == IdpActionStatuses.Cancelled)
                {
                    cancelled++;
                    continue;
                }

                counting++;
                if (status == IdpActionStatuses.Completed)
                {
                    completed++;
                    continue;
                }

                if (status is not (IdpActionStatuses.Planned or IdpActionStatuses.InProgress))
                    continue;

                string dueLabel;
                if (action.DueDate == null)
                {
                    unknownDue++;
                    dueLabel = IdpProgressBarrierLabels.DueDateUnknown;
                }
                else if (action.DueDate.Value.Date < day)
                {
                    overdue++;
                    dueLabel = IdpProgressBarrierLabels.OverdueOpen
                        + " · "
                        + CareerDevelopmentUiLabels.FormatDate(action.DueDate);
                }
                else
                {
                    dueLabel = IdpProgressBarrierLabels.OnTimeOpen
                        + " · "
                        + CareerDevelopmentUiLabels.FormatDate(action.DueDate);
                }

                openRows.Add(new IdpProgressActionDueRow
                {
                    StatusLabel = CareerDevelopmentUiLabels.ActionStatus(status),
                    DueLabel = dueLabel
                });
            }

            var summary = counting == 0
                ? IdpProgressBarrierLabels.NoCountingAction
                : IdpProgressBarrierLabels.CountingSummary(completed, counting);

            return (
                counting,
                completed,
                cancelled,
                overdue,
                unknownDue,
                summary,
                cancelled > 0 ? IdpProgressBarrierLabels.CancelledSummary(cancelled) : string.Empty,
                counting == 0 ? string.Empty : IdpProgressBarrierLabels.OverdueSummary(overdue),
                counting == 0 ? string.Empty : IdpProgressBarrierLabels.UnknownDueSummary(unknownDue),
                openRows);
        }

        private static (string Section, string Empty, IReadOnlyList<IdpBarrierContextRow> Rows) BuildBarriers(
            IdpProgressBarrierBuildRequest request,
            bool hasPlan,
            bool planHasCycle)
        {
            if (!request.CanViewBarriers)
            {
                return (IdpProgressBarrierLabels.BarriersHidden, string.Empty, Array.Empty<IdpBarrierContextRow>());
            }

            IEnumerable<IdpProgressBarrierFactorInput> scoped = request.Barriers;
            string section;
            if (hasPlan && planHasCycle && request.PlanCycleId is Guid planCycleId)
            {
                scoped = request.Barriers.Where(item =>
                    item.EvaluationCycleId == planCycleId || item.EvaluationCycleId == null);
                section = "موانع چرخه برنامه و موانع بدون چرخه";
            }
            else if (!hasPlan)
            {
                section = IdpProgressBarrierLabels.NoPlanSelectedForBarriers;
            }
            else
            {
                section = IdpProgressBarrierLabels.PlanCycleUnknownForBarriers;
            }

            var rows = scoped
                .OrderBy(item => item.RecordedAt)
                .ThenBy(item => item.Id)
                .Select(item => ToBarrierRow(item, request.PlanCycleId, hasPlan, planHasCycle))
                .ToList();

            string empty = string.Empty;
            if (rows.Count == 0)
            {
                if (request.Barriers.Count == 0)
                    empty = IdpProgressBarrierLabels.NoBarrierRecorded;
                else if (hasPlan && planHasCycle)
                {
                    var otherCycleCount = request.Barriers.Count(item =>
                        item.EvaluationCycleId.HasValue && item.EvaluationCycleId != request.PlanCycleId);
                    empty = IdpProgressBarrierLabels.NoBarrierForPlanCycle
                        + " "
                        + IdpProgressBarrierLabels.OtherCycleBarriersExist(otherCycleCount);
                }
                else
                    empty = IdpProgressBarrierLabels.NoBarrierRecorded;
            }

            return (section, empty, rows);
        }

        private static IdpBarrierContextRow ToBarrierRow(
            IdpProgressBarrierFactorInput item,
            Guid? planCycleId,
            bool hasPlan,
            bool planHasCycle)
        {
            var cycleKnown = item.EvaluationCycleId.HasValue;
            var cycleLabel = cycleKnown
                ? (string.IsNullOrWhiteSpace(item.EvaluationCycleTitle)
                    ? IdpProgressBarrierLabels.CycleUnknown
                    : item.EvaluationCycleTitle)
                : IdpProgressBarrierLabels.CycleUnknown;

            string scope;
            if (!hasPlan || !planHasCycle)
                scope = cycleKnown
                    ? IdpProgressBarrierLabels.BarrierPlanCycleRelationUnknown
                    : IdpProgressBarrierLabels.BarrierWithoutCycle;
            else if (!cycleKnown)
                scope = IdpProgressBarrierLabels.BarrierWithoutCycle;
            else if (item.EvaluationCycleId == planCycleId)
                scope = IdpProgressBarrierLabels.BarrierInPlanCycle;
            else
                scope = IdpProgressBarrierLabels.BarrierOtherCycle;

            var resolved = item.ResolvedAt != null;
            return new IdpBarrierContextRow
            {
                Id = item.Id,
                CategoryLabel = EvidenceExecutionUiLabels.BarrierCategory(item.Category),
                SeverityText = IdpProgressBarrierLabels.Severity(item.Severity),
                Description = item.Description,
                RecordedAtLabel = CareerDevelopmentUiLabels.FormatDate(item.RecordedAt),
                StatusLabel = resolved ? IdpProgressBarrierLabels.Resolved : IdpProgressBarrierLabels.StillOpen,
                IsResolved = resolved,
                CycleLabel = cycleLabel,
                CycleScopeLabel = scope
            };
        }
    }
}
