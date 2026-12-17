namespace HR.Services.Files;

/// <summary>
/// Legal item transitions from the approved state machine.
/// Ordinary publication is <c>AwaitingPromotion</c> to <c>Promoted</c> to <c>ReferenceSwitched</c>.
/// <c>AwaitingPromotion</c> to <c>ReferenceSwitched</c> is accepted only when every same-hash condition holds.
/// </summary>
public static class DocumentOperationTransitions
{
    public const string Promote = "Promote";
    public const string PhysicalDelete = "PhysicalDelete";

    public const string AwaitingPromotion = "AwaitingPromotion";
    public const string Promoted = "Promoted";
    public const string ReferenceSwitched = "ReferenceSwitched";
    public const string DeletionCommitted = "DeletionCommitted";
    public const string Completed = "Completed";
    public const string NeedsManualAttention = "NeedsManualAttention";

    public const string EnteredNeedsManualAttention = "EnteredNeedsManualAttention";
    public const string RetryPromotion = "RetryPromotion";
    public const string ConfirmPromoted = "ConfirmPromoted";
    public const string RetryPhysicalDelete = "RetryPhysicalDelete";

    public static TransitionResult TryBegin(string? kind, string? initialState)
    {
        if (kind == Promote && initialState == AwaitingPromotion)
            return TransitionResult.Accept(AwaitingPromotion);

        if (kind == PhysicalDelete && initialState == DeletionCommitted)
            return TransitionResult.Accept(DeletionCommitted);

        return TransitionResult.Reject();
    }

    public static TransitionResult TryApply(
        string? currentState,
        string? requestedState,
        TransitionEvidence evidence)
    {
        if (currentState == AwaitingPromotion && requestedState == ReferenceSwitched)
            return Reuse(evidence);

        if (!evidence.LeaseVersionMatches)
            return TransitionResult.Reject();

        if (requestedState == NeedsManualAttention)
            return ManualAttention(currentState, evidence);

        if (currentState == AwaitingPromotion && requestedState == Promoted)
            return Publish(evidence);

        if (currentState == Promoted && requestedState == ReferenceSwitched)
            return OrdinaryReference(evidence);

        if (currentState == ReferenceSwitched && requestedState == DeletionCommitted)
            return evidence.OldPathRecorded ? TransitionResult.Accept(DeletionCommitted) : TransitionResult.Reject();

        if (currentState == ReferenceSwitched && requestedState == Completed)
            return evidence.NoPreviousPath && !evidence.OldPathRecorded
                ? TransitionResult.Accept(Completed)
                : TransitionResult.Reject();

        if (currentState == DeletionCommitted && requestedState == Completed)
            return evidence.DeleteTargetClear && !evidence.CommittedRowStillStoresPath
                ? TransitionResult.Accept(Completed)
                : TransitionResult.Reject();

        return TransitionResult.Reject();
    }

    public static TransitionResult TryOperator(
        string? currentState,
        string? action,
        OperatorEvidence evidence)
    {
        if (currentState != NeedsManualAttention)
            return TransitionResult.Reject();

        if (action == RetryPromotion &&
            (evidence.StagedFileExists || (evidence.StoredFinalExists && evidence.HashMatchesContent)))
            return TransitionResult.Accept(AwaitingPromotion);

        if (action == ConfirmPromoted && evidence.StoredFinalExists && evidence.HashMatchesContent)
            return TransitionResult.Accept(Promoted);

        if (action == RetryPhysicalDelete &&
            evidence.LiveReferenceCheckExecuted &&
            !evidence.LiveReferenceStoresPath)
            return TransitionResult.Accept(DeletionCommitted);

        return TransitionResult.Reject();
    }

    /// <summary>
    /// A group may close only when it has at least one item and every item is <c>Completed</c>.
    /// <c>NeedsManualAttention</c> is not complete.
    /// </summary>
    public static bool CanCloseGroup(IReadOnlyCollection<string?>? itemStates)
    {
        if (itemStates == null || itemStates.Count == 0)
            return false;

        foreach (var state in itemStates)
        {
            if (state != Completed)
                return false;
        }

        return true;
    }

    private static TransitionResult Publish(TransitionEvidence evidence)
    {
        if (evidence.PublishedWithoutReplace &&
            evidence.PublishedFileExists &&
            evidence.PublishedHashMatches &&
            !evidence.ReferencePathChanged &&
            !evidence.ActiveReferenceIsStaging)
            return TransitionResult.Accept(Promoted);

        return TransitionResult.Reject();
    }

    private static TransitionResult Reuse(TransitionEvidence evidence)
    {
        if (evidence.Reuse.Satisfied && !evidence.ActiveReferenceIsStaging)
            return TransitionResult.Accept(ReferenceSwitched);

        return TransitionResult.Reject();
    }

    private static TransitionResult OrdinaryReference(TransitionEvidence evidence)
    {
        if (evidence.ReferenceTransactionBegun &&
            evidence.ReferenceLockHeld &&
            evidence.ReferenceFileExists &&
            evidence.ReferenceHashMatches &&
            evidence.ReferenceUpdated &&
            !evidence.ReferencePathChanged &&
            !evidence.ActiveReferenceIsStaging)
            return TransitionResult.Accept(ReferenceSwitched);

        return TransitionResult.Reject();
    }

    private static TransitionResult ManualAttention(string? currentState, TransitionEvidence evidence)
    {
        if (!evidence.ManualAttentionRequired)
            return TransitionResult.Reject();

        if (currentState is AwaitingPromotion or Promoted or ReferenceSwitched or DeletionCommitted)
            return TransitionResult.Accept(NeedsManualAttention);

        return TransitionResult.Reject();
    }
}

/// <summary>
/// The seven conditions of the one legal <c>AwaitingPromotion</c> to <c>ReferenceSwitched</c> commit.
/// </summary>
public readonly record struct SameHashReuseEvidence(
    bool TransactionBegun,
    bool ExclusivePathLockHeld,
    bool CandidateFileExists,
    bool HashMatchesContent,
    bool FinalPathSetToCandidate,
    bool ActiveReferenceUpdated,
    bool NoSecondLiveDocument)
{
    public bool Satisfied =>
        TransactionBegun
        && ExclusivePathLockHeld
        && CandidateFileExists
        && HashMatchesContent
        && FinalPathSetToCandidate
        && ActiveReferenceUpdated
        && NoSecondLiveDocument;
}

public readonly record struct TransitionEvidence(
    bool LeaseVersionMatches = false,
    bool PublishedWithoutReplace = false,
    bool PublishedFileExists = false,
    bool PublishedHashMatches = false,
    bool ReferenceTransactionBegun = false,
    bool ReferenceLockHeld = false,
    bool ReferenceFileExists = false,
    bool ReferenceHashMatches = false,
    bool ReferenceUpdated = false,
    bool ReferencePathChanged = false,
    bool ActiveReferenceIsStaging = false,
    bool OldPathRecorded = false,
    bool NoPreviousPath = false,
    bool DeleteTargetClear = false,
    bool CommittedRowStillStoresPath = false,
    bool ManualAttentionRequired = false,
    SameHashReuseEvidence Reuse = default);

public readonly record struct OperatorEvidence(
    bool StagedFileExists = false,
    bool StoredFinalExists = false,
    bool HashMatchesContent = false,
    bool LiveReferenceCheckExecuted = false,
    bool LiveReferenceStoresPath = false);

public readonly record struct TransitionResult(bool Accepted, string? State)
{
    public static TransitionResult Accept(string state) => new(true, state);

    public static TransitionResult Reject() => new(false, null);
}
