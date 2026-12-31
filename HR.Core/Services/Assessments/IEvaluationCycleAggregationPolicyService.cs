namespace HR.Services.Assessments
{
    public interface IEvaluationCycleAggregationPolicyService
    {
        Task SetAsync(Guid cycleId, Guid? policyVersionId, CancellationToken ct = default);
    }
}
