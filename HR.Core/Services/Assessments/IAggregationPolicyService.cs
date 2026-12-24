namespace HR.Services.Assessments
{
    public interface IAggregationPolicyService
    {
        Task<AggregationPolicyVersionRecord> PublishVersionAsync(
            AggregationPolicyDraft draft,
            CancellationToken ct = default);

        Task<AggregationPolicyVersionRecord?> GetPublishedAsync(
            string policyCode,
            CancellationToken ct = default);
    }
}
