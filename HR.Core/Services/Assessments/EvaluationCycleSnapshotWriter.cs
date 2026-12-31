using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// تصویر کارکنان چرخه را روی زمینه فراخوان آماده می‌کند.
    /// ذخیره نمی‌کند، تراکنش باز نمی‌کند و مجوز را بررسی نمی‌کند.
    /// فراخوان باید مجوز را بررسی کند و SaveChanges را صدا بزند.
    /// قاعده انتصاب جاری همان قاعده <see cref="JobProfileService.GetActiveJobProfilesAsync"/> است.
    /// </summary>
    internal static class EvaluationCycleSnapshotWriter
    {
        public static async Task<EvaluationCycleSnapshotPlan> PlanAsync(
            PersonnelDbContext db,
            EvaluationCycle cycle,
            DateTime utcNow,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(cycle);

            var existing = await db.EvaluationCycleSnapshots.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id)
                .Select(item => (Guid?)item.Id)
                .FirstOrDefaultAsync(ct);
            if (existing is Guid snapshotId)
            {
                return new EvaluationCycleSnapshotPlan
                {
                    ExistingSnapshotId = snapshotId,
                    TakeNew = false
                };
            }

            var hasAttempts = await db.AssessmentAttempts.AsNoTracking()
                .AnyAsync(item => item.EvaluationCycleId == cycle.Id, ct);
            if (hasAttempts)
            {
                return new EvaluationCycleSnapshotPlan
                {
                    TakeNew = false
                };
            }

            // Read current assignments and their profiles before Employee rows.
            // Profile, employee, and assignment saves lock JobProfile before Employee.
            // Serializable holds these reads until commit, so the snapshot must use
            // that same order. The assignment read stays here so it still sees the
            // latest committed profile and assignment rows.
            var assignments = await db.EmployeeJobAssignments.AsNoTracking()
                .Where(item => !item.Employee.IsDeleted
                    && item.IsPrimary
                    && item.EffectiveFrom <= utcNow
                    && (item.EffectiveTo == null || item.EffectiveTo > utcNow)
                    && item.JobProfile.IsActive)
                .OrderByDescending(item => item.EffectiveFrom)
                .ThenByDescending(item => item.Id)
                .Select(item => new AssignmentRow
                {
                    Id = item.Id,
                    EmployeeId = item.EmployeeId,
                    JobProfileId = item.JobProfileId,
                    EffectiveFrom = item.EffectiveFrom,
                    ProfileCode = item.JobProfile.Code
                })
                .ToListAsync(ct);

            var employees = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted)
                .Select(item => new { item.EmployeeId, item.FirstName, item.LastName })
                .ToListAsync(ct);
            var employeeIds = employees.Select(item => item.EmployeeId).ToList();

            var supplements = await db.EmployeeSupplements.AsNoTracking()
                .Where(item => employeeIds.Contains(item.EmployeeId))
                .Select(item => new SupplementRow
                {
                    EmployeeId = item.EmployeeId,
                    DirectManagerEmployeeId = item.DirectManagerEmployeeId,
                    DepartmentId = item.DepartmentId
                })
                .ToListAsync(ct);
            var supplementByEmployee = supplements
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(group => group.Key, group => group.First());

            var chosen = new Dictionary<Guid, AssignmentRow>();
            var overlapping = new List<Guid>();
            var overlapCounts = new Dictionary<Guid, int>();
            foreach (var assignment in assignments)
            {
                overlapCounts.TryGetValue(assignment.EmployeeId, out var count);
                overlapCounts[assignment.EmployeeId] = count + 1;
                if (!chosen.ContainsKey(assignment.EmployeeId))
                    chosen[assignment.EmployeeId] = assignment;
            }

            foreach (var pair in overlapCounts)
            {
                if (pair.Value > 1)
                    overlapping.Add(pair.Key);
            }

            var overlappingNames = employees
                .Where(item => overlapping.Contains(item.EmployeeId))
                .ToDictionary(
                    item => item.EmployeeId,
                    item => (item.FirstName + " " + item.LastName).Trim());

            var profileIds = chosen.Values.Select(item => item.JobProfileId).Distinct().ToList();
            var profileCodes = chosen.Values
                .GroupBy(item => item.JobProfileId)
                .ToDictionary(group => group.Key, group => group.First().ProfileCode);

            return new EvaluationCycleSnapshotPlan
            {
                TakeNew = true,
                Employees = employees.Select(item =>
                {
                    supplementByEmployee.TryGetValue(item.EmployeeId, out var supplement);
                    chosen.TryGetValue(item.EmployeeId, out var assignment);
                    return new EvaluationCycleSnapshotEmployeePlan
                    {
                        EmployeeId = item.EmployeeId,
                        FirstName = item.FirstName,
                        LastName = item.LastName,
                        DirectManagerEmployeeId = supplement?.DirectManagerEmployeeId,
                        DepartmentId = supplement?.DepartmentId,
                        AssignmentId = assignment?.Id,
                        JobProfileId = assignment?.JobProfileId,
                        EffectiveFrom = assignment?.EffectiveFrom
                    };
                }).ToList(),
                ProfileIds = profileIds,
                ProfileCodes = profileCodes,
                OverlappingEmployeeIds = overlapping,
                OverlappingEmployeeNames = overlappingNames
            };
        }

        public static async Task<EvaluationCycleSnapshotTakeResult> ApplyAsync(
            PersonnelDbContext db,
            EvaluationCycle cycle,
            EvaluationCycleSnapshotPlan plan,
            string? actorName,
            DateTime utcNow,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(cycle);
            ArgumentNullException.ThrowIfNull(plan);

            if (!plan.TakeNew)
            {
                if (plan.ExistingSnapshotId is Guid existingId
                    && (cycle.SnapshotId == null || cycle.SnapshotId == Guid.Empty))
                    cycle.SnapshotId = existingId;

                return new EvaluationCycleSnapshotTakeResult
                {
                    Taken = false,
                    SnapshotId = cycle.SnapshotId,
                    EmployeeCount = 0,
                    CreatedVersions = Array.Empty<EvaluationCycleCreatedVersion>(),
                    ReusedVersions = Array.Empty<EvaluationCycleCreatedVersion>(),
                    OverlappingEmployeeIds = Array.Empty<Guid>(),
                    OverlappingEmployeeNames = new Dictionary<Guid, string>()
                };
            }

            IReadOnlyList<JobProfileVersionPublishResult> published = Array.Empty<JobProfileVersionPublishResult>();
            if (plan.ProfileIds.Count > 0)
            {
                published = await JobProfileVersionWriter.PublishAsync(
                    db,
                    plan.ProfileIds,
                    actorName,
                    utcNow,
                    ct);
            }

            var versionByProfile = published.ToDictionary(item => item.JobProfileId);
            var snapshot = new EvaluationCycleSnapshot
            {
                Id = Guid.NewGuid(),
                EvaluationCycleId = cycle.Id,
                AggregationPolicyVersionId = cycle.AggregationPolicyVersionId is Guid policyId && policyId != Guid.Empty
                    ? policyId
                    : null,
                TakenAt = utcNow,
                TakenBy = EvaluationCycleEventWriter.CutActor(actorName)
            };
            db.EvaluationCycleSnapshots.Add(snapshot);

            foreach (var employee in plan.Employees)
            {
                Guid? versionId = null;
                if (employee.JobProfileId is Guid profileId
                    && versionByProfile.TryGetValue(profileId, out var version))
                    versionId = version.VersionId;

                db.EvaluationCycleEmployeeSnapshots.Add(new EvaluationCycleEmployeeSnapshot
                {
                    Id = Guid.NewGuid(),
                    CycleSnapshotId = snapshot.Id,
                    EmployeeId = employee.EmployeeId,
                    EmployeeJobAssignmentId = employee.AssignmentId,
                    JobProfileVersionId = versionId,
                    DirectManagerEmployeeId = employee.DirectManagerEmployeeId,
                    DepartmentId = employee.DepartmentId,
                    EffectiveFrom = employee.EffectiveFrom
                });
            }

            cycle.SnapshotId = snapshot.Id;

            var created = published
                .Where(item => item.Created)
                .Select(item => new EvaluationCycleCreatedVersion
                {
                    ProfileCode = plan.ProfileCodes.TryGetValue(item.JobProfileId, out var code) ? code : string.Empty,
                    VersionNumber = item.VersionNumber
                })
                .ToList();
            var reused = published
                .Where(item => !item.Created)
                .Select(item => new EvaluationCycleCreatedVersion
                {
                    ProfileCode = plan.ProfileCodes.TryGetValue(item.JobProfileId, out var code) ? code : string.Empty,
                    VersionNumber = item.VersionNumber
                })
                .ToList();

            return new EvaluationCycleSnapshotTakeResult
            {
                Taken = true,
                SnapshotId = snapshot.Id,
                EmployeeCount = plan.Employees.Count,
                CreatedVersions = created,
                ReusedVersions = reused,
                OverlappingEmployeeIds = plan.OverlappingEmployeeIds,
                OverlappingEmployeeNames = plan.OverlappingEmployeeNames
            };
        }

        private sealed class SupplementRow
        {
            public Guid EmployeeId { get; init; }
            public Guid? DirectManagerEmployeeId { get; init; }
            public short? DepartmentId { get; init; }
        }

        private sealed class AssignmentRow
        {
            public Guid Id { get; init; }
            public Guid EmployeeId { get; init; }
            public Guid JobProfileId { get; init; }
            public DateTime EffectiveFrom { get; init; }
            public string ProfileCode { get; init; } = string.Empty;
        }
    }

    internal sealed class EvaluationCycleSnapshotPlan
    {
        public bool TakeNew { get; init; }
        public Guid? ExistingSnapshotId { get; init; }
        public IReadOnlyList<EvaluationCycleSnapshotEmployeePlan> Employees { get; init; }
            = Array.Empty<EvaluationCycleSnapshotEmployeePlan>();
        public IReadOnlyList<Guid> ProfileIds { get; init; } = Array.Empty<Guid>();
        public IReadOnlyDictionary<Guid, string> ProfileCodes { get; init; }
            = new Dictionary<Guid, string>();
        public IReadOnlyList<Guid> OverlappingEmployeeIds { get; init; } = Array.Empty<Guid>();
        public IReadOnlyDictionary<Guid, string> OverlappingEmployeeNames { get; init; }
            = new Dictionary<Guid, string>();
    }

    internal sealed class EvaluationCycleSnapshotEmployeePlan
    {
        public Guid EmployeeId { get; init; }
        public string FirstName { get; init; } = string.Empty;
        public string LastName { get; init; } = string.Empty;
        public Guid? DirectManagerEmployeeId { get; init; }
        public short? DepartmentId { get; init; }
        public Guid? AssignmentId { get; init; }
        public Guid? JobProfileId { get; init; }
        public DateTime? EffectiveFrom { get; init; }
    }

    internal sealed class EvaluationCycleSnapshotTakeResult
    {
        public bool Taken { get; init; }
        public Guid? SnapshotId { get; init; }
        public int EmployeeCount { get; init; }
        public IReadOnlyList<EvaluationCycleCreatedVersion> CreatedVersions { get; init; }
            = Array.Empty<EvaluationCycleCreatedVersion>();
        public IReadOnlyList<EvaluationCycleCreatedVersion> ReusedVersions { get; init; }
            = Array.Empty<EvaluationCycleCreatedVersion>();
        public IReadOnlyList<Guid> OverlappingEmployeeIds { get; init; } = Array.Empty<Guid>();
        public IReadOnlyDictionary<Guid, string> OverlappingEmployeeNames { get; init; }
            = new Dictionary<Guid, string>();
    }

    internal sealed class EvaluationCycleCreatedVersion
    {
        public string ProfileCode { get; init; } = string.Empty;
        public int VersionNumber { get; init; }
    }
}
