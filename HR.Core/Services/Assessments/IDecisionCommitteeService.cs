namespace HR.Services.Assessments
{
    public interface IDecisionCommitteeService
    {
        Task<DecisionCaseRecord> OpenAsync(DecisionCaseDraft draft, CancellationToken ct);
        Task DeclareConflictAsync(Guid caseId, Guid memberEmployeeId, string reason, CancellationToken ct);
        Task VoteAsync(Guid caseId, DecisionVoteDraft vote, CancellationToken ct);
        Task<DecisionCaseRecord> CloseAsync(Guid caseId, CancellationToken ct);
        Task<DecisionCaseRecord> ReturnAsync(Guid caseId, string reason, CancellationToken ct);
    }
}
