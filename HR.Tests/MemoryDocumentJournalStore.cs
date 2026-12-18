using HR.Data.Entities;
using HR.Services.Files;

namespace HR.Tests;

/// <summary>
/// In-memory journal store. Lease updates use the same predicate as the SQL fence:
/// the caller must still own the current version and the lease must be unexpired.
/// A mismatched version changes zero rows.
/// The reference transaction hashes after the lock is held and applies
/// <see cref="DocumentCatalog"/> without retargeting a live row.
/// </summary>
internal sealed class MemoryDocumentJournalStore : IDocumentJournalStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly MutableClock _clock;

    public MemoryDocumentJournalStore(MutableClock clock)
    {
        _clock = clock;
    }

    public List<DocumentOperationGroup> Groups { get; } = new();
    public List<DocumentOperationItem> Items { get; } = new();
    public List<PersonFile> PersonFiles { get; } = new();
    public List<Document> Documents { get; } = new();
    public List<Department> Departments { get; } = new();
    public List<InterviewRecord> Interviews { get; } = new();
    public List<DocumentOperationAlert> Alerts { get; } = new();
    public List<DocumentOperationAudit> Audits { get; } = new();
    public byte? DocumentTypeId { get; set; } = 1;

    public Task<JournalLease?> ClaimAsync(Guid groupId, string leaseOwner, CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            var group = Require(groupId);
            var now = _clock.UtcNow;
            if (!group.Open)
                return Task.FromResult<JournalLease?>(null);
            if (string.Equals(group.LeaseOwner, leaseOwner, StringComparison.Ordinal) && group.LeaseUntil > now)
                return Task.FromResult<JournalLease?>(Lease(group));
            if (group.LeaseOwner != null && group.LeaseUntil > now)
                return Task.FromResult<JournalLease?>(null);

            group.LeaseVersion += 1;
            group.LeaseOwner = leaseOwner;
            group.LeaseUntil = now.Add(JournalLeaseRules.Duration);
            return Task.FromResult<JournalLease?>(Lease(group));
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<JournalLease?> RenewAsync(JournalLease lease, CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            var group = Require(lease.GroupId);
            if (!Holds(group, lease))
                return Task.FromResult<JournalLease?>(null);
            var version = group.LeaseVersion;
            group.LeaseUntil = _clock.UtcNow.Add(JournalLeaseRules.Duration);
            if (group.LeaseVersion != version)
                return Task.FromResult<JournalLease?>(null);
            return Task.FromResult<JournalLease?>(Lease(group));
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<DocumentOperationGroup?> ReadGroupAsync(Guid groupId, CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            return Task.FromResult(Groups.FirstOrDefault(group => group.GroupId == groupId));
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<IReadOnlyList<DocumentOperationItem>> ReadItemsAsync(Guid groupId, CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            IReadOnlyList<DocumentOperationItem> items = Items
                .Where(item => item.GroupId == groupId)
                .OrderBy(item => item.CreatedAt)
                .ThenBy(item => item.ItemId)
                .Select(Clone)
                .ToList();
            return Task.FromResult(items);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<bool> TryUpdateItemAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            var group = Require(lease.GroupId);
            if (!Holds(group, lease))
                return Task.FromResult(false);
            var stored = Items.FirstOrDefault(candidate => candidate.ItemId == item.ItemId);
            if (stored == null)
                return Task.FromResult(false);
            Copy(item, stored);
            return Task.FromResult(true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<bool> TryMarkNeedsAttentionAsync(
        JournalLease lease,
        DocumentOperationItem item,
        string priorState,
        string summary,
        CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            var group = Require(lease.GroupId);
            if (!Holds(group, lease))
                return Task.FromResult(false);
            var stored = Items.First(candidate => candidate.ItemId == item.ItemId);
            Copy(item, stored);
            Alerts.Add(new DocumentOperationAlert
            {
                AlertId = Guid.NewGuid(),
                GroupId = lease.GroupId,
                ItemId = item.ItemId,
                CreatedAt = _clock.UtcNow,
                Summary = summary
            });
            Audits.Add(new DocumentOperationAudit
            {
                AuditId = Guid.NewGuid(),
                GroupId = lease.GroupId,
                ItemId = item.ItemId,
                Action = DocumentOperationAuditAction.EnteredNeedsManualAttention,
                Actor = lease.Owner,
                Reason = summary,
                PriorState = priorState,
                NewState = DocumentOperationState.NeedsManualAttention,
                LeaseVersion = lease.Version,
                At = _clock.UtcNow
            });
            return Task.FromResult(true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<bool> TryCloseIfCompletedAsync(JournalLease lease, CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            var group = Require(lease.GroupId);
            if (!Holds(group, lease))
                return Task.FromResult(false);
            if (Items.Where(item => item.GroupId == lease.GroupId).Any(item => item.State != DocumentOperationState.Completed))
                return Task.FromResult(false);
            group.Open = false;
            return Task.FromResult(true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<string?> FindReusablePathAsync(Guid employeeId, string contentHash, CancellationToken cancellationToken)
    {
        _gate.Wait(cancellationToken);
        try
        {
            var path = Documents.FirstOrDefault(document =>
                document.EmployeeId == employeeId
                && !document.IsDeleted
                && string.Equals(document.Sha256, contentHash, StringComparison.OrdinalIgnoreCase))?.StoredRelativePath;
            return Task.FromResult(path);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<byte?> ResolveDocumentTypeIdAsync(byte fileTypeId, CancellationToken cancellationToken)
        => Task.FromResult(fileTypeId == 0 ? null : DocumentTypeId);

    public async Task<ReferenceCommitStatus> TryCommitReferenceAsync(
        JournalLease lease,
        ReferenceCommit commit,
        Func<CancellationToken, Task<bool>> hashMatches,
        CancellationToken cancellationToken)
    {
        if (!JournalPaths.TryCanonicalize(commit.StoredPath, out var canonical) || JournalPaths.IsStaged(canonical))
            return ReferenceCommitStatus.RejectedPath;
        if (commit.FileTypeId == 0 || (DocumentTypeId == null && !commit.ReuseExistingDocument))
            return ReferenceCommitStatus.TypeMissing;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var group = Require(lease.GroupId);
            if (!Holds(group, lease))
                return ReferenceCommitStatus.LostLease;

            var canonicalTaken = Documents.Any(document => !document.IsDeleted && DocumentCatalog.SamePath(document.StoredRelativePath, canonical));
            if (!canonicalTaken && DocumentTypeId == null)
                return ReferenceCommitStatus.TypeMissing;

            var matches = await hashMatches(cancellationToken);
            if (!Holds(group, lease))
                return ReferenceCommitStatus.LostLease;
            if (!matches)
                return ReferenceCommitStatus.HashRejected;

            JournalPaths.RejectStagedAddress(canonical);
            if (commit.InsertPersonFile)
            {
                PersonFiles.Add(new PersonFile
                {
                    PersonFileId = commit.PersonFileId,
                    EmployeeId = commit.EmployeeId,
                    FileTypeId = commit.FileTypeId,
                    FileAddress = canonical,
                    FileSize = commit.SizeBytes
                });
            }
            else
            {
                var existing = PersonFiles.FirstOrDefault(file => file.PersonFileId == commit.PersonFileId);
                if (existing == null)
                    return ReferenceCommitStatus.HashRejected;
                existing.FileAddress = canonical;
                existing.FileSize = commit.SizeBytes;
            }

            var pending = string.IsNullOrWhiteSpace(commit.PendingDeletePath)
                ? null
                : JournalPaths.Normalize(commit.PendingDeletePath);
            var referenced = pending != null && LiveReferenceStores(pending) && !DocumentCatalog.SamePath(pending, canonical);
            var plan = DocumentCatalog.Build(
                Documents,
                commit,
                canonical,
                referenced,
                DocumentTypeId,
                _clock.UtcNow,
                createdBy: null);
            if (plan.Insert != null)
                Documents.Add(plan.Insert);
            foreach (var document in plan.Retire)
                document.IsDeleted = true;

            commit.Item.FinalRelativePath = canonical;
            commit.Item.State = DocumentOperationState.ReferenceSwitched;
            commit.Item.PendingDeletePath = pending;
            var stored = Items.First(item => item.ItemId == commit.Item.ItemId);
            Copy(commit.Item, stored);
            return ReferenceCommitStatus.Committed;
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool LiveReferenceStores(string path)
    {
        if (PersonFiles.Any(file => DocumentCatalog.SamePath(file.FileAddress, path)))
            return true;
        if (Departments.Any(department => DocumentCatalog.SamePath(department.LogoPath, path)))
            return true;
        return Interviews.Any(interview =>
            DocumentCatalog.SamePath(interview.TranscriptPath, path)
            || DocumentCatalog.SamePath(interview.AudioPath, path));
    }

    private bool Holds(DocumentOperationGroup group, JournalLease lease)
        => JournalLeaseRules.Holds(group.LeaseOwner, group.LeaseVersion, group.LeaseUntil, lease.Owner, lease.Version, _clock.UtcNow);

    private DocumentOperationGroup Require(Guid groupId)
        => Groups.First(group => group.GroupId == groupId);

    private static JournalLease Lease(DocumentOperationGroup group)
        => new(group.GroupId, group.LeaseOwner!, group.LeaseVersion, group.LeaseUntil!.Value);

    private static DocumentOperationItem Clone(DocumentOperationItem item)
    {
        var copy = new DocumentOperationItem();
        Copy(item, copy);
        return copy;
    }

    private static void Copy(DocumentOperationItem source, DocumentOperationItem target)
    {
        target.ItemId = source.ItemId;
        target.GroupId = source.GroupId;
        target.Kind = source.Kind;
        target.State = source.State;
        target.Slot = source.Slot;
        target.StagedRelativePath = source.StagedRelativePath;
        target.FinalRelativePath = source.FinalRelativePath;
        target.PendingDeletePath = source.PendingDeletePath;
        target.ContentHash = source.ContentHash;
        target.PreallocatedPersonFileId = source.PreallocatedPersonFileId;
        target.FileTypeId = source.FileTypeId;
        target.OriginalFileName = source.OriginalFileName;
        target.SizeBytes = source.SizeBytes;
        target.AttemptCount = source.AttemptCount;
        target.LastError = source.LastError;
        target.CreatedAt = source.CreatedAt;
    }
}

internal sealed class MutableClock
{
    public DateTime UtcNow { get; set; } = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
}
