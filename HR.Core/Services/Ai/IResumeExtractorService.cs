using HR.Services.Assessments;

namespace HR.Services.Ai
{
    public interface IResumeExtractorService
    {
        Task<ResumeExtractionResult> ExtractFromFileAsync(
            Guid employeeId,
            string filePath,
            CancellationToken cancellationToken = default);

        ResumeExtractionResult ExtractFromText(
            Guid employeeId,
            string rawText,
            IReadOnlyList<CompetencyRecord> catalog);

        Task<ResumeApplyResult> ApplyApprovedAsync(
            Guid employeeId,
            IReadOnlyList<ResumeSkillItem> approved,
            CancellationToken cancellationToken = default);
    }
}
