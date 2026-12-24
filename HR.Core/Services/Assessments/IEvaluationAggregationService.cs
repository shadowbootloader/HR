namespace HR.Services.Assessments
{
    public interface IEvaluationAggregationService
    {
        Task<EvaluationAggregateHrView> ComputeAsync(Guid cycleId, Guid employeeId, CancellationToken ct = default);

        Task<EvaluationAggregatePublishResult> PublishAsync(Guid aggregateId, CancellationToken ct = default);

        Task<EvaluationAggregateAudienceView?> GetPublishedAsync(
            Guid cycleId,
            Guid employeeId,
            CancellationToken ct = default);

        Task<EvaluationAggregationReadiness> GetReadinessAsync(Guid cycleId, CancellationToken ct = default);
    }
}
