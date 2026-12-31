using System.Collections.Concurrent;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Serializes aggregation attach, compute, and publish per cycle.
    /// SQL Server locks the cycle row until commit. Other providers use a process gate.
    /// </summary>
    internal static class EvaluationCycleAggregationCoordinator
    {
        private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Gates = new();

        /// <summary>
        /// Optional test probe invoked after the cycle lock is held and before the mutation body.
        /// Production code leaves this null.
        /// </summary>
        internal static Func<Guid, Task>? AfterLockProbe { get; set; }

        public static async Task ExecuteForOptionalCycleAsync(
            PersonnelDbContext db,
            Guid? cycleId,
            Func<Task> action)
        {
            if (cycleId is Guid id && id != Guid.Empty)
            {
                await ExecuteAsync(db, id, action);
                return;
            }

            await action();
        }

        public static async Task ExecuteAsync(PersonnelDbContext db, Guid cycleId, Func<Task> action)
        {
            await ExecuteAsync(db, cycleId, async () =>
            {
                await action();
                return true;
            });
        }

        public static async Task<T> ExecuteAsync<T>(PersonnelDbContext db, Guid cycleId, Func<Task<T>> action)
        {
            var gate = Gates.GetOrAdd(cycleId, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            IDbContextTransaction? transaction = null;
            try
            {
                if (db.Database.IsRelational())
                    transaction = await db.Database.BeginTransactionAsync();

                await LockCycleRowIfSqlServerAsync(db, cycleId);
                if (AfterLockProbe is { } probe)
                    await probe(cycleId);

                var result = await action();
                if (transaction != null)
                    await transaction.CommitAsync();
                return result;
            }
            finally
            {
                if (transaction != null)
                    await transaction.DisposeAsync();
                gate.Release();
            }
        }

        private static async Task LockCycleRowIfSqlServerAsync(PersonnelDbContext db, Guid cycleId)
        {
            if (!db.Database.IsSqlServer())
                return;

            await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [Id]
FROM [EvaluationCycle] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
WHERE [Id] = {cycleId}");
        }
    }
}
