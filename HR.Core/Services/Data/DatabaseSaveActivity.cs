using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Services.Data
{
    /// <summary>
    /// Process-wide EF Core save and explicit-transaction activity.
    /// SaveChanges uses a counter. Explicit transactions are tracked by the
    /// <see cref="DbTransaction"/> instance and pruned when they finish or are disposed.
    /// </summary>
    public static class DatabaseSaveActivity
    {
        private static readonly object Gate = new();
        private static readonly HashSet<DbTransaction> Transactions = new();
        private static int _saveCount;

        public static bool IsBusy
        {
            get
            {
                lock (Gate)
                {
                    PruneFinished_NoLock();
                    return _saveCount > 0 || Transactions.Count > 0;
                }
            }
        }

        public static IDisposable Enter()
        {
            IncrementSave();
            return new Releaser();
        }

        public static void IncrementSave()
        {
            lock (Gate)
            {
                PruneFinished_NoLock();
                _saveCount++;
            }
        }

        public static void DecrementSave()
        {
            lock (Gate)
            {
                if (_saveCount > 0)
                    _saveCount--;
                PruneFinished_NoLock();
            }
        }

        public static void TrackTransaction(DbTransaction? transaction)
        {
            if (transaction == null)
                return;

            lock (Gate)
            {
                PruneFinished_NoLock();
                if (IsFinished(transaction))
                    return;
                Transactions.Add(transaction);
            }
        }

        public static void UntrackTransaction(DbTransaction? transaction)
        {
            lock (Gate)
            {
                if (transaction != null)
                    Transactions.Remove(transaction);
                PruneFinished_NoLock();
            }
        }

        public static async Task WaitUntilIdleAsync(CancellationToken cancellationToken = default)
        {
            while (true)
            {
                lock (Gate)
                {
                    PruneFinished_NoLock();
                    if (_saveCount == 0 && Transactions.Count == 0)
                        return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
            }
        }

        public static void ResetForTests()
        {
            lock (Gate)
            {
                _saveCount = 0;
                Transactions.Clear();
            }
        }

        private static void PruneFinished_NoLock()
            => Transactions.RemoveWhere(IsFinished);

        private static bool IsFinished(DbTransaction transaction)
        {
            try
            {
                return transaction.Connection == null;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private sealed class Releaser : IDisposable
        {
            private int _disposed;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                    DecrementSave();
            }
        }
    }

    /// <summary>
    /// Feeds <see cref="DatabaseSaveActivity"/> from EF Core SaveChanges and explicit transactions.
    /// </summary>
    public sealed class DatabaseSaveActivityInterceptor : ISaveChangesInterceptor, IDbTransactionInterceptor
    {
        public static DatabaseSaveActivityInterceptor Instance { get; } = new();

        public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            DatabaseSaveActivity.IncrementSave();
            return result;
        }

        public ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.IncrementSave();
            return ValueTask.FromResult(result);
        }

        public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            DatabaseSaveActivity.DecrementSave();
            return result;
        }

        public ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.DecrementSave();
            return ValueTask.FromResult(result);
        }

        public void SaveChangesFailed(DbContextErrorEventData eventData)
            => DatabaseSaveActivity.DecrementSave();

        public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.DecrementSave();
            return Task.CompletedTask;
        }

        public void SaveChangesCanceled(DbContextEventData eventData)
            => DatabaseSaveActivity.DecrementSave();

        public Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.DecrementSave();
            return Task.CompletedTask;
        }

        public DbTransaction TransactionStarted(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result)
        {
            DatabaseSaveActivity.TrackTransaction(result);
            return result;
        }

        public ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.TrackTransaction(result);
            return ValueTask.FromResult(result);
        }

        public DbTransaction TransactionUsed(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result)
        {
            DatabaseSaveActivity.TrackTransaction(result);
            return result;
        }

        public ValueTask<DbTransaction> TransactionUsedAsync(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.TrackTransaction(result);
            return ValueTask.FromResult(result);
        }

        public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
            => DatabaseSaveActivity.UntrackTransaction(transaction);

        public Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.UntrackTransaction(transaction);
            return Task.CompletedTask;
        }

        public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
            => DatabaseSaveActivity.UntrackTransaction(transaction);

        public Task TransactionRolledBackAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.UntrackTransaction(transaction);
            return Task.CompletedTask;
        }

        public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
            => DatabaseSaveActivity.UntrackTransaction(transaction);

        public Task TransactionFailedAsync(
            DbTransaction transaction,
            TransactionErrorEventData eventData,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.UntrackTransaction(transaction);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Registers the save interceptor and the EF Core transaction-disposed event
    /// that <see cref="IDbTransactionInterceptor"/> does not expose.
    /// </summary>
    public static class DatabaseSaveActivityOptions
    {
        public static void Register(DbContextOptionsBuilder options)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.AddInterceptors(DatabaseSaveActivityInterceptor.Instance);
            options.LogTo(
                static (eventId, _) => eventId == RelationalEventId.TransactionDisposed,
                static eventData =>
                {
                    if (eventData is TransactionEventData transactionEvent)
                        DatabaseSaveActivity.UntrackTransaction(transactionEvent.Transaction);
                });
        }
    }
}
