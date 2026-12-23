using HR.Data.Entities;

namespace HR.Services.Projects
{
    public sealed class EmployeeProjectMembershipInput
    {
        public int MembershipId { get; init; }
        public int ProjectId { get; init; }
        public string RoleTitle { get; init; } = string.Empty;
        public int AllocationPercent { get; init; }
        public DateTime JoinedAt { get; init; }
        public DateTime? LeftAt { get; init; }
        public bool IsActive { get; init; }
        public Project? Project { get; init; }
    }

    public sealed class EmployeeProjectRow
    {
        public int ProjectId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public int ProgressPercent { get; init; }
        public string RoleTitle { get; init; } = string.Empty;
        public int? AllocationPercent { get; init; }
        public DateTime? JoinedAt { get; init; }
        public DateTime? LeftAt { get; init; }
        public DateTime? StartDate { get; init; }
        public DateTime? PlannedEndDate { get; init; }
        public DateTime? ActualEndDate { get; init; }
        public bool IsActiveMembership { get; init; }
        public bool IsManager { get; init; }
        public bool IsFormerMember { get; init; }
        public string MembershipLabel { get; init; } = string.Empty;
        public string JoinedLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string LeftLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string StartDateLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string PlannedEndLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string ActualEndLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string AllocationLabel { get; init; } = ProjectUiLabels.Unassigned;
        public string ProgressLabel { get; init; } = string.Empty;
    }

    public sealed class EmployeeProjectsSnapshot
    {
        public Guid EmployeeId { get; init; }
        public IReadOnlyList<EmployeeProjectRow> Projects { get; init; } = Array.Empty<EmployeeProjectRow>();
        public bool CanOpenProject { get; init; }
    }

    /// <summary>
    /// فهرست پروژه‌های یک کارمند: عضویت جاری و گذشته، به‌علاوه پروژه‌هایی که مدیر است.
    /// پروژهٔ مشترک مدیر و عضو یک‌بار می‌آید. وضعیت و پیشرفت همان قرارداد صفحات پروژه است.
    /// </summary>
    public static class EmployeeProjectList
    {
        public const string ManagerRoleTitle = "مدیر پروژه";
        public const string CurrentMemberLabel = "عضو فعلی";
        public const string FormerMemberLabel = "عضو سابق";
        public const string ManagerOnlyLabel = "مدیر";
        public const string ManagerAndMemberLabel = "مدیر و عضو";

        public static IReadOnlyList<EmployeeProjectRow> Compose(
            Guid employeeId,
            IEnumerable<EmployeeProjectMembershipInput>? memberships,
            IEnumerable<Project>? managedProjects)
        {
            var rows = new List<EmployeeProjectRow>();
            var membershipList = (memberships ?? Array.Empty<EmployeeProjectMembershipInput>())
                .Where(item => item.Project != null)
                .ToList();
            var managed = (managedProjects ?? Array.Empty<Project>())
                .Where(item => item.ManagerEmployeeId == employeeId)
                .GroupBy(item => item.Id)
                .Select(group => group.First())
                .ToDictionary(item => item.Id);

            var membershipsByProject = membershipList
                .GroupBy(item => item.ProjectId)
                .ToDictionary(group => group.Key, group => group
                    .OrderByDescending(item => item.IsActive)
                    .ThenByDescending(item => item.JoinedAt)
                    .ThenByDescending(item => item.MembershipId)
                    .ToList());

            var projectIds = membershipsByProject.Keys.Union(managed.Keys).ToList();
            foreach (var projectId in projectIds)
            {
                membershipsByProject.TryGetValue(projectId, out var projectMemberships);
                managed.TryGetValue(projectId, out var managedProject);
                var isManager = managedProject != null;

                if (projectMemberships == null || projectMemberships.Count == 0)
                {
                    if (managedProject != null)
                        rows.Add(FromManager(managedProject));
                    continue;
                }

                var primary = projectMemberships[0];
                rows.Add(FromMembership(primary, isManager));
                foreach (var former in projectMemberships.Skip(1))
                    rows.Add(FromMembership(former, isManager: false));
            }

            return rows
                .OrderByDescending(item => item.IsActiveMembership || item.IsManager && !item.IsFormerMember)
                .ThenBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Title, StringComparer.CurrentCulture)
                .ThenByDescending(item => item.JoinedAt)
                .ToList();
        }

        public static EmployeeProjectMembershipInput FromMember(ProjectMember member)
            => new()
            {
                MembershipId = member.Id,
                ProjectId = member.ProjectId,
                RoleTitle = member.RoleTitle,
                AllocationPercent = member.AllocationPercent,
                JoinedAt = member.JoinedAt,
                LeftAt = member.LeftAt,
                IsActive = member.IsActive,
                Project = member.Project
            };

        private static EmployeeProjectRow FromMembership(EmployeeProjectMembershipInput membership, bool isManager)
        {
            var project = membership.Project!;
            var former = !membership.IsActive;
            var role = string.IsNullOrWhiteSpace(membership.RoleTitle)
                ? (isManager ? ManagerRoleTitle : ProjectUiLabels.Unassigned)
                : membership.RoleTitle.Trim();
            if (isManager && !string.Equals(role, ManagerRoleTitle, StringComparison.Ordinal))
                role += " · " + ManagerRoleTitle;

            return Build(
                project,
                role,
                membership.AllocationPercent,
                membership.JoinedAt,
                membership.LeftAt,
                membership.IsActive,
                isManager,
                former,
                isManager
                    ? (former ? ManagerRoleTitle + " · " + FormerMemberLabel : ManagerAndMemberLabel)
                    : (former ? FormerMemberLabel : CurrentMemberLabel));
        }

        private static EmployeeProjectRow FromManager(Project project)
            => Build(
                project,
                ManagerRoleTitle,
                allocation: null,
                joinedAt: null,
                leftAt: null,
                isActiveMembership: false,
                isManager: true,
                isFormerMember: false,
                ManagerOnlyLabel);

        private static EmployeeProjectRow Build(
            Project project,
            string roleTitle,
            int? allocation,
            DateTime? joinedAt,
            DateTime? leftAt,
            bool isActiveMembership,
            bool isManager,
            bool isFormerMember,
            string membershipLabel)
        {
            var progress = Math.Clamp(project.ProgressPercent, 0, 100);
            return new EmployeeProjectRow
            {
                ProjectId = project.Id,
                Code = project.Code,
                Title = project.Title,
                Status = project.Status,
                StatusLabel = ProjectUiLabels.Status(project.Status),
                ProgressPercent = progress,
                RoleTitle = roleTitle,
                AllocationPercent = allocation,
                JoinedAt = joinedAt,
                LeftAt = leftAt,
                StartDate = project.StartDate,
                PlannedEndDate = project.PlannedEndDate,
                ActualEndDate = project.ActualEndDate,
                IsActiveMembership = isActiveMembership,
                IsManager = isManager,
                IsFormerMember = isFormerMember,
                MembershipLabel = membershipLabel,
                JoinedLabel = ProjectUiLabels.FormatDate(joinedAt),
                LeftLabel = ProjectUiLabels.FormatDate(leftAt),
                StartDateLabel = ProjectUiLabels.FormatDate(project.StartDate),
                PlannedEndLabel = ProjectUiLabels.FormatDate(project.PlannedEndDate),
                ActualEndLabel = ProjectUiLabels.FormatDate(project.ActualEndDate),
                AllocationLabel = allocation == null ? ProjectUiLabels.Unassigned : allocation.Value + "٪",
                ProgressLabel = progress + "٪"
            };
        }
    }
}
