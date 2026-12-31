namespace HR.Services.Assessments
{
    public interface IEvaluationCycleLifecycleService
    {
        Task TransitionAsync(Guid cycleId, string toLifecycleStatus, string reason, CancellationToken ct);

        Task<FinalizationGateResult> EvaluateGateAsync(Guid cycleId, CancellationToken ct);

        Task FinalizeAsync(Guid cycleId, CancellationToken ct);
    }
}
