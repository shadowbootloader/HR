using System.Collections.Concurrent;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Serializes aggregation attach, compute, and publish per cycle.
    /// SQL Server locks the cycle row until commit. Other providers use a process gate.
    /// Multi-cycle writers lock cycle ids in ascending order before any case, evidence, or appeal row.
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

        public static Task ExecuteAsync(PersonnelDbContext db, Guid cycleId, Func<Task> action)
            => ExecuteManyAsync(db, new[] { cycleId }, action);

        public static Task<T> ExecuteAsync<T>(PersonnelDbContext db, Guid cycleId, Func<Task<T>> action)
            => ExecuteManyAsync(db, new[] { cycleId }, action);

        public static async Task ExecuteManyAsync(
            PersonnelDbContext db,
            IEnumerable<Guid> cycleIds,
            Func<Task> action)
        {
            await ExecuteManyAsync(db, cycleIds, async () =>
            {
                await action();
                return true;
            });
        }

        public static async Task<T> ExecuteManyAsync<T>(
            PersonnelDbContext db,
            IEnumerable<Guid> cycleIds,
            Func<Task<T>> action)
        {
            var ids = cycleIds
                .Where(item => item != Guid.Empty)
                .Distinct()
                .OrderBy(item => item)
                .ToList();
            if (ids.Count == 0)
                return await ExecuteWithoutCycleLockAsync(db, action);

            var gates = new List<SemaphoreSlim>(ids.Count);
            foreach (var cycleId in ids)
            {
                var gate = Gates.GetOrAdd(cycleId, static _ => new SemaphoreSlim(1, 1));
                await gate.WaitAsync();
                gates.Add(gate);
            }

            IDbContextTransaction? transaction = null;
            var ownsTransaction = false;
            try
            {
                if (db.Database.IsRelational() && db.Database.CurrentTransaction == null)
                {
                    transaction = await db.Database.BeginTransactionAsync();
                    ownsTransaction = true;
                }

                foreach (var cycleId in ids)
                {
                    await LockCycleRowIfSqlServerAsync(db, cycleId);
                    if (AfterLockProbe is { } probe)
                        await probe(cycleId);
                }

                var result = await action();
                if (ownsTransaction && transaction != null)
                    await transaction.CommitAsync();
                return result;
            }
            finally
            {
                if (ownsTransaction && transaction != null)
                    await transaction.DisposeAsync();
                for (var i = gates.Count - 1; i >= 0; i--)
                    gates[i].Release();
            }
        }

        /// <summary>
        /// Opens a transaction even when no cycle row is locked, so a later evidence-row
        /// UPDLOCK stays held until commit.
        /// </summary>
        public static async Task ExecuteWithoutCycleLockAsync(
            PersonnelDbContext db,
            Func<Task> action)
        {
            await ExecuteWithoutCycleLockAsync(db, async () =>
            {
                await action();
                return true;
            });
        }

        public static async Task<T> ExecuteWithoutCycleLockAsync<T>(
            PersonnelDbContext db,
            Func<Task<T>> action)
        {
            IDbContextTransaction? transaction = null;
            var ownsTransaction = false;
            try
            {
                if (db.Database.IsRelational() && db.Database.CurrentTransaction == null)
                {
                    transaction = await db.Database.BeginTransactionAsync();
                    ownsTransaction = true;
                }

                var result = await action();
                if (ownsTransaction && transaction != null)
                    await transaction.CommitAsync();
                return result;
            }
            finally
            {
                if (ownsTransaction && transaction != null)
                    await transaction.DisposeAsync();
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
