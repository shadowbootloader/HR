using HR.Data.Entities;

namespace HR.Services.Files;

internal sealed class JournalPassResult
{
    public bool FilesActive { get; init; }
    public bool LostLease { get; init; }
    public bool DeletionPending { get; init; }
    public bool ReferenceActive { get; init; }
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
    private LeaseSession? _session;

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
        _session = new LeaseSession { Lease = lease, LastRenew = _utcNow() };

        var items = await _store.ReadItemsAsync(groupId, cancellationToken);
        foreach (var item in items)
        {
            if (!await MaintainLeaseAsync(beforeFilesystem: false, cancellationToken))
                return new JournalPassResult { FilesActive = false, LostLease = true };
            lease = _session.Lease;

            if (item.Kind == DocumentOperationKind.PhysicalDelete)
                continue;

            if (item.Kind != DocumentOperationKind.Promote)
                continue;

            var advanced = await AdvancePromoteAsync(lease, employeeId, item, cancellationToken);
            if (advanced == Advance.LostLease)
                return new JournalPassResult { FilesActive = false, LostLease = true };

            var refreshed = await _store.ClaimAsync(groupId, _leaseOwner, cancellationToken);
            if (refreshed == null || refreshed.Version != _session.Lease.Version)
                return new JournalPassResult { FilesActive = false, LostLease = true };
            _session.Lease = refreshed;
            lease = refreshed;
        }

        items = await _store.ReadItemsAsync(groupId, cancellationToken);
        if (items.Count > 0 && items.All(item => item.State == DocumentOperationState.Completed))
        {
            if (!await MaintainLeaseAsync(beforeFilesystem: false, cancellationToken))
                return new JournalPassResult { FilesActive = false, LostLease = true };
            await _store.TryCloseIfCompletedAsync(_session.Lease, cancellationToken);
        }

        items = await _store.ReadItemsAsync(groupId, cancellationToken);
        var promotes = items.Where(item => item.Kind == DocumentOperationKind.Promote).ToList();
        var deletionPending = items.Any(item => item.State == DocumentOperationState.DeletionCommitted);
        return new JournalPassResult
        {
            FilesActive = !deletionPending && promotes.All(item => item.State == DocumentOperationState.Completed),
            DeletionPending = deletionPending,
            ReferenceActive = promotes.Count > 0 && promotes.All(item => DocumentOperationState.ReferenceIsActive(item.State))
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
            if (reused is Advance.LostLease or Advance.Halted)
                return reused;
            if (reused == Advance.Done)
                return await FinishAfterReferenceAsync(_session?.Lease ?? lease, item, cancellationToken);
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
        var result = await _publisher.PublishAsync(new W30PublishRequest
        {
            Storage = _storage,
            ItemId = item.ItemId,
            LeaseVersion = (_session?.Lease ?? lease).Version,
            FinalRelativePath = item.FinalRelativePath,
            SourceRelativePath = item.StagedRelativePath,
            ContentHash = item.ContentHash,
            OriginalFileName = item.OriginalFileName ?? Path.GetFileName(item.StagedRelativePath ?? item.FinalRelativePath),
            ContentType = FileStorageService.ContentTypeFor(extension),
            SizeBytes = item.SizeBytes ?? 0,
            MaintainLease = (beforeFilesystem, token) => MaintainLeaseAsync(beforeFilesystem, token)
        }, cancellationToken);

        if (_session is { Lost: true } || result.Status == W30PublishStatus.LostLease)
            return Advance.LostLease;

        lease = _session?.Lease ?? lease;
        if (result.Status is W30PublishStatus.Published or W30PublishStatus.AlreadyMatched)
        {
            item.State = DocumentOperationState.Promoted;
            item.LastError = null;
            return await PersistAsync(lease, item, cancellationToken) ? Advance.Done : Advance.LostLease;
        }

        if (result.Status == W30PublishStatus.OwnSidecarPending)
            return Advance.Continue;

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
            case ReferenceCommitStatus.HashRejected when reusePath != null && !File.Exists(_storage.FullPath(canonical)):
                return Advance.Continue;
            case ReferenceCommitStatus.HashRejected when reusePath != null:
                return await AttentionAsync(lease, item, item.State, "Reuse candidate hash does not match the journal content hash.", cancellationToken);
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
        return saved ? Advance.Halted : Advance.LostLease;

        static string groupSummary(DocumentOperationItem current, string message)
            => current.Slot + " " + DocumentOperationState.NeedsManualAttention + " " + message;
    }

    private async Task<bool> PersistAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken)
        => await _store.TryUpdateItemAsync(lease, item, cancellationToken);

    private async Task<bool> MaintainLeaseAsync(bool beforeFilesystem, CancellationToken cancellationToken)
    {
        if (_session == null || _session.Lost)
            return false;

        var now = _utcNow();
        var elapsed = now - _session.LastRenew;
        var remaining = _session.Lease.Until - now;
        var cadenceDue = elapsed >= JournalLeaseRules.RenewCadence;
        var filesystemDue = beforeFilesystem && remaining < JournalLeaseRules.RenewWhenRemaining;
        if (!cadenceDue && !filesystemDue)
            return true;

        var renewed = await _store.RenewAsync(_session.Lease, cancellationToken);
        if (renewed == null || renewed.Version != _session.Lease.Version)
        {
            _session.Lost = true;
            return false;
        }

        _session.Lease = renewed;
        _session.LastRenew = now;
        return true;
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
        LostLease,
        Halted
    }

    private sealed class LeaseSession
    {
        public required JournalLease Lease { get; set; }
        public DateTime LastRenew { get; set; }
        public bool Lost { get; set; }
    }
}
