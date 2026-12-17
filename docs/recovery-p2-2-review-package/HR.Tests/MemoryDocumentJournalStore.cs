using HR.Services.Files;

namespace HR.Tests;

/// <summary>In-memory journal store. It does not open SQL Server.</summary>
public sealed class MemoryDocumentJournalStore : IDocumentJournalStore
{
    private readonly SemaphoreSlim _mutex = new(1, 1);
    private readonly List<StoredGroup> _groups = [];
    private readonly HashSet<string> _livePaths = new(StringComparer.OrdinalIgnoreCase);
    private bool _inTransaction;
    private StoredControl? _control = new(1, true);
    private List<StoredGroup>? _snapshot;

    public Exception? QueryFailure { get; set; }
    public bool QueryCompleted { get; set; } = true;
    public int LiveQueries { get; private set; }

    public void SetControl(int? schemaVersion, bool? featureEnabled)
        => _control = schemaVersion == null || featureEnabled == null
            ? null
            : new StoredControl(schemaVersion.Value, featureEnabled.Value);

    public void AddLivePath(string path)
    {
        var normalized = JournalPath.Normalize(path);
        if (normalized != null)
            _livePaths.Add(normalized);
    }

    public async Task<StoredControl?> ReadControlAsync(CancellationToken cancellationToken)
    {
        using var held = await LockAsync(cancellationToken);
        return _control;
    }

    public async Task<IReadOnlyList<DocumentRecoveryOwner>> ListOpenOwnersAsync(CancellationToken cancellationToken)
    {
        using var held = await LockAsync(cancellationToken);
        return _groups.Where(group => group.Open)
            .Select(group => new DocumentRecoveryOwner(group.OwnerKind, group.OwnerId))
            .ToArray();
    }

    public async Task<StoredGroup?> FindGroupByIdempotencyAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        using var held = await LockAsync(cancellationToken);
        return Clone(_groups.SingleOrDefault(group => group.IdempotencyKey == idempotencyKey));
    }

    public async Task<StoredGroup?> FindGroupAsync(Guid groupId, CancellationToken cancellationToken)
    {
        using var held = await LockAsync(cancellationToken);
        return Clone(_groups.SingleOrDefault(group => group.GroupId == groupId));
    }

    public async Task<StoredWrite<StoredGroup>> InsertGroupAsync(StoredGroup group, CancellationToken cancellationToken)
    {
        using var held = await LockAsync(cancellationToken);
        var existing = _groups.SingleOrDefault(item => item.IdempotencyKey == group.IdempotencyKey);
        if (existing != null)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.IdempotencyExists, Clone(existing));
        if (_groups.Any(item => item.Open && item.OwnerKind == group.OwnerKind && item.OwnerId == group.OwnerId))
            return new StoredWrite<StoredGroup>(StoredWriteStatus.DuplicateOpenOwner, null);
        _groups.Add(Clone(group)!);
        return new StoredWrite<StoredGroup>(StoredWriteStatus.Ok, Clone(group));
    }

    public async Task<StoredWrite<StoredGroup>> UpdateGroupAsync(
        Guid groupId,
        byte[] expectedRowVersion,
        Func<StoredGroup, GroupMutation> update,
        CancellationToken cancellationToken)
    {
        using var held = await LockAsync(cancellationToken);
        var index = _groups.FindIndex(group => group.GroupId == groupId);
        if (index < 0)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.NotFound, null);
        var current = _groups[index];
        if (!current.RowVersion.AsSpan().SequenceEqual(expectedRowVersion))
            return new StoredWrite<StoredGroup>(StoredWriteStatus.Conflict, null);

        var mutation = update(Clone(current)!);
        if (mutation.Kind == GroupMutationKind.LeaseHeld)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.LeaseHeld, null);
        if (mutation.Kind == GroupMutationKind.LeaseExpired)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.LeaseExpired, null);
        if (mutation.Kind != GroupMutationKind.Apply || mutation.Group == null)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.Rejected, null);

        var next = mutation.Group with { RowVersion = Increment(current.RowVersion) };
        _groups[index] = next;
        return new StoredWrite<StoredGroup>(StoredWriteStatus.Ok, Clone(next));
    }

    public Task AddAlertAsync(StoredAlert alert, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task AddAuditAsync(StoredAudit audit, CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<LiveReferenceQuery> QueryLiveReferenceAsync(string relativePath, CancellationToken cancellationToken)
    {
        using var held = await LockAsync(cancellationToken);
        LiveQueries++;
        if (QueryFailure != null)
            throw QueryFailure;
        var path = JournalPath.Normalize(relativePath)
            ?? throw new InvalidOperationException("Live reference path is empty.");
        if (!QueryCompleted)
            return new LiveReferenceQuery(false, false);
        return new LiveReferenceQuery(true, _livePaths.Contains(path));
    }

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        if (_inTransaction)
            return await action();

        await _mutex.WaitAsync(cancellationToken);
        _inTransaction = true;
        _snapshot = _groups.Select(group => Clone(group)!).ToList();
        try
        {
            return await action();
        }
        catch
        {
            _groups.Clear();
            _groups.AddRange(_snapshot);
            throw;
        }
        finally
        {
            _snapshot = null;
            _inTransaction = false;
            _mutex.Release();
        }
    }

    private async Task<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        if (_inTransaction)
            return EmptyLock.Instance;
        await _mutex.WaitAsync(cancellationToken);
        return new Releaser(_mutex);
    }

    private static StoredGroup? Clone(StoredGroup? group)
        => group == null
            ? null
            : group with
            {
                RowVersion = group.RowVersion.ToArray(),
                Items = group.Items.ToArray()
            };

    private static byte[] Increment(byte[] current)
    {
        var next = current.Length == 0 ? new byte[8] : current.ToArray();
        for (var index = next.Length - 1; index >= 0; index--)
        {
            next[index]++;
            if (next[index] != 0)
                break;
        }
        return next;
    }

    private sealed class Releaser : IDisposable
    {
        private readonly SemaphoreSlim _mutex;
        public Releaser(SemaphoreSlim mutex) => _mutex = mutex;
        public void Dispose() => _mutex.Release();
    }

    private sealed class EmptyLock : IDisposable
    {
        public static readonly EmptyLock Instance = new();
        public void Dispose() { }
    }
}
