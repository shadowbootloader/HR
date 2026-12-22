using HR.Data.Entities;

namespace HR.Services.Compensation
{
    /// <summary>
    /// موتور قطعی محاسبه حقوق و مزایا بر اساس وضعیت کارمند و قوانین فعال شرکت.
    /// </summary>
    public interface ICompensationPolicyEngine
    {
        CompensationCalculationResult Evaluate(
            CompensationEmployeeState state,
            IReadOnlyList<CompensationPolicyRule> rules,
            DateTime asOf);
    }
}
