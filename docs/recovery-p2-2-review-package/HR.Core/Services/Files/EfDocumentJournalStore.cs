using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Files;

/// <summary>
/// Journal persistence on a caller-owned context. This type does not create or cache a context.
/// </summary>
public sealed class EfDocumentJournalStore : IDocumentJournalStore
{
    private readonly PersonnelDbContext _db;

    public EfDocumentJournalStore(PersonnelDbContext db)
    {
        _db = db;
    }

    public async Task<StoredControl?> ReadControlAsync(CancellationToken cancellationToken)
    {
        var row = await _db.DocumentStorageControls.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == 1, cancellationToken);
        return row == null ? null : new StoredControl(row.SchemaVersion, row.FeatureEnabled);
    }

    public async Task<IReadOnlyList<DocumentRecoveryOwner>> ListOpenOwnersAsync(CancellationToken cancellationToken)
    {
        var rows = await _db.DocumentOperationGroups.AsNoTracking()
            .Where(group => group.Open)
            .Select(group => new { group.OwnerKind, group.OwnerId })
            .ToListAsync(cancellationToken);
        return rows.Select(row => new DocumentRecoveryOwner(row.OwnerKind, row.OwnerId)).ToArray();
    }

    public async Task<StoredGroup?> FindGroupByIdempotencyAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        var group = await _db.DocumentOperationGroups.AsNoTracking()
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.IdempotencyKey == idempotencyKey, cancellationToken);
        return group == null ? null : ToSnapshot(group);
    }

    public async Task<StoredGroup?> FindGroupAsync(Guid groupId, CancellationToken cancellationToken)
    {
        var group = await _db.DocumentOperationGroups.AsNoTracking()
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.GroupId == groupId, cancellationToken);
        return group == null ? null : ToSnapshot(group);
    }

    public async Task<StoredWrite<StoredGroup>> InsertGroupAsync(StoredGroup group, CancellationToken cancellationToken)
    {
        var duplicateOwner = await _db.DocumentOperationGroups.AsNoTracking().AnyAsync(
            item => item.Open && item.OwnerKind == group.OwnerKind && item.OwnerId == group.OwnerId,
            cancellationToken);
        if (duplicateOwner)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.DuplicateOpenOwner, null);

        var duplicateKey = await FindGroupByIdempotencyAsync(group.IdempotencyKey, cancellationToken);
        if (duplicateKey != null)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.IdempotencyExists, duplicateKey);

        var entity = new DocumentOperationGroup
        {
            GroupId = group.GroupId,
            IdempotencyKey = group.IdempotencyKey,
            OwnerKind = group.OwnerKind,
            OwnerId = group.OwnerId,
            Open = group.Open,
            LeaseOwner = group.LeaseOwner,
            LeaseUntil = group.LeaseUntil,
            LeaseVersion = group.LeaseVersion,
            CreatedAt = group.CreatedAt,
            Items = group.Items.Select(item => new DocumentOperationItem
            {
                ItemId = item.ItemId,
                GroupId = group.GroupId,
                Kind = item.Kind,
                State = item.State,
                Slot = item.Slot,
                FinalRelativePath = item.FinalRelativePath,
                PendingDeletePath = item.PendingDeletePath,
                AttemptCount = item.AttemptCount,
                CreatedAt = group.CreatedAt
            }).ToList()
        };
        _db.DocumentOperationGroups.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        return new StoredWrite<StoredGroup>(StoredWriteStatus.Ok, ToSnapshot(entity));
    }

    public async Task<StoredWrite<StoredGroup>> UpdateGroupAsync(
        Guid groupId,
        byte[] expectedRowVersion,
        Func<StoredGroup, GroupMutation> update,
        CancellationToken cancellationToken)
    {
        var entity = await _db.DocumentOperationGroups
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.GroupId == groupId, cancellationToken);
        if (entity == null)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.NotFound, null);
        if (entity.RowVersion == null || !entity.RowVersion.AsSpan().SequenceEqual(expectedRowVersion))
            return new StoredWrite<StoredGroup>(StoredWriteStatus.Conflict, null);

        var mutation = update(ToSnapshot(entity));
        if (mutation.Kind == GroupMutationKind.LeaseHeld)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.LeaseHeld, null);
        if (mutation.Kind == GroupMutationKind.LeaseExpired)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.LeaseExpired, null);
        if (mutation.Kind != GroupMutationKind.Apply || mutation.Group == null)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.Rejected, null);

        Copy(entity, mutation.Group);
        _db.Entry(entity).Property(item => item.RowVersion).OriginalValue = expectedRowVersion;
        _db.Entry(entity).Property(item => item.Open).IsModified = true;
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.Entry(entity).State = EntityState.Detached;
            return new StoredWrite<StoredGroup>(StoredWriteStatus.Conflict, null);
        }

        return new StoredWrite<StoredGroup>(StoredWriteStatus.Ok, ToSnapshot(entity));
    }

    public async Task AddAlertAsync(StoredAlert alert, CancellationToken cancellationToken)
    {
        _db.DocumentOperationAlerts.Add(new DocumentOperationAlert
        {
            AlertId = alert.AlertId,
            GroupId = alert.GroupId,
            ItemId = alert.ItemId,
            CreatedAt = alert.CreatedAt,
            Summary = alert.Summary
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task AddAuditAsync(StoredAudit audit, CancellationToken cancellationToken)
    {
        _db.DocumentOperationAudits.Add(new DocumentOperationAudit
        {
            AuditId = audit.AuditId,
            GroupId = audit.GroupId,
            ItemId = audit.ItemId,
            Action = audit.Action,
            Actor = audit.Actor,
            Reason = audit.Reason,
            PriorState = audit.PriorState,
            NewState = audit.NewState,
            LeaseVersion = audit.LeaseVersion,
            At = audit.At
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<LiveReferenceQuery> QueryLiveReferenceAsync(string relativePath, CancellationToken cancellationToken)
    {
        var path = JournalPath.Normalize(relativePath)
            ?? throw new InvalidOperationException("Live reference path is empty.");
        var alternate = path.Replace('/', '\\');
        var document = await _db.Documents.AsNoTracking().AnyAsync(
            row => !row.IsDeleted && (row.StoredRelativePath == path || row.StoredRelativePath == alternate),
            cancellationToken);
        var personFile = await _db.PersonFiles.AsNoTracking().AnyAsync(
            row => row.FileAddress == path || row.FileAddress == alternate,
            cancellationToken);
        var logo = await _db.Departments.AsNoTracking().AnyAsync(
            row => row.LogoPath == path || row.LogoPath == alternate,
            cancellationToken);
        var interview = await _db.InterviewRecords.AsNoTracking().AnyAsync(
            row => row.TranscriptPath == path || row.TranscriptPath == alternate
                || row.AudioPath == path || row.AudioPath == alternate,
            cancellationToken);
        return new LiveReferenceQuery(true, document || personFile || logo || interview);
    }

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        if (_db.Database.CurrentTransaction != null)
            return await action();

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await action();
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static void Copy(DocumentOperationGroup entity, StoredGroup group)
    {
        entity.Open = group.Open;
        entity.LeaseOwner = group.LeaseOwner;
        entity.LeaseUntil = group.LeaseUntil;
        entity.LeaseVersion = group.LeaseVersion;
        foreach (var item in group.Items)
        {
            var current = entity.Items.Single(candidate => candidate.ItemId == item.ItemId);
            current.State = item.State;
            current.AttemptCount = item.AttemptCount;
            current.FinalRelativePath = item.FinalRelativePath;
            current.PendingDeletePath = item.PendingDeletePath;
        }
    }

    private static StoredGroup ToSnapshot(DocumentOperationGroup group)
        => new(
            group.GroupId,
            group.IdempotencyKey,
            group.OwnerKind,
            group.OwnerId,
            group.Open,
            group.LeaseOwner,
            group.LeaseUntil,
            group.LeaseVersion,
            group.RowVersion == null ? [] : group.RowVersion.ToArray(),
            group.CreatedAt,
            group.Items.Select(item => new StoredItem(
                item.ItemId,
                item.GroupId,
                item.Kind,
                item.State,
                item.Slot,
                item.FinalRelativePath,
                item.PendingDeletePath,
                item.AttemptCount)).ToArray());
}
