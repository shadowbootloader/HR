using HR.Services.Files;

namespace HR.Tests;

/// <summary>
/// In-memory journal store. It serializes callers with a mutex.
/// That is not SQL Server locking, and it does not prove unique-index races.
/// </summary>
public sealed class MemoryDocumentJournalStore : IDocumentJournalStore
{
    private readonly SemaphoreSlim _mutex = new(1, 1);
    private readonly List<StoredGroup> _groups = [];
    private readonly List<MemoryReference> _references = [];
    private bool _inTransaction;
    private StoredControl? _control = new(1, true);
    private List<StoredGroup>? _groupSnapshot;
    private List<StoredAudit>? _auditSnapshot;
    private List<StoredAlert>? _alertSnapshot;
    private long _rowToken = 1;

    public DateTime UtcNow { get; set; } = DateTime.UtcNow;
    public Exception? QueryFailure { get; set; }
    public bool QueryCompleted { get; set; } = true;
    public int LiveQueries { get; private set; }
    public List<StoredAudit> Audits { get; } = [];
    public List<StoredAlert> Alerts { get; } = [];

    public void SetControl(int? schemaVersion, bool? featureEnabled)
        => _control = schemaVersion == null || featureEnabled == null
            ? null
            : new StoredControl(schemaVersion.Value, featureEnabled.Value);

    public void AddReference(string source, string? path, bool isDeleted = false)
        => _references.Add(new MemoryReference(source, path, isDeleted));

    public void AddLivePath(string path)
        => AddReference("PersonFile", path);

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
        var stored = group.RowVersion.Length == 0
            ? group with { RowVersion = NextRowVersion() }
            : Clone(group)!;
        _groups.Add(stored);
        return new StoredWrite<StoredGroup>(StoredWriteStatus.Ok, Clone(stored));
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
            return new StoredWrite<StoredGroup>(StoredWriteStatus.Conflict, Clone(current));

        var mutation = update(Clone(current)!);
        if (mutation.Kind == GroupMutationKind.LeaseHeld)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.LeaseHeld, null);
        if (mutation.Kind == GroupMutationKind.LeaseExpired)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.LeaseExpired, null);
        if (mutation.Kind != GroupMutationKind.Apply || mutation.Group == null)
            return new StoredWrite<StoredGroup>(StoredWriteStatus.Rejected, null);

        var next = mutation.Group with { RowVersion = NextRowVersion() };
        _groups[index] = next;
        return new StoredWrite<StoredGroup>(StoredWriteStatus.Ok, Clone(next));
    }

    public Task AddAlertAsync(StoredAlert alert, CancellationToken cancellationToken)
    {
        Alerts.Add(alert);
        return Task.CompletedTask;
    }

    public Task AddAuditAsync(StoredAudit audit, CancellationToken cancellationToken)
    {
        Audits.Add(audit);
        return Task.CompletedTask;
    }

    public async Task<LiveReferenceQuery> QueryLiveReferenceAsync(string relativePath, CancellationToken cancellationToken)
    {
        using var held = await LockAsync(cancellationToken);
        LiveQueries++;
        if (QueryFailure != null)
            throw QueryFailure;
        if (JournalPath.Canon(relativePath) == null)
            throw new InvalidOperationException("Live reference path is empty or not a stored relative path.");
        if (!QueryCompleted)
            return new LiveReferenceQuery(false, false);
        var stores = _references.Any(row => JournalPath.Same(row.Path, relativePath));
        return new LiveReferenceQuery(true, stores);
    }

    public Task<DateTime> GetUtcNowAsync(CancellationToken cancellationToken)
        => Task.FromResult(UtcNow);

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        if (_inTransaction)
            return await action();

        await _mutex.WaitAsync(cancellationToken);
        _inTransaction = true;
        _groupSnapshot = _groups.Select(group => Clone(group)!).ToList();
        _auditSnapshot = Audits.ToList();
        _alertSnapshot = Alerts.ToList();
        try
        {
            return await action();
        }
        catch
        {
            _groups.Clear();
            _groups.AddRange(_groupSnapshot);
            Audits.Clear();
            Audits.AddRange(_auditSnapshot);
            Alerts.Clear();
            Alerts.AddRange(_alertSnapshot);
            throw;
        }
        finally
        {
            _groupSnapshot = null;
            _auditSnapshot = null;
            _alertSnapshot = null;
            _inTransaction = false;
            _mutex.Release();
        }
    }

    private byte[] NextRowVersion()
    {
        _rowToken++;
        return BitConverter.GetBytes(_rowToken);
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

    private sealed record MemoryReference(string Source, string? Path, bool IsDeleted);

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
