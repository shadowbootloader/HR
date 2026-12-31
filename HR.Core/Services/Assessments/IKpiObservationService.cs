namespace HR.Services.Assessments
{
    public interface IKpiObservationService
    {
        Task<KpiObservationRecord> RecordAsync(KpiObservationDraft draft, CancellationToken ct = default);

        Task<KpiObservationRecord> VerifyAsync(
            Guid observationId,
            string status,
            string reason,
            CancellationToken ct = default);

        Task<KpiObservationRecord> CorrectAsync(
            Guid observationId,
            decimal newRaw,
            string reason,
            CancellationToken ct = default);

        Task<JobProfileKpiEvaluationResult> EvaluateCycleAsync(
            Guid employeeId,
            Guid cycleId,
            CancellationToken ct = default);
    }
}
