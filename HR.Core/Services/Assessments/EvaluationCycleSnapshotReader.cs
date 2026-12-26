using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// تصویر چرخه را از جداول تصویر و نسخه می‌خواند.
    /// ذخیره نمی‌کند، تراکنش باز نمی‌کند و مجوز را بررسی نمی‌کند.
    /// فراخوان باید مجوز را بررسی کند.
    /// شناسه‌های <c>readableEmployeeIds</c> باید از قبل با دسترسی خواندن فراخوان فیلتر شده باشند.
    /// وجود تصویر فقط با ردیف <see cref="EvaluationCycleSnapshot"/> برای EvaluationCycleId تعیین می‌شود؛
    /// <see cref="EvaluationCycle.SnapshotId"/> فقط اشاره‌گر است و استفاده نمی‌شود.
    /// الزامات شایستگی از جداول نسخه خوانده می‌شود، نه از شناسنامه زنده.
    /// کد و عنوان شایستگی از ردیف زنده <see cref="Competency"/> می‌آید چون نسخه آن‌ها را نگه نمی‌دارد؛
    /// تغییر نام شایستگی با نام تازه دیده می‌شود.
    /// </summary>
    internal static class EvaluationCycleSnapshotReader
    {
        /// <summary>
        /// تصویر چرخه را برای کارمندانی می‌خواند که فراخوان از قبل با دسترسی خواندن فیلتر کرده است.
        /// این متد مجوز را بررسی نمی‌کند.
        /// </summary>
        public static async Task<EvaluationCycleSnapshotReadResult> LoadForReadableEmployeesAsync(
            PersonnelDbContext db,
            Guid cycleId,
            IReadOnlyCollection<Guid> readableEmployeeIds,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(readableEmployeeIds);

            var ids = DistinctIds(readableEmployeeIds);
            var snapshotId = await db.EvaluationCycleSnapshots.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId)
                .Select(item => (Guid?)item.Id)
                .FirstOrDefaultAsync(ct);
            if (snapshotId is not Guid snapshot)
            {
                return new EvaluationCycleSnapshotReadResult
                {
                    HasSnapshot = false,
                    Employees = ids.ToDictionary(
                        id => id,
                        id => new EvaluationCycleEmployeeSnapshotRead
                        {
                            EmployeeId = id,
                            Kind = EvaluationCycleEmployeeSnapshotReadKind.CycleHasNoSnapshot
                        })
                };
            }

            if (ids.Count == 0)
            {
                return new EvaluationCycleSnapshotReadResult
                {
                    HasSnapshot = true,
                    SnapshotId = snapshot
                };
            }

            var rows = await db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
                .Where(item => item.CycleSnapshotId == snapshot && ids.Contains(item.EmployeeId))
                .Select(item => new EmployeeSnapshotRow
                {
                    EmployeeId = item.EmployeeId,
                    EmployeeJobAssignmentId = item.EmployeeJobAssignmentId,
                    JobProfileVersionId = item.JobProfileVersionId
                })
                .ToListAsync(ct);
            var rowByEmployee = rows.ToDictionary(item => item.EmployeeId);

            var versionIds = rows
                .Where(item => item.JobProfileVersionId != null)
                .Select(item => item.JobProfileVersionId!.Value)
                .Distinct()
                .ToList();

            var versions = versionIds.Count == 0
                ? new List<VersionRow>()
                : await db.JobProfileVersions.AsNoTracking()
                    .Where(item => versionIds.Contains(item.Id))
                    .Select(item => new VersionRow
                    {
                        Id = item.Id,
                        VersionNumber = item.VersionNumber,
                        Code = item.Code,
                        Title = item.Title
                    })
                    .ToListAsync(ct);
            var versionById = versions.ToDictionary(item => item.Id);

            // کد و عنوان از Competency زنده است؛ نسخه فقط CompetencyId را نگه می‌دارد.
            var requirementRows = versionIds.Count == 0
                ? new List<RequirementRow>()
                : await (
                    from requirement in db.JobProfileVersionCompetencies.AsNoTracking()
                    join competency in db.Competencies.AsNoTracking()
                        on requirement.CompetencyId equals competency.Id
                    where versionIds.Contains(requirement.JobProfileVersionId)
                    select new RequirementRow
                    {
                        JobProfileVersionId = requirement.JobProfileVersionId,
                        CompetencyId = requirement.CompetencyId,
                        Code = competency.Code,
                        Title = competency.Title,
                        RequiredLevel = requirement.RequiredLevel,
                        IsCritical = requirement.IsCritical
                    })
                    .ToListAsync(ct);
            var requirementsByVersion = requirementRows
                .GroupBy(item => item.JobProfileVersionId)
                .ToDictionary(
                    group => group.Key,
                    group => (IReadOnlyList<EvaluationCycleSnapshotCompetencyRequirement>)group
                        .OrderBy(item => item.Code, StringComparer.Ordinal)
                        .ThenBy(item => item.CompetencyId)
                        .Select(item => new EvaluationCycleSnapshotCompetencyRequirement
                        {
                            CompetencyId = item.CompetencyId,
                            Code = item.Code,
                            Title = item.Title,
                            RequiredLevel = item.RequiredLevel,
                            IsCritical = item.IsCritical
                        })
                        .ToList());

            var employees = new Dictionary<Guid, EvaluationCycleEmployeeSnapshotRead>(ids.Count);
            foreach (var id in ids)
            {
                if (!rowByEmployee.TryGetValue(id, out var row))
                {
                    employees[id] = new EvaluationCycleEmployeeSnapshotRead
                    {
                        EmployeeId = id,
                        Kind = EvaluationCycleEmployeeSnapshotReadKind.NotInSnapshot
                    };
                    continue;
                }

                if (row.JobProfileVersionId is not Guid versionId)
                {
                    employees[id] = new EvaluationCycleEmployeeSnapshotRead
                    {
                        EmployeeId = id,
                        Kind = EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithoutJobProfile,
                        EmployeeJobAssignmentId = row.EmployeeJobAssignmentId
                    };
                    continue;
                }

                versionById.TryGetValue(versionId, out var version);
                requirementsByVersion.TryGetValue(versionId, out var requirements);
                employees[id] = new EvaluationCycleEmployeeSnapshotRead
                {
                    EmployeeId = id,
                    Kind = EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile,
                    EmployeeJobAssignmentId = row.EmployeeJobAssignmentId,
                    JobProfileVersionId = versionId,
                    VersionNumber = version?.VersionNumber,
                    ProfileCode = version?.Code,
                    ProfileTitle = version?.Title,
                    Requirements = requirements ?? Array.Empty<EvaluationCycleSnapshotCompetencyRequirement>()
                };
            }

            return new EvaluationCycleSnapshotReadResult
            {
                HasSnapshot = true,
                SnapshotId = snapshot,
                Employees = employees
            };
        }

        private static List<Guid> DistinctIds(IReadOnlyCollection<Guid> employeeIds)
        {
            var ids = new List<Guid>(employeeIds.Count);
            var seen = new HashSet<Guid>();
            foreach (var id in employeeIds)
            {
                if (seen.Add(id))
                    ids.Add(id);
            }

            return ids;
        }

        private sealed class EmployeeSnapshotRow
        {
            public Guid EmployeeId { get; init; }
            public Guid? EmployeeJobAssignmentId { get; init; }
            public Guid? JobProfileVersionId { get; init; }
        }

        private sealed class VersionRow
        {
            public Guid Id { get; init; }
            public int VersionNumber { get; init; }
            public string Code { get; init; } = string.Empty;
            public string Title { get; init; } = string.Empty;
        }

        private sealed class RequirementRow
        {
            public Guid JobProfileVersionId { get; init; }
            public Guid CompetencyId { get; init; }
            public string Code { get; init; } = string.Empty;
            public string Title { get; init; } = string.Empty;
            public int RequiredLevel { get; init; }
            public bool IsCritical { get; init; }
        }
    }

    /// <summary>
    /// پاسخ خواندن تصویر یک چرخه. <see cref="HasSnapshot"/> فقط از ردیف تصویر چرخه می‌آید.
    /// </summary>
    internal sealed class EvaluationCycleSnapshotReadResult
    {
        public bool HasSnapshot { get; init; }
        public Guid? SnapshotId { get; init; }
        public IReadOnlyDictionary<Guid, EvaluationCycleEmployeeSnapshotRead> Employees { get; init; }
            = new Dictionary<Guid, EvaluationCycleEmployeeSnapshotRead>();
    }

    /// <summary>
    /// پاسخ یک کارمند. حالت‌ها جدا هستند تا نبودن شناسنامه با نبودن کارمند در تصویر یکی نشود.
    /// </summary>
    internal sealed class EvaluationCycleEmployeeSnapshotRead
    {
        public Guid EmployeeId { get; init; }
        public EvaluationCycleEmployeeSnapshotReadKind Kind { get; init; }
        public Guid? EmployeeJobAssignmentId { get; init; }
        public Guid? JobProfileVersionId { get; init; }
        public int? VersionNumber { get; init; }
        public string? ProfileCode { get; init; }
        public string? ProfileTitle { get; init; }
        public IReadOnlyList<EvaluationCycleSnapshotCompetencyRequirement> Requirements { get; init; }
            = Array.Empty<EvaluationCycleSnapshotCompetencyRequirement>();
    }

    internal sealed class EvaluationCycleSnapshotCompetencyRequirement
    {
        public Guid CompetencyId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public int RequiredLevel { get; init; }
        public bool IsCritical { get; init; }
    }

    internal enum EvaluationCycleEmployeeSnapshotReadKind
    {
        CycleHasNoSnapshot = 1,
        InSnapshotWithJobProfile = 2,
        InSnapshotWithoutJobProfile = 3,
        NotInSnapshot = 4
    }
}
