using System.Diagnostics;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// انتشار نسخه شناسنامه شغل. نوشتن به مجوز ویرایش شناسنامه شغل نیاز دارد.
    /// هیچ صفحه‌ای هنوز این سرویس را صدا نمی‌زند.
    /// </summary>
    public sealed class JobProfileVersionService
    {
        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public JobProfileVersionService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<JobProfileVersionRecord> PublishAsync(Guid jobProfileId, CancellationToken ct = default)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                var result = await PublishCoreAsync(jobProfileId, ct);
                EncryptedAudit.Write(new EncryptedAuditWrite
                {
                    Level = "Information",
                    Category = "Assessments.JobProfile",
                    Operation = result.Created ? "Publish" : "Reuse",
                    EntityType = "JobProfileVersion",
                    EntityId = jobProfileId.ToString(),
                    DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    Outcome = "success"
                });
                return result;
            }
            catch (Exception ex)
            {
                EncryptedAudit.Write(new EncryptedAuditWrite
                {
                    Level = ex is UnauthorizedAccessException ? "Warning" : "Error",
                    Category = "Assessments.JobProfile",
                    Operation = "Publish",
                    EntityType = "JobProfileVersion",
                    EntityId = jobProfileId.ToString(),
                    DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    Outcome = ex is UnauthorizedAccessException ? "denied" : "failure",
                    Message = ex.Message,
                    Exception = ex,
                    ActorUser = AuthSession.Current?.Username,
                    ActorRole = AuthSession.Current?.RoleLabel
                });
                throw;
            }
        }

        private async Task<JobProfileVersionRecord> PublishCoreAsync(Guid jobProfileId, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            if (jobProfileId == Guid.Empty)
                throw new InvalidOperationException(JobProfileService.MissingProfileMessage);

            try
            {
                return await PublishOnceAsync(jobProfileId, ct);
            }
            catch (DbUpdateException ex) when (IsProfileVersionUniqueConflict(ex))
            {
                return await PublishOnceAsync(jobProfileId, ct);
            }
        }

        private async Task<JobProfileVersionRecord> PublishOnceAsync(Guid jobProfileId, CancellationToken ct)
        {
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);

            var published = await JobProfileVersionWriter.PublishAsync(
                db,
                new[] { jobProfileId },
                AuthSession.ActorName,
                DateTime.UtcNow,
                ct);
            await db.SaveChangesAsync(ct);

            var result = published[0];
            var version = await db.JobProfileVersions.AsNoTracking()
                .FirstAsync(item => item.Id == result.VersionId, ct);
            return ToRecord(version, result.Created);
        }

        internal static bool IsProfileVersionUniqueConflict(DbUpdateException exception)
        {
            ArgumentNullException.ThrowIfNull(exception);
            for (var inner = exception.InnerException; inner != null; inner = inner.InnerException)
            {
                if (inner is SqlException sql && (sql.Number == 2601 || sql.Number == 2627)
                    && MentionsProfileVersionUniqueIndex(sql.Message))
                    return true;

                if (MentionsProfileVersionUniqueIndex(inner.Message)
                    && (inner.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                        || inner.Message.Contains("unique index", StringComparison.OrdinalIgnoreCase)
                        || inner.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            return MentionsProfileVersionUniqueIndex(exception.Message)
                && (exception.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                    || exception.Message.Contains("unique index", StringComparison.OrdinalIgnoreCase)
                    || exception.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase));
        }

        private static bool MentionsProfileVersionUniqueIndex(string? message)
        {
            if (string.IsNullOrEmpty(message))
                return false;

            return message.Contains("UX_JobProfileVersion_ProfileVersion", StringComparison.OrdinalIgnoreCase)
                || (message.Contains("JobProfileVersion", StringComparison.OrdinalIgnoreCase)
                    && message.Contains("VersionNumber", StringComparison.OrdinalIgnoreCase));
        }

        private static JobProfileVersionRecord ToRecord(JobProfileVersion entity, bool created)
            => new()
            {
                Id = entity.Id,
                JobProfileId = entity.JobProfileId,
                VersionNumber = entity.VersionNumber,
                Code = entity.Code,
                Title = entity.Title,
                JobFamily = entity.JobFamily,
                CareerTrack = entity.CareerTrack,
                Level = entity.Level,
                Purpose = entity.Purpose,
                Responsibilities = entity.Responsibilities,
                AuthorityLimits = entity.AuthorityLimits,
                DepartmentId = entity.DepartmentId,
                PublishedAt = entity.PublishedAt,
                PublishedBy = entity.PublishedBy,
                ContentHash = entity.ContentHash,
                Created = created
            };
    }
}
