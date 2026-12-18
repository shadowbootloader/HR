using HR.Data.Entities;

namespace HR.Services.Files;

internal sealed class JournalPassResult
{
    public bool FilesActive { get; init; }
    public bool LostLease { get; init; }
}

/// <summary>
/// One processor pass for an employee journal group. Publication uses W30.
/// Physical deletion of a committed or staged file is not performed in this phase.
/// </summary>
internal sealed class DocumentJournalProcessor
{
    private readonly IDocumentJournalStore _store;
    private readonly IW30Publisher _publisher;
    private readonly FileStorageService _storage;
    private readonly string _leaseOwner;
    private readonly Func<DateTime> _utcNow;

    public DocumentJournalProcessor(
        IDocumentJournalStore store,
        IW30Publisher publisher,
        FileStorageService storage,
        string? leaseOwner = null,
        Func<DateTime>? utcNow = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        var owner = string.IsNullOrWhiteSpace(leaseOwner)
            ? Environment.MachineName + ":" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : leaseOwner.Trim();
        _leaseOwner = owner.Length <= 64 ? owner : owner[..64];
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public async Task<JournalPassResult> PassAsync(Guid groupId, CancellationToken cancellationToken = default)
    {
        var group = await _store.ReadGroupAsync(groupId, cancellationToken);
        if (group == null)
            return new JournalPassResult { FilesActive = false };
        if (!string.Equals(group.OwnerKind, DocumentOperationOwnerKind.Employee, StringComparison.Ordinal))
            return new JournalPassResult { FilesActive = false };
        if (!Guid.TryParseExact(group.OwnerId, "N", out var employeeId))
            return new JournalPassResult { FilesActive = false };

        var lease = await _store.ClaimAsync(groupId, _leaseOwner, cancellationToken);
        if (lease == null)
            return new JournalPassResult { FilesActive = false, LostLease = true };

        var items = await _store.ReadItemsAsync(groupId, cancellationToken);
        foreach (var item in items)
        {
            lease = await EnsureLeaseAsync(lease, cancellationToken);
            if (lease == null)
                return new JournalPassResult { FilesActive = false, LostLease = true };

            if (item.Kind == DocumentOperationKind.PhysicalDelete)
                continue;

            if (item.Kind != DocumentOperationKind.Promote)
                continue;

            var advanced = await AdvancePromoteAsync(lease, employeeId, item, cancellationToken);
            if (advanced == Advance.LostLease)
                return new JournalPassResult { FilesActive = false, LostLease = true };
            lease = await _store.ClaimAsync(groupId, _leaseOwner, cancellationToken) ?? lease;
        }

        items = await _store.ReadItemsAsync(groupId, cancellationToken);
        if (items.Count > 0 && items.All(item => item.State == DocumentOperationState.Completed))
        {
            lease = await EnsureLeaseAsync(lease, cancellationToken);
            if (lease != null)
                await _store.TryCloseIfCompletedAsync(lease, cancellationToken);
        }

        items = await _store.ReadItemsAsync(groupId, cancellationToken);
        var promotes = items.Where(item => item.Kind == DocumentOperationKind.Promote).ToList();
        return new JournalPassResult
        {
            FilesActive = promotes.All(item => DocumentOperationState.ReferenceIsActive(item.State))
        };
    }

    private async Task<Advance> AdvancePromoteAsync(
        JournalLease lease,
        Guid employeeId,
        DocumentOperationItem item,
        CancellationToken cancellationToken)
    {
        if (item.State is DocumentOperationState.Completed or DocumentOperationState.DeletionCommitted or DocumentOperationState.NeedsManualAttention)
            return Advance.Done;

        if (item.State == DocumentOperationState.ReferenceSwitched)
            return await FinishAfterReferenceAsync(lease, item, cancellationToken);

        if (item.State == DocumentOperationState.AwaitingPromotion)
        {
            var reused = await TryReuseAsync(lease, employeeId, item, cancellationToken);
            if (reused == Advance.LostLease)
                return reused;
            if (reused == Advance.Done)
                return await FinishAfterReferenceAsync(lease, item, cancellationToken);
        }

        if (item.State is DocumentOperationState.AwaitingPromotion or DocumentOperationState.Promoted)
        {
            if (item.State == DocumentOperationState.AwaitingPromotion)
            {
                var published = await PublishAsync(lease, item, cancellationToken);
                if (published != Advance.Done)
                    return published;
            }

            var committed = await CommitStoredPathAsync(lease, employeeId, item, reusePath: null, cancellationToken);
            if (committed != Advance.Done)
                return committed;
            return await FinishAfterReferenceAsync(lease, item, cancellationToken);
        }

        return Advance.Done;
    }

    private async Task<Advance> TryReuseAsync(
        JournalLease lease,
        Guid employeeId,
        DocumentOperationItem item,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.ContentHash))
            return Advance.Continue;
        var reusable = await _store.FindReusablePathAsync(employeeId, item.ContentHash, cancellationToken);
        if (string.IsNullOrWhiteSpace(reusable) || !JournalPaths.TryCanonicalize(reusable, out var canonical) || JournalPaths.IsStaged(canonical))
            return Advance.Continue;

