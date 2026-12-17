namespace HR.Services.Files;

/// <summary>
/// SQL journal processor. It persists groups, leases, and legal transitions.
/// It does not publish or delete files. That remains <see cref="RecoveryFileBoundary"/>.
/// </summary>
public sealed class DocumentJournalProcessor
{
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);
    public const int MaxAttempts = 8;

    private readonly IDocumentJournalStore _store;

    public DocumentJournalProcessor(IDocumentJournalStore store)
    {
        _store = store;
    }

    public async Task<JournalCommandResult> BeginAsync(
        string idempotencyKey,
        string? ownerKind,
        string? ownerId,
        IReadOnlyList<JournalBeginItem> items,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Trim().Length > 128)
            return JournalCommandResult.Of(JournalCommandStatus.Refused);
        if (items == null || items.Count == 0)
            return JournalCommandResult.Of(JournalCommandStatus.Refused);

        var control = await _store.ReadControlAsync(cancellationToken);
        var open = await _store.ListOpenOwnersAsync(cancellationToken);
        var decision = DocumentRecoveryGate.Decide(
            control?.SchemaVersion,
            control?.FeatureEnabled,
            ownerKind,
            ownerId,
            open);
        if (decision == DocumentRecoveryDecision.Refuse)
            return JournalCommandResult.Of(JournalCommandStatus.Refused, decision);

        var key = idempotencyKey.Trim();
        var existing = await _store.FindGroupByIdempotencyAsync(key, cancellationToken);
        if (existing != null)
            return Replay(existing, ownerKind, ownerId, decision);

        if (decision == DocumentRecoveryDecision.Legacy)
            return JournalCommandResult.Of(JournalCommandStatus.Legacy, decision);
        if (decision == DocumentRecoveryDecision.Drain)
            return JournalCommandResult.Of(JournalCommandStatus.Drain, decision);
        if (decision != DocumentRecoveryDecision.Journal)
            return JournalCommandResult.Of(JournalCommandStatus.Refused, decision);

        var groupId = Guid.NewGuid();
        var built = BuildItems(groupId, items);
        if (built == null)
            return JournalCommandResult.Of(JournalCommandStatus.InvalidTransition, decision);

        var now = await _store.GetUtcNowAsync(cancellationToken);
        var group = new StoredGroup(
            groupId,
            key,
            ownerKind!.Trim(),
            ownerId!.Trim(),
            Open: true,
            LeaseOwner: null,
            LeaseUntil: null,
            LeaseVersion: 0,
            RowVersion: [],
            CreatedAt: now,
            built);
        var written = await _store.InsertGroupAsync(group, cancellationToken);
        if (written.Status == StoredWriteStatus.DuplicateOpenOwner)
            return JournalCommandResult.Of(JournalCommandStatus.Drain, DocumentRecoveryDecision.Drain);
        if (written.Status == StoredWriteStatus.IdempotencyExists && written.Value != null)
            return Replay(written.Value, ownerKind, ownerId, decision);
        if (written.Status != StoredWriteStatus.Ok || written.Value == null)
            return JournalCommandResult.Of(JournalCommandStatus.Refused, decision);
        return JournalCommandResult.FromGroup(JournalCommandStatus.Applied, decision, written.Value);
    }

    public Task<JournalCommandResult> ClaimAsync(
        Guid groupId,
        byte[] rowVersion,
        string leaseOwner,
        CancellationToken cancellationToken = default)
        => UpdateLeaseAsync(groupId, rowVersion, leaseOwner, renew: false, cancellationToken);

    public Task<JournalCommandResult> RenewAsync(
        Guid groupId,
        byte[] rowVersion,
        string leaseOwner,
        long leaseVersion,
        CancellationToken cancellationToken = default)
        => UpdateLeaseAsync(groupId, rowVersion, leaseOwner, renew: true, cancellationToken, leaseVersion);

    public Task<JournalCommandResult> PromoteAsync(
        Guid groupId,
        Guid itemId,
        byte[] rowVersion,
        string leaseOwner,
        CancellationToken cancellationToken = default)
    {
        _ = groupId;
        _ = itemId;
        _ = rowVersion;
        _ = leaseOwner;
        _ = cancellationToken;
        return Task.FromResult(JournalCommandResult.Of(JournalCommandStatus.FilesystemNotImplemented));
    }

    public async Task<JournalCommandResult> ApplyAsync(
        Guid groupId,
        Guid itemId,
        byte[] rowVersion,
        string leaseOwner,
        long leaseVersion,
        string requestedState,
        TransitionEvidence evidence,
        CancellationToken cancellationToken = default)
    {
        var now = await _store.GetUtcNowAsync(cancellationToken);
        var write = await _store.UpdateGroupAsync(groupId, rowVersion, group =>
        {
            if (LeaseProblem(group, leaseOwner, leaseVersion, now) is { } problem)
                return problem;
            var item = FindItem(group, itemId);
            if (item == null)
                return GroupMutation.Reject();
            var checkedEvidence = evidence with { LeaseVersionMatches = true };
            var transition = DocumentOperationTransitions.TryApply(item.State, requestedState, checkedEvidence);
            if (!transition.Accepted || transition.State == null)
                return GroupMutation.Reject();
            return GroupMutation.Apply(ReplaceItem(group, item, transition.State, item.AttemptCount));
        }, cancellationToken);
        return FinishItemWrite(write, itemId, requestedState);
    }

    public async Task<JournalCommandResult> RecordUnrecoverableAsync(
        Guid groupId,
        Guid itemId,
        byte[] rowVersion,
        string leaseOwner,
        long leaseVersion,
        string actor,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(reason))
            return JournalCommandResult.Of(JournalCommandStatus.Refused);

        return await _store.InTransactionAsync(async () =>
        {
            var current = await _store.FindGroupAsync(groupId, cancellationToken);
            var prior = current == null ? null : FindItem(current, itemId);
            var now = await _store.GetUtcNowAsync(cancellationToken);
            var write = await _store.UpdateGroupAsync(groupId, rowVersion, group =>
            {
                if (LeaseProblem(group, leaseOwner, leaseVersion, now) is { } problem)
                    return problem;
                var item = FindItem(group, itemId);
                if (item == null)
                    return GroupMutation.Reject();
                var evidence = new TransitionEvidence(LeaseVersionMatches: true, ManualAttentionRequired: true);
                var transition = DocumentOperationTransitions.TryApply(
                    item.State,
                    DocumentOperationTransitions.NeedsManualAttention,
                    evidence);
                if (!transition.Accepted || transition.State == null)
                    return GroupMutation.Reject();
                return GroupMutation.Apply(ReplaceItem(group, item, transition.State, item.AttemptCount + 1));
            }, cancellationToken);

            if (write.Status != StoredWriteStatus.Ok || write.Value == null || prior == null)
                return MapWrite(write.Status);

            var updated = FindItem(write.Value, itemId);
            if (updated == null || updated.State != DocumentOperationTransitions.NeedsManualAttention)
                return JournalCommandResult.Of(JournalCommandStatus.InvalidTransition);

            await _store.AddAlertAsync(new StoredAlert(
                Guid.NewGuid(), groupId, itemId, now, reason.Trim()), cancellationToken);
            await _store.AddAuditAsync(new StoredAudit(
                Guid.NewGuid(),
                groupId,
                itemId,
                DocumentOperationTransitions.EnteredNeedsManualAttention,
                actor.Trim(),
                reason.Trim(),
                prior.State,
                updated.State,
                write.Value.LeaseVersion,
                now), cancellationToken);
            return JournalCommandResult.FromGroup(JournalCommandStatus.Applied, null, write.Value, updated.State);
        }, cancellationToken);
    }

    public async Task<JournalCommandResult> AuthorizeRetryPhysicalDeleteAsync(
        Guid groupId,
        Guid itemId,
        byte[] rowVersion,
        string leaseOwner,
        long leaseVersion,
        string actor,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(reason))
            return JournalCommandResult.Of(JournalCommandStatus.Refused);

        return await _store.InTransactionAsync(async () =>
        {
            var now = await _store.GetUtcNowAsync(cancellationToken);
            var group = await _store.FindGroupAsync(groupId, cancellationToken);
            if (group == null)
                return JournalCommandResult.Of(JournalCommandStatus.NotFound);
            if (!RowVersionsEqual(group.RowVersion, rowVersion))
                return JournalCommandResult.Of(JournalCommandStatus.RowVersionConflict);
            if (LeaseStatus(group, leaseOwner, leaseVersion, now) is { } leaseStatus)
                return JournalCommandResult.Of(leaseStatus);

            var item = FindItem(group, itemId);
            if (item == null)
                return JournalCommandResult.Of(JournalCommandStatus.NotFound);
            var path = JournalPath.Canon(item.PendingDeletePath) ?? JournalPath.Canon(item.FinalRelativePath);
            if (path == null)
                return JournalCommandResult.Of(JournalCommandStatus.Refused);

            var query = await _store.QueryLiveReferenceAsync(path, cancellationToken);
            if (!query.Completed)
            {
                return new JournalCommandResult
                {
                    Status = JournalCommandStatus.QueryFailed,
                    LiveReferenceCheckExecuted = false,
                    ItemState = item.State
                };
            }

            // A completed READ COMMITTED lookup is not exclusive coordination.
            // The item stays where it is. No audit row is written. W30 is not called.
            return new JournalCommandResult
            {
                Status = JournalCommandStatus.FilesystemNotImplemented,
                GroupId = group.GroupId,
                LeaseVersion = group.LeaseVersion,
                RowVersion = group.RowVersion,
                ItemState = item.State,
                LiveReferenceCheckExecuted = true,
                LiveReferenceStoresPath = query.StoresPath
            };
        }, cancellationToken);
    }

    private async Task<JournalCommandResult> UpdateLeaseAsync(
        Guid groupId,
        byte[] rowVersion,
        string leaseOwner,
        bool renew,
        CancellationToken cancellationToken,
        long leaseVersion = 0)
    {
        if (string.IsNullOrWhiteSpace(leaseOwner))
            return JournalCommandResult.Of(JournalCommandStatus.Refused);
        var now = await _store.GetUtcNowAsync(cancellationToken);
        var write = await _store.UpdateGroupAsync(groupId, rowVersion, group =>
        {
            if (renew)
            {
                if (group.LeaseOwner != leaseOwner || group.LeaseVersion != leaseVersion)
                    return GroupMutation.Held();
                if (group.LeaseUntil <= now)
                    return GroupMutation.Expired();
                return GroupMutation.Apply(group with { LeaseUntil = now.Add(LeaseDuration) });
            }

            if (group.LeaseOwner != null &&
                group.LeaseOwner != leaseOwner &&
                group.LeaseUntil > now)
                return GroupMutation.Held();
            return GroupMutation.Apply(group with
            {
                LeaseOwner = leaseOwner,
                LeaseUntil = now.Add(LeaseDuration),
                LeaseVersion = group.LeaseVersion + 1
            });
        }, cancellationToken);
        if (write.Status == StoredWriteStatus.LeaseHeld)
            return JournalCommandResult.Of(JournalCommandStatus.LeaseHeld);
        if (write.Status == StoredWriteStatus.LeaseExpired)
            return JournalCommandResult.Of(JournalCommandStatus.LeaseExpired);
        if (write.Status == StoredWriteStatus.Conflict)
            return JournalCommandResult.Of(JournalCommandStatus.RowVersionConflict);
        if (write.Status != StoredWriteStatus.Ok || write.Value == null)
            return JournalCommandResult.Of(JournalCommandStatus.NotFound);
        return JournalCommandResult.FromGroup(JournalCommandStatus.Applied, null, write.Value);
    }

    private static GroupMutation? LeaseProblem(StoredGroup group, string leaseOwner, long leaseVersion, DateTime now)
    {
        if (group.LeaseUntil <= now)
            return GroupMutation.Expired();
        if (group.LeaseOwner != leaseOwner || group.LeaseVersion != leaseVersion)
            return GroupMutation.Held();
        return null;
    }

    private static JournalCommandStatus? LeaseStatus(StoredGroup group, string leaseOwner, long leaseVersion, DateTime now)
    {
        if (group.LeaseUntil <= now)
            return JournalCommandStatus.LeaseExpired;
        if (group.LeaseOwner != leaseOwner || group.LeaseVersion != leaseVersion)
            return JournalCommandStatus.LeaseHeld;
        return null;
    }

    /// <summary>
    /// The idempotency key names the operation. The owner names who it belongs to.
    /// The group has no operation-kind column. Item kind, slot, and paths are not compared:
    /// a replay returns the original group rather than treating a different payload as a new request.
    /// </summary>
    private static JournalCommandResult Replay(
        StoredGroup winner,
        string? ownerKind,
        string? ownerId,
        DocumentRecoveryDecision decision)
    {
        if (!SameRequest(winner, ownerKind, ownerId))
            return JournalCommandResult.Of(JournalCommandStatus.IdempotencyConflict, decision);
        return JournalCommandResult.FromGroup(JournalCommandStatus.Idempotent, decision, winner);
    }

    private static bool SameRequest(StoredGroup group, string? ownerKind, string? ownerId)
        => string.Equals(group.OwnerKind, ownerKind?.Trim(), StringComparison.Ordinal)
           && string.Equals(group.OwnerId, ownerId?.Trim(), StringComparison.Ordinal);

    private static IReadOnlyList<StoredItem>? BuildItems(Guid groupId, IReadOnlyList<JournalBeginItem> items)
    {
        var built = new List<StoredItem>(items.Count);
        var slots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Slot) || !slots.Add(item.Slot))
                return null;
            var begun = DocumentOperationTransitions.TryBegin(item.Kind, item.InitialState);
            if (!begun.Accepted || begun.State == null)
                return null;
            built.Add(new StoredItem(
                Guid.NewGuid(),
                groupId,
                item.Kind,
                begun.State,
                item.Slot,
                item.FinalRelativePath,
                item.PendingDeletePath,
                AttemptCount: 0));
        }
        return built;
    }

    private static JournalCommandResult FinishItemWrite(StoredWrite<StoredGroup> write, Guid itemId, string requestedState)
    {
        if (write.Status == StoredWriteStatus.Rejected)
            return JournalCommandResult.Of(JournalCommandStatus.InvalidTransition);
        if (write.Status != StoredWriteStatus.Ok || write.Value == null)
            return MapWrite(write.Status);
        var updated = FindItem(write.Value, itemId);
        if (updated == null || updated.State != requestedState)
            return JournalCommandResult.Of(JournalCommandStatus.InvalidTransition);
        return JournalCommandResult.FromGroup(JournalCommandStatus.Applied, null, write.Value, updated.State);
    }

    private static StoredGroup ReplaceItem(StoredGroup group, StoredItem item, string state, int attemptCount)
    {
        var items = group.Items.Select(current => current.ItemId == item.ItemId
            ? current with { State = state, AttemptCount = attemptCount }
            : current).ToArray();
        var open = !DocumentOperationTransitions.CanCloseGroup(items.Select(current => current.State).ToArray());
        return group with { Items = items, Open = open };
    }

    private static StoredItem? FindItem(StoredGroup group, Guid itemId)
        => group.Items.FirstOrDefault(item => item.ItemId == itemId);

    private static bool RowVersionsEqual(byte[] left, byte[] right)
        => left.AsSpan().SequenceEqual(right);

    private static JournalCommandResult MapWrite(StoredWriteStatus status)
        => status switch
        {
            StoredWriteStatus.Conflict => JournalCommandResult.Of(JournalCommandStatus.RowVersionConflict),
            StoredWriteStatus.LeaseHeld => JournalCommandResult.Of(JournalCommandStatus.LeaseHeld),
            StoredWriteStatus.LeaseExpired => JournalCommandResult.Of(JournalCommandStatus.LeaseExpired),
            StoredWriteStatus.Rejected => JournalCommandResult.Of(JournalCommandStatus.InvalidTransition),
            StoredWriteStatus.NotFound => JournalCommandResult.Of(JournalCommandStatus.NotFound),
            _ => JournalCommandResult.Of(JournalCommandStatus.Refused)
        };
}

