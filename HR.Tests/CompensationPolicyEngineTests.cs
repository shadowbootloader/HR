using HR.Data.Entities;
using HR.Services.Compensation;

namespace HR.Tests;

public class CompensationPolicyEngineTests
{
    private readonly CompensationPolicyEngine _engine = new();
    private static readonly DateTime AsOf = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FixedPercentageMultiplierAndPriority_AreDeterministic()
    {
        var state = State(grade: 4, tenure: 3, score: 85, degree: 5);
        var rules = new[]
        {
            Rule("پایه پایین", CompensationRuleTypes.BaseSalaryByPosition, CompensationCalculationModes.FixedAmount, 10, amount: 80000000m),
            Rule("پایه بالاتر", CompensationRuleTypes.BaseSalaryByPosition, CompensationCalculationModes.FixedAmount, 20, amount: 100000000m),
            Rule("مسئولیت", CompensationRuleTypes.ResponsibilityAllowance, CompensationCalculationModes.PercentageOfBase, 30, percentage: 10m),
            Rule("ضریب عملکرد", CompensationRuleTypes.PerformanceMultiplier, CompensationCalculationModes.Multiplier, 40, multiplier: 1.05m)
        };

        var result = _engine.Evaluate(state, rules, AsOf);

        Assert.Equal(100000000m, result.BaseSalary);
        Assert.Contains(result.Lines, line => line.ElementTitle == "حقوق پایه" || line.RuleName == "پایه بالاتر");
        Assert.Equal(10000000m, result.Lines.Single(line => line.RuleName == "مسئولیت").Amount);
        Assert.True(result.TotalPackage > 110000000m);
        Assert.Contains("پایه بالاتر", result.BreakdownText);
        Assert.Equal(result.TotalPackage, _engine.Evaluate(state, rules, AsOf).TotalPackage);
    }

    [Fact]
    public void InactiveFutureAndUnmatchedFilters_AreIgnored()
    {
        var state = State(grade: 2, departmentId: 7, jobFamily: JobFamilies.Technical);
        var inactive = Rule("خاموش", CompensationRuleTypes.HousingOrTransportAllowance, CompensationCalculationModes.FixedAmount, 10, amount: 9000000m);
        inactive.IsActive = false;
        var future = Rule("آینده", CompensationRuleTypes.HousingOrTransportAllowance, CompensationCalculationModes.FixedAmount, 11, amount: 8000000m);
        future.EffectiveFrom = AsOf.AddDays(2);
        var otherDept = Rule("واحد دیگر", CompensationRuleTypes.HousingOrTransportAllowance, CompensationCalculationModes.FixedAmount, 12, amount: 7000000m);
        otherDept.FilterDepartmentId = 99;
        var housing = Rule("مسکن", CompensationRuleTypes.HousingOrTransportAllowance, CompensationCalculationModes.FixedAmount, 13, amount: 5000000m);
        housing.FilterDepartmentId = 7;
        var gradeMiss = Rule("سطح بالا", CompensationRuleTypes.TenureBonus, CompensationCalculationModes.FixedAmount, 14, amount: 1000000m);
        gradeMiss.FilterMinGrade = 8;

        var result = _engine.Evaluate(state, new[] { inactive, future, otherDept, housing, gradeMiss }, AsOf);

        Assert.DoesNotContain(result.Lines, line => line.RuleName is "خاموش" or "آینده" or "واحد دیگر" or "سطح بالا");
        Assert.Contains(result.Lines, line => line.RuleName == "مسکن" && line.Amount == 5000000m);
    }

    [Fact]
    public void TieredBaseAndTenure_UseConfiguredBands()
    {
        var state = State(grade: 5, tenure: 4);
        var rules = CompensationPolicyCatalog.CreateDefaultRules(AsOf);
        var result = _engine.Evaluate(state, rules, AsOf);

        Assert.Equal(130000000m, result.BaseSalary);
        Assert.Contains(result.Lines, line => line.RuleName == "پایه سنوات سالانه" && line.Amount == 8000000m);
        Assert.Contains(result.Lines, line => line.RuleName == "حق مسکن");
        Assert.Contains("حقوق پایه بر اساس سطح شغل", result.BreakdownText);
        Assert.Equal(result.TotalPackage - result.PreviousTotal, result.Delta);
    }

    [Fact]
    public void CustomFormula_EvaluatesSafeIdentifiers()
    {
        var state = State(grade: 3, tenure: 2, score: 70, degree: 4);
        var baseRule = Rule("پایه", CompensationRuleTypes.BaseSalaryByPosition, CompensationCalculationModes.FixedAmount, 1, amount: 100000000m);
        var formula = Rule("فرمول", CompensationRuleTypes.CustomFormula, CompensationCalculationModes.FixedAmount, 2);
        formula.Formula = "BASE * 0.02 + YEARS * 1000000";

        var result = _engine.Evaluate(state, new[] { baseRule, formula }, AsOf);
        Assert.Equal(4000000m, result.Lines.Single(line => line.RuleName == "فرمول").Amount);
    }

    private static CompensationEmployeeState State(
        int grade = 1,
        int tenure = 0,
        decimal score = 0,
        byte degree = 0,
        short? departmentId = 1,
        string? jobFamily = JobFamilies.Administrative)
        => new()
        {
            EmployeeId = Guid.NewGuid(),
            EmployeeName = "آزمون",
            PositionTitle = "کارشناس",
            Grade = grade,
            TenureYears = tenure,
            EvaluationScore = score,
            EducationDegreeId = degree,
            DepartmentId = departmentId,
            JobFamily = jobFamily,
            EmploymentStatus = CompensationEmploymentStatuses.Active,
            CurrentSalary = 0m
        };

    private static CompensationPolicyRule Rule(
        string name,
        string type,
        string mode,
        int priority,
        decimal amount = 0,
        decimal percentage = 0,
        decimal multiplier = 1)
        => new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            RuleType = type,
            CalculationMode = mode,
            ElementCode = type,
            ElementTitle = name,
            Amount = amount,
            Percentage = percentage,
            Multiplier = multiplier,
            Priority = priority,
            IsActive = true,
            EffectiveFrom = new DateTime(2020, 1, 1),
            CreatedAt = AsOf
        };
}