        var full = _storage.FullPath(canonical);
        if (!File.Exists(full))
            return Advance.Continue;

        return await CommitStoredPathAsync(lease, employeeId, item, canonical, cancellationToken);
    }

    private async Task<Advance> PublishAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.FinalRelativePath) || string.IsNullOrWhiteSpace(item.ContentHash))
            return await AttentionAsync(lease, item, item.State, "Promote item is missing its stored final path or content hash.", cancellationToken);

        var extension = Path.GetExtension(item.FinalRelativePath);
        var result = _publisher.Publish(new W30PublishRequest
        {
            Storage = _storage,
            ItemId = item.ItemId,
            LeaseVersion = lease.Version,
            FinalRelativePath = item.FinalRelativePath,
            SourceRelativePath = item.StagedRelativePath,
            ContentHash = item.ContentHash,
            OriginalFileName = item.OriginalFileName ?? Path.GetFileName(item.StagedRelativePath ?? item.FinalRelativePath),
            ContentType = FileStorageService.ContentTypeFor(extension),
            SizeBytes = item.SizeBytes ?? 0
        });

        if (result.Status is W30PublishStatus.Published or W30PublishStatus.AlreadyMatched)
        {
            item.State = DocumentOperationState.Promoted;
            item.LastError = null;
            return await PersistAsync(lease, item, cancellationToken) ? Advance.Done : Advance.LostLease;
        }

        if (result.Status == W30PublishStatus.NeedsManualAttention)
            return await AttentionAsync(lease, item, item.State, result.Error ?? "Publication needs manual attention.", cancellationToken);

        return await FailAttemptAsync(lease, item, result.Error ?? "Publication failed.", cancellationToken);
    }

    private async Task<Advance> CommitStoredPathAsync(
        JournalLease lease,
        Guid employeeId,
        DocumentOperationItem item,
        string? reusePath,
        CancellationToken cancellationToken)
    {
        var stored = reusePath ?? item.FinalRelativePath;
        if (string.IsNullOrWhiteSpace(stored) || !JournalPaths.TryCanonicalize(stored, out var canonical))
            return await AttentionAsync(lease, item, item.State, "Stored final path is not canonical.", cancellationToken);

        if (!JournalSlots.TryPersonFileId(item.Slot, out var personFileId))
            return await AttentionAsync(lease, item, item.State, "Promote slot does not name a person file.", cancellationToken);

        item.PendingDeletePath = SamePath(item.PendingDeletePath, canonical) ? null : item.PendingDeletePath;
        JournalSlots.TryCertificate(item.Slot, out var certificateKind, out var certificateOwner);
        var extension = Path.GetExtension(canonical);
        var commit = new ReferenceCommit
        {
            Item = item,
            EmployeeId = employeeId,
            StoredPath = canonical,
            ContentHash = item.ContentHash ?? string.Empty,
            ContentType = FileStorageService.ContentTypeFor(extension),
            PersonFileId = personFileId,
            InsertPersonFile = item.PreallocatedPersonFileId.HasValue,
            FileTypeId = item.FileTypeId ?? 0,
            OriginalFileName = item.OriginalFileName ?? string.Empty,
            SizeBytes = item.SizeBytes ?? 0,
            PendingDeletePath = SamePath(item.PendingDeletePath, canonical) ? null : item.PendingDeletePath,
            ReuseExistingDocument = reusePath != null,
            CertificateKind = certificateKind == default ? null : certificateKind,
            CertificateOwnerId = certificateOwner == Guid.Empty ? null : certificateOwner
        };

        var status = await _store.TryCommitReferenceAsync(
            lease,
            commit,
            _ => Task.FromResult(HashMatches(canonical, item.ContentHash)),
            cancellationToken);

        switch (status)
        {
            case ReferenceCommitStatus.Committed:
                item.FinalRelativePath = canonical;
                item.State = DocumentOperationState.ReferenceSwitched;
                return Advance.Done;
            case ReferenceCommitStatus.LostLease:
                return Advance.LostLease;
            case ReferenceCommitStatus.HashRejected when reusePath != null:
                return Advance.Continue;
            case ReferenceCommitStatus.HashRejected:
                return await AttentionAsync(lease, item, DocumentOperationState.Promoted, "Final file hash did not match under the reference lock.", cancellationToken);
            case ReferenceCommitStatus.TypeMissing:
                return await FailAttemptAsync(lease, item, "Document type is missing. The active reference was not changed.", cancellationToken);
            case ReferenceCommitStatus.LockFailed:
                return await FailAttemptAsync(lease, item, "Path lock was not acquired.", cancellationToken);
            default:
                return await AttentionAsync(lease, item, item.State, "Reference path was rejected.", cancellationToken);
        }
    }

    private async Task<Advance> FinishAfterReferenceAsync(
        JournalLease lease,
        DocumentOperationItem item,
        CancellationToken cancellationToken)
    {
        if (SamePath(item.PendingDeletePath, item.FinalRelativePath))
            item.PendingDeletePath = null;
        item.State = string.IsNullOrWhiteSpace(item.PendingDeletePath)
            ? DocumentOperationState.Completed
            : DocumentOperationState.DeletionCommitted;
        item.LastError = null;
        return await PersistAsync(lease, item, cancellationToken) ? Advance.Done : Advance.LostLease;
    }

    private bool HashMatches(string canonical, string? expected)
    {
        var full = _storage.FullPath(canonical);
        if (!File.Exists(full) || string.IsNullOrWhiteSpace(expected))
            return false;
        return string.Equals(FileStorageService.ComputeHash(full), expected, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<Advance> FailAttemptAsync(
        JournalLease lease,
        DocumentOperationItem item,
        string error,
        CancellationToken cancellationToken)
    {
        var prior = item.State;
        item.AttemptCount += 1;
        item.LastError = error;
        if (item.AttemptCount >= JournalLeaseRules.AttemptBudget)
            return await AttentionAsync(lease, item, prior, error, cancellationToken);

        return await PersistAsync(lease, item, cancellationToken) ? Advance.Continue : Advance.LostLease;
    }

    private async Task<Advance> AttentionAsync(
        JournalLease lease,
        DocumentOperationItem item,
        string priorState,
        string error,
        CancellationToken cancellationToken)
    {
        item.State = DocumentOperationState.NeedsManualAttention;
        item.LastError = error;
        var summary = Trim(groupSummary(item, error), 1000);
        var saved = await _store.TryMarkNeedsAttentionAsync(lease, item, priorState, summary, cancellationToken);
        return saved ? Advance.Done : Advance.LostLease;

        static string groupSummary(DocumentOperationItem current, string message)
            => current.Slot + " " + DocumentOperationState.NeedsManualAttention + " " + message;
    }

    private async Task<bool> PersistAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken)
        => await _store.TryUpdateItemAsync(lease, item, cancellationToken);

    private async Task<JournalLease?> EnsureLeaseAsync(JournalLease lease, CancellationToken cancellationToken)
    {
        if (lease.Until - _utcNow() >= JournalLeaseRules.RenewWhenRemaining)
            return lease;
        return await _store.RenewAsync(lease, cancellationToken);
    }

    private static bool SamePath(string? left, string? right)
        => !string.IsNullOrWhiteSpace(left)
           && !string.IsNullOrWhiteSpace(right)
           && string.Equals(JournalPaths.Normalize(left), JournalPaths.Normalize(right), StringComparison.OrdinalIgnoreCase);

    private static string Trim(string value, int max)
        => value.Length <= max ? value : value[..max];

    private enum Advance
    {
        Done,
        Continue,
        LostLease
    }
}
