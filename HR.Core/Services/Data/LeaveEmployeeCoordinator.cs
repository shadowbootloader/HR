using System.Collections.Concurrent;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HR.Services.Data
{
    /// <summary>
    /// Serializes leave mutations per employee. SQL Server takes a row lock on
    /// that employee inside the caller transaction. Other providers, including
    /// the offline InMemory tests, use a per-employee in-process gate.
    /// Different employees never share a gate or a SQL row lock.
    /// </summary>
    internal static class LeaveEmployeeCoordinator
    {
        private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Gates = new();

        /// <summary>
        /// Optional test probe invoked after the per-employee lock is held and
        /// before the mutation body runs. Production code leaves this null.
        /// </summary>
        internal static Func<Guid, Task>? AfterLockProbe { get; set; }

        public static async Task ExecuteAsync(PersonnelDbContext db, Guid employeeId, Func<Task> action)
        {
            await ExecuteAsync(db, employeeId, async () =>
            {
                await action();
                return true;
            });
        }

        public static async Task<T> ExecuteAsync<T>(PersonnelDbContext db, Guid employeeId, Func<Task<T>> action)
        {
            var gate = Gates.GetOrAdd(employeeId, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            IDbContextTransaction? transaction = null;
            try
            {
                // EF Core InMemory throws on BeginTransaction. Relational
                // providers, including SQL Server and SQLite, get an explicit
                // transaction so the SQL row lock is held until commit.
                if (db.Database.IsRelational())
                    transaction = await db.Database.BeginTransactionAsync();

                await LockEmployeeRowIfSqlServerAsync(db, employeeId);
                if (AfterLockProbe is { } probe)
                    await probe(employeeId);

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

        private static async Task LockEmployeeRowIfSqlServerAsync(PersonnelDbContext db, Guid employeeId)
        {
            if (!db.Database.IsSqlServer())
                return;

            // UPDLOCK + HOLDLOCK holds this employee row until commit/rollback,
            // so concurrent leave writers for the same employee wait here.
            // ROWLOCK keeps the lock on the primary-key row instead of a page.
            await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [EmployeeId]
FROM [Employee] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
WHERE [EmployeeId] = {employeeId}");
        }
    }
}
