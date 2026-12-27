using HR.Data.Entities;

namespace HR.Services.Compensation
{
    public sealed class ShadowPayScenarioDraft
    {
        public string? Code { get; set; }
        public string Title { get; set; } = string.Empty;
        public Guid? EvaluationCycleId { get; set; }
        public short? TargetDepartmentId { get; set; }
        public DateTime? AsOfDateUtc { get; set; }
        public decimal? BudgetCap { get; set; }
    }

    public sealed class ShadowPayScenarioRecord
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? PolicyFingerprint { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string? EvaluationCycleTitle { get; set; }
        public short? TargetDepartmentId { get; set; }
        public string? TargetDepartmentTitle { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime AsOfDateUtc { get; set; }
        public decimal? BudgetCap { get; set; }
        public int PublishedAggregateCount { get; set; }
        public int LatestAttemptCount { get; set; }
        public int NoScoreCount { get; set; }
        public int EmployeeCount { get; set; }
        public decimal TotalCurrentSalary { get; set; }
        public decimal TotalSimulated { get; set; }
        public decimal TotalDelta { get; set; }
        public decimal? BudgetVariance { get; set; }
        public bool? IsOverBudget { get; set; }
        public string BudgetStatusLabel { get; set; } = string.Empty;
        public string ScoreSourceSummaryLabel { get; set; } = string.Empty;
        public IReadOnlyList<ShadowPayScenarioEmployeeRecord> Employees { get; set; } =
            Array.Empty<ShadowPayScenarioEmployeeRecord>();
    }

    public sealed class ShadowPayScenarioEmployeeRecord
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public double? InputScore { get; set; }
        public string? InputScoreSource { get; set; }
        public string InputScoreSourceLabel { get; set; } = string.Empty;
        public string InputScoreLabel { get; set; } = string.Empty;
        public decimal CurrentSalary { get; set; }
        public string CurrentSalarySource { get; set; } = string.Empty;
        public string CurrentSalarySourceLabel { get; set; } = string.Empty;
        public decimal SimulatedTotal { get; set; }
        public decimal Delta { get; set; }
        public string CurrentSalaryLabel { get; set; } = string.Empty;
        public string SimulatedTotalLabel { get; set; } = string.Empty;
        public string DeltaLabel { get; set; } = string.Empty;
        public IReadOnlyList<ShadowPayBreakdownLine> Lines { get; set; } = Array.Empty<ShadowPayBreakdownLine>();
    }

    public sealed class ShadowPayBreakdownLine
    {
        public string ElementCode { get; set; } = string.Empty;
        public string ElementTitle { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string AmountLabel { get; set; } = string.Empty;
        public string RuleName { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
    }

    public sealed class ShadowPayScenarioSummary
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? PolicyFingerprint { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string? EvaluationCycleTitle { get; set; }
        public short? TargetDepartmentId { get; set; }
        public string? TargetDepartmentTitle { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public int EmployeeCount { get; set; }
        public decimal TotalCurrentSalary { get; set; }
        public decimal TotalSimulated { get; set; }
        public decimal TotalDelta { get; set; }
        public decimal? BudgetCap { get; set; }
        public string DisplayLabel { get; set; } = string.Empty;
        public string TotalsLabel { get; set; } = string.Empty;
    }

    public sealed class ShadowPayScenarioComparison
    {
        public Guid BaseScenarioId { get; set; }
        public Guid CompareScenarioId { get; set; }
        public string BaseTitle { get; set; } = string.Empty;
        public string CompareTitle { get; set; } = string.Empty;
        public int BaseEmployeeCount { get; set; }
        public int CompareEmployeeCount { get; set; }
        public int EmployeeCountDelta { get; set; }
        public decimal BaseTotalCurrentSalary { get; set; }
        public decimal CompareTotalCurrentSalary { get; set; }
        public decimal BaseTotalSimulated { get; set; }
        public decimal CompareTotalSimulated { get; set; }
        public decimal SimulatedTotalDelta { get; set; }
        public decimal BaseTotalDelta { get; set; }
        public decimal CompareTotalDelta { get; set; }
        public decimal TotalDeltaDifference { get; set; }
        public string SummaryLabel { get; set; } = string.Empty;
        public IReadOnlyList<ShadowPayEmployeeComparison> Employees { get; set; } =
            Array.Empty<ShadowPayEmployeeComparison>();
    }

    public sealed class ShadowPayEmployeeComparison
    {
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public decimal? BaseDelta { get; set; }
        public decimal? CompareDelta { get; set; }
        public decimal DeltaDifference { get; set; }
        public string? BaseInputScoreSource { get; set; }
        public string? CompareInputScoreSource { get; set; }
        public string BaseInputScoreSourceLabel { get; set; } = string.Empty;
        public string CompareInputScoreSourceLabel { get; set; } = string.Empty;
        public string DeltaDifferenceLabel { get; set; } = string.Empty;
    }

    public sealed class ShadowPayLookups
    {
        public IReadOnlyList<ShadowPayCycleOption> Cycles { get; set; } = Array.Empty<ShadowPayCycleOption>();
        public IReadOnlyList<ShadowPayDepartmentOption> Departments { get; set; } =
            Array.Empty<ShadowPayDepartmentOption>();
        public IReadOnlyList<ShadowPayScenarioSummary> Scenarios { get; set; } =
            Array.Empty<ShadowPayScenarioSummary>();
        public bool CanRun { get; set; }
    }

    public sealed class ShadowPayCycleOption
    {
        public Guid Id { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    public sealed class ShadowPayDepartmentOption
    {
        public short Id { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    public static class ShadowPaySimulationLabels
    {
        public const string PublishedAggregate = "تجمیع منتشرشده";
        public const string LatestAttempt = "آخرین ارزیابی";
        public const string NoScore = "بدون نمره";
        public const string SnapshotBaseline = "بسته فعلی تصویر حقوق";
        public const string SupplementBaseline = "حقوق ثبت‌شده پرونده";
        public const string AllCycles = "همه چرخه‌ها";
        public const string AllDepartments = "همه دپارتمان‌ها";
        public const string NoBudgetCap = "سقف بودجه تعیین نشده است.";
        public const string UnderBudget = "مجموع تغییر شبیه‌سازی‌شده زیر سقف بودجه است.";
        public const string OverBudget = "مجموع تغییر شبیه‌سازی‌شده از سقف بودجه بیشتر است.";
        public const string OnBudget = "مجموع تغییر شبیه‌سازی‌شده برابر سقف بودجه است.";

        public static string InputScoreSource(string? source) => source switch
        {
            ShadowPayInputScoreSources.PublishedAggregate => PublishedAggregate,
            ShadowPayInputScoreSources.LatestAttempt => LatestAttempt,
            _ => NoScore
        };

        public static string CurrentSalarySource(string? source) => source switch
        {
            ShadowPayCurrentSalarySources.SnapshotTotalPackage => SnapshotBaseline,
            _ => SupplementBaseline
        };

        public static string BudgetStatus(decimal? budgetCap, decimal totalDelta)
        {
            if (budgetCap is not decimal cap)
                return NoBudgetCap;
            if (totalDelta > cap)
                return OverBudget;
            if (totalDelta < cap)
                return UnderBudget;
            return OnBudget;
        }
    }

    public static class ShadowPayCurrentSalarySources
    {
        public const string SnapshotTotalPackage = "SnapshotTotalPackage";
        public const string SupplementSalary = "SupplementSalary";
    }
}
