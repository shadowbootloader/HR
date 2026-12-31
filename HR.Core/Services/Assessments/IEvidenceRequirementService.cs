namespace HR.Services.Assessments
{
    public interface IEvidenceRequirementService
    {
        Task ReplaceForProfileVersionAsync(
            Guid jobProfileVersionId,
            IReadOnlyList<EvidenceRequirementDraft> rows,
            CancellationToken ct);

        Task<CriterionEvidenceStatus> EvaluateCriterionAsync(
            Guid employeeId,
            Guid cycleId,
            string criterionCode,
            CancellationToken ct);
    }
}
