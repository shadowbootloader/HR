using HR.Data.Entities;

namespace HR.Services.Files;

internal sealed record JournalLease(Guid GroupId, string Owner, long Version, DateTime Until);

internal enum ReferenceCommitStatus
{
    Committed,
    HashRejected,
    LostLease,
    TypeMissing,
    LockFailed,
    RejectedPath
}

internal sealed class ReferenceCommit
{
    public required DocumentOperationItem Item { get; init; }
    public required Guid EmployeeId { get; init; }
    public required string StoredPath { get; init; }
    public required string ContentHash { get; init; }
    public required string ContentType { get; init; }
    public required Guid PersonFileId { get; init; }
    public required bool InsertPersonFile { get; init; }
    public required byte FileTypeId { get; init; }
    public required string OriginalFileName { get; init; }
    public required long SizeBytes { get; init; }
    public string? PendingDeletePath { get; init; }
    public bool ReuseExistingDocument { get; init; }
    public char? CertificateKind { get; init; }
    public Guid? CertificateOwnerId { get; init; }
}

internal interface IDocumentJournalStore
{
    Task<JournalLease?> ClaimAsync(Guid groupId, string leaseOwner, CancellationToken cancellationToken);

    Task<JournalLease?> RenewAsync(JournalLease lease, CancellationToken cancellationToken);

    Task<DocumentOperationGroup?> ReadGroupAsync(Guid groupId, CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentOperationItem>> ReadItemsAsync(Guid groupId, CancellationToken cancellationToken);

    Task<bool> TryUpdateItemAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken);

    Task<bool> TryMarkNeedsAttentionAsync(
        JournalLease lease,
        DocumentOperationItem item,
        string priorState,
        string summary,
        CancellationToken cancellationToken);

    Task<bool> TryCloseIfCompletedAsync(JournalLease lease, CancellationToken cancellationToken);

    Task<string?> FindReusablePathAsync(Guid employeeId, string contentHash, CancellationToken cancellationToken);

    Task<byte?> ResolveDocumentTypeIdAsync(byte fileTypeId, CancellationToken cancellationToken);

    Task<ReferenceCommitStatus> TryCommitReferenceAsync(
        JournalLease lease,
        ReferenceCommit commit,
        Func<CancellationToken, Task<bool>> hashMatches,
        CancellationToken cancellationToken);
}
