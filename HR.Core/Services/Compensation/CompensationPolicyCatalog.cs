using HR.Data.Entities;

namespace HR.Services.Compensation
{
    /// <summary>
    /// قوانین پیش‌فرض شرکت تا موتور بلافاصله پس از نصب قابل استفاده باشد.
    /// </summary>
    public static class CompensationPolicyCatalog
    {
        public static readonly Guid BaseSalaryRuleId = Guid.Parse("c0a1e001-1111-4a01-9c01-000000000001");
        public static readonly Guid ResponsibilityRuleId = Guid.Parse("c0a1e001-1111-4a01-9c01-000000000002");
        public static readonly Guid TenureRuleId = Guid.Parse("c0a1e001-1111-4a01-9c01-000000000003");
        public static readonly Guid PerformanceRuleId = Guid.Parse("c0a1e001-1111-4a01-9c01-000000000004");
        public static readonly Guid EducationRuleId = Guid.Parse("c0a1e001-1111-4a01-9c01-000000000005");
        public static readonly Guid HousingRuleId = Guid.Parse("c0a1e001-1111-4a01-9c01-000000000006");
        public static readonly Guid TransportRuleId = Guid.Parse("c0a1e001-1111-4a01-9c01-000000000007");

        public static IReadOnlyList<CompensationPolicyRule> CreateDefaultRules(DateTime utcNow)
        {
            var from = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return new[]
            {
                Rule(BaseSalaryRuleId, "حقوق پایه بر اساس سطح شغل", CompensationRuleTypes.BaseSalaryByPosition,
                    CompensationCalculationModes.Tiered, CompensationElementCodes.BaseSalary, "حقوق پایه",
                    10, from, utcNow,
                    tiers: """[{"min":1,"max":2,"amount":70000000},{"min":3,"max":4,"amount":95000000},{"min":5,"max":6,"amount":130000000},{"min":7,"max":8,"amount":180000000},{"min":9,"max":10,"amount":240000000}]""",
                    description: "حقوق پایه ماهانه بر اساس سطح شناسنامه شغل."),
                Rule(ResponsibilityRuleId, "حق مسئولیت مشاغل مدیریتی", CompensationRuleTypes.ResponsibilityAllowance,
                    CompensationCalculationModes.PercentageOfBase, CompensationElementCodes.Responsibility, "حق سمت / مسئولیت",
                    20, from, utcNow, percentage: 15m, jobFamily: JobFamilies.Management,
                    description: "پانزده درصد حقوق پایه برای خانواده شغلی مدیریتی."),
                Rule(TenureRuleId, "پایه سنوات سالانه", CompensationRuleTypes.TenureBonus,
                    CompensationCalculationModes.FixedAmount, CompensationElementCodes.Tenure, "پایه سنوات",
                    30, from, utcNow, amount: 2000000m,
                    description: "دو میلیون ریال به ازای هر سال سابقه از تاریخ شروع همکاری."),
                Rule(PerformanceRuleId, "فوق‌العاده عملکرد", CompensationRuleTypes.PerformanceMultiplier,
                    CompensationCalculationModes.Tiered, CompensationElementCodes.Performance, "فوق‌العاده عملکرد",
                    40, from, utcNow,
                    tiers: """[{"min":0,"max":59.99,"percentage":0},{"min":60,"max":79.99,"percentage":5},{"min":80,"max":100,"percentage":10}]""",
                    description: "درصد از پایه بر اساس آخرین امتیاز ارزیابی."),
                Rule(EducationRuleId, "فوق‌العاده مدرک تحصیلی", CompensationRuleTypes.EducationAllowance,
                    CompensationCalculationModes.Tiered, CompensationElementCodes.Education, "فوق‌العاده مدرک",
                    50, from, utcNow,
                    tiers: """[{"min":4,"max":4,"percentage":5},{"min":5,"max":5,"percentage":10},{"min":6,"max":6,"percentage":15}]""",
                    description: "کارشناسی ۵٪، کارشناسی ارشد ۱۰٪، دکتری ۱۵٪ حقوق پایه."),
                Rule(HousingRuleId, "حق مسکن", CompensationRuleTypes.HousingOrTransportAllowance,
                    CompensationCalculationModes.FixedAmount, CompensationElementCodes.Housing, "حق مسکن",
                    60, from, utcNow, amount: 9000000m,
                    description: "مبلغ ثابت ماهانه حق مسکن."),
                Rule(TransportRuleId, "حق ایاب و ذهاب", CompensationRuleTypes.HousingOrTransportAllowance,
                    CompensationCalculationModes.FixedAmount, CompensationElementCodes.Transport, "حق ایاب و ذهاب",
                    70, from, utcNow, amount: 4000000m,
                    description: "مبلغ ثابت ماهانه ایاب و ذهاب.")
            };
        }

        private static CompensationPolicyRule Rule(
            Guid id,
            string name,
            string type,
            string mode,
            string elementCode,
            string elementTitle,
            int priority,
            DateTime from,
            DateTime utcNow,
            decimal amount = 0m,
            decimal percentage = 0m,
            string? tiers = null,
            string? jobFamily = null,
            string? description = null)
            => new()
            {
                Id = id,
                Name = name,
                RuleType = type,
                CalculationMode = mode,
                ElementCode = elementCode,
                ElementTitle = elementTitle,
                Amount = amount,
                Percentage = percentage,
                Multiplier = 1m,
                TiersJson = tiers,
                FilterJobFamily = jobFamily,
                Priority = priority,
                IsActive = true,
                EffectiveFrom = from,
                Description = description,
                CreatedAt = utcNow,
                CreatedBy = "سامانه"
            };
    }
}
