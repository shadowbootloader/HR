using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Projects
{
    public sealed class DepartmentProjectSummary
    {
        public short? DepartmentId { get; init; }
        public int Planned { get; init; }
        public int Active { get; init; }
        public int OnHold { get; init; }
        public int Completed { get; init; }
        public int Cancelled { get; init; }
        public int Total { get; init; }
        public double AverageProgress { get; init; }
    }

    public sealed class ProjectService
    {
        public const string MissingCodeMessage = "کد پروژه الزامی است.";
        public const string MissingTitleMessage = "عنوان پروژه الزامی است.";
        public const string DuplicateCodeMessage = "این کد پروژه قبلاً ثبت شده است.";
        public const string InvalidStatusMessage = "وضعیت پروژه معتبر نیست.";
        public const string InvalidProgressMessage = "درصد پیشرفت باید بین ۰ تا ۱۰۰ باشد.";
        public const string InvalidDateRangeMessage = "تاریخ پایان نمی‌تواند قبل از تاریخ شروع باشد.";
        public const string MissingProjectMessage = "پروژه یافت نشد.";
        public const string MissingDepartmentMessage = "دپارتمان انتخاب‌شده در پایگاه داده وجود ندارد.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string InvalidTransitionMessage = "تغییر وضعیت پروژه در این مرحله مجاز نیست.";
        public const string CancelledProgressMessage = "پیشرفت پروژه لغو شده قابل به‌روزرسانی نیست.";
        public const string MissingRoleTitleMessage = "عنوان نقش الزامی است.";
        public const string InvalidAllocationMessage = "درصد تخصیص باید بین ۱ تا ۱۰۰ باشد.";
        public const string DuplicateMemberMessage = "این کارمند با همین نقش هم‌اکنون عضو فعال پروژه است.";
        public const string MissingMemberMessage = "عضویت پروژه یافت نشد.";
        public const string ClosedProjectMemberMessage = "برای پروژه تکمیل‌شده یا لغو شده نمی‌توان عضو تخصیص داد.";
        public const string MissingCompetencyMessage = "کد شایستگی الزامی است.";
        public const string DuplicateCompetencyMessage = "کد شایستگی در این نقش تکراری است.";
        public const string InvalidMinimumScoreMessage = "حداقل نمره باید بین ۰ تا ۱۰۰ باشد.";
        public const string InvalidWeightMessage = "وزن شایستگی باید بزرگ‌تر از صفر باشد.";
        public const string MissingRequirementsMessage = "فهرست شایستگی نقش نامعتبر است.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public ProjectService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task<Project> CreateProjectAsync(Project project)
            => EncryptedAudit.WatchAsync("Projects", "Create", "Project", () => CreateProjectCoreAsync(project));

        private async Task<Project> CreateProjectCoreAsync(Project project)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            if (project == null) throw new ArgumentNullException(nameof(project));

            var prepared = NormalizeProject(project);
            ValidateProjectFields(prepared);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            await EnsureUniqueCodeAsync(db, prepared.Code, excludeId: null);
            await EnsureDepartmentAsync(db, prepared.DepartmentId);
            await EnsureManagerAsync(db, prepared.ManagerEmployeeId);

            var now = DateTime.UtcNow;
            if (prepared.Status == ProjectStatuses.Completed && prepared.ActualEndDate == null)
                prepared.ActualEndDate = now.Date;
            ValidateDates(prepared.StartDate, prepared.PlannedEndDate, prepared.ActualEndDate);

            prepared.Id = 0;
            prepared.CreatedAt = now;
            prepared.CreatedBy = AuthSession.ActorName;
            prepared.UpdatedAt = now;
            prepared.UpdatedBy = AuthSession.ActorName;
            prepared.Department = null;
            prepared.ManagerEmployee = null;
            prepared.Members = new List<ProjectMember>();
            prepared.RoleRequirements = new List<ProjectRoleRequirement>();

            db.Projects.Add(prepared);
            await db.SaveChangesAsync();
            return prepared;
        }

        public Task<Project> UpdateProjectAsync(Project project)
            => EncryptedAudit.WatchAsync("Projects", "Update", "Project", () => UpdateProjectCoreAsync(project), project?.Id.ToString());

        private async Task<Project> UpdateProjectCoreAsync(Project project)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            if (project == null) throw new ArgumentNullException(nameof(project));

            var prepared = NormalizeProject(project);
            ValidateProjectFields(prepared);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);

            var existing = await db.Projects.FirstOrDefaultAsync(item => item.Id == prepared.Id)
                ?? throw new InvalidOperationException(MissingProjectMessage);

            await EnsureUniqueCodeAsync(db, prepared.Code, existing.Id);
            await EnsureDepartmentAsync(db, prepared.DepartmentId);
            await EnsureManagerAsync(db, prepared.ManagerEmployeeId);

            if (!string.Equals(existing.Status, prepared.Status, StringComparison.Ordinal))
                EnsureTransition(existing.Status, prepared.Status);

            if (prepared.Status == ProjectStatuses.Completed && prepared.ActualEndDate == null)
                prepared.ActualEndDate = existing.ActualEndDate ?? DateTime.UtcNow.Date;
            ValidateDates(prepared.StartDate, prepared.PlannedEndDate, prepared.ActualEndDate);

            existing.Code = prepared.Code;
            existing.Title = prepared.Title;
            existing.Description = prepared.Description;
            existing.DepartmentId = prepared.DepartmentId;
            existing.ManagerEmployeeId = prepared.ManagerEmployeeId;
            existing.Status = prepared.Status;
            existing.ProgressPercent = prepared.ProgressPercent;
            existing.StartDate = prepared.StartDate;
            existing.PlannedEndDate = prepared.PlannedEndDate;
            existing.ActualEndDate = prepared.ActualEndDate;
            StampUpdated(existing);
            await db.SaveChangesAsync();
            return existing;
        }

        public async Task<Project?> GetByIdAsync(int id)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            return await QueryProjects(db)
                .FirstOrDefaultAsync(item => item.Id == id);
        }

        public async Task<Project?> GetByCodeAsync(string code)
        {
            EmployeeReadAccess.RequireAuthenticated();
            var normalized = NormalizeRequired(code, MissingCodeMessage);
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            var key = normalized.ToUpperInvariant();
            return await QueryProjects(db)
                .FirstOrDefaultAsync(item => item.Code.ToUpper() == key);
        }

        public async Task<List<Project>> ListAsync(
            string? status = null,
            short? departmentId = null,
            Guid? managerEmployeeId = null,
            string? searchText = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (!string.IsNullOrWhiteSpace(status) && !ProjectStatuses.IsDefined(status.Trim()))
                throw new InvalidOperationException(InvalidStatusMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var query = QueryProjects(db);
            if (!string.IsNullOrWhiteSpace(status))
            {
                var statusValue = status.Trim();
                query = query.Where(item => item.Status == statusValue);
            }

            if (departmentId is short deptId)
                query = query.Where(item => item.DepartmentId == deptId);

            if (managerEmployeeId is Guid managerId)
                query = query.Where(item => item.ManagerEmployeeId == managerId);

            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var term = searchText.Trim().ToUpperInvariant();
                query = query.Where(item =>
                    item.Code.ToUpper().Contains(term) ||
                    item.Title.ToUpper().Contains(term) ||
                    (item.Description != null && item.Description.ToUpper().Contains(term)));
            }

            return await query
                .OrderBy(item => item.Code)
                .ThenBy(item => item.Id)
                .ToListAsync();
        }

        public Task<Project> ChangeStatusAsync(int projectId, string status)
            => EncryptedAudit.WatchAsync("Projects", "ChangeStatus", "Project", () => ChangeStatusCoreAsync(projectId, status), projectId.ToString());

        private async Task<Project> ChangeStatusCoreAsync(int projectId, string status)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var next = NormalizeRequired(status, InvalidStatusMessage);
            if (!ProjectStatuses.IsDefined(next))
                throw new InvalidOperationException(InvalidStatusMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);

            var project = await db.Projects.FirstOrDefaultAsync(item => item.Id == projectId)
                ?? throw new InvalidOperationException(MissingProjectMessage);

            if (!string.Equals(project.Status, next, StringComparison.Ordinal))
                EnsureTransition(project.Status, next);

            project.Status = next;
            if (next == ProjectStatuses.Completed && project.ActualEndDate == null)
                project.ActualEndDate = DateTime.UtcNow.Date;
            ValidateDates(project.StartDate, project.PlannedEndDate, project.ActualEndDate);
            StampUpdated(project);
            await db.SaveChangesAsync();
            return project;
        }

        public Task<Project> UpdateProgressAsync(int projectId, int progressPercent)
            => EncryptedAudit.WatchAsync("Projects", "UpdateProgress", "Project", () => UpdateProgressCoreAsync(projectId, progressPercent), projectId.ToString());

        private async Task<Project> UpdateProgressCoreAsync(int projectId, int progressPercent)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            if (progressPercent < 0 || progressPercent > 100)
                throw new InvalidOperationException(InvalidProgressMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);

            var project = await db.Projects.FirstOrDefaultAsync(item => item.Id == projectId)
                ?? throw new InvalidOperationException(MissingProjectMessage);
            if (project.Status == ProjectStatuses.Cancelled)
                throw new InvalidOperationException(CancelledProgressMessage);

            project.ProgressPercent = progressPercent;
            StampUpdated(project);
            await db.SaveChangesAsync();
            return project;
        }

        public async Task<ProjectMember> AssignMemberAsync(
            int projectId,
            Guid employeeId,
            string roleTitle,
            int allocationPercent,
            string? notes = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var role = NormalizeRequired(roleTitle, MissingRoleTitleMessage);
            if (allocationPercent < 1 || allocationPercent > 100)
                throw new InvalidOperationException(InvalidAllocationMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);

            var project = await db.Projects.FirstOrDefaultAsync(item => item.Id == projectId)
                ?? throw new InvalidOperationException(MissingProjectMessage);
            if (ProjectStatuses.IsTerminal(project.Status))
                throw new InvalidOperationException(ClosedProjectMemberMessage);

            await EnsureActiveEmployeeAsync(db, employeeId);
            await EnsureNoActiveDuplicateAsync(db, projectId, employeeId, role, excludeMemberId: null);

            var member = new ProjectMember
            {
                ProjectId = projectId,
                EmployeeId = employeeId,
                RoleTitle = role,
                AllocationPercent = allocationPercent,
                JoinedAt = DateTime.UtcNow,
                LeftAt = null,
                IsActive = true,
                Notes = NormalizeOptional(notes)
            };
            db.ProjectMembers.Add(member);
            await db.SaveChangesAsync();
            return member;
        }

        public async Task<ProjectMember> UpdateMemberAsync(
            int memberId,
            string roleTitle,
            int allocationPercent,
            string? notes = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var role = NormalizeRequired(roleTitle, MissingRoleTitleMessage);
            if (allocationPercent < 1 || allocationPercent > 100)
                throw new InvalidOperationException(InvalidAllocationMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);

            var member = await db.ProjectMembers.FirstOrDefaultAsync(item => item.Id == memberId)
                ?? throw new InvalidOperationException(MissingMemberMessage);

            if (member.IsActive)
                await EnsureNoActiveDuplicateAsync(db, member.ProjectId, member.EmployeeId, role, member.Id);

            member.RoleTitle = role;
            member.AllocationPercent = allocationPercent;
            member.Notes = NormalizeOptional(notes);
            await db.SaveChangesAsync();
            return member;
        }

        public async Task RemoveMemberAsync(int memberId)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);

            var member = await db.ProjectMembers.FirstOrDefaultAsync(item => item.Id == memberId)
                ?? throw new InvalidOperationException(MissingMemberMessage);
            if (!member.IsActive)
                return;

            member.IsActive = false;
            member.LeftAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        public async Task<List<ProjectMember>> ListMembersAsync(int projectId, bool includeInactive = false)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (!await db.Projects.AsNoTracking().AnyAsync(item => item.Id == projectId))
                throw new InvalidOperationException(MissingProjectMessage);

            var query = db.ProjectMembers.AsNoTracking().Where(item => item.ProjectId == projectId);
            if (!includeInactive)
                query = query.Where(item => item.IsActive);

            return await query
                .OrderBy(item => item.RoleTitle)
                .ThenBy(item => item.EmployeeId)
                .ThenBy(item => item.Id)
                .ToListAsync();
        }

        public async Task<List<ProjectMember>> GetEmployeeProjectsAsync(Guid employeeId, bool includeInactive = false)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var query = db.ProjectMembers.AsNoTracking()
                .Include(item => item.Project)
                .Where(item => item.EmployeeId == employeeId);
            if (!includeInactive)
                query = query.Where(item => item.IsActive);

            return await query
                .OrderBy(item => item.Project.Code)
                .ThenBy(item => item.RoleTitle)
                .ThenBy(item => item.Id)
                .ToListAsync();
        }

        public async Task SetRoleRequirementsAsync(
            int projectId,
            string roleTitle,
            IReadOnlyList<ProjectRoleRequirement> requirements)
        {
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);
            var role = NormalizeRequired(roleTitle, MissingRoleTitleMessage);
            if (requirements == null)
                throw new ArgumentNullException(nameof(requirements), MissingRequirementsMessage);

            var prepared = new List<ProjectRoleRequirement>(requirements.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var requirement in requirements)
            {
                if (requirement == null)
                    throw new InvalidOperationException(MissingRequirementsMessage);
                var competency = NormalizeRequired(requirement.CompetencyCode, MissingCompetencyMessage);
                if (!seen.Add(competency))
                    throw new InvalidOperationException(DuplicateCompetencyMessage);
                if (requirement.MinimumScore < 0 || requirement.MinimumScore > 100)
                    throw new InvalidOperationException(InvalidMinimumScoreMessage);
                if (requirement.Weight <= 0)
                    throw new InvalidOperationException(InvalidWeightMessage);

                prepared.Add(new ProjectRoleRequirement
                {
                    ProjectId = projectId,
                    RoleTitle = role,
                    CompetencyCode = competency,
                    MinimumScore = requirement.MinimumScore,
                    Weight = requirement.Weight,
                    IsMandatory = requirement.IsMandatory
                });
            }

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.ProjectsWrite);

            if (!await db.Projects.AnyAsync(item => item.Id == projectId))
                throw new InvalidOperationException(MissingProjectMessage);

            await using var transaction = await db.Database.BeginTransactionAsync();
            var existing = await db.ProjectRoleRequirements
                .Where(item => item.ProjectId == projectId)
                .ToListAsync();
            var roleKey = role.ToUpperInvariant();
            var current = existing
                .Where(item => item.RoleTitle.ToUpperInvariant() == roleKey)
                .ToList();
            db.ProjectRoleRequirements.RemoveRange(current);
            db.ProjectRoleRequirements.AddRange(prepared);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        public async Task<List<ProjectRoleRequirement>> ListRoleRequirementsAsync(int projectId, string? roleTitle = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (!await db.Projects.AsNoTracking().AnyAsync(item => item.Id == projectId))
                throw new InvalidOperationException(MissingProjectMessage);

            var query = db.ProjectRoleRequirements.AsNoTracking().Where(item => item.ProjectId == projectId);
            var rows = await query.ToListAsync();
            if (!string.IsNullOrWhiteSpace(roleTitle))
            {
                var roleKey = roleTitle.Trim().ToUpperInvariant();
                rows = rows.Where(item => item.RoleTitle.ToUpperInvariant() == roleKey).ToList();
            }

            return rows
                .OrderBy(item => item.RoleTitle, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.CompetencyCode, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id)
                .ToList();
        }

        public async Task<List<DepartmentProjectSummary>> GetDepartmentProjectSummaryAsync(short? departmentId = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var query = db.Projects.AsNoTracking().AsQueryable();
            if (departmentId is short deptId)
                query = query.Where(item => item.DepartmentId == deptId);

            var rows = await query
                .Select(item => new { item.DepartmentId, item.Status, item.ProgressPercent })
                .ToListAsync();

            return rows
                .GroupBy(item => item.DepartmentId)
                .OrderBy(group => group.Key.HasValue ? 0 : 1)
                .ThenBy(group => group.Key)
                .Select(group => new DepartmentProjectSummary
                {
                    DepartmentId = group.Key,
                    Planned = group.Count(item => item.Status == ProjectStatuses.Planned),
                    Active = group.Count(item => item.Status == ProjectStatuses.Active),
                    OnHold = group.Count(item => item.Status == ProjectStatuses.OnHold),
                    Completed = group.Count(item => item.Status == ProjectStatuses.Completed),
                    Cancelled = group.Count(item => item.Status == ProjectStatuses.Cancelled),
                    Total = group.Count(),
                    AverageProgress = group.Average(item => item.ProgressPercent)
                })
                .ToList();
        }

        private static IQueryable<Project> QueryProjects(PersonnelDbContext db)
            => db.Projects.AsNoTracking()
                .Include(item => item.Department)
                .Include(item => item.ManagerEmployee)
                .Include(item => item.Members)
                .Include(item => item.RoleRequirements);

        private static Project NormalizeProject(Project project)
        {
            var status = string.IsNullOrWhiteSpace(project.Status)
                ? ProjectStatuses.Planned
                : project.Status.Trim();
            return new Project
            {
                Id = project.Id,
                Code = NormalizeRequired(project.Code, MissingCodeMessage),
                Title = NormalizeRequired(project.Title, MissingTitleMessage),
                Description = NormalizeOptional(project.Description),
                DepartmentId = project.DepartmentId,
                ManagerEmployeeId = project.ManagerEmployeeId,
                Status = status,
                ProgressPercent = project.ProgressPercent,
                StartDate = NormalizeDate(project.StartDate),
                PlannedEndDate = NormalizeDate(project.PlannedEndDate),
                ActualEndDate = NormalizeDate(project.ActualEndDate)
            };
        }

        private static void ValidateProjectFields(Project project)
        {
            if (!ProjectStatuses.IsDefined(project.Status))
                throw new InvalidOperationException(InvalidStatusMessage);
            if (project.ProgressPercent < 0 || project.ProgressPercent > 100)
                throw new InvalidOperationException(InvalidProgressMessage);
            ValidateDates(project.StartDate, project.PlannedEndDate, project.ActualEndDate);
        }

        private static void ValidateDates(DateTime? start, DateTime? plannedEnd, DateTime? actualEnd)
        {
            if (start is DateTime startDate && plannedEnd is DateTime planned && planned < startDate)
                throw new InvalidOperationException(InvalidDateRangeMessage);
            if (start is DateTime startValue && actualEnd is DateTime actual && actual < startValue)
                throw new InvalidOperationException(InvalidDateRangeMessage);
        }

        private static void EnsureTransition(string current, string next)
        {
            if (string.Equals(current, next, StringComparison.Ordinal))
                return;

            var allowed = current switch
            {
                ProjectStatuses.Planned => next is ProjectStatuses.Active or ProjectStatuses.OnHold or ProjectStatuses.Cancelled,
                ProjectStatuses.Active => next is ProjectStatuses.OnHold or ProjectStatuses.Completed or ProjectStatuses.Cancelled,
                ProjectStatuses.OnHold => next is ProjectStatuses.Active or ProjectStatuses.Completed or ProjectStatuses.Cancelled,
                _ => false
            };
            if (!allowed)
                throw new InvalidOperationException(InvalidTransitionMessage);
        }

        private static async Task EnsureUniqueCodeAsync(PersonnelDbContext db, string code, int? excludeId)
        {
            var key = code.ToUpperInvariant();
            var query = db.Projects.AsNoTracking().Where(item => item.Code.ToUpper() == key);
            if (excludeId is int id)
                query = query.Where(item => item.Id != id);
            if (await query.AnyAsync())
                throw new InvalidOperationException(DuplicateCodeMessage);
        }

        private static async Task EnsureDepartmentAsync(PersonnelDbContext db, short? departmentId)
        {
            if (departmentId is not short id)
                return;
            if (!await db.Departments.AsNoTracking().AnyAsync(item => item.DepartmentId == id))
                throw new InvalidOperationException(MissingDepartmentMessage);
        }

        private static async Task EnsureManagerAsync(PersonnelDbContext db, Guid? managerEmployeeId)
        {
            if (managerEmployeeId is not Guid id)
                return;
            await EnsureActiveEmployeeAsync(db, id);
        }

        private static async Task EnsureActiveEmployeeAsync(PersonnelDbContext db, Guid employeeId)
        {
            if (!await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted))
                throw new InvalidOperationException(MissingEmployeeMessage);
        }

        private static async Task EnsureNoActiveDuplicateAsync(
            PersonnelDbContext db,
            int projectId,
            Guid employeeId,
            string roleTitle,
            int? excludeMemberId)
        {
            var roleKey = roleTitle.ToUpperInvariant();
            var query = db.ProjectMembers.AsNoTracking()
                .Where(item => item.ProjectId == projectId && item.EmployeeId == employeeId && item.IsActive)
                .Where(item => item.RoleTitle.ToUpper() == roleKey);
            if (excludeMemberId is int id)
                query = query.Where(item => item.Id != id);
            if (await query.AnyAsync())
                throw new InvalidOperationException(DuplicateMemberMessage);
        }

        private static void StampUpdated(Project project)
        {
            project.UpdatedAt = DateTime.UtcNow;
            project.UpdatedBy = AuthSession.ActorName;
        }

        private static string NormalizeRequired(string? value, string message)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(message);
            return value.Trim();
        }

        private static string? NormalizeOptional(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static DateTime? NormalizeDate(DateTime? value)
            => value?.Date;
    }
}
