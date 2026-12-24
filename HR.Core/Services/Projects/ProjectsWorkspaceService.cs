using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Projects
{
    /// <summary>
    /// منطق صفحه پروژه‌ها: فهرست، جزئیات، اعتبارسنجی فرم و اتصال به سرویس‌های پروژه، شایستگی و تحلیل ارزیابی.
    /// هر عملیات زمینه را از <see cref="IDbContextFactory{TContext}"/> می‌سازد.
    /// </summary>
    public sealed class ProjectsWorkspaceService
    {
        public const string InvalidProgressInputMessage = "درصد پیشرفت باید عددی بین ۰ تا ۱۰۰ باشد.";
        public const string InvalidAllocationInputMessage = "درصد تخصیص باید عددی بین ۱ تا ۱۰۰ باشد.";
        public const string InvalidMinimumScoreInputMessage = "حداقل نمره باید عددی بین ۰ تا ۱۰۰ باشد.";
        public const string InvalidWeightInputMessage = "وزن شایستگی باید عددی بزرگ‌تر از صفر باشد.";
        public const string MissingEmployeeSelectionMessage = "کارمند را انتخاب کنید.";
        public const string MissingCompetencySelectionMessage = "شایستگی را انتخاب کنید.";
        public const string MissingAssessmentSelectionMessage = "آزمون را انتخاب کنید.";
        public const string EmptyRoleRequirementsMessage = "حداقل یک شایستگی برای نقش تعریف کنید.";
        public const string DuplicateDraftCompetencyMessage = "کد شایستگی در این نقش تکراری است.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly ProjectService _projects;
        private readonly AssessmentAnalyticsService _analytics;
        private readonly AssessmentExecutionService _execution;
        private readonly EvaluationCycleService _cycles;

        public ProjectsWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _projects = new ProjectService(factory);
            _analytics = new AssessmentAnalyticsService(factory);
            _execution = new AssessmentExecutionService(factory);
            _cycles = new EvaluationCycleService(factory);
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.ProjectsWrite);

        public static string? ValidateProjectDraft(ProjectFormDraft draft)
        {
            if (draft == null)
                return ProjectService.MissingTitleMessage;
            if (string.IsNullOrWhiteSpace(draft.Code))
                return ProjectService.MissingCodeMessage;
            if (string.IsNullOrWhiteSpace(draft.Title))
                return ProjectService.MissingTitleMessage;
            if (!ProjectStatuses.IsDefined(string.IsNullOrWhiteSpace(draft.Status) ? ProjectStatuses.Planned : draft.Status.Trim()))
                return ProjectService.InvalidStatusMessage;
            if (draft.ProgressPercent < 0 || draft.ProgressPercent > 100)
                return ProjectService.InvalidProgressMessage;
            if (draft.StartDate is DateTime start && draft.PlannedEndDate is DateTime planned && planned.Date < start.Date)
                return ProjectService.InvalidDateRangeMessage;
            if (draft.StartDate is DateTime startActual && draft.ActualEndDate is DateTime actual && actual.Date < startActual.Date)
                return ProjectService.InvalidDateRangeMessage;
            return null;
        }

        public static string? ValidateMemberDraft(ProjectMemberDraft draft, bool requireEmployee)
        {
            if (draft == null)
                return ProjectService.MissingRoleTitleMessage;
            if (requireEmployee && draft.EmployeeId == Guid.Empty)
                return MissingEmployeeSelectionMessage;
            if (string.IsNullOrWhiteSpace(draft.RoleTitle))
                return ProjectService.MissingRoleTitleMessage;
            if (draft.AllocationPercent < 1 || draft.AllocationPercent > 100)
                return ProjectService.InvalidAllocationMessage;
            return null;
        }

        public static string? ValidateRoleRequirements(string? roleTitle, IReadOnlyList<ProjectRequirementDraft>? requirements)
        {
            if (string.IsNullOrWhiteSpace(roleTitle))
                return ProjectService.MissingRoleTitleMessage;
            if (requirements == null || requirements.Count == 0)
                return EmptyRoleRequirementsMessage;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var requirement in requirements)
            {
                if (requirement == null || string.IsNullOrWhiteSpace(requirement.CompetencyCode))
                    return MissingCompetencySelectionMessage;
                if (!seen.Add(requirement.CompetencyCode.Trim()))
                    return DuplicateDraftCompetencyMessage;
                if (requirement.MinimumScore < 0 || requirement.MinimumScore > 100)
                    return ProjectService.InvalidMinimumScoreMessage;
                if (requirement.Weight <= 0)
                    return ProjectService.InvalidWeightMessage;
            }

            return null;
        }

        public static bool TryParseProgress(string? text, out int value)
            => TryParseInt(text, 0, 100, out value);

        public static bool TryParseAllocation(string? text, out int value)
            => TryParseInt(text, 1, 100, out value);

        public static bool TryParseScore(string? text, out int value)
            => TryParseInt(text, 0, 100, out value);

        public static bool TryParseWeight(string? text, out decimal value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            var normalized = text.Trim().Replace('٫', '.').Replace('/', '.');
            if (!decimal.TryParse(normalized, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out value) &&
                !decimal.TryParse(text.Trim(), out value))
                return false;
            return value > 0;
        }

        public async Task<ProjectsListSnapshot> LoadListAsync(ProjectListFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new ProjectListFilter();

            var all = await _projects.ListAsync();
            var status = NormalizeFilter(filter.Status);
            var searchText = string.IsNullOrWhiteSpace(filter.SearchText) ? null : filter.SearchText.Trim();
            var filtered = status == null
                && filter.DepartmentId == null
                && filter.ManagerEmployeeId == null
                && searchText == null
                ? all
                : await _projects.ListAsync(
                    status: status,
                    departmentId: filter.DepartmentId,
                    managerEmployeeId: filter.ManagerEmployeeId,
                    searchText: searchText);

            var lookups = await LoadLookupsAsync();
            return new ProjectsListSnapshot
            {
                CanManage = CanManage,
                Metrics = BuildMetrics(all),
                Projects = filtered.Select(ToListRow).ToList(),
                Departments = lookups.Departments,
                Managers = lookups.Employees,
                Employees = lookups.Employees
            };
        }

        public async Task<Project> CreateProjectAsync(ProjectFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var error = ValidateProjectDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            return await _projects.CreateProjectAsync(ToEntity(draft));
        }

        public async Task<Project> UpdateProjectAsync(ProjectFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var error = ValidateProjectDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);
            if (draft.Id <= 0)
                throw new InvalidOperationException(ProjectService.MissingProjectMessage);

            return await _projects.UpdateProjectAsync(ToEntity(draft));
        }

        public async Task<Project> ChangeStatusAsync(int projectId, string status)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            return await _projects.ChangeStatusAsync(projectId, status);
        }

        public async Task<Project> ArchiveProjectAsync(int projectId)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            return await _projects.ChangeStatusAsync(projectId, ProjectStatuses.Cancelled);
        }

        public async Task<Project> UpdateProgressAsync(int projectId, int progressPercent)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            return await _projects.UpdateProgressAsync(projectId, progressPercent);
        }

        public async Task<ProjectDetailSnapshot> LoadDetailAsync(int projectId, bool includeInactiveMembers = false, int candidateTopN = 8)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsRead);
            await using (var db = await _factory.CreateDbContextAsync())
            {
                await EmployeeReadAccess.EnsureLiveSessionAsync(db);
                AccessGuard.RequirePermission(PermissionKeys.ProjectsRead);
            }

            var project = await _projects.GetByIdAsync(projectId)
                ?? throw new InvalidOperationException(ProjectService.MissingProjectMessage);

            var members = await _projects.ListMembersAsync(projectId, includeInactiveMembers);
            var requirements = await _projects.ListRoleRequirementsAsync(projectId);
            var coverage = await _analytics.GetProjectCompetencyCoverageAsync(projectId);
            var assessments = await _execution.GetProjectAssessmentsAsync(projectId);
            var lookups = await LoadLookupsAsync();
            var employeeNames = lookups.Employees.ToDictionary(item => item.EmployeeId, item => item.FullName);
            var competencyTitles = lookups.Competencies.ToDictionary(item => item.Code, item => item.Title, StringComparer.OrdinalIgnoreCase);
            var assessmentTitles = await LoadAssessmentTitlesAsync();

            var roleTitles = requirements
                .Select(item => item.RoleTitle)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var matches = new List<ProjectRoleMatchGroup>(roleTitles.Count);
            foreach (var role in roleTitles)
            {
                var candidates = await _analytics.MatchCandidatesForProjectRoleAsync(projectId, role, candidateTopN);
                matches.Add(new ProjectRoleMatchGroup
                {
                    RoleTitle = role,
                    Candidates = candidates.Select(item => ToCandidateRow(item, role, CanManage && !ProjectStatuses.IsTerminal(project.Status))).ToList()
                });
            }

            return new ProjectDetailSnapshot
            {
                CanManage = CanManage,
                Id = project.Id,
                Code = project.Code,
                Title = project.Title,
                Description = project.Description,
                DepartmentId = project.DepartmentId,
                DepartmentName = project.Department?.Title ?? ProjectUiLabels.Unassigned,
                ManagerEmployeeId = project.ManagerEmployeeId,
                ManagerName = FormatEmployeeName(project.ManagerEmployee),
                Status = project.Status,
                StatusLabel = ProjectUiLabels.Status(project.Status),
                ProgressPercent = project.ProgressPercent,
                StartDate = project.StartDate,
                PlannedEndDate = project.PlannedEndDate,
                ActualEndDate = project.ActualEndDate,
                StartDateLabel = ProjectUiLabels.FormatDate(project.StartDate),
                PlannedEndLabel = ProjectUiLabels.FormatDate(project.PlannedEndDate),
                ActualEndLabel = ProjectUiLabels.FormatDate(project.ActualEndDate),
                IsTerminal = ProjectStatuses.IsTerminal(project.Status),
                AllowedNextStatuses = ProjectUiLabels.AllowedNextStatuses(project.Status),
                ActiveMemberCount = members.Count(item => item.IsActive),
                RoleCount = roleTitles.Count,
                Members = members.Select(item => ToMemberRow(item, employeeNames)).ToList(),
                RoleGroups = GroupRequirements(requirements, competencyTitles),
                Coverage = coverage.Requirements.Select(ToCoverageRow).ToList(),
                CoveredRequirements = coverage.CoveredRequirements,
                UncoveredRequirements = coverage.UncoveredRequirements,
                TeamReadinessScore = coverage.TeamReadinessScore,
                MandatoryRequirementsMet = coverage.MandatoryRequirementsMet,
                CandidateMatches = matches,
                Assignments = assessments.Assignments.Select(item => ToAssignmentRow(item, employeeNames, assessmentTitles, CanManage)).ToList(),
                Attempts = assessments.Attempts.Select(item => ToAttemptRow(item, employeeNames, assessmentTitles)).ToList(),
                Departments = lookups.Departments,
                Employees = lookups.Employees,
                Competencies = lookups.Competencies,
                Assessments = lookups.Assessments,
                ExistingRoleTitles = roleTitles
            };
        }

        public async Task<ProjectMember> AssignMemberAsync(int projectId, ProjectMemberDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var error = ValidateMemberDraft(draft, requireEmployee: true);
            if (error != null)
                throw new InvalidOperationException(error);

            return await _projects.AssignMemberAsync(
                projectId,
                draft.EmployeeId,
                draft.RoleTitle,
                draft.AllocationPercent,
                draft.Notes);
        }

        public async Task<ProjectMember> UpdateMemberAsync(ProjectMemberDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var error = ValidateMemberDraft(draft, requireEmployee: false);
            if (error != null)
                throw new InvalidOperationException(error);
            if (draft.MemberId <= 0)
                throw new InvalidOperationException(ProjectService.MissingMemberMessage);

            return await _projects.UpdateMemberAsync(draft.MemberId, draft.RoleTitle, draft.AllocationPercent, draft.Notes);
        }

        public async Task RemoveMemberAsync(int memberId)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            await _projects.RemoveMemberAsync(memberId);
        }

        public async Task SaveRoleRequirementsAsync(int projectId, string roleTitle, IReadOnlyList<ProjectRequirementDraft> requirements)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var error = ValidateRoleRequirements(roleTitle, requirements);
            if (error != null)
                throw new InvalidOperationException(error);

            await _projects.SetRoleRequirementsAsync(
                projectId,
                roleTitle,
                requirements.Select(item => new ProjectRoleRequirement
                {
                    CompetencyCode = item.CompetencyCode,
                    MinimumScore = item.MinimumScore,
                    Weight = item.Weight,
                    IsMandatory = item.IsMandatory
                }).ToList());
        }

        public async Task ClearRoleRequirementsAsync(int projectId, string roleTitle)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            if (string.IsNullOrWhiteSpace(roleTitle))
                throw new InvalidOperationException(ProjectService.MissingRoleTitleMessage);

            await _projects.SetRoleRequirementsAsync(projectId, roleTitle, Array.Empty<ProjectRoleRequirement>());
        }

        public async Task SeedCompetencyCatalogAsync()
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            using var competencies = new CompetencyService(_factory);
            await competencies.SeedDefaultsAsync();
        }

        public async Task<IReadOnlyList<AssessmentAssignment>> AssignProjectAssessmentAsync(
            int projectId,
            string assessmentCode,
            DateTime dueDate,
            string? evaluationType = null,
            Guid? evaluatorEmployeeId = null,
            Guid? evaluationCycleId = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            if (string.IsNullOrWhiteSpace(assessmentCode))
                throw new InvalidOperationException(MissingAssessmentSelectionMessage);

            return await _execution.AssignProjectEvaluationsAsync(new ProjectEvaluationAssignRequest
            {
                ProjectId = projectId,
                AssessmentCode = assessmentCode.Trim(),
                DueDate = dueDate.Date,
                EvaluationType = evaluationType,
                EvaluatorEmployeeId = evaluatorEmployeeId,
                EvaluationCycleId = evaluationCycleId
            });
        }

        public async Task<AssessmentAssignment> AssignMemberAssessmentAsync(
            int projectId,
            Guid employeeId,
            string assessmentCode,
            DateTime dueDate,
            string? evaluationType = null,
            Guid? evaluatorEmployeeId = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeSelectionMessage);
            if (string.IsNullOrWhiteSpace(assessmentCode))
                throw new InvalidOperationException(MissingAssessmentSelectionMessage);

            return await _execution.AssignContextualAsync(new ContextualAssignmentRequest
            {
                EmployeeId = employeeId,
                AssessmentCode = assessmentCode.Trim(),
                DueDate = dueDate.Date,
                ProjectId = projectId,
                EvaluationType = evaluationType,
                EvaluatorEmployeeId = evaluatorEmployeeId
            });
        }

        public async Task CancelAssignmentAsync(Guid assignmentId)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            await _execution.CancelAssignmentAsync(assignmentId);
        }

        public async Task<IReadOnlyList<EvaluationCycleRecord>> ListOpenCyclesAsync()
        {
            AccessGuard.RequireAuthenticated();
            return await _cycles.ListCyclesAsync();
        }

        private async Task<LookupBundle> LoadLookupsAsync()
        {
            using var departments = new DepartmentService(_factory);
            using var employees = new EmployeeService(_factory);
            using var competencies = new CompetencyService(_factory);
            using var assessments = new AssessmentService(_factory);

            var departmentRows = await departments.GetAllAsync();
            var employeeRows = await employees.GetAllAsync();
            var competencyRows = await competencies.ListAsync();
            IReadOnlyList<AssessmentRecord> assessmentRows;
            try
            {
                assessmentRows = await assessments.ListAsync();
            }
            catch (UnauthorizedAccessException)
            {
                assessmentRows = Array.Empty<AssessmentRecord>();
            }

            return new LookupBundle
            {
                Departments = departmentRows
                    .OrderBy(item => item.Title)
                    .Select(item => new ProjectDepartmentOption { DepartmentId = item.DepartmentId, Title = item.Title })
                    .ToList(),
                Employees = employeeRows
                    .Select(item => new ProjectEmployeeOption
                    {
                        EmployeeId = item.EmployeeId,
                        FullName = FormatEmployeeName(item),
                        DepartmentName = item.Supplement?.Department?.Title
                    })
                    .OrderBy(item => item.FullName, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                Competencies = competencyRows
                    .Select(item => new ProjectCompetencyOption
                    {
                        Code = item.Code,
                        Title = item.Title,
                        Category = item.Category
                    })
                    .ToList(),
                Assessments = assessmentRows
                    .Select(item => new ProjectAssessmentOption { Code = item.Code, Title = item.Title })
                    .ToList()
            };
        }

        private async Task<Dictionary<Guid, string>> LoadAssessmentTitlesAsync()
        {
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            return await db.Assessments.AsNoTracking()
                .ToDictionaryAsync(item => item.AssessmentId, item => item.Title);
        }

        private static ProjectListMetrics BuildMetrics(IReadOnlyList<Project> projects)
        {
            var active = projects.Where(item => item.Status == ProjectStatuses.Active).ToList();
            var open = projects.Where(item => !ProjectStatuses.IsTerminal(item.Status)).ToList();
            return new ProjectListMetrics
            {
                TotalProjects = projects.Count,
                ActiveProjects = active.Count,
                PlannedProjects = projects.Count(item => item.Status == ProjectStatuses.Planned),
                OnHoldProjects = projects.Count(item => item.Status == ProjectStatuses.OnHold),
                CompletedProjects = projects.Count(item => item.Status == ProjectStatuses.Completed),
                ArchivedProjects = projects.Count(item => item.Status == ProjectStatuses.Cancelled),
                AssignedMembers = projects.Sum(item => item.Members.Count(member => member.IsActive)),
                OpenRoleRequirements = open.Sum(item => item.RoleRequirements.Count),
                OpenRoles = open.SelectMany(item => item.RoleRequirements.Select(requirement => item.Id + "\n" + requirement.RoleTitle.ToUpperInvariant()))
                    .Distinct(StringComparer.Ordinal)
                    .Count(),
                AverageActiveProgress = active.Count == 0 ? 0 : Math.Round(active.Average(item => item.ProgressPercent), 1)
            };
        }

        private static ProjectListRow ToListRow(Project project)
            => new()
            {
                Id = project.Id,
                Code = project.Code,
                Title = project.Title,
                Status = project.Status,
                StatusLabel = ProjectUiLabels.Status(project.Status),
                ProgressPercent = project.ProgressPercent,
                DepartmentName = project.Department?.Title ?? ProjectUiLabels.Unassigned,
                ManagerName = FormatEmployeeName(project.ManagerEmployee),
                ActiveMemberCount = project.Members.Count(item => item.IsActive),
                RoleRequirementCount = project.RoleRequirements.Count,
                PlannedEndLabel = ProjectUiLabels.FormatDate(project.PlannedEndDate),
                IsTerminal = ProjectStatuses.IsTerminal(project.Status)
            };

        private static ProjectMemberRow ToMemberRow(ProjectMember member, IReadOnlyDictionary<Guid, string> names)
            => new()
            {
                Id = member.Id,
                EmployeeId = member.EmployeeId,
                EmployeeName = names.TryGetValue(member.EmployeeId, out var name) ? name : member.EmployeeId.ToString(),
                RoleTitle = member.RoleTitle,
                AllocationPercent = member.AllocationPercent,
                JoinedLabel = ProjectUiLabels.FormatDate(member.JoinedAt),
                LeftLabel = ProjectUiLabels.FormatDate(member.LeftAt),
                IsActive = member.IsActive,
                Notes = member.Notes
            };

        private static IReadOnlyList<ProjectRoleGroup> GroupRequirements(
            IReadOnlyList<ProjectRoleRequirement> requirements,
            IReadOnlyDictionary<string, string> competencyTitles)
        {
            return requirements
                .GroupBy(item => item.RoleTitle, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new ProjectRoleGroup
                {
                    RoleTitle = group.Key,
                    RequirementCount = group.Count(),
                    MandatoryCount = group.Count(item => item.IsMandatory),
                    Requirements = group
                        .OrderBy(item => item.CompetencyCode, StringComparer.OrdinalIgnoreCase)
                        .Select(item => new ProjectRequirementRow
                        {
                            Id = item.Id,
                            RoleTitle = item.RoleTitle,
                            CompetencyCode = item.CompetencyCode,
                            CompetencyTitle = competencyTitles.TryGetValue(item.CompetencyCode, out var title) ? title : item.CompetencyCode,
                            MinimumScore = item.MinimumScore,
                            Weight = item.Weight,
                            IsMandatory = item.IsMandatory
                        })
                        .ToList()
                })
                .ToList();
        }

        private static ProjectCoverageRow ToCoverageRow(ProjectRequirementCoverageItem item)
            => new()
            {
                RoleTitle = item.RoleTitle,
                CompetencyCode = item.CompetencyCode,
                CompetencyTitle = item.CompetencyTitle,
                MinimumScore = item.MinimumScore,
                Weight = item.Weight,
                IsMandatory = item.IsMandatory,
                BestTeamScoreLabel = ProjectUiLabels.FormatScore(item.BestTeamScore),
                CoveringEmployeeCount = item.CoveringEmployeeCount,
                IsCovered = item.IsCovered,
                Gap = item.Gap
            };

        private static ProjectCandidateRow ToCandidateRow(RoleCandidateMatch match, string roleTitle, bool canAssign)
            => new()
            {
                EmployeeId = match.EmployeeId,
                RoleTitle = roleTitle,
                EmployeeName = match.EmployeeName,
                DepartmentName = match.DepartmentName,
                WeightedFitScore = match.WeightedFitScore,
                FitScoreLabel = match.WeightedFitScore.ToString("0.##"),
                MeetsAllMandatory = match.MeetsAllMandatory,
                IsAlreadyActiveProjectMember = match.IsAlreadyActiveProjectMember,
                BreakdownSummary = string.Join("، ", match.CompetencyBreakdowns.Select(item =>
                    item.CompetencyTitle + ": " + ProjectUiLabels.FormatScore(item.ActualScore) + "/" + item.RequiredScore.ToString("0.##"))),
                CanAssign = canAssign && !match.IsAlreadyActiveProjectMember
            };

        private static ProjectAssignmentRow ToAssignmentRow(
            AssessmentAssignment assignment,
            IReadOnlyDictionary<Guid, string> names,
            IReadOnlyDictionary<Guid, string> assessmentTitles,
            bool canManage)
            => new()
            {
                AssignmentId = assignment.AssignmentId,
                EmployeeName = names.TryGetValue(assignment.EmployeeId, out var name) ? name : assignment.EmployeeId.ToString(),
                AssessmentTitle = assessmentTitles.TryGetValue(assignment.AssessmentId, out var title) ? title : assignment.AssessmentId.ToString(),
                Status = assignment.Status,
                StatusLabel = ProjectUiLabels.AssignmentStatus(assignment.Status),
                EvaluationTypeLabel = ProjectUiLabels.EvaluationType(assignment.EvaluationType),
                DueDateLabel = ProjectUiLabels.FormatDate(assignment.DueDate),
                CanCancel = canManage && AssignmentStatuses.IsOpen(assignment.Status)
            };

        private static ProjectAttemptRow ToAttemptRow(
            AssessmentAttempt attempt,
            IReadOnlyDictionary<Guid, string> names,
            IReadOnlyDictionary<Guid, string> assessmentTitles)
            => new()
            {
                AttemptId = attempt.AttemptId,
                EmployeeName = names.TryGetValue(attempt.EmployeeId, out var name) ? name : attempt.EmployeeId.ToString(),
                AssessmentTitle = !string.IsNullOrWhiteSpace(attempt.AssessmentTitleSnapshot)
                    ? attempt.AssessmentTitleSnapshot!
                    : assessmentTitles.TryGetValue(attempt.AssessmentId, out var title) ? title : attempt.AssessmentId.ToString(),
                Status = attempt.Status,
                ScoreLabel = ProjectUiLabels.FormatScore(attempt.TotalScore),
                SubmittedLabel = ProjectUiLabels.FormatDate(attempt.SubmittedAt),
                EvaluationTypeLabel = ProjectUiLabels.EvaluationType(attempt.EvaluationType)
            };

        private static Project ToEntity(ProjectFormDraft draft)
            => new()
            {
                Id = draft.Id,
                Code = draft.Code,
                Title = draft.Title,
                Description = draft.Description,
                DepartmentId = draft.DepartmentId,
                ManagerEmployeeId = draft.ManagerEmployeeId,
                Status = string.IsNullOrWhiteSpace(draft.Status) ? ProjectStatuses.Planned : draft.Status.Trim(),
                ProgressPercent = draft.ProgressPercent,
                StartDate = draft.StartDate,
                PlannedEndDate = draft.PlannedEndDate,
                ActualEndDate = draft.ActualEndDate
            };

        private static string FormatEmployeeName(Employee? employee)
        {
            if (employee == null)
                return ProjectUiLabels.Unassigned;
            var name = (employee.FirstName + " " + employee.LastName).Trim();
            return string.IsNullOrWhiteSpace(name) ? ProjectUiLabels.Unassigned : name;
        }

        private static string? NormalizeFilter(string? status)
        {
            if (string.IsNullOrWhiteSpace(status) || status == ProjectUiLabels.AllFilter)
                return null;
            return status.Trim();
        }

        private static bool TryParseInt(string? text, int min, int max, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            var normalized = ToEnglishDigits(text.Trim());
            if (!int.TryParse(normalized, out value))
                return false;
            return value >= min && value <= max;
        }

        private static string ToEnglishDigits(string value)
        {
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '۰' and <= '۹')
                    chars[i] = (char)('0' + (chars[i] - '۰'));
                else if (chars[i] is >= '٠' and <= '٩')
                    chars[i] = (char)('0' + (chars[i] - '٠'));
            }

            return new string(chars);
        }

        private sealed class LookupBundle
        {
            public IReadOnlyList<ProjectDepartmentOption> Departments { get; init; } = Array.Empty<ProjectDepartmentOption>();
            public IReadOnlyList<ProjectEmployeeOption> Employees { get; init; } = Array.Empty<ProjectEmployeeOption>();
            public IReadOnlyList<ProjectCompetencyOption> Competencies { get; init; } = Array.Empty<ProjectCompetencyOption>();
            public IReadOnlyList<ProjectAssessmentOption> Assessments { get; init; } = Array.Empty<ProjectAssessmentOption>();
        }
    }
}