public sealed record JournalBeginItem(
    string Kind,
    string InitialState,
    string Slot,
    string? FinalRelativePath = null,
    string? PendingDeletePath = null);

public enum JournalCommandStatus
{
    Applied = 0,
    Idempotent = 1,
    Refused = 2,
    Drain = 3,
    Legacy = 4,
    RowVersionConflict = 5,
    LeaseHeld = 6,
    LeaseExpired = 7,
    InvalidTransition = 8,
    NotFound = 9,
    QueryFailed = 10,
    FilesystemNotImplemented = 11,
    IdempotencyConflict = 12
}

public sealed class JournalCommandResult
{
    public JournalCommandStatus Status { get; init; }
    public DocumentRecoveryDecision? Decision { get; init; }
    public Guid? GroupId { get; init; }
    public long? LeaseVersion { get; init; }
    public byte[]? RowVersion { get; init; }
    public string? ItemState { get; init; }
    public bool LiveReferenceCheckExecuted { get; init; }
    public bool? LiveReferenceStoresPath { get; init; }

    public static JournalCommandResult Of(JournalCommandStatus status, DocumentRecoveryDecision? decision = null)
        => new() { Status = status, Decision = decision };

    public static JournalCommandResult FromGroup(
        JournalCommandStatus status,
        DocumentRecoveryDecision? decision,
        StoredGroup group,
        string? itemState = null)
        => new()
        {
            Status = status,
            Decision = decision,
            GroupId = group.GroupId,
            LeaseVersion = group.LeaseVersion,
            RowVersion = group.RowVersion,
            ItemState = itemState
        };
}
