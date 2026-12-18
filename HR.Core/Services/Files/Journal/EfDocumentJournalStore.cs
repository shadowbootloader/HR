using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HR.Services.Files;

internal sealed class EfDocumentJournalStore : IDocumentJournalStore
{
    private readonly PersonnelDbContext _db;

    public EfDocumentJournalStore(PersonnelDbContext db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public async Task<JournalLease?> ClaimAsync(Guid groupId, string leaseOwner, CancellationToken cancellationToken)
    {
        var held = await ReadHeldAsync(groupId, leaseOwner, cancellationToken);
        if (held != null)
            return held;

        var current = await ReloadGroupAsync(groupId, cancellationToken);
        if (current == null || !current.Open || current.RowVersion == null || current.RowVersion.Length == 0)
            return null;

        var updated = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE DocumentOperationGroup
            SET LeaseOwner = {leaseOwner},
                LeaseUntil = DATEADD(minute, 2, SYSUTCDATETIME()),
                LeaseVersion = LeaseVersion + 1
            WHERE GroupId = {groupId}
              AND [Open] = 1
              AND RowVersion = {current.RowVersion}
              AND (LeaseUntil IS NULL OR LeaseOwner IS NULL OR LeaseUntil <= SYSUTCDATETIME())
            """, cancellationToken);
        if (updated == 0)
            return null;

        await ReloadGroupAsync(groupId, cancellationToken);
        return await ReadHeldAsync(groupId, leaseOwner, cancellationToken);
    }

    public async Task<JournalLease?> RenewAsync(JournalLease lease, CancellationToken cancellationToken)
    {
        var updated = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE DocumentOperationGroup
            SET LeaseUntil = DATEADD(minute, 2, SYSUTCDATETIME())
            WHERE GroupId = {lease.GroupId}
              AND LeaseOwner = {lease.Owner}
              AND LeaseVersion = {lease.Version}
              AND LeaseUntil > SYSUTCDATETIME()
            """, cancellationToken);
        if (updated == 0)
            return null;
        return await ReadHeldAsync(lease.GroupId, lease.Owner, cancellationToken);
    }

    public async Task<DocumentOperationGroup?> ReadGroupAsync(Guid groupId, CancellationToken cancellationToken)
        => await _db.DocumentOperationGroups.AsNoTracking()
            .FirstOrDefaultAsync(group => group.GroupId == groupId, cancellationToken);

    public async Task<IReadOnlyList<DocumentOperationItem>> ReadItemsAsync(Guid groupId, CancellationToken cancellationToken)
        => await _db.DocumentOperationItems.AsNoTracking()
            .Where(item => item.GroupId == groupId)
            .OrderBy(item => item.CreatedAt)
            .ThenBy(item => item.ItemId)
            .ToListAsync(cancellationToken);

