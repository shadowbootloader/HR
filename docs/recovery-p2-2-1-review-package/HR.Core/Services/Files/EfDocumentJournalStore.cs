using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Files;

/// <summary>
/// Journal persistence on a caller-owned context. This type does not create or cache a context.
/// Reads that need a fresh <c>rowversion</c> detach any already tracked group first, then query.
/// A concurrency failure detaches that group, its items, and any journal rows still marked Added.
/// <see cref="InTransactionAsync"/> commits only when the delegate returns without throwing.
/// If the context already has a transaction, this type does not commit it. The caller does.
/// A transaction around the live-reference selects is READ COMMITTED unless the caller changed it.
/// Those selects do not take range locks, so they do not stop a concurrent insert of a reference.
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
        DetachTrackedGroup(groupId);
        var group = await _db.DocumentOperationGroups.AsNoTracking()
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.GroupId == groupId, cancellationToken);
        return group == null ? null : ToSnapshot(group);
    }

    public async Task<StoredWrite<StoredGroup>> InsertGroupAsync(StoredGroup group, CancellationToken cancellationToken)
    {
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
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            DetachPendingJournalAdds();
            if (!JournalUniqueConflict.TryClassify(ex, out var kind))
                throw;
            if (kind == JournalUniqueConflictKind.IdempotencyKey)
            {
                var winner = await FindGroupByIdempotencyAsync(group.IdempotencyKey, cancellationToken);
                return new StoredWrite<StoredGroup>(StoredWriteStatus.IdempotencyExists, winner);
            }

            var openWinner = await _db.DocumentOperationGroups.AsNoTracking()
                .Include(item => item.Items)
                .SingleOrDefaultAsync(
                    item => item.Open && item.OwnerKind == group.OwnerKind && item.OwnerId == group.OwnerId,
                    cancellationToken);
            return new StoredWrite<StoredGroup>(
                StoredWriteStatus.DuplicateOpenOwner,
                openWinner == null ? null : ToSnapshot(openWinner));
        }

        return new StoredWrite<StoredGroup>(StoredWriteStatus.Ok, ToSnapshot(entity));
    }

    public async Task<StoredWrite<StoredGroup>> UpdateGroupAsync(
        Guid groupId,
        byte[] expectedRowVersion,
        Func<StoredGroup, GroupMutation> update,
        CancellationToken cancellationToken)
    {
        DetachTrackedGroup(groupId);
        var entity = await _db.DocumentOperationGroups
            .Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.GroupId == groupId, cancellationToken);
        if (entity == null)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.NotFound, null);
        if (entity.RowVersion == null || !entity.RowVersion.AsSpan().SequenceEqual(expectedRowVersion))
            return new StoredWrite<StoredGroup>(StoredWriteStatus.Conflict, ToSnapshot(entity));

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
            DetachTrackedGroup(groupId);
            DetachPendingJournalAdds();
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
        if (JournalPath.Canon(relativePath) == null)
            throw new InvalidOperationException("Live reference path is empty or not a stored relative path.");

        // Both sides are normalized in SQL. IsDeleted is not a reason to ignore a Document path.
        // This statement does not lock the reference tables. It is not W30 deletion authorization.
        var count = await _db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value]
            FROM (
                SELECT [StoredRelativePath] AS [Path] FROM [Document]
                UNION ALL
                SELECT [FileAddress] FROM [PersonFile]
                UNION ALL
                SELECT [LogoPath] FROM [Department]
                UNION ALL
                SELECT [TranscriptPath] FROM [InterviewRecord]
                UNION ALL
                SELECT [AudioPath] FROM [InterviewRecord]
            ) AS [refs]
            WHERE LOWER(TRIM(N'/' FROM LTRIM(RTRIM(REPLACE(ISNULL([Path], N''), NCHAR(92), N'/')))))
                = LOWER(TRIM(N'/' FROM LTRIM(RTRIM(REPLACE({relativePath}, NCHAR(92), N'/')))))
              AND LOWER(TRIM(N'/' FROM LTRIM(RTRIM(REPLACE(ISNULL([Path], N''), NCHAR(92), N'/'))))) NOT IN (N'', N'—')
              AND CHARINDEX(N'..', REPLACE(ISNULL([Path], N''), NCHAR(92), N'/')) = 0
              AND CHARINDEX(N':', ISNULL([Path], N'')) = 0
            """).SingleAsync(cancellationToken);
        return new LiveReferenceQuery(true, count > 0);
    }

    public async Task<DateTime> GetUtcNowAsync(CancellationToken cancellationToken)
    {
        var value = await _db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(cancellationToken);
        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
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

    private void DetachTrackedGroup(Guid groupId)
    {
        var local = _db.DocumentOperationGroups.Local.FirstOrDefault(group => group.GroupId == groupId);
        foreach (var item in _db.DocumentOperationItems.Local.Where(item => item.GroupId == groupId).ToList())
            _db.Entry(item).State = EntityState.Detached;
        if (local != null)
            _db.Entry(local).State = EntityState.Detached;
    }

    private void DetachPendingJournalAdds()
    {
        foreach (var entry in _db.ChangeTracker.Entries().ToList())
        {
            if (entry.State != EntityState.Added)
                continue;
            if (entry.Entity is DocumentOperationGroup or DocumentOperationItem or DocumentOperationAlert or DocumentOperationAudit)
                entry.State = EntityState.Detached;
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
