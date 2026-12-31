using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// نسخه تغییرناپذیر شناسنامه شغل را روی زمینه فراخوان اضافه می‌کند.
    /// ذخیره نمی‌کند، تراکنش باز نمی‌کند و مجوز را بررسی نمی‌کند.
    /// فراخوان باید مجوز را بررسی کند و SaveChanges را صدا بزند.
    /// </summary>
    internal static class JobProfileVersionWriter
    {
        public static async Task<IReadOnlyList<JobProfileVersionPublishResult>> PublishAsync(
            PersonnelDbContext db,
            IReadOnlyCollection<Guid> jobProfileIds,
            string? actorName,
            DateTime utcNow,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(jobProfileIds);

            var ids = new List<Guid>();
            var seen = new HashSet<Guid>();
            foreach (var id in jobProfileIds)
            {
                if (seen.Add(id))
                    ids.Add(id);
            }

            if (ids.Count == 0)
                return Array.Empty<JobProfileVersionPublishResult>();

            var profiles = await db.JobProfiles.AsNoTracking()
                .Where(item => ids.Contains(item.Id))
                .ToListAsync(ct);
            if (profiles.Count != ids.Count)
                throw new InvalidOperationException(JobProfileService.MissingProfileMessage);

            var kpis = await db.JobProfileKpis.AsNoTracking()
                .Where(item => ids.Contains(item.JobProfileId))
                .ToListAsync(ct);
            var competencies = await db.JobProfileCompetencies.AsNoTracking()
                .Where(item => ids.Contains(item.JobProfileId))
                .ToListAsync(ct);
            var versions = await db.JobProfileVersions.AsNoTracking()
                .Where(item => ids.Contains(item.JobProfileId))
                .Select(item => new
                {
                    item.Id,
                    item.JobProfileId,
                    item.VersionNumber,
                    item.ContentHash
                })
                .ToListAsync(ct);

            var profileById = profiles.ToDictionary(item => item.Id);
            var kpisByProfile = kpis.GroupBy(item => item.JobProfileId)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<JobProfileKpi>)group.ToList());
            var competenciesByProfile = competencies.GroupBy(item => item.JobProfileId)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<JobProfileCompetency>)group.ToList());
            var latestByProfile = versions
                .GroupBy(item => item.JobProfileId)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderByDescending(item => item.VersionNumber).First());

            var publishedBy = EvaluationCycleEventWriter.CutActor(actorName);
            var results = new List<JobProfileVersionPublishResult>(ids.Count);
            foreach (var id in ids)
            {
                var profile = profileById[id];
                kpisByProfile.TryGetValue(id, out var profileKpis);
                competenciesByProfile.TryGetValue(id, out var profileCompetencies);
                profileKpis ??= Array.Empty<JobProfileKpi>();
                profileCompetencies ??= Array.Empty<JobProfileCompetency>();

                var contentHash = JobProfileVersionContentHash.Compute(profile, profileKpis, profileCompetencies);
                latestByProfile.TryGetValue(id, out var latest);
                if (latest != null
                    && !string.IsNullOrWhiteSpace(latest.ContentHash)
                    && string.Equals(latest.ContentHash, contentHash, StringComparison.Ordinal))
                {
                    results.Add(new JobProfileVersionPublishResult
                    {
                        JobProfileId = id,
                        VersionId = latest.Id,
                        VersionNumber = latest.VersionNumber,
                        Created = false
                    });
                    continue;
                }

                var versionNumber = latest == null ? 1 : latest.VersionNumber + 1;
                var version = new JobProfileVersion
                {
                    Id = Guid.NewGuid(),
                    JobProfileId = profile.Id,
                    VersionNumber = versionNumber,
                    Code = profile.Code,
                    Title = profile.Title,
                    JobFamily = profile.JobFamily,
                    CareerTrack = profile.CareerTrack,
                    Level = profile.Level,
                    Purpose = profile.Purpose,
                    Responsibilities = profile.Responsibilities,
                    AuthorityLimits = profile.AuthorityLimits,
                    DepartmentId = profile.DepartmentId,
                    PublishedAt = utcNow,
                    PublishedBy = publishedBy,
                    ContentHash = contentHash
                };
                db.JobProfileVersions.Add(version);

                foreach (var kpi in profileKpis)
                {
                    db.JobProfileVersionKpis.Add(new JobProfileVersionKpi
                    {
                        Id = Guid.NewGuid(),
                        JobProfileVersionId = version.Id,
                        SourceKpiId = kpi.Id,
                        Code = kpi.Code,
                        Title = kpi.Title,
                        Dimension = kpi.Dimension,
                        WeightPercent = kpi.WeightPercent,
                        IsReverseScored = kpi.IsReverseScored,
                        TargetValue = kpi.TargetValue,
                        MinAcceptableValue = kpi.MinAcceptableValue,
                        MaxScoreValue = kpi.MaxScoreValue,
                        DataSource = kpi.DataSource,
                        Unit = kpi.Unit,
                        MissingDataPolicy = kpi.MissingDataPolicy
                    });
                }

                foreach (var requirement in profileCompetencies)
                {
                    db.JobProfileVersionCompetencies.Add(new JobProfileVersionCompetency
                    {
                        Id = Guid.NewGuid(),
                        JobProfileVersionId = version.Id,
                        CompetencyId = requirement.CompetencyId,
                        RequiredLevel = requirement.RequiredLevel,
                        IsCritical = requirement.IsCritical
                    });
                }

                results.Add(new JobProfileVersionPublishResult
                {
                    JobProfileId = id,
                    VersionId = version.Id,
                    VersionNumber = version.VersionNumber,
                    Created = true
                });
            }

            return results;
        }
    }
}
