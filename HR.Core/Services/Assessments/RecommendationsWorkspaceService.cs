using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// منطق صفحه پیشنهادها و تطبیق استعداد: تطبیق فرد با شناسنامه شغل یا نقش پروژه،
    /// و پیشنهادهای مشورتی نگهداری/توسعه بر اساس نه خانه، بحرانیت، نبض ماندگاری و شکاف شایستگی.
    /// هیچ تصمیم خودکار منابع انسانی صادر نمی‌شود.
    /// </summary>
    public sealed class RecommendationsWorkspaceService
    {
        public const string MissingJobProfileMessage = JobProfileService.MissingProfileMessage;
        public const string MissingProjectMessage = AssessmentAnalyticsService.MissingProjectMessage;
        public const string MissingRoleTitleMessage = AssessmentAnalyticsService.MissingRoleTitleMessage;
        public const string TalentAccessMessage = "پیشنهادهای نگهداری و توسعه استعداد فقط برای نقش منابع انسانی یا مدیر نمایش داده می‌شود.";
        public const string DirectoryAccessMessage = "تطبیق استعداد برای فهرست کارکنان در دسترس این حساب نیست.";
        public const int DefaultMatchTopN = 50;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public RecommendationsWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.RecommendationsWrite);

        public static bool CanViewTalent => PermissionRuntime.Has(PermissionKeys.RecommendationsWrite)
            || PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite);

        public async Task<RecommendationsWorkspaceSnapshot> LoadWorkspaceAsync(RecommendationsWorkspaceFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new RecommendationsWorkspaceFilter();

            var jobProfiles = new JobProfileService(_factory);
            var projects = new ProjectService(_factory);
            var analytics = new AssessmentAnalyticsService(_factory);
            var cycles = new EvaluationCycleService(_factory);
            using var employees = new EmployeeService(_factory);
            using var departments = new DepartmentService(_factory);

            var profiles = await jobProfiles.ListAsync();
            var projectRows = await projects.ListAsync();
            var departmentRows = await departments.GetAllAsync(onlyActive: true);
            var cycleRows = await cycles.ListCyclesAsync(includeInactive: true);
            var visibleEmployees = await employees.GetAllAsync();
            var visibleIds = visibleEmployees.Select(item => item.EmployeeId).ToHashSet();
            var departmentNames = departmentRows.ToDictionary(item => item.DepartmentId, item => item.Title);

            var targetKind = NormalizeTargetKind(filter.TargetKind, profiles.Count, projectRows.Count);
            var selectedProfile = ResolveJobProfile(profiles, filter.JobProfileId, targetKind);
            var selectedProject = ResolveProject(projectRows, filter.ProjectId, targetKind);
            var projectRoles = selectedProject == null
                ? Array.Empty<string>()
                : DistinctRoles(await projects.ListRoleRequirementsAsync(selectedProject.Id));
            var selectedRole = ResolveRole(projectRoles, filter.ProjectRoleTitle, targetKind);

            var matches = await BuildMatchesAsync(
                analytics,
                jobProfiles,
                visibleEmployees,
                visibleIds,
                departmentNames,
                targetKind,
                selectedProfile,
                selectedProject,
                selectedRole,
                filter);

            var talent = await BuildTalentRecommendationsAsync(
                visibleEmployees,
                departmentNames,
                cycleRows,
                jobProfiles,
                analytics,
                filter);

            var metrics = BuildMetrics(matches, talent.Rows);
            var matchEmpty = DescribeMatchEmpty(profiles.Count, projectRows.Count, targetKind, selectedProfile, selectedRole, matches.Count);
            var talentEmpty = DescribeTalentEmpty(talent.AccessMessage, talent.Rows.Count, filter);

            return new RecommendationsWorkspaceSnapshot
            {
                CanManage = CanManage,
                CanViewTalent = CanViewTalent,
                TargetsAreEmpty = profiles.Count == 0 && projectRows.Count == 0,
                MatchesAreEmpty = matches.Count == 0,
                TalentIsEmpty = talent.Rows.Count == 0,
                TalentAccessMessage = talent.AccessMessage,
                MatchEmptyTitle = matchEmpty.Title,
                MatchEmptyHint = matchEmpty.Hint,
                TalentEmptyTitle = talentEmpty.Title,
                TalentEmptyHint = talentEmpty.Hint,
                Metrics = metrics,
                JobProfiles = profiles.Select(item => new JobProfileMatchOption
                {
                    Id = item.Id,
                    Code = item.Code,
                    Title = item.Title
                }).ToList(),
                Projects = projectRows.Select(item => new ProjectMatchOption
                {
                    Id = item.Id,
                    Code = item.Code,
                    Title = item.Title
                }).ToList(),
                ProjectRoles = projectRoles,
                Departments = BuildDepartmentOptions(departmentRows),
                Cycles = BuildCycleOptions(cycleRows),
                Matches = matches,
                TalentRecommendations = talent.Rows,
                TargetKind = targetKind,
                SelectedJobProfileId = selectedProfile?.Id,
                SelectedProjectId = selectedProject?.Id,
                SelectedRoleTitle = selectedRole,
                SelectedTargetLabel = BuildTargetLabel(targetKind, selectedProfile, selectedProject, selectedRole)
            };
        }

        public async Task<CandidateMatchRow?> LoadCandidateDetailAsync(
            Guid employeeId,
            RecommendationsWorkspaceFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            if (employeeId == Guid.Empty)
                return null;

            var snapshot = await LoadWorkspaceAsync(filter);
            return snapshot.Matches.FirstOrDefault(item => item.EmployeeId == employeeId);
        }

        public async Task<TalentRecommendationRow?> LoadTalentDetailAsync(
            Guid employeeId,
            RecommendationsWorkspaceFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            if (employeeId == Guid.Empty)
                return null;

            var snapshot = await LoadWorkspaceAsync(filter);
            return snapshot.TalentRecommendations.FirstOrDefault(item => item.EmployeeId == employeeId);
        }

        /// <summary>
        /// شکاف‌های شایستگی یک کارمند از همان محاسبه <see cref="BuildAssignmentGaps"/>.
        /// شایستگی بدون نمره ارزیابی‌نشده است و به‌عنوان شکاف از صفر برنمی‌گردد.
        /// </summary>
        public async Task<IReadOnlyList<EmployeeCompetencyGapRow>> LoadEmployeeCompetencyGapsAsync(Guid employeeId)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(JobProfileService.MissingEmployeeMessage);

            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            var employeeExists = await db.Employees.AsNoTracking()
                .AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted);
            if (!employeeExists)
                throw new InvalidOperationException(JobProfileService.MissingEmployeeMessage);

            var analytics = new AssessmentAnalyticsService(_factory);
            var jobProfiles = new JobProfileService(_factory);
            var competencyProfile = await analytics.GetEmployeeCompetencyProfileAsync(employeeId);
            var assignments = await jobProfiles.GetActiveJobProfilesAsync(new[] { employeeId });
            assignments.TryGetValue(employeeId, out var assignment);

            var breakdowns = BuildAssignmentGaps(assignment, competencyProfile);
            var idByCode = competencyProfile.Competencies
                .Where(item => !string.IsNullOrWhiteSpace(item.CompetencyCode))
                .GroupBy(item => item.CompetencyCode.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().CompetencyId, StringComparer.OrdinalIgnoreCase);

            if (assignment?.JobProfile?.CompetencyRequirements != null)
            {
                foreach (var requirement in assignment.JobProfile.CompetencyRequirements)
                {
                    var code = (requirement.CompetencyCode ?? string.Empty).Trim();
                    if (code.Length == 0 || requirement.CompetencyId == Guid.Empty)
                        continue;
                    idByCode[code] = requirement.CompetencyId;
                }
            }

            return breakdowns
                .Where(item => item.ActualScore.HasValue && !item.IsMet)
                .Select(item =>
                {
                    idByCode.TryGetValue(item.CompetencyCode, out var competencyId);
                    return new EmployeeCompetencyGapRow
                    {
                        CompetencyId = competencyId,
                        CompetencyCode = item.CompetencyCode,
                        CompetencyTitle = item.CompetencyTitle,
                        ActualScore = item.ActualScore!.Value,
                        RequiredScore = item.RequiredScore,
                        Gap = item.Gap,
                        IsMandatory = item.IsMandatory
                    };
                })
                .Where(item => item.CompetencyId != Guid.Empty)
                .ToList();
        }

        private async Task<IReadOnlyList<CandidateMatchRow>> BuildMatchesAsync(
            AssessmentAnalyticsService analytics,
            JobProfileService jobProfiles,
            IReadOnlyList<Employee> visibleEmployees,
            HashSet<Guid> visibleIds,
            IReadOnlyDictionary<short, string> departmentNames,
            string targetKind,
            JobProfileRecord? selectedProfile,
            Project? selectedProject,
            string? selectedRole,
            RecommendationsWorkspaceFilter filter)
        {
            if (!EmployeeReadAccess.CanReadDirectory && visibleEmployees.Count == 0)
                return Array.Empty<CandidateMatchRow>();

            IReadOnlyList<CandidateMatchRow> rows;
            if (targetKind == RecommendationUiLabels.ProjectRoleTarget)
            {
                if (selectedProject == null || string.IsNullOrWhiteSpace(selectedRole))
                    return Array.Empty<CandidateMatchRow>();

                var topN = filter.MatchTopN > 0 ? filter.MatchTopN : DefaultMatchTopN;
                var ranked = await analytics.MatchCandidatesForProjectRoleAsync(
                    selectedProject.Id,
                    selectedRole,
                    Math.Max(topN, visibleEmployees.Count == 0 ? topN : visibleEmployees.Count));

                var targetLabel = selectedProject.Code + " · " + selectedRole;
                rows = ranked
                    .Where(item => visibleIds.Contains(item.EmployeeId))
                    .Select(item => ToProjectMatchRow(item, departmentNames, targetLabel))
                    .ToList();
            }
            else
            {
                if (selectedProfile == null)
                    return Array.Empty<CandidateMatchRow>();

                var profile = await jobProfiles.GetByCodeAsync(selectedProfile.Code) ?? selectedProfile;
                rows = await MatchJobProfileAsync(analytics, jobProfiles, profile, visibleEmployees, departmentNames);
            }

            return ApplyMatchFilter(rows, filter).ToList();
        }

        private async Task<IReadOnlyList<CandidateMatchRow>> MatchJobProfileAsync(
            AssessmentAnalyticsService analytics,
            JobProfileService jobProfiles,
            JobProfileRecord profile,
            IReadOnlyList<Employee> visibleEmployees,
            IReadOnlyDictionary<short, string> departmentNames)
        {
            var requirements = profile.CompetencyRequirements ?? Array.Empty<JobProfileCompetencyRecord>();
            if (requirements.Count == 0 || visibleEmployees.Count == 0)
                return Array.Empty<CandidateMatchRow>();

            var employeeIds = visibleEmployees.Select(item => item.EmployeeId).ToList();
            var assignments = await jobProfiles.GetActiveJobProfilesAsync(employeeIds);
            var assignedIds = assignments
                .Where(item => item.Value.JobProfileId == profile.Id)
                .Select(item => item.Key)
                .ToHashSet();
            var profiles = await analytics.GetEmployeeCompetencyProfilesAsync(employeeIds);

            var rows = new List<CandidateMatchRow>(visibleEmployees.Count);
            foreach (var employee in visibleEmployees)
            {
                if (!profiles.TryGetValue(employee.EmployeeId, out var competencyProfile))
                    continue;
                rows.Add(ScoreJobProfileCandidate(
                    competencyProfile,
                    profile,
                    requirements,
                    assignedIds.Contains(employee.EmployeeId),
                    departmentNames));
            }

            return rows
                .OrderByDescending(item => item.MeetsAllMandatory)
                .ThenByDescending(item => item.MatchScore)
                .ThenBy(item => item.EmployeeId)
                .ToList();
        }

        private static CandidateMatchRow ScoreJobProfileCandidate(
            EmployeeCompetencyProfile competencyProfile,
            JobProfileRecord profile,
            IReadOnlyList<JobProfileCompetencyRecord> requirements,
            bool isAssigned,
            IReadOnlyDictionary<short, string> departmentNames)
        {
            var scoreByCode = competencyProfile.Competencies.ToDictionary(
                item => item.CompetencyCode,
                item => item.LatestScore,
                StringComparer.OrdinalIgnoreCase);

            var breakdowns = new List<CompetencyBreakdownRow>(requirements.Count);
            double weightedSum = 0;
            double weightTotal = 0;
            var meetsAllCritical = true;

            foreach (var requirement in requirements)
            {
                var code = (requirement.CompetencyCode ?? string.Empty).Trim();
                var title = string.IsNullOrWhiteSpace(requirement.CompetencyTitle) ? code : requirement.CompetencyTitle!;
                var requiredScore = RecommendationUiLabels.RequiredScoreFromLevel(requirement.RequiredLevel);
                var hasScore = !string.IsNullOrWhiteSpace(code) && scoreByCode.TryGetValue(code, out var rawActual);
                double? actualScore = hasScore ? Math.Round(scoreByCode[code], 2) : null;
                var isMet = actualScore.HasValue && actualScore.Value >= requiredScore;
                var gap = actualScore.HasValue
                    ? Math.Round(Math.Max(0.0, requiredScore - actualScore.Value), 2)
                    : Math.Round(Math.Max(0.0, requiredScore), 2);

                if (requirement.IsCritical && !isMet)
                    meetsAllCritical = false;

                var weight = requirement.IsCritical ? 2.0 : 1.0;
                var effectiveScore = actualScore.HasValue ? Math.Clamp(actualScore.Value, 0.0, 100.0) : 0.0;
                weightedSum += effectiveScore * weight;
                weightTotal += weight;

                breakdowns.Add(new CompetencyBreakdownRow
                {
                    CompetencyCode = code,
                    CompetencyTitle = title,
                    RequiredScore = requiredScore,
                    ActualScore = actualScore,
                    Gap = gap,
                    IsMandatory = requirement.IsCritical,
                    IsMet = isMet
                });
            }

            var matchScore = weightTotal > 0
                ? Math.Round(Math.Clamp(weightedSum / weightTotal, 0.0, 100.0), 2)
                : 0.0;

            return ToMatchRow(
                competencyProfile.EmployeeId,
                competencyProfile.EmployeeName,
                competencyProfile.DepartmentId,
                ResolveDepartmentName(competencyProfile.DepartmentId, competencyProfile.DepartmentName, departmentNames),
                matchScore,
                meetsAllCritical,
                isAssigned,
                breakdowns,
                profile.Code + " · " + profile.Title);
        }

        private static CandidateMatchRow ToProjectMatchRow(
            RoleCandidateMatch match,
            IReadOnlyDictionary<short, string> departmentNames,
            string targetLabel)
        {
            var breakdowns = match.CompetencyBreakdowns.Select(item => new CompetencyBreakdownRow
            {
                CompetencyCode = item.CompetencyCode,
                CompetencyTitle = item.CompetencyTitle,
                RequiredScore = item.RequiredScore,
                ActualScore = item.ActualScore,
                Gap = item.Gap,
                IsMandatory = item.IsMandatory,
                IsMet = item.IsMet
            }).ToList();

            return ToMatchRow(
                match.EmployeeId,
                match.EmployeeName,
                match.DepartmentId,
                ResolveDepartmentName(match.DepartmentId, match.DepartmentName, departmentNames),
                match.WeightedFitScore,
                match.MeetsAllMandatory,
                match.IsAlreadyActiveProjectMember,
                breakdowns,
                targetLabel);
        }

        private static CandidateMatchRow ToMatchRow(
            Guid employeeId,
            string employeeName,
            short? departmentId,
            string departmentName,
            double matchScore,
            bool meetsAllMandatory,
            bool isAssigned,
            IReadOnlyList<CompetencyBreakdownRow> breakdowns,
            string targetLabel)
        {
            var matched = breakdowns.Where(item => item.IsMet).Select(item => item.CompetencyTitle).ToList();
            var gaps = breakdowns.Where(item => !item.IsMet).Select(item => item.CompetencyTitle).ToList();
            var tone = RecommendationUiLabels.MatchTone(meetsAllMandatory, matchScore);
            return new CandidateMatchRow
            {
                EmployeeId = employeeId,
                EmployeeName = employeeName,
                DepartmentId = departmentId,
                DepartmentName = departmentName,
                MatchScore = matchScore,
                MeetsAllMandatory = meetsAllMandatory,
                IsAlreadyAssigned = isAssigned,
                RationaleLabel = RecommendationUiLabels.MatchRationale(meetsAllMandatory, matchScore, gaps.Count),
                RationaleForeground = tone.Foreground,
                RationaleBackground = tone.Background,
                RationaleBorder = tone.Border,
                MatchedCompetencies = matched,
                GapCompetencies = gaps,
                MatchedPreview = RecommendationUiLabels.Preview(matched),
                GapPreview = RecommendationUiLabels.Preview(gaps),
                Breakdowns = breakdowns,
                NextSteps = BuildMatchNextSteps(meetsAllMandatory, gaps, isAssigned, targetLabel),
                TargetLabel = targetLabel
            };
        }

        private async Task<(IReadOnlyList<TalentRecommendationRow> Rows, string? AccessMessage)> BuildTalentRecommendationsAsync(
            IReadOnlyList<Employee> visibleEmployees,
            IReadOnlyDictionary<short, string> departmentNames,
            IReadOnlyList<EvaluationCycleRecord> cycles,
            JobProfileService jobProfiles,
            AssessmentAnalyticsService analytics,
            RecommendationsWorkspaceFilter filter)
        {
            if (!CanViewTalent)
                return (Array.Empty<TalentRecommendationRow>(), TalentAccessMessage);

            if (!EmployeeReadAccess.CanReadDirectory)
                return (Array.Empty<TalentRecommendationRow>(), DirectoryAccessMessage);

            var talent = new NineBoxTalentService(_factory);
            var idp = new GovernanceAndIdpService(_factory);
            var nineBox = await talent.GetOrganizationNineBoxAsync(filter.DepartmentId);
            var cycle = filter.EvaluationCycleId is Guid cycleId
                ? cycles.FirstOrDefault(item => item.Id == cycleId)
                : null;

            var employeesById = visibleEmployees.ToDictionary(item => item.EmployeeId);
            var placementIds = nineBox.Placements
                .Select(item => item.EmployeeId)
                .Where(employeesById.ContainsKey)
                .Distinct()
                .ToList();
            var competencyProfiles = await analytics.GetEmployeeCompetencyProfilesAsync(placementIds);
            EvaluationCycleSnapshotReadResult? cycleSnapshot = null;
            if (cycle != null)
                cycleSnapshot = await LoadCycleSnapshotAsync(cycle.Id, placementIds);

            IReadOnlyDictionary<Guid, EmployeeJobAssignmentRecord> assignments;
            if (cycleSnapshot is { HasSnapshot: true })
            {
                var liveIds = placementIds
                    .Where(id => cycleSnapshot.Employees.TryGetValue(id, out var answer)
                        && answer.Kind == EvaluationCycleEmployeeSnapshotReadKind.NotInSnapshot)
                    .ToList();
                assignments = liveIds.Count == 0
                    ? new Dictionary<Guid, EmployeeJobAssignmentRecord>()
                    : await jobProfiles.GetActiveJobProfilesAsync(liveIds);
            }
            else
            {
                assignments = await jobProfiles.GetActiveJobProfilesAsync(placementIds);
            }

            var allPlans = await idp.ListIdpsAsync();
            var plansByEmployee = allPlans
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<IndividualDevelopmentPlanDto>)group.ToList());
            var retentionByEmployee = await LoadRetentionScoresAsync(placementIds, cycle);
            var rows = new List<TalentRecommendationRow>();

            foreach (var placement in nineBox.Placements)
            {
                if (!employeesById.TryGetValue(placement.EmployeeId, out var employee))
                    continue;
                if (filter.DepartmentId is short departmentId && employee.Supplement?.DepartmentId != departmentId)
                    continue;
                if (cycle != null && !IsAssessedInCycle(placement, cycle))
                    continue;
                if (!competencyProfiles.TryGetValue(placement.EmployeeId, out var competencyProfile))
                    continue;

                assignments.TryGetValue(placement.EmployeeId, out var assignment);
                if (!plansByEmployee.TryGetValue(placement.EmployeeId, out var plans))
                    plans = Array.Empty<IndividualDevelopmentPlanDto>();
                retentionByEmployee.TryGetValue(placement.EmployeeId, out var retentionScore);

                string? snapshotBasisLabel = null;
                var keepWithoutTalentSignal = false;
                IReadOnlyList<CompetencyBreakdownRow> breakdowns;
                if (cycleSnapshot is { HasSnapshot: true }
                    && cycleSnapshot.Employees.TryGetValue(placement.EmployeeId, out var employeeSnapshot))
                {
                    if (employeeSnapshot.Kind == EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile)
                    {
                        assignment = AssignmentFromSnapshot(employeeSnapshot);
                        breakdowns = BuildAssignmentGaps(assignment, competencyProfile);
                    }
                    else if (employeeSnapshot.Kind == EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithoutJobProfile)
                    {
                        assignment = null;
                        breakdowns = Array.Empty<CompetencyBreakdownRow>();
                        snapshotBasisLabel = RecommendationUiLabels.MissingCycleJobProfile;
                        keepWithoutTalentSignal = true;
                    }
                    else
                    {
                        breakdowns = BuildAssignmentGaps(assignment, competencyProfile);
                        snapshotBasisLabel = RecommendationUiLabels.OutsideCycleSnapshot;
                    }
                }
                else
                {
                    breakdowns = BuildAssignmentGaps(assignment, competencyProfile);
                }

                var row = ToTalentRow(
                    placement,
                    employee,
                    departmentNames,
                    competencyProfile,
                    assignment,
                    plans,
                    retentionScore,
                    breakdowns,
                    snapshotBasisLabel,
                    keepWithoutTalentSignal);

                if (row != null)
                    rows.Add(row);
            }

            return (ApplyTalentFilter(rows, filter).ToList(), null);
        }

        private static TalentRecommendationRow? ToTalentRow(
            NineBoxPlacement placement,
            Employee employee,
            IReadOnlyDictionary<short, string> departmentNames,
            EmployeeCompetencyProfile competencyProfile,
            EmployeeJobAssignmentRecord? assignment,
            IReadOnlyList<IndividualDevelopmentPlanDto> plans,
            double? retentionScore,
            IReadOnlyList<CompetencyBreakdownRow> breakdowns,
            string? snapshotBasisLabel = null,
            bool keepWithoutTalentSignal = false)
        {
            var criticality = placement.CriticalityView;
            var highCriticality = criticality.HasEvidence &&
                ((criticality.SummaryScore ?? 0) >= RecommendationUiLabels.HighCriticalitySummaryInclusiveLowerBound
                 || (criticality.ReplacementRiskLevel ?? 0) >= RecommendationUiLabels.HighReplacementRiskInclusiveLowerBound);
            var retentionRisk = retentionScore.HasValue &&
                retentionScore.Value < RecommendationUiLabels.RetentionRiskScoreExclusiveUpperBound;
            var keyTalent = placement.BoxNumber is 8 or 9 || highCriticality;
            var succession = placement.BoxNumber is 8 or 9
                || (placement.PotentialBand == TalentBand.High && placement.PerformanceBand != TalentBand.Low);
            var gaps = breakdowns.Where(item => !item.IsMet).Select(item => item.CompetencyTitle).ToList();
            var hasGaps = gaps.Count > 0;

            if (!keepWithoutTalentSignal
                && !keyTalent && !retentionRisk && !succession && !hasGaps && placement.PlacementStatus != PlacementStatus.Placed)
                return null;
            if (!keepWithoutTalentSignal
                && !keyTalent && !retentionRisk && !succession && !hasGaps)
                return null;

            string kind;
            if (retentionRisk && keyTalent)
                kind = RecommendationUiLabels.RetentionKind;
            else if (succession)
                kind = RecommendationUiLabels.SuccessionKind;
            else
                kind = RecommendationUiLabels.DevelopmentKind;

            var tone = RecommendationUiLabels.KindTone(kind);
            var focus = new List<string>();
            focus.AddRange(gaps);
            foreach (var plan in plans)
            {
                if (!string.IsNullOrWhiteSpace(plan.TargetRoleTitle))
                    focus.Add(plan.TargetRoleTitle);
                foreach (var action in plan.ActionItems)
                {
                    if (!string.IsNullOrWhiteSpace(action.CompetencyTitle))
                        focus.Add(action.CompetencyTitle!);
                }
            }

            if (!string.IsNullOrWhiteSpace(placement.DevelopmentGuidanceFa))
                focus.Add(placement.DevelopmentGuidanceFa!);

            var distinctFocus = focus
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var departmentId = employee.Supplement?.DepartmentId ?? placement.DepartmentId;
            return new TalentRecommendationRow
            {
                EmployeeId = placement.EmployeeId,
                EmployeeName = string.IsNullOrWhiteSpace(placement.EmployeeName)
                    ? FormatEmployeeName(employee)
                    : placement.EmployeeName,
                DepartmentId = departmentId,
                DepartmentName = ResolveDepartmentName(departmentId, employee.Supplement?.Department?.Title, departmentNames),
                Kind = kind,
                KindLabel = kind,
                KindForeground = tone.Foreground,
                KindBackground = tone.Background,
                KindBorder = tone.Border,
                Summary = BuildTalentSummary(kind, placement, retentionRisk, highCriticality, hasGaps, assignment, snapshotBasisLabel),
                NineBoxLabel = placement.BoxNumber is int box
                    ? RecommendationUiLabels.ToPersianDigits(box) + " · " + (placement.BoxLabelFa ?? RecommendationUiLabels.Unassigned)
                    : (placement.InsufficientReason ?? "داده ناکافی برای جایگاه نه‌خانه‌ای"),
                CriticalityLabel = criticality.HasEvidence
                    ? "بحرانیت " + RecommendationUiLabels.ToPersianDigits(((int)Math.Round(criticality.SummaryScore ?? 0)).ToString()) + "٪"
                    : "بحرانیت ثبت نشده",
                RetentionLabel = retentionScore.HasValue
                    ? "نبض ماندگاری " + RecommendationUiLabels.FormatScore(retentionScore.Value)
                    : "نبض ماندگاری ثبت نشده",
                IsKeyTalent = keyTalent,
                HasRetentionRisk = retentionRisk && keyTalent,
                HasSuccessionOpportunity = succession,
                IdpFocusAreas = distinctFocus,
                IdpFocusPreview = RecommendationUiLabels.Preview(distinctFocus),
                Breakdowns = breakdowns,
                BreakdownEmptyLabel = string.Equals(snapshotBasisLabel, RecommendationUiLabels.MissingCycleJobProfile, StringComparison.Ordinal)
                    ? RecommendationUiLabels.MissingCycleJobProfile
                    : RecommendationUiLabels.TalentBreakdownEmpty,
                MissingCycleJobProfileOnly = keepWithoutTalentSignal
                    && !keyTalent && !retentionRisk && !succession && !hasGaps,
                NextSteps = BuildTalentNextSteps(kind, placement, gaps, retentionRisk, highCriticality, snapshotBasisLabel),
                GovernanceDisclaimer = placement.GovernanceDisclaimerFa
            };
        }

        private static IReadOnlyList<CompetencyBreakdownRow> BuildAssignmentGaps(
            EmployeeJobAssignmentRecord? assignment,
            EmployeeCompetencyProfile profile)
        {
            var requirements = assignment?.JobProfile?.CompetencyRequirements;
            if (requirements == null || requirements.Count == 0)
            {
                return profile.Competencies
                    .Where(item => item.LatestScore < RecommendationUiLabels.StrongMatchScoreInclusiveLowerBound)
                    .Select(item => new CompetencyBreakdownRow
                    {
                        CompetencyCode = item.CompetencyCode,
                        CompetencyTitle = item.CompetencyTitle,
                        RequiredScore = RecommendationUiLabels.StrongMatchScoreInclusiveLowerBound,
                        ActualScore = item.LatestScore,
                        Gap = Math.Round(Math.Max(0.0, RecommendationUiLabels.StrongMatchScoreInclusiveLowerBound - item.LatestScore), 2),
                        IsMandatory = false,
                        IsMet = false
                    })
                    .ToList();
            }

            var scoreByCode = profile.Competencies.ToDictionary(
                item => item.CompetencyCode,
                item => item.LatestScore,
                StringComparer.OrdinalIgnoreCase);

            var rows = new List<CompetencyBreakdownRow>(requirements.Count);
            foreach (var requirement in requirements)
            {
                var code = (requirement.CompetencyCode ?? string.Empty).Trim();
                var requiredScore = RecommendationUiLabels.RequiredScoreFromLevel(requirement.RequiredLevel);
                var hasScore = !string.IsNullOrWhiteSpace(code) && scoreByCode.TryGetValue(code, out var actual);
                double? actualScore = hasScore ? Math.Round(scoreByCode[code], 2) : null;
                var isMet = actualScore.HasValue && actualScore.Value >= requiredScore;
                rows.Add(new CompetencyBreakdownRow
                {
                    CompetencyCode = code,
                    CompetencyTitle = string.IsNullOrWhiteSpace(requirement.CompetencyTitle) ? code : requirement.CompetencyTitle!,
                    RequiredScore = requiredScore,
                    ActualScore = actualScore,
                    Gap = actualScore.HasValue
                        ? Math.Round(Math.Max(0.0, requiredScore - actualScore.Value), 2)
                        : requiredScore,
                    IsMandatory = requirement.IsCritical,
                    IsMet = isMet
                });
            }

            return rows;
        }

        private async Task<EvaluationCycleSnapshotReadResult> LoadCycleSnapshotAsync(
            Guid cycleId,
            IReadOnlyCollection<Guid> employeeIds)
        {
            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            foreach (var id in employeeIds)
                EmployeeReadAccess.RequireEmployeeRecord(id);
            return await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, cycleId, employeeIds);
        }

        private static EmployeeJobAssignmentRecord AssignmentFromSnapshot(EvaluationCycleEmployeeSnapshotRead snapshot)
            => new()
            {
                Id = snapshot.EmployeeJobAssignmentId ?? Guid.Empty,
                EmployeeId = snapshot.EmployeeId,
                JobProfileId = snapshot.JobProfileVersionId ?? Guid.Empty,
                IsPrimary = true,
                JobProfile = new JobProfileRecord
                {
                    Code = snapshot.ProfileCode ?? string.Empty,
                    Title = snapshot.ProfileTitle ?? string.Empty,
                    IsActive = true,
                    CompetencyRequirements = snapshot.Requirements.Select(item => new JobProfileCompetencyRecord
                    {
                        CompetencyId = item.CompetencyId,
                        CompetencyCode = item.Code,
                        CompetencyTitle = item.Title,
                        RequiredLevel = item.RequiredLevel,
                        IsCritical = item.IsCritical
                    }).ToList()
                }
            };

        private async Task<Dictionary<Guid, double?>> LoadRetentionScoresAsync(
            IReadOnlyCollection<Guid> employeeIds,
            EvaluationCycleRecord? cycle)
        {
            var result = new Dictionary<Guid, double?>();
            if (employeeIds.Count == 0)
                return result;

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var code = RecommendationUiLabels.RetentionAssessmentCode;
            var rows = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => employeeIds.Contains(item.EmployeeId) && item.SubmittedAt != null)
                .Select(item => new
                {
                    item.AttemptId,
                    item.EmployeeId,
                    AssessmentCode = item.Assessment.Code,
                    item.Status,
                    SubmittedAt = item.SubmittedAt!.Value,
                    item.TotalScore
                })
                .ToListAsync();

            var completed = rows
                .Where(item => string.Equals(item.Status?.Trim(), "Completed", StringComparison.OrdinalIgnoreCase))
                .Where(item => string.Equals(item.AssessmentCode, code, StringComparison.OrdinalIgnoreCase))
                .Where(item => cycle == null
                    || (item.SubmittedAt.Date >= cycle.StartDate.Date && item.SubmittedAt.Date <= cycle.EndDate.Date))
                .OrderBy(item => item.SubmittedAt)
                .ThenBy(item => item.AttemptId)
                .ToList();

            var missingScoreIds = completed.Where(item => item.TotalScore == null).Select(item => item.AttemptId).ToList();
            var answersByAttempt = missingScoreIds.Count == 0
                ? new Dictionary<Guid, List<(double Score, bool CountsTowardTotal, string QuestionType)>>()
                : (await db.AssessmentAnswers.AsNoTracking()
                    .Where(item => missingScoreIds.Contains(item.AttemptId))
                    .Select(item => new
                    {
                        item.AttemptId,
                        item.Score,
                        item.Question.CountsTowardTotal,
                        item.Question.QuestionType
                    })
                    .ToListAsync())
                    .GroupBy(item => item.AttemptId)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Select(item => (item.Score, item.CountsTowardTotal, item.QuestionType)).ToList());

            foreach (var group in completed.GroupBy(item => item.EmployeeId))
            {
                var latest = group.Last();
                if (latest.TotalScore.HasValue)
                {
                    result[group.Key] = Math.Round(latest.TotalScore.Value, 2);
                    continue;
                }

                var scored = answersByAttempt.TryGetValue(latest.AttemptId, out var answers)
                    ? answers.Where(answer => answer.CountsTowardTotal
                        && !string.Equals(answer.QuestionType?.Trim(), "text", StringComparison.OrdinalIgnoreCase)).ToList()
                    : [];
                var rawScore = scored.Count > 0
                    ? Math.Round(scored.Sum(answer => answer.Score), 2)
                    : 0.0;
                var maxScore = scored.Count > 0 ? Math.Round(scored.Count * 100.0, 2) : 100.0;
                result[group.Key] = maxScore > 0 ? Math.Round((rawScore / maxScore) * 100.0, 2) : 0.0;
            }

            return result;
        }

        private static bool IsAssessedInCycle(NineBoxPlacement placement, EvaluationCycleRecord cycle)
        {
            return InCycle(placement.PerformanceView.LastAssessedAt, cycle)
                || InCycle(placement.PotentialView.LastAssessedAt, cycle)
                || InCycle(placement.CriticalityView.AssessedAt, cycle);
        }

        private static bool InCycle(DateTime? value, EvaluationCycleRecord cycle)
            => value.HasValue
               && value.Value.Date >= cycle.StartDate.Date
               && value.Value.Date <= cycle.EndDate.Date;

        private static IEnumerable<CandidateMatchRow> ApplyMatchFilter(
            IReadOnlyList<CandidateMatchRow> rows,
            RecommendationsWorkspaceFilter filter)
        {
            IEnumerable<CandidateMatchRow> query = rows;
            if (filter.DepartmentId is short departmentId)
                query = query.Where(item => item.DepartmentId == departmentId);

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim();
                query = query.Where(item =>
                    Contains(item.EmployeeName, term) ||
                    Contains(item.DepartmentName, term) ||
                    Contains(item.RationaleLabel, term) ||
                    Contains(item.TargetLabel, term) ||
                    item.MatchedCompetencies.Any(value => Contains(value, term)) ||
                    item.GapCompetencies.Any(value => Contains(value, term)));
            }

            return query;
        }

        private static IEnumerable<TalentRecommendationRow> ApplyTalentFilter(
            IReadOnlyList<TalentRecommendationRow> rows,
            RecommendationsWorkspaceFilter filter)
        {
            IEnumerable<TalentRecommendationRow> query = rows;
            if (!string.IsNullOrWhiteSpace(filter.TalentKind) &&
                !string.Equals(filter.TalentKind.Trim(), RecommendationUiLabels.AllFilter, StringComparison.Ordinal))
            {
                var kind = filter.TalentKind.Trim();
                query = query.Where(item => string.Equals(item.Kind, kind, StringComparison.Ordinal));
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim();
                query = query.Where(item =>
                    Contains(item.EmployeeName, term) ||
                    Contains(item.DepartmentName, term) ||
                    Contains(item.Summary, term) ||
                    Contains(item.KindLabel, term) ||
                    Contains(item.NineBoxLabel, term) ||
                    item.IdpFocusAreas.Any(value => Contains(value, term)));
            }

            return query
                .OrderByDescending(item => item.HasRetentionRisk)
                .ThenByDescending(item => item.IsKeyTalent)
                .ThenByDescending(item => item.HasSuccessionOpportunity)
                .ThenBy(item => item.MissingCycleJobProfileOnly)
                .ThenBy(item => item.EmployeeName, StringComparer.OrdinalIgnoreCase);
        }

        private static RecommendationsMetrics BuildMetrics(
            IReadOnlyList<CandidateMatchRow> matches,
            IReadOnlyList<TalentRecommendationRow> talent)
            => new()
            {
                MatchSuggestions = matches.Count(item =>
                    item.MeetsAllMandatory || item.MatchScore >= RecommendationUiLabels.StrongMatchScoreInclusiveLowerBound),
                KeyTalentRetentionRisk = talent.Count(item => item.HasRetentionRisk),
                PriorityCompetencyGaps = matches
                    .SelectMany(item => item.Breakdowns)
                    .Where(item => item.IsMandatory && !item.IsMet)
                    .Select(item => item.CompetencyCode)
                    .Where(item => !string.IsNullOrWhiteSpace(item))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count()
                    + talent.SelectMany(item => item.Breakdowns).Count(item => item.IsMandatory && !item.IsMet),
                SuccessionOpportunities = talent.Count(item => item.HasSuccessionOpportunity)
            };

        private static (string Title, string Hint) DescribeMatchEmpty(
            int profileCount,
            int projectCount,
            string targetKind,
            JobProfileRecord? profile,
            string? role,
            int matchCount)
        {
            if (matchCount > 0)
                return (string.Empty, string.Empty);
            if (profileCount == 0 && projectCount == 0)
                return ("هنوز نقش یا پروژه‌ای برای تطبیق ثبت نشده است.", "پس از تعریف شناسنامه شغل یا الزام نقش پروژه، نامزدها اینجا رتبه‌بندی می‌شوند.");
            if (targetKind == RecommendationUiLabels.ProjectRoleTarget && string.IsNullOrWhiteSpace(role))
                return ("نقشی برای این پروژه تعریف نشده است.", "الزام شایستگی نقش پروژه را ثبت کنید تا تطبیق انجام شود.");
            if (targetKind == RecommendationUiLabels.JobProfileTarget && profile == null)
                return ("شناسنامه شغلی برای تطبیق انتخاب نشده است.", "یک شناسنامه شغل فعال را انتخاب کنید.");
            return ("نامزدی با این فیلتر پیدا نشد.", "عبارت جستجو، واحد سازمانی یا نقش انتخابی را تغییر دهید.");
        }

        private static (string Title, string Hint) DescribeTalentEmpty(
            string? accessMessage,
            int count,
            RecommendationsWorkspaceFilter filter)
        {
            if (!string.IsNullOrWhiteSpace(accessMessage))
                return (accessMessage!, "برای مشاهده پیشنهادهای استعداد با نقش منابع انسانی یا مدیر وارد شوید.");
            if (count > 0)
                return (string.Empty, string.Empty);
            if (!string.IsNullOrWhiteSpace(filter.SearchText) || filter.DepartmentId.HasValue || filter.EvaluationCycleId.HasValue)
                return ("پیشنهاد استعدادی با این فیلتر پیدا نشد.", "جستجو، واحد یا چرخه ارزیابی را تغییر دهید.");
            return ("پیشنهاد نگهداری یا توسعه‌ای برای نمایش وجود ندارد.", "پس از ثبت ارزیابی عملکرد، استعداد، بحرانیت یا نبض ماندگاری، پیشنهادهای مشورتی اینجا ظاهر می‌شوند.");
        }

        private static IReadOnlyList<string> BuildMatchNextSteps(
            bool meetsAllMandatory,
            IReadOnlyList<string> gaps,
            bool isAssigned,
            string targetLabel)
        {
            var steps = new List<string>
            {
                "این تطبیق فقط پشتیبان تصمیم است و انتصاب یا رد خودکار انجام نمی‌شود."
            };
            if (isAssigned)
                steps.Add("فرد هم‌اکنون به «" + targetLabel + "» متصل است؛ تناسب فعلی را با شواهد تازه بازبینی کنید.");
            else if (meetsAllMandatory)
                steps.Add("در صورت تأیید انسانی، می‌توان این نامزد را برای گفتگوی نقش «" + targetLabel + "» در نظر گرفت.");
            if (gaps.Count > 0)
                steps.Add("شکاف‌های «" + RecommendationUiLabels.Preview(gaps, 4) + "» را در برنامه توسعه فردی بررسی کنید.");
            else
                steps.Add("شواهد شایستگی را پیش از هر اقدام نگهداشت یا تخصیص دوباره مرور کنید.");
            return steps;
        }

        private static IReadOnlyList<string> BuildTalentNextSteps(
            string kind,
            NineBoxPlacement placement,
            IReadOnlyList<string> gaps,
            bool retentionRisk,
            bool highCriticality,
            string? snapshotBasisLabel = null)
        {
            var steps = new List<string>
            {
                placement.GovernanceDisclaimerFa,
                RecommendationUiLabels.AdvisoryDisclaimer
            };
            if (!string.IsNullOrWhiteSpace(placement.DevelopmentGuidanceFa))
                steps.Add(placement.DevelopmentGuidanceFa!);
            if (retentionRisk)
                steps.Add("ریسک ماندگاری را با گفتگوی نگهداشت و بررسی نقش کلیدی پیگیری کنید؛ نبض ماندگاری ابزار تنبیه یا رتبه‌بندی منفی نیست.");
            if (highCriticality)
                steps.Add("برای نقش با بحرانیت بالا، گزینه‌های جانشین‌پروری و انتقال دانش را با بازبین انسانی مطرح کنید.");
            if (string.Equals(snapshotBasisLabel, RecommendationUiLabels.MissingCycleJobProfile, StringComparison.Ordinal))
                steps.Add(RecommendationUiLabels.MissingCycleJobProfile);
            else if (gaps.Count > 0)
                steps.Add("تمرکز پیشنهادی برنامه توسعه: " + RecommendationUiLabels.Preview(gaps, 4) + ".");
            if (kind == RecommendationUiLabels.SuccessionKind)
                steps.Add("فرصت ارتقا یا جانشینی فقط پیشنهاد گفتگو است و ارتقای خودکار محسوب نمی‌شود.");
            return steps.Distinct(StringComparer.Ordinal).ToList();
        }

        private static string BuildTalentSummary(
            string kind,
            NineBoxPlacement placement,
            bool retentionRisk,
            bool highCriticality,
            bool hasGaps,
            EmployeeJobAssignmentRecord? assignment,
            string? snapshotBasisLabel = null)
        {
            var parts = new List<string> { kind };
            if (placement.BoxNumber is int box && !string.IsNullOrWhiteSpace(placement.BoxLabelFa))
                parts.Add("خانه " + RecommendationUiLabels.ToPersianDigits(box) + " (" + placement.BoxLabelFa + ")");
            if (highCriticality)
                parts.Add("بحرانیت بالا");
            if (retentionRisk)
                parts.Add("ریسک ماندگاری");
            if (hasGaps)
                parts.Add("شکاف شایستگی نقش فعلی");
            if (!string.IsNullOrWhiteSpace(assignment?.JobProfile?.Title))
                parts.Add(assignment!.JobProfile!.Title);
            if (!string.IsNullOrWhiteSpace(snapshotBasisLabel))
                parts.Add(snapshotBasisLabel);
            return string.Join(" · ", parts);
        }

        private static string NormalizeTargetKind(string? targetKind, int profileCount, int projectCount)
        {
            if (string.Equals(targetKind?.Trim(), RecommendationUiLabels.ProjectRoleTarget, StringComparison.Ordinal))
                return RecommendationUiLabels.ProjectRoleTarget;
            if (string.Equals(targetKind?.Trim(), RecommendationUiLabels.JobProfileTarget, StringComparison.Ordinal))
                return RecommendationUiLabels.JobProfileTarget;
            if (profileCount == 0 && projectCount > 0)
                return RecommendationUiLabels.ProjectRoleTarget;
            return RecommendationUiLabels.JobProfileTarget;
        }

        private static JobProfileRecord? ResolveJobProfile(
            IReadOnlyList<JobProfileRecord> profiles,
            Guid? selectedId,
            string targetKind)
        {
            if (targetKind != RecommendationUiLabels.JobProfileTarget || profiles.Count == 0)
                return selectedId is Guid id ? profiles.FirstOrDefault(item => item.Id == id) : profiles.FirstOrDefault();
            if (selectedId is Guid requested)
                return profiles.FirstOrDefault(item => item.Id == requested) ?? profiles[0];
            return profiles[0];
        }

        private static Project? ResolveProject(IReadOnlyList<Project> projects, int? selectedId, string targetKind)
        {
            if (projects.Count == 0)
                return null;
            if (selectedId is int requested)
                return projects.FirstOrDefault(item => item.Id == requested) ?? projects[0];
            return targetKind == RecommendationUiLabels.ProjectRoleTarget ? projects[0] : projects[0];
        }

        private static string? ResolveRole(IReadOnlyList<string> roles, string? selectedRole, string targetKind)
        {
            if (roles.Count == 0)
                return null;
            if (!string.IsNullOrWhiteSpace(selectedRole))
            {
                var match = roles.FirstOrDefault(item =>
                    string.Equals(item, selectedRole.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    return match;
            }

            return targetKind == RecommendationUiLabels.ProjectRoleTarget ? roles[0] : roles[0];
        }

        private static IReadOnlyList<string> DistinctRoles(IReadOnlyList<ProjectRoleRequirement> requirements)
            => requirements
                .Select(item => item.RoleTitle.Trim())
                .Where(item => item.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToList();

        private static IReadOnlyList<RecommendationLookupOption> BuildDepartmentOptions(IReadOnlyList<Department> departments)
        {
            var options = new List<RecommendationLookupOption>
            {
                new() { Id = string.Empty, Label = RecommendationUiLabels.AllFilter }
            };
            options.AddRange(departments
                .OrderBy(item => item.Title, StringComparer.Ordinal)
                .Select(item => new RecommendationLookupOption
                {
                    Id = item.DepartmentId.ToString(),
                    Label = item.Title
                }));
            return options;
        }

        private static IReadOnlyList<RecommendationLookupOption> BuildCycleOptions(IReadOnlyList<EvaluationCycleRecord> cycles)
        {
            var options = new List<RecommendationLookupOption>
            {
                new() { Id = string.Empty, Label = RecommendationUiLabels.AllFilter }
            };
            options.AddRange(cycles
                .OrderByDescending(item => item.StartDate)
                .Select(item => new RecommendationLookupOption
                {
                    Id = item.Id.ToString(),
                    Label = item.Title
                }));
            return options;
        }

        private static string BuildTargetLabel(
            string targetKind,
            JobProfileRecord? profile,
            Project? project,
            string? role)
        {
            if (targetKind == RecommendationUiLabels.ProjectRoleTarget)
            {
                if (project == null)
                    return RecommendationUiLabels.ProjectRoleTarget;
                return string.IsNullOrWhiteSpace(role)
                    ? project.Code + " · " + project.Title
                    : project.Code + " · " + role;
            }

            return profile == null
                ? RecommendationUiLabels.JobProfileTarget
                : profile.Code + " · " + profile.Title;
        }

        private static string ResolveDepartmentName(
            short? departmentId,
            string? fallback,
            IReadOnlyDictionary<short, string> names)
        {
            if (departmentId is short id && names.TryGetValue(id, out var title) && !string.IsNullOrWhiteSpace(title))
                return title;
            return string.IsNullOrWhiteSpace(fallback) ? RecommendationUiLabels.Unassigned : fallback!;
        }

        private static string FormatEmployeeName(Employee employee)
            => string.Join(" ", new[] { employee.FirstName?.Trim(), employee.LastName?.Trim() }
                .Where(part => !string.IsNullOrWhiteSpace(part)));

        private static bool Contains(string? value, string term)
            => !string.IsNullOrWhiteSpace(value) &&
               value.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
