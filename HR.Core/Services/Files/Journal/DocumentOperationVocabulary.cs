namespace HR.Services.Files;

/// <summary>Stored values checked by the Phase 1 constraints. No other table names are introduced.</summary>
internal static class DocumentOperationKind
{
    public const string Promote = "Promote";
    public const string PhysicalDelete = "PhysicalDelete";
}

internal static class DocumentOperationState
{
    public const string AwaitingPromotion = "AwaitingPromotion";
    public const string Promoted = "Promoted";
    public const string ReferenceSwitched = "ReferenceSwitched";
    public const string DeletionCommitted = "DeletionCommitted";
    public const string Completed = "Completed";
    public const string NeedsManualAttention = "NeedsManualAttention";

    public static bool ReferenceIsActive(string? state)
        => state is ReferenceSwitched or DeletionCommitted or Completed;
}

internal static class DocumentOperationOwnerKind
{
    public const string Employee = "Employee";
    public const string Department = "Department";
}

internal static class DocumentOperationAuditAction
{
    public const string EnteredNeedsManualAttention = "EnteredNeedsManualAttention";
}

internal static class JournalLeaseRules
{
    public const int AttemptBudget = 8;
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan RenewCadence = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan RenewWhenRemaining = TimeSpan.FromSeconds(60);

    public static bool Holds(string? leaseOwner, long leaseVersion, DateTime? leaseUntil, string owner, long version, DateTime utcNow)
        => string.Equals(leaseOwner, owner, StringComparison.Ordinal)
           && leaseVersion == version
           && leaseUntil.HasValue
           && leaseUntil.Value > utcNow;
}
