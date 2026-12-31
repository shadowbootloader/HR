using System.Collections.Concurrent;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Serializes vote, conflict, close, return, minutes, and membership changes per decision case.
    /// SQL Server locks the case row with UPDLOCK/HOLDLOCK until commit.
    /// Other providers use a process gate plus a transaction.
    /// </summary>
    internal static class DecisionCaseCoordinator
    {
        private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Gates = new();

        /// <summary>
        /// Optional test probe invoked after the case lock is held and before the mutation body.
        /// Production code leaves this null.
        /// </summary>
        internal static Func<Guid, Task>? AfterLockProbe { get; set; }

        public static Task ExecuteAsync(PersonnelDbContext db, Guid caseId, Func<Task> action)
            => ExecuteManyAsync(db, new[] { caseId }, action);

        public static Task<T> ExecuteAsync<T>(PersonnelDbContext db, Guid caseId, Func<Task<T>> action)
            => ExecuteManyAsync(db, new[] { caseId }, action);

        public static async Task ExecuteManyAsync(
            PersonnelDbContext db,
            IReadOnlyList<Guid> caseIds,
            Func<Task> action)
        {
            await ExecuteManyAsync(db, caseIds, async () =>
            {
                await action();
                return true;
            });
        }

        public static async Task<T> ExecuteManyAsync<T>(
            PersonnelDbContext db,
            IReadOnlyList<Guid> caseIds,
            Func<Task<T>> action)
        {
            var ids = caseIds
                .Where(item => item != Guid.Empty)
                .Distinct()
                .OrderBy(item => item)
                .ToList();
            var gates = new List<SemaphoreSlim>(ids.Count);
            foreach (var caseId in ids)
            {
                var gate = Gates.GetOrAdd(caseId, static _ => new SemaphoreSlim(1, 1));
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

                foreach (var caseId in ids)
                {
                    await LockCaseRowIfSqlServerAsync(db, caseId);
                    if (AfterLockProbe is { } probe)
                        await probe(caseId);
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

        private static async Task LockCaseRowIfSqlServerAsync(PersonnelDbContext db, Guid caseId)
        {
            if (!db.Database.IsSqlServer())
                return;

            await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [Id]
FROM [DecisionCase] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
WHERE [Id] = {caseId}");
        }
    }
}
