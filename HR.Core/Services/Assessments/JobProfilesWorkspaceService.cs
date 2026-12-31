using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// منطق صفحه شناسنامه شغل و KPI چهاربعدی: فهرست، فیلتر، جزئیات، اعتبارسنجی و اتصال به <see cref="JobProfileService"/>.
    /// هر عملیات زمینه را از <see cref="IDbContextFactory{TContext}"/> می‌سازد.
    /// </summary>
    public sealed class JobProfilesWorkspaceService
    {
        public const string MissingCodeMessage = JobProfileService.MissingCodeMessage;
        public const string CodeTooLongMessage = JobProfileService.CodeTooLongMessage;
        public const string MissingTitleMessage = JobProfileService.MissingTitleMessage;
        public const string InvalidJobFamilyMessage = JobProfileService.InvalidJobFamilyMessage;
        public const string InvalidCareerTrackMessage = JobProfileService.InvalidCareerTrackMessage;
        public const string InvalidLevelMessage = JobProfileService.InvalidLevelMessage;
        public const string MissingIdMessage = JobProfileService.MissingProfileMessage;
        public const string InvalidKpiCodeMessage = JobProfileService.InvalidKpiCodeMessage;
        public const string InvalidKpiTitleMessage = JobProfileService.InvalidKpiTitleMessage;
        public const string DuplicateKpiCodeMessage = JobProfileService.DuplicateKpiCodeMessage;
        public const string InvalidDimensionMessage = JobProfileService.InvalidDimensionMessage;
        public const string NegativeWeightMessage = JobProfileService.NegativeWeightMessage;
        public const string WeightSumMessage = JobProfileService.WeightSumMessage;
        public const string InvalidMissingDataPolicyMessage = JobProfileService.InvalidMissingDataPolicyMessage;
        public const string InvalidRequiredLevelMessage = JobProfileService.InvalidRequiredLevelMessage;
        public const string MissingCompetencyMessage = JobProfileService.MissingCompetencyMessage;
        public const string DuplicateCompetencyMessage = JobProfileService.DuplicateCompetencyMessage;
        public const int MaxCodeLength = 64;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public JobProfilesWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.JobProfilesWrite);

        public static string? ValidateDraft(JobProfileFormDraft? draft)
        {
            if (draft == null)
                return MissingCodeMessage;
            if (string.IsNullOrWhiteSpace(draft.Code))
                return MissingCodeMessage;
            if (draft.Code.Trim().Length > MaxCodeLength)
                return CodeTooLongMessage;
            if (string.IsNullOrWhiteSpace(draft.Title))
                return MissingTitleMessage;

            var family = JobProfileUiLabels.JobFamilyValue(draft.JobFamily) ?? draft.JobFamily;
            if (!JobFamilies.IsDefined(family))
                return InvalidJobFamilyMessage;

            var track = JobProfileUiLabels.CareerTrackValue(draft.CareerTrack) ?? draft.CareerTrack;
            if (!CareerTracks.IsDefined(track))
                return InvalidCareerTrackMessage;

            if (draft.Level < 1 || draft.Level > 10)
                return InvalidLevelMessage;
            return null;
        }

        public static string? ValidateKpis(IReadOnlyList<JobProfileKpiDraft>? kpis)
        {
            if (kpis == null)
                return InvalidKpiCodeMessage;

            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            decimal weightSum = 0m;
            foreach (var kpi in kpis)
            {
                if (kpi == null || string.IsNullOrWhiteSpace(kpi.Code))
                    return InvalidKpiCodeMessage;
                if (string.IsNullOrWhiteSpace(kpi.Title))
                    return InvalidKpiTitleMessage;
                if (!codes.Add(kpi.Code.Trim()))
                    return DuplicateKpiCodeMessage;

                var dimension = JobProfileUiLabels.DimensionValue(kpi.Dimension) ?? kpi.Dimension;
                if (!JobProfileKpiDimensions.IsDefined(dimension))
                    return InvalidDimensionMessage;
                if (kpi.WeightPercent < 0m || kpi.WeightPercent > 100m)
                    return NegativeWeightMessage;

                var policy = JobProfileUiLabels.MissingDataPolicyValue(kpi.MissingDataPolicy);
                if (!JobProfileMissingDataPolicies.IsDefined(policy))
                    return InvalidMissingDataPolicyMessage;
                if (!string.IsNullOrWhiteSpace(kpi.Unit) && kpi.Unit.Trim().Length > JobProfileService.MaxUnitLength)
                    return JobProfileService.UnitTooLongMessage;
                weightSum += kpi.WeightPercent;
            }

            if (kpis.Count > 0 && weightSum != 100m)
                return WeightSumMessage;
            return null;
        }

        public static string? ValidateCompetencies(IReadOnlyList<JobProfileCompetencyDraft>? reqs)
        {
            if (reqs == null)
                return MissingCompetencyMessage;

            var ids = new HashSet<Guid>();
            foreach (var req in reqs)
            {
                if (req == null || req.CompetencyId == Guid.Empty)
                    return MissingCompetencyMessage;
                if (req.RequiredLevel < 1 || req.RequiredLevel > 5)
                    return InvalidRequiredLevelMessage;
                if (!ids.Add(req.CompetencyId))
                    return DuplicateCompetencyMessage;
            }

            return null;
        }

        public async Task<JobProfilesListSnapshot> LoadListAsync(JobProfileListFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new JobProfileListFilter();

            var profiles = new JobProfileService(_factory);
            var listed = await profiles.ListAsync(includeInactive: true);
            var coverage = await ReadCoverageAsync(profiles);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var ids = listed.Select(item => item.Id).ToList();
            var kpiCounts = ids.Count == 0
                ? new Dictionary<Guid, int>()
                : await db.JobProfileKpis.AsNoTracking()
                    .Where(item => ids.Contains(item.JobProfileId))
                    .GroupBy(item => item.JobProfileId)
                    .Select(group => new { group.Key, Count = group.Count() })
                    .ToDictionaryAsync(item => item.Key, item => item.Count);
            var criticalCounts = ids.Count == 0
                ? new Dictionary<Guid, int>()
                : await db.JobProfileCompetencies.AsNoTracking()
                    .Where(item => ids.Contains(item.JobProfileId) && item.IsCritical)
                    .GroupBy(item => item.JobProfileId)
                    .Select(group => new { group.Key, Count = group.Count() })
                    .ToDictionaryAsync(item => item.Key, item => item.Count);
            var departments = await LoadDepartmentsAsync(db);
            var departmentNames = departments
                .Where(item => item.Id != null)
                .ToDictionary(item => item.Id!.Value, item => item.Title);

            using var competencies = new CompetencyService(_factory);
            var catalog = await competencies.ListAsync(includeInactive: true);

            var canManage = CanManage;
            var rows = listed.Select(item => ToRow(
                item,
                kpiCounts.GetValueOrDefault(item.Id),
                criticalCounts.GetValueOrDefault(item.Id),
                departmentNames,
                canManage)).ToList();
            var filtered = ApplyFilter(rows, filter).ToList();

            return new JobProfilesListSnapshot
            {
                CanManage = canManage,
                CatalogIsEmpty = listed.Count == 0,
                Metrics = BuildMetrics(listed, kpiCounts, criticalCounts, coverage),
                Profiles = filtered,
                Departments = departments,
                JobFamilies = BuildFamilyOptions(listed),
                Competencies = catalog
                    .OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
                    .Select(item => new JobProfileCompetencyOption
                    {
                        Id = item.Id,
                        Code = item.Code,
                        Title = item.Title
                    }).ToList(),
                JobFamilyChoices = JobProfileUiLabels.JobFamilyChoices(),
                CareerTrackChoices = JobProfileUiLabels.CareerTrackChoices(),
                DimensionChoices = JobProfileUiLabels.DimensionChoices(),
                MissingDataPolicyChoices = JobProfileUiLabels.MissingDataPolicyChoices(),
                LevelChoices = JobProfileUiLabels.LevelChoices(),
                RequiredLevelChoices = JobProfileUiLabels.RequiredLevelChoices()
            };
        }

        public async Task<JobProfileDetailSnapshot> LoadDetailAsync(Guid id)
        {
            AccessGuard.RequireAuthenticated();
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var entity = await db.JobProfiles.AsNoTracking()
                .Include(item => item.Department)
                .Include(item => item.Kpis)
                .Include(item => item.CompetencyRequirements)
                    .ThenInclude(item => item.Competency)
                .FirstOrDefaultAsync(item => item.Id == id)
                ?? throw new InvalidOperationException(MissingIdMessage);

            var when = DateTime.UtcNow;
            var assignmentCount = await db.EmployeeJobAssignments.AsNoTracking()
                .CountAsync(item => item.JobProfileId == id
                    && item.EffectiveFrom <= when
                    && (item.EffectiveTo == null || item.EffectiveTo > when));

            var kpis = entity.Kpis.OrderBy(item => item.Code).Select(ToKpiRow).ToList();
            var weightTotal = kpis.Sum(item => item.WeightPercent);
            return new JobProfileDetailSnapshot
            {
                CanManage = CanManage,
                Profile = new JobProfileFormDraft
                {
                    Id = entity.Id,
                    Code = entity.Code,
                    Title = entity.Title,
                    JobFamily = entity.JobFamily,
                    CareerTrack = entity.CareerTrack,
                    Level = entity.Level,
                    Purpose = entity.Purpose,
                    Responsibilities = entity.Responsibilities,
                    AuthorityLimits = entity.AuthorityLimits,
                    DepartmentId = entity.DepartmentId,
                    IsActive = entity.IsActive
                },
                DepartmentLabel = entity.Department?.Title ?? JobProfileUiLabels.Unassigned,
                ActiveAssignmentCount = assignmentCount,
                ActiveAssignmentLabel = JobProfileUiLabels.ToPersianDigits(assignmentCount) + " انتصاب فعال",
                KpiWeightTotal = weightTotal,
                KpiWeightTotalLabel = "مجموع وزن: " + JobProfileUiLabels.PercentLabel(weightTotal),
                Kpis = kpis,
                Competencies = entity.CompetencyRequirements
                    .OrderBy(item => item.Competency?.Code ?? string.Empty)
                    .Select(ToCompetencyRow)
                    .ToList()
            };
        }

        public async Task<JobProfileRecord> CreateAsync(JobProfileFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            var error = ValidateDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            var profiles = new JobProfileService(_factory);
            return await profiles.CreateJobProfileAsync(ToRecord(draft, Guid.Empty));
        }

        public async Task<JobProfileRecord> UpdateAsync(JobProfileFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            var error = ValidateDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);
            if (draft.Id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            var profiles = new JobProfileService(_factory);
            return await profiles.UpdateJobProfileAsync(ToRecord(draft, draft.Id));
        }

        public async Task<JobProfileRecord> SetActiveAsync(Guid id, bool isActive)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            var profiles = new JobProfileService(_factory);
            return await profiles.SetActiveAsync(id, isActive);
        }

        public async Task<IReadOnlyList<JobProfileKpiRecord>> SetKpisAsync(
            Guid jobProfileId,
            IReadOnlyList<JobProfileKpiDraft> kpis)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            if (jobProfileId == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            var error = ValidateKpis(kpis);
            if (error != null)
                throw new InvalidOperationException(error);

            var profiles = new JobProfileService(_factory);
            return await profiles.SetKpisAsync(jobProfileId, kpis.Select(ToKpiRecord).ToList());
        }

        public async Task<IReadOnlyList<JobProfileCompetencyRecord>> SetCompetencyRequirementsAsync(
            Guid jobProfileId,
            IReadOnlyList<JobProfileCompetencyDraft> reqs)
        {
            AccessGuard.RequirePermission(PermissionKeys.JobProfilesWrite);
            if (jobProfileId == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            var error = ValidateCompetencies(reqs);
            if (error != null)
                throw new InvalidOperationException(error);

            var profiles = new JobProfileService(_factory);
            return await profiles.SetCompetencyRequirementsAsync(
                jobProfileId,
                reqs.Select(ToCompetencyRecord).ToList());
        }

        private static async Task<JobProfileCoverageStats> ReadCoverageAsync(JobProfileService profiles)
        {
            if (!EmployeeReadAccess.CanReadDirectory)
            {
                return new JobProfileCoverageStats();
            }

            return await profiles.GetJobProfileCoverageAsync();
        }

        private static async Task<IReadOnlyList<JobProfileDepartmentOption>> LoadDepartmentsAsync(PersonnelDbContext db)
        {
            var options = new List<JobProfileDepartmentOption>
            {
                new() { Id = null, Title = JobProfileUiLabels.AllFilter }
            };

            var rows = await db.Departments.AsNoTracking()
                .OrderBy(item => item.Title)
                .Select(item => new { item.DepartmentId, item.Title })
                .ToListAsync();
            options.AddRange(rows.Select(item => new JobProfileDepartmentOption
            {
                Id = item.DepartmentId,
                Title = item.Title
            }));
            return options;
        }

        private static IEnumerable<JobProfileListRow> ApplyFilter(
            IReadOnlyList<JobProfileListRow> rows,
            JobProfileListFilter filter)
        {
            IEnumerable<JobProfileListRow> query = rows;
            var status = NormalizeStatus(filter.Status);
            if (status == true)
                query = query.Where(item => item.IsActive);
            else if (status == false)
                query = query.Where(item => !item.IsActive);

            if (filter.DepartmentId is short departmentId)
                query = query.Where(item => item.DepartmentId == departmentId);

            var family = JobProfileUiLabels.JobFamilyValue(filter.JobFamily);
            if (!string.IsNullOrWhiteSpace(family))
            {
                if (!JobFamilies.IsDefined(family))
                    throw new InvalidOperationException(InvalidJobFamilyMessage);
                query = query.Where(item => string.Equals(item.JobFamily, family, StringComparison.Ordinal));
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim();
                query = query.Where(item =>
                    Contains(item.Code, term) ||
                    Contains(item.Title, term) ||
                    Contains(item.Purpose, term) ||
                    Contains(item.JobFamilyLabel, term) ||
                    Contains(item.DepartmentLabel, term));
            }

            return query
                .OrderByDescending(item => item.IsActive)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Code, StringComparer.OrdinalIgnoreCase);
        }

        private static JobProfileListMetrics BuildMetrics(
            IReadOnlyList<JobProfileRecord> rows,
            IReadOnlyDictionary<Guid, int> kpiCounts,
            IReadOnlyDictionary<Guid, int> criticalCounts,
            JobProfileCoverageStats coverage)
            => new()
            {
                Total = rows.Count,
                Active = rows.Count(item => item.IsActive),
                CoveragePercent = coverage.CoveragePercent,
                ConfiguredKpiCount = kpiCounts.Values.Sum(),
                CriticalCompetencyCount = criticalCounts.Values.Sum()
            };

        private static IReadOnlyList<JobProfileFamilyOption> BuildFamilyOptions(IReadOnlyList<JobProfileRecord> rows)
        {
            var options = new List<JobProfileFamilyOption>
            {
                new() { Value = null, Label = JobProfileUiLabels.AllFilter, Count = rows.Count }
            };

            options.AddRange(JobFamilies.All.Select(family => new JobProfileFamilyOption
            {
                Value = family,
                Label = JobProfileUiLabels.JobFamily(family),
                Count = rows.Count(item => string.Equals(item.JobFamily, family, StringComparison.Ordinal))
            }));
            return options;
        }

        private static JobProfileListRow ToRow(
            JobProfileRecord item,
            int kpiCount,
            int criticalCount,
            IReadOnlyDictionary<short, string> departmentNames,
            bool canManage)
        {
            var status = JobProfileUiLabels.StatusTone(item.IsActive);
            var family = JobProfileUiLabels.FamilyTone(item.JobFamily);
            var department = item.DepartmentId is short id && departmentNames.TryGetValue(id, out var title)
                ? title
                : JobProfileUiLabels.Unassigned;
            return new JobProfileListRow
            {
                Id = item.Id,
                Code = item.Code,
                Title = item.Title,
                JobFamily = item.JobFamily,
                JobFamilyLabel = JobProfileUiLabels.JobFamily(item.JobFamily),
                CareerTrack = item.CareerTrack,
                CareerTrackLabel = JobProfileUiLabels.CareerTrack(item.CareerTrack),
                Level = item.Level,
                LevelLabel = "سطح " + JobProfileUiLabels.ToPersianDigits(item.Level),
                DepartmentId = item.DepartmentId,
                DepartmentLabel = department,
                Purpose = item.Purpose,
                PurposePreview = JobProfileUiLabels.Preview(item.Purpose),
                KpiCount = kpiCount,
                KpiCountLabel = JobProfileUiLabels.ToPersianDigits(kpiCount) + " شاخص",
                CriticalCompetencyCount = criticalCount,
                CriticalCompetencyCountLabel = JobProfileUiLabels.ToPersianDigits(criticalCount) + " شایستگی الزامی",
                IsActive = item.IsActive,
                StatusLabel = JobProfileUiLabels.Status(item.IsActive),
                StatusForeground = status.Foreground,
                StatusBackground = status.Background,
                StatusBorder = status.Border,
                FamilyForeground = family.Foreground,
                FamilyBackground = family.Background,
                FamilyBorder = family.Border,
                ToggleActionLabel = JobProfileUiLabels.ToggleAction(item.IsActive),
                CanManage = canManage
            };
        }

        private static JobProfileKpiRow ToKpiRow(JobProfileKpi entity)
        {
            var tone = JobProfileUiLabels.DimensionTone(entity.Dimension);
            return new JobProfileKpiRow
            {
                Id = entity.Id,
                Code = entity.Code,
                Title = entity.Title,
                Dimension = entity.Dimension,
                DimensionLabel = JobProfileUiLabels.Dimension(entity.Dimension),
                DimensionForeground = tone.Foreground,
                DimensionBackground = tone.Background,
                DimensionBorder = tone.Border,
                WeightPercent = entity.WeightPercent,
                WeightLabel = JobProfileUiLabels.PercentLabel(entity.WeightPercent),
                IsReverseScored = entity.IsReverseScored,
                ScoringLabel = entity.IsReverseScored
                    ? JobProfileUiLabels.ReverseScoreLabel
                    : JobProfileUiLabels.DirectScoreLabel,
                TargetValue = entity.TargetValue,
                MinAcceptableValue = entity.MinAcceptableValue,
                MaxScoreValue = entity.MaxScoreValue,
                TargetLabel = "هدف " + JobProfileUiLabels.ToPersianDigits(entity.TargetValue),
                DataSource = entity.DataSource,
                Unit = entity.Unit,
                MissingDataPolicy = entity.MissingDataPolicy,
                MissingDataPolicyLabel = JobProfileUiLabels.MissingDataPolicy(entity.MissingDataPolicy)
            };
        }

        private static JobProfileCompetencyRow ToCompetencyRow(JobProfileCompetency entity)
            => new()
            {
                Id = entity.Id,
                CompetencyId = entity.CompetencyId,
                CompetencyCode = entity.Competency?.Code ?? string.Empty,
                CompetencyTitle = entity.Competency?.Title ?? JobProfileUiLabels.Unassigned,
                RequiredLevel = entity.RequiredLevel,
                RequiredLevelLabel = JobProfileUiLabels.ToPersianDigits(entity.RequiredLevel),
                IsCritical = entity.IsCritical,
                CriticalLabel = entity.IsCritical
                    ? JobProfileUiLabels.CriticalLabel
                    : JobProfileUiLabels.OptionalCompetencyLabel,
                CriticalForeground = entity.IsCritical ? "#FCA5A5" : "#93C5FD",
                CriticalBackground = entity.IsCritical ? "#7F1D1D" : "#1E3A8A",
                CriticalBorder = entity.IsCritical ? "#F87171" : "#3B82F6"
            };

        private static JobProfileRecord ToRecord(JobProfileFormDraft draft, Guid id)
            => new()
            {
                Id = id,
                Code = draft.Code,
                Title = draft.Title,
                JobFamily = JobProfileUiLabels.JobFamilyValue(draft.JobFamily) ?? draft.JobFamily,
                CareerTrack = JobProfileUiLabels.CareerTrackValue(draft.CareerTrack) ?? draft.CareerTrack,
                Level = draft.Level,
                Purpose = draft.Purpose,
                Responsibilities = draft.Responsibilities,
                AuthorityLimits = draft.AuthorityLimits,
                DepartmentId = draft.DepartmentId,
                IsActive = draft.IsActive
            };

        private static JobProfileKpiRecord ToKpiRecord(JobProfileKpiDraft draft)
            => new()
            {
                Id = draft.Id,
                Code = draft.Code,
                Title = draft.Title,
                Dimension = JobProfileUiLabels.DimensionValue(draft.Dimension) ?? draft.Dimension,
                WeightPercent = draft.WeightPercent,
                IsReverseScored = draft.IsReverseScored,
                TargetValue = draft.TargetValue,
                MinAcceptableValue = draft.MinAcceptableValue,
                MaxScoreValue = draft.MaxScoreValue,
                DataSource = draft.DataSource,
                Unit = draft.Unit,
                MissingDataPolicy = JobProfileUiLabels.MissingDataPolicyValue(draft.MissingDataPolicy)
                    ?? JobProfileMissingDataPolicies.Zero
            };

        private static JobProfileCompetencyRecord ToCompetencyRecord(JobProfileCompetencyDraft draft)
            => new()
            {
                Id = draft.Id,
                CompetencyId = draft.CompetencyId,
                RequiredLevel = draft.RequiredLevel,
                IsCritical = draft.IsCritical
            };

        private static bool? NormalizeStatus(string? status)
        {
            if (string.IsNullOrWhiteSpace(status) ||
                string.Equals(status.Trim(), JobProfileUiLabels.AllFilter, StringComparison.Ordinal))
                return null;
            if (string.Equals(status.Trim(), JobProfileUiLabels.ActiveFilter, StringComparison.Ordinal))
                return true;
            if (string.Equals(status.Trim(), JobProfileUiLabels.InactiveFilter, StringComparison.Ordinal))
                return false;
            return null;
        }

        private static bool Contains(string? value, string term)
            => !string.IsNullOrWhiteSpace(value) &&
               value.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