    public Task<bool> TryUpdateItemAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken)
        => UpdateItemAsync(lease, item, cancellationToken);

    public async Task<bool> TryMarkNeedsAttentionAsync(
        JournalLease lease,
        DocumentOperationItem item,
        string priorState,
        string summary,
        CancellationToken cancellationToken)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        DetachJournalGraph(lease.GroupId);
        var updated = await UpdateItemCoreAsync(lease, item, cancellationToken);
        if (!updated)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }

        var text = Trim(summary, 1000);
        _db.DocumentOperationAlerts.Add(new DocumentOperationAlert
        {
            AlertId = Guid.NewGuid(),
            GroupId = lease.GroupId,
            ItemId = item.ItemId,
            CreatedAt = DateTime.UtcNow,
            Summary = text
        });
        _db.DocumentOperationAudits.Add(new DocumentOperationAudit
        {
            AuditId = Guid.NewGuid(),
            GroupId = lease.GroupId,
            ItemId = item.ItemId,
            Action = DocumentOperationAuditAction.EnteredNeedsManualAttention,
            Actor = Trim(lease.Owner, 100),
            Reason = text,
            PriorState = Trim(priorState, 40),
            NewState = DocumentOperationState.NeedsManualAttention,
            LeaseVersion = lease.Version,
            At = DateTime.UtcNow
        });
        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> TryCloseIfCompletedAsync(JournalLease lease, CancellationToken cancellationToken)
    {
        var updated = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE g
            SET g.[Open] = 0
            FROM DocumentOperationGroup AS g
            WHERE g.GroupId = {lease.GroupId}
              AND g.LeaseOwner = {lease.Owner}
              AND g.LeaseVersion = {lease.Version}
              AND g.LeaseUntil > SYSUTCDATETIME()
              AND NOT EXISTS (
                  SELECT 1 FROM DocumentOperationItem AS i
                  WHERE i.GroupId = g.GroupId AND i.State <> N'Completed')
            """, cancellationToken);
        if (updated == 0)
            return false;

        var tracked = _db.DocumentOperationGroups.Local.FirstOrDefault(group => group.GroupId == lease.GroupId);
        if (tracked != null)
        {
            tracked.Open = false;
            _db.Entry(tracked).State = EntityState.Unchanged;
        }
        return true;
    }

    public async Task<string?> FindReusablePathAsync(Guid employeeId, string contentHash, CancellationToken cancellationToken)
        => await _db.Documents.AsNoTracking()
            .Where(document => document.EmployeeId == employeeId
                && !document.IsDeleted
                && document.Sha256 == contentHash)
            .Select(document => document.StoredRelativePath)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<byte?> ResolveDocumentTypeIdAsync(byte fileTypeId, CancellationToken cancellationToken)
    {
        var title = await _db.FileTypes.AsNoTracking()
            .Where(type => type.FileTypeId == fileTypeId)
            .Select(type => type.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(title))
            return null;

        return await _db.DocumentTypes.AsNoTracking()
            .Where(type => type.Title == title)
            .Select(type => (byte?)type.DocumentTypeId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<ReferenceCommitStatus> TryCommitReferenceAsync(
        JournalLease lease,
        ReferenceCommit commit,
        Func<CancellationToken, Task<bool>> hashMatches,
        CancellationToken cancellationToken)
    {
        if (!JournalPaths.TryCanonicalize(commit.StoredPath, out var canonical) || JournalPaths.IsStaged(canonical))
            return ReferenceCommitStatus.RejectedPath;

        if (commit.FileTypeId == 0)
            return ReferenceCommitStatus.TypeMissing;
        var documentTypeId = await ResolveDocumentTypeIdAsync(commit.FileTypeId, cancellationToken);
        if (documentTypeId == null && !commit.ReuseExistingDocument)
            return ReferenceCommitStatus.TypeMissing;

        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryAppLockAsync(JournalPaths.LockResource(canonical), cancellationToken))
        {
            await tx.RollbackAsync(cancellationToken);
            return ReferenceCommitStatus.LockFailed;
        }

        if (!await hashMatches(cancellationToken))
        {
            await tx.RollbackAsync(cancellationToken);
            return ReferenceCommitStatus.HashRejected;
        }

        DetachJournalGraph(lease.GroupId);
        JournalPaths.RejectStagedAddress(canonical);
        if (commit.InsertPersonFile)
        {
            _db.PersonFiles.Add(new PersonFile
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
            var existing = await _db.PersonFiles.FirstOrDefaultAsync(
                file => file.PersonFileId == commit.PersonFileId, cancellationToken);
            if (existing == null)
            {
                await tx.RollbackAsync(cancellationToken);
                return ReferenceCommitStatus.HashRejected;
            }
            existing.FileAddress = canonical;
            existing.FileSize = commit.SizeBytes;
        }

        await ApplyCertificateAsync(commit, cancellationToken);
        await ApplyDocumentAsync(commit, canonical, documentTypeId, cancellationToken);

        commit.Item.FinalRelativePath = canonical;
        commit.Item.State = DocumentOperationState.ReferenceSwitched;
        commit.Item.PendingDeletePath = string.IsNullOrWhiteSpace(commit.PendingDeletePath)
            ? null
            : JournalPaths.Normalize(commit.PendingDeletePath);
        commit.Item.LastError = null;

        await _db.SaveChangesAsync(cancellationToken);
        var fenced = await UpdateItemCoreAsync(lease, commit.Item, cancellationToken);
        if (!fenced)
        {
            await tx.RollbackAsync(cancellationToken);
            return ReferenceCommitStatus.LostLease;
        }

        await tx.CommitAsync(cancellationToken);
        return ReferenceCommitStatus.Committed;
    }

    private async Task ApplyCertificateAsync(ReferenceCommit commit, CancellationToken cancellationToken)
    {
        if (commit.CertificateKind is not char kind || commit.CertificateOwnerId is not Guid ownerId)
            return;

        switch (kind)
        {
            case 'e':
                var education = await _db.Educations.FirstOrDefaultAsync(row => row.EducationId == ownerId, cancellationToken);
                if (education != null)
                    education.CertificateFileId = commit.PersonFileId;
                break;
            case 'c':
                var course = await _db.Courses.FirstOrDefaultAsync(row => row.CourseId == ownerId, cancellationToken);
                if (course != null)
                    course.CertificateFileId = commit.PersonFileId;
                break;
            case 'l':
                var language = await _db.EmployeeLanguages.FirstOrDefaultAsync(row => row.EmployeeLanguageId == ownerId, cancellationToken);
                if (language != null)
                    language.CertificateFileId = commit.PersonFileId;
                break;
            case 's':
                var software = await _db.EmployeeSoftwares.FirstOrDefaultAsync(row => row.EmployeeSoftwareId == ownerId, cancellationToken);
                if (software != null)
                    software.CertificateFileId = commit.PersonFileId;
                break;
        }
    }

    private async Task ApplyDocumentAsync(
        ReferenceCommit commit,
        string canonical,
        byte? documentTypeId,
        CancellationToken cancellationToken)
    {
        if (commit.ReuseExistingDocument)
        {
            if (!string.IsNullOrWhiteSpace(commit.PendingDeletePath))
            {
                var previous = JournalPaths.Normalize(commit.PendingDeletePath);
                var retired = await _db.Documents
                    .Where(document => document.EmployeeId == commit.EmployeeId
                        && !document.IsDeleted
                        && document.StoredRelativePath == previous
                        && document.StoredRelativePath != canonical)
                    .ToListAsync(cancellationToken);
                foreach (var document in retired)
                    document.IsDeleted = true;
            }
            return;
        }

        Document? current = null;
        if (!string.IsNullOrWhiteSpace(commit.PendingDeletePath))
        {
            var previous = JournalPaths.Normalize(commit.PendingDeletePath);
            current = await _db.Documents.FirstOrDefaultAsync(
                document => document.EmployeeId == commit.EmployeeId
                    && !document.IsDeleted
                    && document.StoredRelativePath == previous,
                cancellationToken);
        }
        if (current != null)
        {
            current.StoredRelativePath = canonical;
            current.Sha256 = commit.ContentHash;
            current.SizeBytes = commit.SizeBytes;
            current.OriginalFileName = Trim(commit.OriginalFileName, 260);
            current.ContentType = Trim(commit.ContentType, 127);
            return;
        }

        if (documentTypeId == null)
            throw new InvalidOperationException("Document type is missing.");

        _db.Documents.Add(new Document
        {
            DocumentId = Guid.NewGuid(),
            EmployeeId = commit.EmployeeId,
            DocumentTypeId = documentTypeId.Value,
            OriginalFileName = Trim(commit.OriginalFileName, 260),
            StoredRelativePath = canonical,
            ContentType = Trim(commit.ContentType, 127),
            SizeBytes = commit.SizeBytes,
            Sha256 = commit.ContentHash,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = Trim(DocumentLinkService.Actor, 100),
            IsDeleted = false
        });
    }

    private async Task<bool> TryAppLockAsync(string resource, CancellationToken cancellationToken)
    {
        if (_db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) != true)
            return true;

        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sp_getapplock
                @Resource = @resource,
                @LockMode = N'Exclusive',
                @LockOwner = N'Transaction',
                @LockTimeout = 10000;
            SELECT @result;
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@resource";
        parameter.Value = resource;
        command.Parameters.Add(parameter);
        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        var code = scalar == null || scalar is DBNull ? -999 : Convert.ToInt32(scalar);
        return code is 0 or 1;
    }

    private async Task<bool> UpdateItemAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        DetachJournalGraph(lease.GroupId);
        var updated = await UpdateItemCoreAsync(lease, item, cancellationToken);
        if (!updated)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<bool> UpdateItemCoreAsync(JournalLease lease, DocumentOperationItem item, CancellationToken cancellationToken)
    {
        var updated = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE i
            SET i.State = {item.State},
                i.AttemptCount = {item.AttemptCount},
                i.LastError = {(object?)Trim(item.LastError, 1000)},
                i.FinalRelativePath = {(object?)item.FinalRelativePath},
                i.PendingDeletePath = {(object?)item.PendingDeletePath}
            FROM DocumentOperationItem AS i
            INNER JOIN DocumentOperationGroup AS g ON g.GroupId = i.GroupId
            WHERE i.ItemId = {item.ItemId}
              AND g.LeaseOwner = {lease.Owner}
              AND g.LeaseVersion = {lease.Version}
              AND g.LeaseUntil > SYSUTCDATETIME()
            """, cancellationToken);
        return updated == 1;
    }

    private async Task<JournalLease?> ReadHeldAsync(Guid groupId, string leaseOwner, CancellationToken cancellationToken)
    {
        var rows = await _db.Database.SqlQuery<HeldLeaseRow>($"""
            SELECT LeaseVersion, LeaseUntil
            FROM DocumentOperationGroup
            WHERE GroupId = {groupId}
              AND [Open] = 1
              AND LeaseOwner = {leaseOwner}
              AND LeaseUntil > SYSUTCDATETIME()
            """).ToListAsync(cancellationToken);
        var row = rows.FirstOrDefault();
        if (row?.LeaseUntil == null)
            return null;
        return new JournalLease(groupId, leaseOwner, row.LeaseVersion, DateTime.SpecifyKind(row.LeaseUntil.Value, DateTimeKind.Utc));
    }

    private async Task<DocumentOperationGroup?> ReloadGroupAsync(Guid groupId, CancellationToken cancellationToken)
    {
        var local = _db.DocumentOperationGroups.Local.FirstOrDefault(group => group.GroupId == groupId);
        if (local != null)
        {
            await _db.Entry(local).ReloadAsync(cancellationToken);
            return local;
        }
        return await _db.DocumentOperationGroups.FirstOrDefaultAsync(group => group.GroupId == groupId, cancellationToken);
    }

    private void DetachJournalGraph(Guid groupId)
    {
        foreach (var entry in _db.ChangeTracker.Entries<DocumentOperationItem>().Where(entry => entry.Entity.GroupId == groupId).ToList())
            entry.State = EntityState.Detached;
        foreach (var entry in _db.ChangeTracker.Entries<DocumentOperationGroup>().Where(entry => entry.Entity.GroupId == groupId).ToList())
            entry.State = EntityState.Detached;
    }

    private static string Trim(string? value, int max)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        return value.Length <= max ? value : value[..max];
    }

    private sealed class HeldLeaseRow
    {
        public long LeaseVersion { get; set; }
        public DateTime? LeaseUntil { get; set; }
    }
}
