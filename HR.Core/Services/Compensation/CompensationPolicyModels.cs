using System.Globalization;
using HR.Data.Entities;

namespace HR.Services.Compensation
{
    public sealed class CompensationEmployeeState
    {
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public string PositionTitle { get; set; } = string.Empty;
        public Guid? OrgPositionId { get; set; }
        public Guid? JobProfileId { get; set; }
        public string? JobProfileTitle { get; set; }
        public string? JobFamily { get; set; }
        public string? CareerTrack { get; set; }
        public int Grade { get; set; }
        public short? DepartmentId { get; set; }
        public byte? CooperationTypeId { get; set; }
        public string EmploymentStatus { get; set; } = CompensationEmploymentStatuses.Active;
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int TenureYears { get; set; }
        public byte EducationDegreeId { get; set; }
        public string? EducationDegreeTitle { get; set; }
        public decimal EvaluationScore { get; set; }
        public decimal CurrentSalary { get; set; }
        public decimal CurrentBaseSalary { get; set; }
        public decimal CurrentTotalPackage { get; set; }
    }

    public sealed class CompensationLineItem
    {
        public string ElementCode { get; set; } = string.Empty;
        public string ElementTitle { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public Guid? RuleId { get; set; }
        public string RuleName { get; set; } = string.Empty;
        public string RuleType { get; set; } = string.Empty;
        public string CalculationMode { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
        public bool IsDeduction { get; set; }
    }

    public sealed class CompensationCalculationResult
    {
        public Guid EmployeeId { get; set; }
        public decimal BaseSalary { get; set; }
        public decimal TotalPackage { get; set; }
        public decimal PreviousTotal { get; set; }
        public decimal Delta { get; set; }
        public IReadOnlyList<CompensationLineItem> Lines { get; set; } = Array.Empty<CompensationLineItem>();
        public string BreakdownText { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
    }

    public sealed class CompensationPolicyRuleRecord
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string RuleType { get; set; } = CompensationRuleTypes.BaseSalaryByPosition;
        public string CalculationMode { get; set; } = CompensationCalculationModes.FixedAmount;
        public string ElementCode { get; set; } = CompensationElementCodes.BaseSalary;
        public string ElementTitle { get; set; } = "حقوق پایه";
        public decimal Amount { get; set; }
        public decimal Percentage { get; set; }
        public decimal Multiplier { get; set; } = 1m;
        public string? TiersJson { get; set; }
        public string? Formula { get; set; }
        public Guid? FilterJobProfileId { get; set; }
        public short? FilterDepartmentId { get; set; }
        public int? FilterMinGrade { get; set; }
        public int? FilterMaxGrade { get; set; }
        public byte? FilterCooperationTypeId { get; set; }
        public string? FilterEmploymentStatus { get; set; }
        public string? FilterJobFamily { get; set; }
        public string? FilterPositionTitleContains { get; set; }
        public int Priority { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime EffectiveFrom { get; set; }
        public DateTime? EffectiveTo { get; set; }
        public string? Description { get; set; }
    }

    public sealed class CompensationAdjustmentLogRecord
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public string TriggerReason { get; set; } = string.Empty;
        public decimal PreviousTotal { get; set; }
        public decimal NewTotal { get; set; }
        public decimal Delta { get; set; }
        public string NewBreakdownJson { get; set; } = "[]";
        public string? Explanation { get; set; }
        public DateTime OccurredAt { get; set; }
        public string Actor { get; set; } = string.Empty;
    }

    public sealed class CompensationTier
    {
        public decimal Min { get; set; }
        public decimal? Max { get; set; }
        public decimal Amount { get; set; }
        public decimal Percentage { get; set; }
        public decimal Multiplier { get; set; } = 1m;
    }

    public static class CompensationUiLabels
    {
        public static string RuleType(string? value) => value switch
        {
            CompensationRuleTypes.BaseSalaryByPosition => "حقوق پایه بر اساس سمت",
            CompensationRuleTypes.ResponsibilityAllowance => "حق سمت / مسئولیت",
            CompensationRuleTypes.TenureBonus => "پایه سنوات",
            CompensationRuleTypes.PerformanceMultiplier => "فوق‌العاده عملکرد",
            CompensationRuleTypes.EducationAllowance => "فوق‌العاده مدرک تحصیلی",
            CompensationRuleTypes.HousingOrTransportAllowance => "حق مسکن یا ایاب‌وذهاب",
            CompensationRuleTypes.CustomFormula => "فرمول سفارشی",
            _ => string.IsNullOrWhiteSpace(value) ? "—" : value
        };

        public static string CalculationMode(string? value) => value switch
        {
            CompensationCalculationModes.FixedAmount => "مبلغ ثابت",
            CompensationCalculationModes.PercentageOfBase => "درصد از پایه",
            CompensationCalculationModes.Multiplier => "ضریب",
            CompensationCalculationModes.Tiered => "پلکانی",
            _ => string.IsNullOrWhiteSpace(value) ? "—" : value
        };

        public static string Money(decimal value)
            => value.ToString("#,0", CultureInfo.InvariantCulture) + " ریال";
    }
}
