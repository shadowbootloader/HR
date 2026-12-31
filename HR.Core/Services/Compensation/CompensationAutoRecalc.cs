using System.Data;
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

            await LockEmployeeRowsAsync(db, new[] { employeeId }, ct);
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

            var ids = new List<Guid> { destinationJobProfileId };
            var currentId = await db.OrgPositions.AsNoTracking()
                .Where(item => item.OccupantEmployeeId == employeeId && item.JobProfileId != null)
                .Select(item => item.JobProfileId)
                .FirstOrDefaultAsync(ct);
            if (currentId == null)
            {
                currentId = await db.EmployeeJobAssignments.AsNoTracking()
                    .Where(item => item.EmployeeId == employeeId && item.IsPrimary && item.EffectiveTo == null)
                    .OrderByDescending(item => item.EffectiveFrom)
                    .Select(item => (Guid?)item.JobProfileId)
                    .FirstOrDefaultAsync(ct);
            }

            if (currentId is Guid current && current != destinationJobProfileId)
                ids.Add(current);

            ids.Sort();
            await LockJobProfileRowsAsync(db, ids, ct);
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

            var employeeIds = await db.OrgPositions.AsNoTracking()
                .Where(item => item.JobProfileId == jobProfileId && item.OccupantEmployeeId != null)
                .Select(item => item.OccupantEmployeeId!.Value)
                .ToListAsync(ct);
            var assignedIds = await db.EmployeeJobAssignments.AsNoTracking()
                .Where(item => item.JobProfileId == jobProfileId && item.EffectiveTo == null)
                .Select(item => item.EmployeeId)
                .ToListAsync(ct);
            employeeIds.AddRange(assignedIds);
            employeeIds = employeeIds.Distinct().ToList();

            var profileIds = new List<Guid> { jobProfileId };
            if (employeeIds.Count > 0)
            {
                var positionProfiles = await db.OrgPositions.AsNoTracking()
                    .Where(item => item.OccupantEmployeeId != null
                        && employeeIds.Contains(item.OccupantEmployeeId.Value)
                        && item.JobProfileId != null)
                    .Select(item => item.JobProfileId!.Value)
                    .ToListAsync(ct);
                var assignmentProfiles = await db.EmployeeJobAssignments.AsNoTracking()
                    .Where(item => employeeIds.Contains(item.EmployeeId) && item.IsPrimary && item.EffectiveTo == null)
                    .Select(item => item.JobProfileId)
                    .ToListAsync(ct);
                profileIds.AddRange(positionProfiles);
                profileIds.AddRange(assignmentProfiles);
            }

            await LockJobProfileRowsAsync(db, profileIds, ct);
            await LockEmployeeRowsAsync(db, employeeIds, ct);
        }

        private static async Task LockJobProfileRowsAsync(
            PersonnelDbContext db,
            IEnumerable<Guid> profileIds,
            CancellationToken ct)
        {
            foreach (var id in profileIds.Where(item => item != Guid.Empty).Distinct().OrderBy(item => item))
            {
                await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [Id]
FROM [JobProfile] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
WHERE [Id] = {id}", ct);
            }
        }

        private static async Task LockEmployeeRowsAsync(
            PersonnelDbContext db,
            IEnumerable<Guid> employeeIds,
            CancellationToken ct)
        {
            foreach (var id in employeeIds.Where(item => item != Guid.Empty).Distinct().OrderBy(item => item))
            {
                await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [EmployeeId]
FROM [Employee] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
WHERE [EmployeeId] = {id}", ct);
            }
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
