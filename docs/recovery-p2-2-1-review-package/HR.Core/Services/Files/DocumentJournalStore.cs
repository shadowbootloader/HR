namespace HR.Services.Files;

/// <summary>
/// Persistence port for the recovery journal. The processor owns the decisions.
/// A SQL implementation enforces them with the group's rowversion. Tests use a fake.
/// </summary>
public interface IDocumentJournalStore
{
    Task<StoredControl?> ReadControlAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentRecoveryOwner>> ListOpenOwnersAsync(CancellationToken cancellationToken);

    Task<StoredGroup?> FindGroupByIdempotencyAsync(string idempotencyKey, CancellationToken cancellationToken);

    Task<StoredGroup?> FindGroupAsync(Guid groupId, CancellationToken cancellationToken);

    Task<StoredWrite<StoredGroup>> InsertGroupAsync(StoredGroup group, CancellationToken cancellationToken);

    Task<StoredWrite<StoredGroup>> UpdateGroupAsync(
        Guid groupId,
        byte[] expectedRowVersion,
        Func<StoredGroup, GroupMutation> update,
        CancellationToken cancellationToken);

    Task AddAlertAsync(StoredAlert alert, CancellationToken cancellationToken);

    Task AddAuditAsync(StoredAudit audit, CancellationToken cancellationToken);

    /// <summary>
    /// Queries committed business references. <see cref="LiveReferenceQuery.Completed"/> is true
    /// only after every lookup returns. A failure throws and must not be reported as completed.
    /// A READ COMMITTED transaction around these selects does not stop another transaction from
    /// inserting a reference before the journal update commits. It is not deletion authorization.
    /// </summary>
    Task<LiveReferenceQuery> QueryLiveReferenceAsync(string relativePath, CancellationToken cancellationToken);

    /// <summary>
    /// Authoritative UTC for lease decisions. The SQL store reads <c>SYSUTCDATETIME()</c>.
    /// </summary>
    Task<DateTime> GetUtcNowAsync(CancellationToken cancellationToken);

    Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken);
}

public enum StoredWriteStatus
{
    Ok = 0,
    NotFound = 1,
    Conflict = 2,
    LeaseHeld = 3,
    LeaseExpired = 4,
    Rejected = 5,
    DuplicateOpenOwner = 6,
    IdempotencyExists = 7
}

public readonly record struct StoredWrite<T>(StoredWriteStatus Status, T? Value);

public readonly record struct LiveReferenceQuery(bool Completed, bool StoresPath);

public enum GroupMutationKind
{
    Apply = 0,
    LeaseHeld = 1,
    LeaseExpired = 2,
    Rejected = 3
}

public readonly record struct GroupMutation(GroupMutationKind Kind, StoredGroup? Group)
{
    public static GroupMutation Apply(StoredGroup group) => new(GroupMutationKind.Apply, group);

    public static GroupMutation Held() => new(GroupMutationKind.LeaseHeld, null);

    public static GroupMutation Expired() => new(GroupMutationKind.LeaseExpired, null);

    public static GroupMutation Reject() => new(GroupMutationKind.Rejected, null);
}

public sealed record StoredControl(int SchemaVersion, bool FeatureEnabled);

public sealed record StoredItem(
    Guid ItemId,
    Guid GroupId,
    string Kind,
    string State,
    string Slot,
    string? FinalRelativePath,
    string? PendingDeletePath,
    int AttemptCount);

public sealed record StoredGroup(
    Guid GroupId,
    string IdempotencyKey,
    string OwnerKind,
    string OwnerId,
    bool Open,
    string? LeaseOwner,
    DateTime? LeaseUntil,
    long LeaseVersion,
    byte[] RowVersion,
    DateTime CreatedAt,
    IReadOnlyList<StoredItem> Items);

public sealed record StoredAlert(
    Guid AlertId,
    Guid GroupId,
    Guid ItemId,
    DateTime CreatedAt,
    string Summary);

public sealed record StoredAudit(
    Guid AuditId,
    Guid GroupId,
    Guid? ItemId,
    string Action,
    string Actor,
    string? Reason,
    string PriorState,
    string NewState,
    long LeaseVersion,
    DateTime At);
