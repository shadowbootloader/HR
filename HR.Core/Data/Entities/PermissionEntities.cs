using System;

namespace HR.Data.Entities
{
    public static class PermissionOverrideEffects
    {
        public const string Inherit = "Inherit";
        public const string Allow = "Allow";
        public const string Deny = "Deny";
    }

    public static class PermissionAuditTargets
    {
        public const string Role = "Role";
        public const string User = "User";
    }

    public class RolePermissionRule
    {
        public Guid Id { get; set; }
        public string RoleName { get; set; } = string.Empty;
        public string PermissionKey { get; set; } = string.Empty;
        public bool IsGranted { get; set; }
        public DateTime UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
    }

    public class UserPermissionOverride
    {
        public Guid Id { get; set; }
        public Guid AppUserId { get; set; }
        public string PermissionKey { get; set; } = string.Empty;
        public string Effect { get; set; } = PermissionOverrideEffects.Inherit;
        public DateTime UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        public AppUser? User { get; set; }
    }

    public class PermissionAuditLog
    {
        public Guid Id { get; set; }
        public Guid? ActorUserId { get; set; }
        public string ActorName { get; set; } = string.Empty;
        public string TargetKind { get; set; } = string.Empty;
        public string TargetKey { get; set; } = string.Empty;
        public string PermissionKey { get; set; } = string.Empty;
        public string OldValue { get; set; } = string.Empty;
        public string NewValue { get; set; } = string.Empty;
        public DateTime OccurredAt { get; set; }
    }
}
