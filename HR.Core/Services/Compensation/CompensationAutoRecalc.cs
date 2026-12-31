using System.Data;
using System.Text.Json;
using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HR.Services.Compensation
{
    /// <summary>
    /// قلاب محاسبه مجدد پس از تغییر سمت یا شرایط. عملیات اصلی منابع انسانی را به‌خاطر نبود جدول قدیمی نمی‌شکند.
    /// </summary>
    public static class CompensationAutoRecalc
    {
        private static readonly string[] RequiredTables =
        {
            "CompensationPolicyRule",
            "EmployeeCompensationSnapshot",
            "CompensationAdjustmentLog"
        };

        public const int MaxLockSetAttempts = 3;
        public const string LockSetChangedMessage =
            "ذخیره انجام نشد و هیچ تغییری ثبت نشد. انتصاب یا شناسنامه شغل هم‌زمان تغییر کرد. لطفاً دوباره تلاش کنید.";

        private static int _lockSetReruns;

        internal static int LockSetRerunCount => _lockSetReruns;

        internal static void ResetLockSetRerunCount() => _lockSetReruns = 0;

        public static bool IsLockSetChanged(Exception? exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is CompensationLockSetChangedException)
                    return true;
            }

            return false;
        }

        internal static void NoteLockSetRerun() => Interlocked.Increment(ref _lockSetReruns);

        public static async Task AfterEmployeeChangeAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string triggerReason,
            CancellationToken ct = default)
        {
            if (employeeId == Guid.Empty)
                return;

            if (!await IsSchemaReadyAsync(db, ct))
                return;

            var service = new CompensationPolicyService(db);
            await service.RecalculateEmployeeOnContextAsync(db, employeeId, triggerReason, forceLog: false, ct);
        }

        public static async Task AfterEmployeeChangeAsync(
            IDbContextFactory<PersonnelDbContext> factory,
            Guid employeeId,
            string triggerReason,
            CancellationToken ct = default)
        {
            if (employeeId == Guid.Empty)
                return;

            await using var db = await factory.CreateDbContextAsync(ct);
            await AfterEmployeeChangeAsync(db, employeeId, triggerReason, ct);
        }

        public static async Task AfterJobProfileChangeAsync(
            PersonnelDbContext db,
            Guid jobProfileId,
            string triggerReason,
            CancellationToken ct = default)
        {
            if (jobProfileId == Guid.Empty)
                return;

            if (!await IsSchemaReadyAsync(db, ct))
                return;

            var service = new CompensationPolicyService(db);
            await service.RecalculateForJobProfileOnContextAsync(db, jobProfileId, triggerReason, ct);
        }

        public static async Task AfterJobProfileChangeAsync(
            IDbContextFactory<PersonnelDbContext> factory,
            Guid jobProfileId,
            string triggerReason,
            CancellationToken ct = default)
        {
            if (jobProfileId == Guid.Empty)
                return;

            await using var db = await factory.CreateDbContextAsync(ct);
            await AfterJobProfileChangeAsync(db, jobProfileId, triggerReason, ct);
        }

        /// <summary>
        /// Holds the employee's current job-profile row before the employee write.
        /// Compensation later re-reads that profile, and a concurrent profile edit
        /// locks the profile first and the employee second. Taking the profile lock
        /// first keeps both saves in the same order. The profile read stays after
        /// the employee write so the recalculation still sees the saved employee
        /// and the latest committed profile.
        /// </summary>
        public static async Task LockCurrentJobProfileForEmployeeSaveAsync(
            PersonnelDbContext db,
            Guid employeeId,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (employeeId == Guid.Empty || !db.Database.IsSqlServer())
                return;
            if (db.Database.CurrentTransaction == null)
                return;

            var profileId = await db.OrgPositions.AsNoTracking()
                .Where(item => item.OccupantEmployeeId == employeeId && item.JobProfileId != null)
                .Select(item => item.JobProfileId)
                .FirstOrDefaultAsync(ct);
            if (profileId == null)
            {
                profileId = await db.EmployeeJobAssignments.AsNoTracking()
                    .Where(item => item.EmployeeId == employeeId && item.IsPrimary && item.EffectiveTo == null)
                    .OrderByDescending(item => item.EffectiveFrom)
                    .Select(item => (Guid?)item.JobProfileId)
                    .FirstOrDefaultAsync(ct);
            }

            if (profileId is Guid id)
                await LockJobProfileRowsAsync(db, new[] { id }, ct);

            await LockAssignmentRowsForEmployeesAsync(db, new[] { employeeId }, ct);
            await LockEmployeeRowsAsync(db, new[] { employeeId }, ct);

            var currentAgain = await ReadCurrentJobProfileIdAsync(db, employeeId, ct);
            if (currentAgain != profileId)
                throw new CompensationLockSetChangedException();
        }

        /// <summary>
        /// Holds the destination job-profile row, and the employee's current profile
        /// row when compensation will re-read it, before the assignment write.
        /// A concurrent destination-profile edit locks JobProfile first and then
        /// reads Employee/assignment rows. Taking the profile locks first, in Id
        /// order, keeps both saves in the same order. The later compensation reads
        /// stay after the assignment write so they still see the saved assignment
        /// and the latest committed profile.
        /// </summary>
        public static async Task LockJobProfilesForAssignmentSaveAsync(
            PersonnelDbContext db,
            Guid employeeId,
            Guid destinationJobProfileId,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (employeeId == Guid.Empty || destinationJobProfileId == Guid.Empty || !db.Database.IsSqlServer())
                return;
            if (db.Database.CurrentTransaction == null)
                return;

            var currentId = await ReadCurrentJobProfileIdAsync(db, employeeId, ct);
            var ids = new List<Guid> { destinationJobProfileId };
            if (currentId is Guid current && current != destinationJobProfileId)
                ids.Add(current);

            ids.Sort();
            await LockJobProfileRowsAsync(db, ids, ct);
            await LockAssignmentRowsForEmployeesAsync(db, new[] { employeeId }, ct);

            var currentAgain = await ReadCurrentJobProfileIdAsync(db, employeeId, ct);
            if (currentAgain != currentId)
                throw new CompensationLockSetChangedException();
        }

        /// <summary>
        /// Holds the profile being saved, and the current profiles of employees that
        /// recalculation will re-read, before the profile write. Those employees are
        /// locked next, in Id order, so a concurrent assignment or activation waits
        /// instead of taking Employee/assignment locks first.
        /// </summary>
        public static async Task LockForJobProfileChangeAsync(
            PersonnelDbContext db,
            Guid jobProfileId,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (jobProfileId == Guid.Empty || !db.Database.IsSqlServer())
                return;
            if (db.Database.CurrentTransaction == null)
                return;

            var snapshot = await ReadJobProfileLockSetAsync(db, jobProfileId, ct);
            await LockJobProfileRowsAsync(db, snapshot.ProfileIds, ct);
            await LockAssignmentRowsForEmployeesAsync(db, snapshot.EmployeeIds, ct);
            await LockEmployeeRowsAsync(db, snapshot.EmployeeIds, ct);

            var again = await ReadJobProfileLockSetAsync(db, jobProfileId, ct);
            if (!snapshot.EmployeeIds.SequenceEqual(again.EmployeeIds)
                || !snapshot.ProfileIds.SequenceEqual(again.ProfileIds))
                throw new CompensationLockSetChangedException();
        }

        private static async Task<Guid?> ReadCurrentJobProfileIdAsync(
            PersonnelDbContext db,
            Guid employeeId,
            CancellationToken ct)
        {
            var profileId = await db.OrgPositions.AsNoTracking()
                .Where(item => item.OccupantEmployeeId == employeeId && item.JobProfileId != null)
                .Select(item => item.JobProfileId)
                .FirstOrDefaultAsync(ct);
            if (profileId != null)
                return profileId;

            return await db.EmployeeJobAssignments.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && item.IsPrimary && item.EffectiveTo == null)
                .OrderByDescending(item => item.EffectiveFrom)
                .Select(item => (Guid?)item.JobProfileId)
                .FirstOrDefaultAsync(ct);
        }

        private static async Task<JobProfileLockSet> ReadJobProfileLockSetAsync(
            PersonnelDbContext db,
            Guid jobProfileId,
            CancellationToken ct)
        {
            var employeeIds = await db.OrgPositions.AsNoTracking()
                .Where(item => item.JobProfileId == jobProfileId && item.OccupantEmployeeId != null)
                .Select(item => item.OccupantEmployeeId!.Value)
                .ToListAsync(ct);
            var assignedIds = await db.EmployeeJobAssignments.AsNoTracking()
                .Where(item => item.JobProfileId == jobProfileId && item.EffectiveTo == null)
                .Select(item => item.EmployeeId)
                .ToListAsync(ct);
            employeeIds.AddRange(assignedIds);
            employeeIds = employeeIds.Where(id => id != Guid.Empty).Distinct().OrderBy(id => id).ToList();

            var profileIds = new List<Guid> { jobProfileId };
            if (employeeIds.Count > 0)
            {
                var json = JsonSerializer.Serialize(employeeIds);
                var positionProfiles = await db.Database.SqlQuery<Guid>($@"
SELECT [JobProfileId] AS [Value]
FROM [OrgPosition]
WHERE [OccupantEmployeeId] IN (
    SELECT TRY_CONVERT(uniqueidentifier, [value])
    FROM OPENJSON({json})
    WHERE TRY_CONVERT(uniqueidentifier, [value]) IS NOT NULL
)
  AND [JobProfileId] IS NOT NULL").ToListAsync(ct);
                var assignmentProfiles = await db.Database.SqlQuery<Guid>($@"
SELECT [JobProfileId] AS [Value]
FROM [EmployeeJobAssignment]
WHERE [EmployeeId] IN (
    SELECT TRY_CONVERT(uniqueidentifier, [value])
    FROM OPENJSON({json})
    WHERE TRY_CONVERT(uniqueidentifier, [value]) IS NOT NULL
)
  AND [IsPrimary] = 1
  AND [EffectiveTo] IS NULL").ToListAsync(ct);
                profileIds.AddRange(positionProfiles);
                profileIds.AddRange(assignmentProfiles);
            }

            profileIds = profileIds.Where(id => id != Guid.Empty).Distinct().OrderBy(id => id).ToList();
            return new JobProfileLockSet(employeeIds, profileIds);
        }

        private static async Task LockJobProfileRowsAsync(
            PersonnelDbContext db,
            IEnumerable<Guid> profileIds,
            CancellationToken ct)
        {
            var ids = profileIds.Where(item => item != Guid.Empty).Distinct().OrderBy(item => item).ToList();
            if (ids.Count == 0)
                return;

            // One statement, one parameter. A per-row cursor kept exact lock order
            // but measured about 200 ms at 500 rows and 1.5 s at 2000 on this server.
            // The clustered-key seek with ORDER BY [Id] is the reviewer's set-based form.
            var json = JsonSerializer.Serialize(ids);
            await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [Id]
FROM [JobProfile] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_JobProfile))
WHERE [Id] IN (
    SELECT TRY_CONVERT(uniqueidentifier, [value])
    FROM OPENJSON({json})
    WHERE TRY_CONVERT(uniqueidentifier, [value]) IS NOT NULL
)
ORDER BY [Id]", ct);
        }

        private static async Task LockEmployeeRowsAsync(
            PersonnelDbContext db,
            IEnumerable<Guid> employeeIds,
            CancellationToken ct)
        {
            var ids = employeeIds.Where(item => item != Guid.Empty).Distinct().OrderBy(item => item).ToList();
            if (ids.Count == 0)
                return;

            var json = JsonSerializer.Serialize(ids);
            await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [EmployeeId]
FROM [Employee] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_Employee))
WHERE [EmployeeId] IN (
    SELECT TRY_CONVERT(uniqueidentifier, [value])
    FROM OPENJSON({json})
    WHERE TRY_CONVERT(uniqueidentifier, [value]) IS NOT NULL
)
ORDER BY [EmployeeId]", ct);
        }

        private static async Task LockAssignmentRowsForEmployeesAsync(
            PersonnelDbContext db,
            IEnumerable<Guid> employeeIds,
            CancellationToken ct)
        {
            var ids = employeeIds.Where(item => item != Guid.Empty).Distinct().OrderBy(item => item).ToList();
            if (ids.Count == 0)
                return;

            var json = JsonSerializer.Serialize(ids);
            await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [Id]
FROM [EmployeeJobAssignment] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_EmployeeJobAssignment))
WHERE [EmployeeId] IN (
    SELECT TRY_CONVERT(uniqueidentifier, [value])
    FROM OPENJSON({json})
    WHERE TRY_CONVERT(uniqueidentifier, [value]) IS NOT NULL
)
ORDER BY [Id]", ct);
        }

        private sealed record JobProfileLockSet(List<Guid> EmployeeIds, List<Guid> ProfileIds);

        private sealed class CompensationLockSetChangedException : Exception
        {
        }

        /// <summary>
        /// Checks catalog metadata before a write transaction starts.
        /// Missing compensation tables must not be discovered by catching SQL errors
        /// inside an open employee transaction.
        /// </summary>
        public static async Task<bool> IsSchemaReadyAsync(PersonnelDbContext db, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            var provider = db.Database.ProviderName ?? string.Empty;
            if (provider.Contains("InMemory", StringComparison.OrdinalIgnoreCase))
                return true;

            var connection = db.Database.GetDbConnection();
            var shouldClose = connection.State != ConnectionState.Open;
            if (shouldClose)
                await db.Database.OpenConnectionAsync(ct);

            try
            {
                await using var command = connection.CreateCommand();
                command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
                if (provider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase))
                {
                    command.CommandText =
                        "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN (" +
                        "'CompensationPolicyRule', 'EmployeeCompensationSnapshot', 'CompensationAdjustmentLog')";
                    var count = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
                    return count == RequiredTables.Length;
                }

                command.CommandText =
                    "SELECT CASE WHEN OBJECT_ID(N'dbo.CompensationPolicyRule', N'U') IS NOT NULL " +
                    "AND OBJECT_ID(N'dbo.EmployeeCompensationSnapshot', N'U') IS NOT NULL " +
                    "AND OBJECT_ID(N'dbo.CompensationAdjustmentLog', N'U') IS NOT NULL THEN 1 ELSE 0 END";
                var ready = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
                return ready == 1;
            }
            finally
            {
                if (shouldClose)
                    await db.Database.CloseConnectionAsync();
            }
        }
    }
}
