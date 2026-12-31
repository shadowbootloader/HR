using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// سرویس تحلیلی فقط‌خواندنی برای پروفایل شایستگی کارکنان، تطبیق نامزد با نقش‌های پروژه،
    /// پوشش شایستگی تیم پروژه، مقایسه کارکنان، روند نمره و خلاصه دپارتمان‌ها.
    /// </summary>
    public sealed class AssessmentAnalyticsService
    {
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string MissingProjectMessage = "پروژه یافت نشد.";
        public const string MissingRoleTitleMessage = "عنوان نقش الزامی است.";
        private const string CompletedStatus = "Completed";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public AssessmentAnalyticsService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<EmployeeCompetencyProfile> GetEmployeeCompetencyProfileAsync(
            Guid employeeId,
            CancellationToken ct = default)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            var employee = await db.Employees.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && !item.IsDeleted)
                .Select(item => new EmployeeSnapshot(
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.Supplement != null ? item.Supplement.DepartmentId : null,
                    item.Supplement != null && item.Supplement.Department != null
                        ? item.Supplement.Department.Title
                        : null))
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);

            var profiles = await BuildProfilesAsync(db, new[] { employee }, ct);
            return profiles[employee.EmployeeId];
        }

        public async Task<IReadOnlyDictionary<Guid, EmployeeCompetencyProfile>> GetEmployeeCompetencyProfilesAsync(
            IReadOnlyCollection<Guid> employeeIds,
            CancellationToken ct = default)
        {
            EmployeeReadAccess.RequireAuthenticated();
            ArgumentNullException.ThrowIfNull(employeeIds);
            var ids = employeeIds.Where(id => id != Guid.Empty).Distinct().ToList();
            if (ids.Count == 0)
                return new Dictionary<Guid, EmployeeCompetencyProfile>();

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            foreach (var id in ids)
                EmployeeReadAccess.RequireEmployeeRecord(id);

            var employees = await db.Employees.AsNoTracking()
                .Where(item => ids.Contains(item.EmployeeId) && !item.IsDeleted)
                .Select(item => new EmployeeSnapshot(
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.Supplement != null ? item.Supplement.DepartmentId : null,
                    item.Supplement != null && item.Supplement.Department != null
                        ? item.Supplement.Department.Title
                        : null))
                .ToListAsync(ct);

            return await BuildProfilesAsync(db, employees, ct);
        }

        public async Task<IReadOnlyList<RoleCandidateMatch>> MatchCandidatesForProjectRoleAsync(
            int projectId,
            string roleTitle,
            int topN = 10,
            CancellationToken ct = default)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (string.IsNullOrWhiteSpace(roleTitle))
                throw new InvalidOperationException(MissingRoleTitleMessage);
            if (topN <= 0)
                throw new ArgumentOutOfRangeException(nameof(topN), "تعداد نامزدها باید بزرگ‌تر از صفر باشد.");

            var normalizedRole = roleTitle.Trim();

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (!await db.Projects.AsNoTracking().AnyAsync(item => item.Id == projectId, ct))
                throw new InvalidOperationException(MissingProjectMessage);

            var allRequirements = await db.ProjectRoleRequirements.AsNoTracking()
                .Where(item => item.ProjectId == projectId)
                .ToListAsync(ct);

            var requirements = allRequirements
                .Where(item => string.Equals(item.RoleTitle.Trim(), normalizedRole, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.CompetencyCode, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id)
                .ToList();

            if (requirements.Count == 0)
                return Array.Empty<RoleCandidateMatch>();

            var employees = await EmployeeReadAccess.RestrictToVisibleEmployees(
                    db.Employees.AsNoTracking().Where(item => !item.IsDeleted))
                .Select(item => new EmployeeSnapshot(
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.Supplement != null ? item.Supplement.DepartmentId : null,
                    item.Supplement != null && item.Supplement.Department != null
                        ? item.Supplement.Department.Title
                        : null))
                .ToListAsync(ct);

            if (employees.Count == 0)
                return Array.Empty<RoleCandidateMatch>();

            var activeMemberIds = (await db.ProjectMembers.AsNoTracking()
                .Where(item => item.ProjectId == projectId && item.IsActive)
                .Select(item => item.EmployeeId)
                .ToListAsync(ct))
                .ToHashSet();

            var competencyTitles = await LoadCompetencyTitleMapAsync(db, ct);
            var profiles = await BuildProfilesAsync(db, employees, ct);

            var matches = new List<RoleCandidateMatch>(employees.Count);
            foreach (var employee in employees)
            {
                var profile = profiles[employee.EmployeeId];
                var scoreByCode = profile.Competencies.ToDictionary(
                    item => item.CompetencyCode,
                    item => item.LatestScore,
                    StringComparer.OrdinalIgnoreCase);

                var breakdowns = new List<CompetencyMatchBreakdown>(requirements.Count);
                double weightedSum = 0;
                double weightTotal = 0;
                var meetsAllMandatory = true;

                foreach (var requirement in requirements)
                {
                    var code = requirement.CompetencyCode.Trim();
                    var hasScore = scoreByCode.TryGetValue(code, out var rawActual);
                    double? actualScore = hasScore ? Math.Round(rawActual, 2) : null;
                    double requiredScore = requirement.MinimumScore;
                    var isMet = actualScore.HasValue && actualScore.Value >= requiredScore;
                    var gap = actualScore.HasValue
                        ? Math.Round(Math.Max(0.0, requiredScore - actualScore.Value), 2)
                        : Math.Round(Math.Max(0.0, requiredScore), 2);

                    if (requirement.IsMandatory && !isMet)
                        meetsAllMandatory = false;

                    var weight = requirement.Weight > 0 ? (double)requirement.Weight : 1.0;
                    var effectiveScore = actualScore.HasValue
                        ? Math.Clamp(actualScore.Value, 0.0, 100.0)
                        : 0.0;
                    weightedSum += effectiveScore * weight;
                    weightTotal += weight;

                    breakdowns.Add(new CompetencyMatchBreakdown
                    {
                        CompetencyCode = code,
                        CompetencyTitle = competencyTitles.TryGetValue(code, out var title) ? title : code,
                        RequiredScore = requiredScore,
                        ActualScore = actualScore,
                        Gap = gap,
                        Weight = requirement.Weight,
                        IsMandatory = requirement.IsMandatory,
                        IsMet = isMet
                    });
                }

                var weightedFitScore = weightTotal > 0
                    ? Math.Round(Math.Clamp(weightedSum / weightTotal, 0.0, 100.0), 2)
                    : 0.0;

                matches.Add(new RoleCandidateMatch
                {
                    EmployeeId = employee.EmployeeId,
                    EmployeeName = FormatEmployeeName(employee.FirstName, employee.LastName),
                    DepartmentId = employee.DepartmentId,
                    DepartmentName = employee.DepartmentName,
                    WeightedFitScore = weightedFitScore,
                    MeetsAllMandatory = meetsAllMandatory,
                    IsAlreadyActiveProjectMember = activeMemberIds.Contains(employee.EmployeeId),
                    CompetencyBreakdowns = breakdowns
                });
            }

            return matches
                .OrderByDescending(item => item.MeetsAllMandatory)
                .ThenByDescending(item => item.WeightedFitScore)
                .ThenBy(item => item.EmployeeId)
                .Take(topN)
                .ToList();
        }

        public async Task<ProjectCompetencyCoverage> GetProjectCompetencyCoverageAsync(
            int projectId,
            CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsRead);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsRead);

            var project = await db.Projects.AsNoTracking()
                .Where(item => item.Id == projectId)
                .Select(item => new { item.Id, item.Code, item.Title })
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(MissingProjectMessage);

            var requirements = (await db.ProjectRoleRequirements.AsNoTracking()
                .Where(item => item.ProjectId == projectId)
                .ToListAsync(ct))
                .OrderBy(item => item.RoleTitle, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.CompetencyCode, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id)
                .ToList();

            var activeMemberSnapshots = await db.ProjectMembers.AsNoTracking()
                .Where(item => item.ProjectId == projectId && item.IsActive && !item.Employee.IsDeleted)
                .Select(item => new EmployeeSnapshot(
                    item.Employee.EmployeeId,
                    item.Employee.FirstName,
                    item.Employee.LastName,
                    item.Employee.Supplement != null ? item.Employee.Supplement.DepartmentId : null,
                    item.Employee.Supplement != null && item.Employee.Supplement.Department != null
                        ? item.Employee.Supplement.Department.Title
                        : null))
                .ToListAsync(ct);

            var distinctMembers = activeMemberSnapshots
                .GroupBy(item => item.EmployeeId)
                .Select(group => group.First())
                .ToList();

            var competencyTitles = await LoadCompetencyTitleMapAsync(db, ct);
            var profiles = distinctMembers.Count > 0
                ? await BuildProfilesAsync(db, distinctMembers, ct)
                : new Dictionary<Guid, EmployeeCompetencyProfile>();

            var memberScoreMaps = profiles.Values
                .Select(profile => profile.Competencies.ToDictionary(
                    item => item.CompetencyCode,
                    item => item.LatestScore,
                    StringComparer.OrdinalIgnoreCase))
                .ToList();

            var coverageItems = new List<ProjectRequirementCoverageItem>(requirements.Count);
            double weightedReadinessSum = 0;
            double weightTotal = 0;

            foreach (var requirement in requirements)
            {
                var code = requirement.CompetencyCode.Trim();
                double? bestScore = null;
                var coveringCount = 0;

                foreach (var scoreMap in memberScoreMaps)
                {
                    if (!scoreMap.TryGetValue(code, out var score))
                        continue;

                    if (!bestScore.HasValue || score > bestScore.Value)
                        bestScore = score;

                    if (score >= requirement.MinimumScore)
                        coveringCount++;
                }

                var roundedBest = bestScore.HasValue ? Math.Round(bestScore.Value, 2) : (double?)null;
                var isCovered = coveringCount > 0;
                var gap = roundedBest.HasValue
                    ? Math.Round(Math.Max(0.0, requirement.MinimumScore - roundedBest.Value), 2)
                    : Math.Round(Math.Max(0.0, (double)requirement.MinimumScore), 2);

                double requirementReadiness;
                if (!roundedBest.HasValue)
                {
                    requirementReadiness = 0.0;
                }
                else if (requirement.MinimumScore <= 0)
                {
                    requirementReadiness = 100.0;
                }
                else
                {
                    requirementReadiness = Math.Clamp(roundedBest.Value / requirement.MinimumScore, 0.0, 1.0) * 100.0;
                }

                var weight = requirement.Weight > 0 ? (double)requirement.Weight : 1.0;
                weightedReadinessSum += requirementReadiness * weight;
                weightTotal += weight;

                coverageItems.Add(new ProjectRequirementCoverageItem
                {
                    RoleTitle = requirement.RoleTitle,
                    CompetencyCode = code,
                    CompetencyTitle = competencyTitles.TryGetValue(code, out var title) ? title : code,
                    MinimumScore = requirement.MinimumScore,
                    Weight = requirement.Weight,
                    IsMandatory = requirement.IsMandatory,
                    BestTeamScore = roundedBest,
                    CoveringEmployeeCount = coveringCount,
                    IsCovered = isCovered,
                    Gap = gap
                });
            }

            var coveredCount = coverageItems.Count(item => item.IsCovered);
            var readinessScore = weightTotal > 0
                ? Math.Round(Math.Clamp(weightedReadinessSum / weightTotal, 0.0, 100.0), 2)
                : 0.0;

            return new ProjectCompetencyCoverage
            {
                ProjectId = project.Id,
                ProjectCode = project.Code,
                ProjectTitle = project.Title,
                ActiveMemberCount = distinctMembers.Count,
                TotalRequirements = coverageItems.Count,
                CoveredRequirements = coveredCount,
                UncoveredRequirements = coverageItems.Count - coveredCount,
                MandatoryRequirementsMet = coverageItems.Where(item => item.IsMandatory).All(item => item.IsCovered),
                TeamReadinessScore = readinessScore,
                Requirements = coverageItems
            };
        }

        public async Task<EmployeeComparisonResult> CompareEmployeesAsync(
            IReadOnlyCollection<Guid> employeeIds,
            CancellationToken ct = default)
        {
            EmployeeReadAccess.RequireAuthenticated();
            ArgumentNullException.ThrowIfNull(employeeIds);

            var requestedIds = employeeIds
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (requestedIds.Count == 0)
            {
                return new EmployeeComparisonResult();
            }

            foreach (var id in requestedIds)
                EmployeeReadAccess.RequireEmployeeRecord(id);

            var employees = await db.Employees.AsNoTracking()
                .Where(item => requestedIds.Contains(item.EmployeeId) && !item.IsDeleted)
                .Select(item => new EmployeeSnapshot(
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.Supplement != null ? item.Supplement.DepartmentId : null,
                    item.Supplement != null && item.Supplement.Department != null
                        ? item.Supplement.Department.Title
                        : null))
                .ToListAsync(ct);

            if (employees.Count == 0)
            {
                return new EmployeeComparisonResult();
            }

            var profiles = await BuildProfilesAsync(db, employees, ct);
            var byId = employees.ToDictionary(item => item.EmployeeId);
            var competencyCodes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var entries = new List<EmployeeComparisonEntry>(employees.Count);

            foreach (var id in requestedIds)
            {
                if (!byId.TryGetValue(id, out var employee))
                    continue;

                var profile = profiles[id];
                var scoreMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var competency in profile.Competencies)
                {
                    competencyCodes.Add(competency.CompetencyCode);
                    scoreMap[competency.CompetencyCode] = competency.LatestScore;
                }

                entries.Add(new EmployeeComparisonEntry
                {
                    EmployeeId = employee.EmployeeId,
                    EmployeeName = profile.EmployeeName,
                    DepartmentId = profile.DepartmentId,
                    DepartmentName = profile.DepartmentName,
                    OverallAverageScore = profile.OverallAverageScore,
                    TotalCompletedAttempts = profile.TotalCompletedAttempts,
                    CompetencyScores = scoreMap,
                    Profile = profile
                });
            }

            return new EmployeeComparisonResult
            {
                CompetencyCodes = competencyCodes.ToList(),
                Employees = entries
            };
        }

        public async Task<IReadOnlyList<EmployeeScoreTrendPoint>> GetEmployeeScoreTrendAsync(
            Guid employeeId,
            string? assessmentCode = null,
            CancellationToken ct = default)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            if (!await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct))
                throw new InvalidOperationException(MissingEmployeeMessage);

            var rows = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => item.EmployeeId == employeeId && item.SubmittedAt != null)
                .Select(item => new
                {
                    item.AttemptId,
                    item.AssessmentId,
                    AssessmentCode = item.Assessment.Code,
                    TitleSnapshot = item.AssessmentTitleSnapshot,
                    LiveTitle = item.Assessment.Title,
                    item.Status,
                    SubmittedAt = item.SubmittedAt!.Value,
                    item.TotalScore
                })
                .ToListAsync(ct);

            var codeFilter = string.IsNullOrWhiteSpace(assessmentCode) ? null : assessmentCode.Trim();

            var filtered = rows
                .Where(item => IsCompletedStatus(item.Status))
                .Where(item => codeFilter == null || string.Equals(item.AssessmentCode, codeFilter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.SubmittedAt)
                .ThenBy(item => item.AttemptId)
                .ToList();

            var filteredAttemptIds = filtered.Select(item => item.AttemptId).ToList();
            var answerRows = filteredAttemptIds.Count == 0
                ? new List<TrendAnswerRow>()
                : await db.AssessmentAnswers.AsNoTracking()
                    .Where(item => filteredAttemptIds.Contains(item.AttemptId))
                    .Select(item => new TrendAnswerRow(
                        item.AttemptId,
                        item.Score,
                        item.Question.CountsTowardTotal,
                        item.Question.QuestionType))
                    .ToListAsync(ct);

            var answersByAttempt = answerRows
                .GroupBy(item => item.AttemptId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var points = new List<EmployeeScoreTrendPoint>(filtered.Count);
            double? previousNormalized = null;

            foreach (var row in filtered)
            {
                var scoredAnswers = answersByAttempt.TryGetValue(row.AttemptId, out var attemptAnswers)
                    ? attemptAnswers.Where(answer => IsScoredQuestion(answer.CountsTowardTotal, answer.QuestionType)).ToList()
                    : new List<TrendAnswerRow>();

                var rawScore = scoredAnswers.Count > 0
                    ? Math.Round(scoredAnswers.Sum(answer => answer.Score), 2)
                    : Math.Round(row.TotalScore ?? 0.0, 2);

                var maxScore = scoredAnswers.Count > 0
                    ? Math.Round(scoredAnswers.Count * 100.0, 2)
                    : 100.0;

                var normalizedScore = row.TotalScore.HasValue
                    ? Math.Round(row.TotalScore.Value, 2)
                    : (maxScore > 0 ? Math.Round((rawScore / maxScore) * 100.0, 2) : 0.0);

                double? delta = previousNormalized.HasValue
                    ? Math.Round(normalizedScore - previousNormalized.Value, 2)
                    : null;

                var assessmentTitle = string.IsNullOrWhiteSpace(row.TitleSnapshot)
                    ? row.LiveTitle
                    : row.TitleSnapshot;

                points.Add(new EmployeeScoreTrendPoint
                {
                    AttemptId = row.AttemptId,
                    AssessmentId = row.AssessmentId,
                    AssessmentCode = row.AssessmentCode,
                    AssessmentTitle = assessmentTitle,
                    CompletedAt = row.SubmittedAt,
                    RawScore = rawScore,
                    MaxScore = maxScore,
                    NormalizedScore = normalizedScore,
                    DeltaFromPrevious = delta
                });

                previousNormalized = normalizedScore;
            }

            return points;
        }

        public Task<IReadOnlyList<DepartmentAssessmentSummary>> GetDepartmentAssessmentSummaryAsync(
            short? departmentId = null,
            CancellationToken ct = default)
            => GetDepartmentAssessmentSummaryCoreAsync(departmentId, asOfDate: null, ct);

        public Task<IReadOnlyList<DepartmentAssessmentSummary>> GetDepartmentAssessmentSummaryAsync(
            short? departmentId,
            DateTime asOfDate,
            CancellationToken ct = default)
            => GetDepartmentAssessmentSummaryCoreAsync(departmentId, asOfDate, ct);

        private async Task<IReadOnlyList<DepartmentAssessmentSummary>> GetDepartmentAssessmentSummaryCoreAsync(
            short? departmentId,
            DateTime? asOfDate,
            CancellationToken ct)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var departmentsQuery = db.Departments.AsNoTracking().AsQueryable();
            if (departmentId is short targetDeptId)
            {
                departmentsQuery = departmentsQuery.Where(item => item.DepartmentId == targetDeptId);
            }
            else
            {
                departmentsQuery = departmentsQuery.Where(item => item.IsActive);
            }

            var departments = await departmentsQuery
                .OrderBy(item => item.DepartmentId)
                .Select(item => new { item.DepartmentId, item.Title })
                .ToListAsync(ct);

            if (departments.Count == 0)
                return Array.Empty<DepartmentAssessmentSummary>();

            var departmentIds = departments.Select(item => item.DepartmentId).ToList();

            var activeEmployees = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted
                    && item.Supplement != null
                    && item.Supplement.DepartmentId.HasValue
                    && departmentIds.Contains(item.Supplement.DepartmentId.Value))
                .Select(item => new
                {
                    item.EmployeeId,
                    DepartmentId = item.Supplement!.DepartmentId!.Value
                })
                .ToListAsync(ct);

            var employeeDeptMap = activeEmployees.ToDictionary(item => item.EmployeeId, item => item.DepartmentId);
            var activeEmployeeIds = activeEmployees.Select(item => item.EmployeeId).ToList();

            var completedAttempts = activeEmployeeIds.Count == 0
                ? new List<AttemptDeptRow>()
                : (await db.AssessmentAttempts.AsNoTracking()
                    .WhereCompletedResult()
                    .Where(item => activeEmployeeIds.Contains(item.EmployeeId) && item.SubmittedAt != null)
                    .Select(item => new AttemptDeptRow(
                        item.EmployeeId,
                        item.AssessmentId,
                        item.Status,
                        item.TotalScore,
                        item.ProjectId,
                        item.EvaluationCycleId,
                        item.EvaluationType,
                        item.EvaluatorEmployeeId,
                        item.SubmittedAt,
                        item.ResponseDisposition))
                    .ToListAsync(ct))
                    .Where(item => IsCompletedStatus(item.Status))
                    .ToList();

            var assignments = activeEmployeeIds.Count == 0
                ? new List<AssignmentDeptRow>()
                : await db.AssessmentAssignments.AsNoTracking()
                    .Where(item => activeEmployeeIds.Contains(item.EmployeeId))
                    .Select(item => new AssignmentDeptRow(
                        item.EmployeeId,
                        item.AssessmentId,
                        item.DueDate,
                        item.Status,
                        item.CompletedAttemptId,
                        item.ProjectId,
                        item.EvaluationCycleId,
                        item.EvaluationType,
                        item.EvaluatorEmployeeId))
                    .ToListAsync(ct);

            var activeProjects = await db.Projects.AsNoTracking()
                .Where(item => item.DepartmentId.HasValue
                    && departmentIds.Contains(item.DepartmentId.Value)
                    && item.Status == ProjectStatuses.Active)
                .Select(item => new
                {
                    DepartmentId = item.DepartmentId!.Value,
                    item.ProgressPercent
                })
                .ToListAsync(ct);

            var today = (asOfDate ?? DateTime.UtcNow).Date;
            var employeesByDept = activeEmployees
                .GroupBy(item => item.DepartmentId)
                .ToDictionary(group => group.Key, group => group.Count());

            var attemptsByDept = completedAttempts
                .GroupBy(item => employeeDeptMap[item.EmployeeId])
                .ToDictionary(group => group.Key, group => group.ToList());

            var pendingByDept = new Dictionary<short, int>();
            var overdueByDept = new Dictionary<short, int>();
            foreach (var assignment in assignments)
            {
                if (!IsOutstandingAssignment(assignment, completedAttempts))
                    continue;

                var deptId = employeeDeptMap[assignment.EmployeeId];
                if (assignment.DueDate.Date < today)
                {
                    overdueByDept[deptId] = overdueByDept.GetValueOrDefault(deptId) + 1;
                }
                else
                {
                    pendingByDept[deptId] = pendingByDept.GetValueOrDefault(deptId) + 1;
                }
            }

            var projectsByDept = activeProjects
                .GroupBy(item => item.DepartmentId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var summaries = new List<DepartmentAssessmentSummary>(departments.Count);
            foreach (var dept in departments)
            {
                var deptAttempts = attemptsByDept.TryGetValue(dept.DepartmentId, out var aList)
                    ? aList
                    : new List<AttemptDeptRow>();
                var scoredAttempts = deptAttempts
                    .Where(item => item.TotalScore.HasValue)
                    .Select(item => item.TotalScore!.Value)
                    .ToList();

                var deptProjects = projectsByDept.TryGetValue(dept.DepartmentId, out var pList)
                    ? pList
                    : null;

                summaries.Add(new DepartmentAssessmentSummary
                {
                    DepartmentId = dept.DepartmentId,
                    DepartmentName = dept.Title,
                    ActiveEmployeeCount = employeesByDept.GetValueOrDefault(dept.DepartmentId),
                    CompletedAttemptCount = deptAttempts.Count,
                    AverageNormalizedScore = scoredAttempts.Count > 0
                        ? Math.Round(scoredAttempts.Average(), 2)
                        : null,
                    PendingAssignmentCount = pendingByDept.GetValueOrDefault(dept.DepartmentId),
                    OverdueAssignmentCount = overdueByDept.GetValueOrDefault(dept.DepartmentId),
                    ActiveProjectCount = deptProjects?.Count ?? 0,
                    AverageProjectProgress = deptProjects is { Count: > 0 }
                        ? Math.Round(deptProjects.Average(item => item.ProgressPercent), 2)
                        : null
                });
            }

            return summaries;
        }

        private static async Task<Dictionary<Guid, EmployeeCompetencyProfile>> BuildProfilesAsync(
            PersonnelDbContext db,
            IReadOnlyList<EmployeeSnapshot> employees,
            CancellationToken ct)
        {
            var employeeIds = employees.Select(item => item.EmployeeId).ToList();
            if (employeeIds.Count == 0)
                return new Dictionary<Guid, EmployeeCompetencyProfile>();

            var attemptRows = (await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => employeeIds.Contains(item.EmployeeId) && item.SubmittedAt != null)
                .Select(item => new AttemptProfileRow(
                    item.AttemptId,
                    item.EmployeeId,
                    item.AssessmentId,
                    item.Status,
                    item.SubmittedAt!.Value,
                    item.TotalScore,
                    item.Assessment.NormalizeTo100))
                .ToListAsync(ct))
                .Where(item => IsCompletedStatus(item.Status))
                .ToList();

            var attemptIds = attemptRows.Select(item => item.AttemptId).ToList();
            var assessmentIds = attemptRows.Select(item => item.AssessmentId).Distinct().ToList();

            var dimensions = assessmentIds.Count == 0
                ? new List<DimensionCompetencyRow>()
                : await db.AssessmentDimensions.AsNoTracking()
                    .Where(item => assessmentIds.Contains(item.AssessmentId)
                        && item.CompetencyId.HasValue
                        && item.Competency != null)
                    .Select(item => new DimensionCompetencyRow(
                        item.AssessmentId,
                        item.Key,
                        item.Weight,
                        item.CompetencyId!.Value,
                        item.Competency!.Code,
                        item.Competency!.Title))
                    .ToListAsync(ct);

            var answers = attemptIds.Count == 0
                ? new List<AnswerDimensionRow>()
                : await db.AssessmentAnswers.AsNoTracking()
                    .Where(item => attemptIds.Contains(item.AttemptId)
                        && item.Question.DimensionKey != null)
                    .Select(item => new AnswerDimensionRow(
                        item.AttemptId,
                        item.Question.DimensionKey!,
                        item.Score,
                        item.Question.Weight,
                        item.Question.CountsTowardTotal,
                        item.Question.QuestionType))
                    .ToListAsync(ct);

            var dimensionsByAssessment = dimensions
                .GroupBy(item => item.AssessmentId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var answersByAttempt = answers
                .Where(item => IsScoredQuestion(item.CountsTowardTotal, item.QuestionType)
                    && !string.IsNullOrWhiteSpace(item.DimensionKey))
                .GroupBy(item => item.AttemptId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var attemptsByEmployee = attemptRows
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var result = new Dictionary<Guid, EmployeeCompetencyProfile>(employees.Count);

            foreach (var employee in employees)
            {
                var empAttempts = attemptsByEmployee.TryGetValue(employee.EmployeeId, out var list)
                    ? list
                    : new List<AttemptProfileRow>();

                var scoredTotals = empAttempts
                    .Where(item => item.TotalScore.HasValue)
                    .Select(item => item.TotalScore!.Value)
                    .ToList();

                var observations = new List<CompetencyObservation>();

                foreach (var attempt in empAttempts)
                {
                    if (!dimensionsByAssessment.TryGetValue(attempt.AssessmentId, out var assessmentDimensions))
                        continue;
                    if (!answersByAttempt.TryGetValue(attempt.AttemptId, out var attemptAnswers))
                        continue;

                    var answersByDimKey = attemptAnswers
                        .GroupBy(item => item.DimensionKey.Trim(), StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

                    var perCompetencyInAttempt = new Dictionary<Guid, List<(double Score, double Weight, string Code, string Title)>>();

                    foreach (var dim in assessmentDimensions)
                    {
                        var dimKey = dim.DimensionKey.Trim();
                        if (dimKey.Length == 0 || !answersByDimKey.TryGetValue(dimKey, out var dimAnswers))
                            continue;

                        var dimScore = ComputeWeightedAverage(
                            dimAnswers.Select(item => (item.Score, item.QuestionWeight)));

                        if (attempt.NormalizeTo100)
                            dimScore = Math.Clamp(dimScore, 0.0, 100.0);

                        var dimWeight = dim.DimensionWeight > 0 ? dim.DimensionWeight : 1.0;

                        if (!perCompetencyInAttempt.TryGetValue(dim.CompetencyId, out var bucket))
                        {
                            bucket = new List<(double, double, string, string)>();
                            perCompetencyInAttempt[dim.CompetencyId] = bucket;
                        }

                        bucket.Add((dimScore, dimWeight, dim.CompetencyCode, dim.CompetencyTitle));
                    }

                    foreach (var pair in perCompetencyInAttempt)
                    {
                        var first = pair.Value[0];
                        var score = ComputeWeightedAverage(
                            pair.Value.Select(item => (item.Score, item.Weight)));

                        if (attempt.NormalizeTo100)
                            score = Math.Clamp(score, 0.0, 100.0);

                        observations.Add(new CompetencyObservation(
                            pair.Key,
                            first.Code,
                            first.Title,
                            Math.Round(score, 2),
                            attempt.SubmittedAt,
                            attempt.AttemptId));
                    }
                }

                var competencies = observations
                    .GroupBy(item => item.CompetencyId)
                    .Select(group =>
                    {
                        var ordered = group
                            .OrderBy(item => item.AssessedAt)
                            .ThenBy(item => item.AttemptId)
                            .ToList();
                        var latest = ordered[^1];
                        return new EmployeeCompetencyScore
                        {
                            CompetencyId = latest.CompetencyId,
                            CompetencyCode = latest.CompetencyCode,
                            CompetencyTitle = latest.CompetencyTitle,
                            LatestScore = latest.Score,
                            AverageScore = Math.Round(ordered.Average(item => item.Score), 2),
                            AttemptCount = ordered.Count,
                            LastAssessedAt = latest.AssessedAt
                        };
                    })
                    .OrderBy(item => item.CompetencyCode, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.CompetencyId)
                    .ToList();

                result[employee.EmployeeId] = new EmployeeCompetencyProfile
                {
                    EmployeeId = employee.EmployeeId,
                    EmployeeName = FormatEmployeeName(employee.FirstName, employee.LastName),
                    DepartmentId = employee.DepartmentId,
                    DepartmentName = employee.DepartmentName,
                    OverallAverageScore = scoredTotals.Count > 0 ? Math.Round(scoredTotals.Average(), 2) : null,
                    TotalCompletedAttempts = empAttempts.Count,
                    Competencies = competencies
                };
            }

            return result;
        }

        private static async Task<Dictionary<string, string>> LoadCompetencyTitleMapAsync(
            PersonnelDbContext db,
            CancellationToken ct)
        {
            var rows = await db.Competencies.AsNoTracking()
                .Select(item => new { item.Code, item.Title })
                .ToListAsync(ct);

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (!string.IsNullOrWhiteSpace(row.Code))
                    map[row.Code.Trim()] = row.Title;
            }

            return map;
        }

        internal static double ComputeWeightedAverage(IEnumerable<(double Value, double Weight)> items)
        {
            double weightedSum = 0;
            double weightSum = 0;
            double unweightedSum = 0;
            var count = 0;

            foreach (var (value, weight) in items)
            {
                unweightedSum += value;
                count++;
                if (weight > 0)
                {
                    weightedSum += value * weight;
                    weightSum += weight;
                }
            }

            if (count == 0)
                return 0.0;

            return weightSum > 0 ? weightedSum / weightSum : unweightedSum / count;
        }

        private static bool IsCompletedStatus(string? status)
            => string.Equals(status?.Trim(), CompletedStatus, StringComparison.OrdinalIgnoreCase);

        private static bool IsOutstandingAssignment(
            AssignmentDeptRow assignment,
            IReadOnlyList<AttemptDeptRow> completedAttempts)
        {
            if (!AssignmentStatuses.IsOpen(assignment.Status) || assignment.CompletedAttemptId != null)
                return false;

            var probe = new AssessmentAssignment
            {
                EmployeeId = assignment.EmployeeId,
                AssessmentId = assignment.AssessmentId,
                ProjectId = assignment.ProjectId,
                EvaluationCycleId = assignment.EvaluationCycleId,
                EvaluationType = assignment.EvaluationType,
                EvaluatorEmployeeId = assignment.EvaluatorEmployeeId,
                Status = assignment.Status,
                CompletedAttemptId = assignment.CompletedAttemptId
            };
            var attempts = completedAttempts.Select(item => new AssessmentAttempt
            {
                EmployeeId = item.EmployeeId,
                AssessmentId = item.AssessmentId,
                ProjectId = item.ProjectId,
                EvaluationCycleId = item.EvaluationCycleId,
                EvaluationType = item.EvaluationType,
                EvaluatorEmployeeId = item.EvaluatorEmployeeId,
                SubmittedAt = item.SubmittedAt,
                ResponseDisposition = item.ResponseDisposition
            });
            return AssessmentAssignmentMatching.IsOutstanding(probe, attempts);
        }

        private static bool IsScoredQuestion(bool countsTowardTotal, string? questionType)
            => countsTowardTotal
                && !string.Equals(questionType?.Trim(), "text", StringComparison.OrdinalIgnoreCase);

        private static string FormatEmployeeName(string? firstName, string? lastName)
            => string.Join(" ", new[] { firstName?.Trim(), lastName?.Trim() }.Where(part => !string.IsNullOrWhiteSpace(part)));

        private sealed record EmployeeSnapshot(
            Guid EmployeeId,
            string FirstName,
            string LastName,
            short? DepartmentId,
            string? DepartmentName);

        private sealed record AttemptProfileRow(
            Guid AttemptId,
            Guid EmployeeId,
            Guid AssessmentId,
            string Status,
            DateTime SubmittedAt,
            double? TotalScore,
            bool NormalizeTo100);

        private sealed record DimensionCompetencyRow(
            Guid AssessmentId,
            string DimensionKey,
            double DimensionWeight,
            Guid CompetencyId,
            string CompetencyCode,
            string CompetencyTitle);

        private sealed record AnswerDimensionRow(
            Guid AttemptId,
            string DimensionKey,
            double Score,
            double QuestionWeight,
            bool CountsTowardTotal,
            string QuestionType);

        private sealed record CompetencyObservation(
            Guid CompetencyId,
            string CompetencyCode,
            string CompetencyTitle,
            double Score,
            DateTime AssessedAt,
            Guid AttemptId);

        private sealed record AttemptDeptRow(
            Guid EmployeeId,
            Guid AssessmentId,
            string Status,
            double? TotalScore,
            int? ProjectId,
            Guid? EvaluationCycleId,
            string EvaluationType,
            Guid? EvaluatorEmployeeId,
            DateTime? SubmittedAt,
            string? ResponseDisposition);

        private sealed record AssignmentDeptRow(
            Guid EmployeeId,
            Guid AssessmentId,
            DateTime DueDate,
            string Status,
            Guid? CompletedAttemptId,
            int? ProjectId,
            Guid? EvaluationCycleId,
            string EvaluationType,
            Guid? EvaluatorEmployeeId);

        private sealed record TrendAnswerRow(
            Guid AttemptId,
            double Score,
            bool CountsTowardTotal,
            string QuestionType);
    }
}
