using System.Collections.Concurrent;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Serializes vote, conflict, close, and return per decision case.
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

        public static async Task ExecuteAsync(PersonnelDbContext db, Guid caseId, Func<Task> action)
        {
            await ExecuteAsync(db, caseId, async () =>
            {
                await action();
                return true;
            });
        }

        public static async Task<T> ExecuteAsync<T>(PersonnelDbContext db, Guid caseId, Func<Task<T>> action)
        {
            var gate = Gates.GetOrAdd(caseId, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            IDbContextTransaction? transaction = null;
            try
            {
                if (db.Database.IsRelational())
                    transaction = await db.Database.BeginTransactionAsync();

                await LockCaseRowIfSqlServerAsync(db, caseId);
                if (AfterLockProbe is { } probe)
                    await probe(caseId);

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
