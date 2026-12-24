using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Services.Data
{
    /// <summary>
    /// Process-wide count of EF Core SaveChanges and explicit transactions.
    /// Success, failure, and cancellation all release the count.
    /// </summary>
    public static class DatabaseSaveActivity
    {
        private static readonly object Gate = new();
        private static int _count;
        private static TaskCompletionSource _idle = Completed();

        public static bool IsBusy => Volatile.Read(ref _count) > 0;

        public static IDisposable Enter()
        {
            Increment();
            return new Releaser();
        }

        public static void Increment()
        {
            lock (Gate)
            {
                if (_count == 0)
                    _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _count++;
            }
        }

        public static void Decrement()
        {
            lock (Gate)
            {
                if (_count == 0)
                    return;
                _count--;
                if (_count == 0)
                    _idle.TrySetResult();
            }
        }

        public static async Task WaitUntilIdleAsync(CancellationToken cancellationToken = default)
        {
            while (true)
            {
                Task wait;
                lock (Gate)
                {
                    if (_count == 0)
                        return;
                    wait = _idle.Task;
                }

                await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public static void ResetForTests()
        {
            lock (Gate)
            {
                _count = 0;
                _idle.TrySetResult();
                _idle = Completed();
            }
        }

        private static TaskCompletionSource Completed()
        {
            var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            idle.TrySetResult();
            return idle;
        }

        private sealed class Releaser : IDisposable
        {
            private int _disposed;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                    Decrement();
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
            DatabaseSaveActivity.Increment();
            return result;
        }

        public ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.Increment();
            return ValueTask.FromResult(result);
        }

        public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            DatabaseSaveActivity.Decrement();
            return result;
        }

        public ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.Decrement();
            return ValueTask.FromResult(result);
        }

        public void SaveChangesFailed(DbContextErrorEventData eventData)
            => DatabaseSaveActivity.Decrement();

        public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.Decrement();
            return Task.CompletedTask;
        }

        public void SaveChangesCanceled(DbContextEventData eventData)
            => DatabaseSaveActivity.Decrement();

        public Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.Decrement();
            return Task.CompletedTask;
        }

        public DbTransaction TransactionStarted(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result)
        {
            DatabaseSaveActivity.Increment();
            return result;
        }

        public ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.Increment();
            return ValueTask.FromResult(result);
        }

        public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
            => DatabaseSaveActivity.Decrement();

        public Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.Decrement();
            return Task.CompletedTask;
        }

        public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
            => DatabaseSaveActivity.Decrement();

        public Task TransactionRolledBackAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.Decrement();
            return Task.CompletedTask;
        }

        public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
            => DatabaseSaveActivity.Decrement();

        public Task TransactionFailedAsync(
            DbTransaction transaction,
            TransactionErrorEventData eventData,
            CancellationToken cancellationToken = default)
        {
            DatabaseSaveActivity.Decrement();
            return Task.CompletedTask;
        }
    }
}
