using System;

namespace HR.Data.Entities
{
    public static class CompensationRuleTypes
    {
        public const string BaseSalaryByPosition = "BaseSalaryByPosition";
        public const string ResponsibilityAllowance = "ResponsibilityAllowance";
        public const string TenureBonus = "TenureBonus";
        public const string PerformanceMultiplier = "PerformanceMultiplier";
        public const string EducationAllowance = "EducationAllowance";
        public const string HousingOrTransportAllowance = "HousingOrTransportAllowance";
        public const string CustomFormula = "CustomFormula";

        public static readonly string[] All =
        {
            BaseSalaryByPosition,
            ResponsibilityAllowance,
            TenureBonus,
            PerformanceMultiplier,
            EducationAllowance,
            HousingOrTransportAllowance,
            CustomFormula
        };

        public static bool IsDefined(string? value)
            => value is BaseSalaryByPosition or ResponsibilityAllowance or TenureBonus
                or PerformanceMultiplier or EducationAllowance or HousingOrTransportAllowance
                or CustomFormula;
    }

    public static class CompensationCalculationModes
    {
        public const string FixedAmount = "FixedAmount";
        public const string PercentageOfBase = "PercentageOfBase";
        public const string Multiplier = "Multiplier";
        public const string Tiered = "Tiered";

        public static readonly string[] All =
        {
            FixedAmount,
            PercentageOfBase,
            Multiplier,
            Tiered
        };

        public static bool IsDefined(string? value)
            => value is FixedAmount or PercentageOfBase or Multiplier or Tiered;
    }

    public static class CompensationTriggerReasons
    {
        public const string NewPositionAssignment = "انتصاب سمت جدید";
        public const string PositionCleared = "خروج از جایگاه سازمانی";
        public const string PositionUpdated = "به‌روزرسانی جایگاه سازمانی";
        public const string JobProfileAssigned = "انتصاب شناسنامه شغل";
        public const string JobProfileUpdated = "به‌روزرسانی شناسنامه شغل";
        public const string ConditionChanged = "تغییر وضعیت/شرایط";
        public const string PolicyUpdated = "به‌روزرسانی قوانین شرکت";
        public const string ManualReevaluation = "اعمال مجدد قوانین شرکت";
        public const string Simulation = "شبیه‌سازی محاسبه";
    }

    public static class CompensationEmploymentStatuses
    {
        public const string Active = "Active";
        public const string Ended = "Ended";

        public static bool IsDefined(string? value)
            => value is Active or Ended;
    }

    public static class CompensationElementCodes
    {
        public const string BaseSalary = "BaseSalary";
        public const string Responsibility = "Responsibility";
        public const string Tenure = "Tenure";
        public const string Performance = "Performance";
        public const string Education = "Education";
        public const string Housing = "Housing";
        public const string Transport = "Transport";
        public const string Custom = "Custom";
    }

    /// <summary>
    /// سیاست‌ها و قوانین محاسبه حقوق و مزایا.
    /// </summary>
    public class CompensationPolicyRule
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
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        public JobProfile? FilterJobProfile { get; set; }
        public Department? FilterDepartment { get; set; }
    }

    /// <summary>
    /// خلاصه فعال حقوق و مزایای محاسبه‌شده برای یک کارمند.
    /// </summary>
    public class EmployeeCompensationSnapshot
    {
        public Guid EmployeeId { get; set; }
        public decimal BaseSalary { get; set; }
        public decimal TotalPackage { get; set; }
        public decimal PreviousTotal { get; set; }
        public string BreakdownJson { get; set; } = "[]";
        public string StateFingerprint { get; set; } = string.Empty;
        public string LastTriggerReason { get; set; } = string.Empty;
        public DateTime CalculatedAt { get; set; }
        public string? CalculatedBy { get; set; }

        public Employee Employee { get; set; } = null!;
    }

    /// <summary>
    /// تاریخچه محاسبات و تغییرات خودکار حقوق و مزایا.
    /// </summary>
    public class CompensationAdjustmentLog
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public string TriggerReason { get; set; } = string.Empty;
        public decimal PreviousTotal { get; set; }
        public decimal NewTotal { get; set; }
        public decimal Delta { get; set; }
        public decimal PreviousSalary { get; set; }
        public decimal NewSalary { get; set; }
        public string PreviousBreakdownJson { get; set; } = "[]";
        public string NewBreakdownJson { get; set; } = "[]";
        public string? Explanation { get; set; }
        public DateTime OccurredAt { get; set; }
        public string Actor { get; set; } = string.Empty;

        public Employee Employee { get; set; } = null!;
    }
}
