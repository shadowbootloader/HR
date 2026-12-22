using System;
using System.Collections.Generic;

namespace HR.Data.Entities
{
    /// <summary>
    /// وضعیت پروژه. مقدار در پایگاه به‌صورت رشته ذخیره می‌شود تا با SQL Server و SQLite یکی بماند.
    /// </summary>
    public static class ProjectStatuses
    {
        public const string Planned = "Planned";
        public const string Active = "Active";
        public const string OnHold = "OnHold";
        public const string Completed = "Completed";
        public const string Cancelled = "Cancelled";

        public static readonly string[] All =
        {
            Planned,
            Active,
            OnHold,
            Completed,
            Cancelled
        };

        public static bool IsDefined(string? status)
            => status is Planned or Active or OnHold or Completed or Cancelled;

        public static bool IsTerminal(string status)
            => status is Completed or Cancelled;
    }

    public class Project
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public short? DepartmentId { get; set; }
        public Guid? ManagerEmployeeId { get; set; }
        public string Status { get; set; } = ProjectStatuses.Planned;
        public int ProgressPercent { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? PlannedEndDate { get; set; }
        public DateTime? ActualEndDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        public Department? Department { get; set; }
        public Employee? ManagerEmployee { get; set; }
        public ICollection<ProjectMember> Members { get; set; } = new List<ProjectMember>();
        public ICollection<ProjectRoleRequirement> RoleRequirements { get; set; } = new List<ProjectRoleRequirement>();
    }

    public class ProjectMember
    {
        public int Id { get; set; }
        public int ProjectId { get; set; }
        public Guid EmployeeId { get; set; }
        public string RoleTitle { get; set; } = string.Empty;
        public int AllocationPercent { get; set; }
        public DateTime JoinedAt { get; set; }
        public DateTime? LeftAt { get; set; }
        public bool IsActive { get; set; } = true;
        public string? Notes { get; set; }

        public Project Project { get; set; } = null!;
        public Employee Employee { get; set; } = null!;
    }

    public class ProjectRoleRequirement
    {
        public int Id { get; set; }
        public int ProjectId { get; set; }
        public string RoleTitle { get; set; } = string.Empty;
        public string CompetencyCode { get; set; } = string.Empty;
        public int MinimumScore { get; set; }
        public decimal Weight { get; set; }
        public bool IsMandatory { get; set; }

        public Project Project { get; set; } = null!;
    }
}
