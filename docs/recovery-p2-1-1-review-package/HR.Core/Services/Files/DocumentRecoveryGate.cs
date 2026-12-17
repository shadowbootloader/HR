namespace HR.Services.Files;

/// <summary>
/// Decides whether one owner may use today's file path, the journal, or neither.
/// The open-group fact is for this owner only. Another owner's open group is ignored.
/// Anything that is not an exact schema-1 decision fails closed as <see cref="DocumentRecoveryDecision.Refuse"/>.
/// </summary>
public static class DocumentRecoveryGate
{
    public const int SupportedSchemaVersion = 1;
    public const string EmployeeOwnerKind = "Employee";
    public const string DepartmentOwnerKind = "Department";

    public static DocumentRecoveryDecision Decide(
        int? schemaVersion,
        bool? featureEnabled,
        string? ownerKind,
        string? ownerId,
        IReadOnlyCollection<DocumentRecoveryOwner>? ownersWithOpenGroups)
    {
        if (schemaVersion != SupportedSchemaVersion)
            return DocumentRecoveryDecision.Refuse;

        if (!TryCanonicalOwner(ownerKind, ownerId, out var owner))
            return DocumentRecoveryDecision.Refuse;

        if (ownersWithOpenGroups == null)
            return DocumentRecoveryDecision.Refuse;

        if (OwnerIsOpen(owner, ownersWithOpenGroups))
            return DocumentRecoveryDecision.Drain;

        if (featureEnabled == true)
            return DocumentRecoveryDecision.Journal;

        if (featureEnabled == false)
            return DocumentRecoveryDecision.Legacy;

        return DocumentRecoveryDecision.Refuse;
    }

    private static bool OwnerIsOpen(
        DocumentRecoveryOwner owner,
        IReadOnlyCollection<DocumentRecoveryOwner> ownersWithOpenGroups)
    {
        foreach (var open in ownersWithOpenGroups)
        {
            if (!TryCanonicalOwner(open.Kind, open.Id, out var canonical))
                continue;
            if (canonical.Kind == owner.Kind && canonical.Id == owner.Id)
                return true;
        }

        return false;
    }

    private static bool TryCanonicalOwner(string? kind, string? id, out DocumentRecoveryOwner owner)
    {
        owner = default;
        if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(id))
            return false;

        var canonicalKind = kind.Trim();
        var canonicalId = id.Trim();
        if (canonicalKind != EmployeeOwnerKind && canonicalKind != DepartmentOwnerKind)
            return false;
        if (canonicalId.Length == 0)
            return false;

        owner = new DocumentRecoveryOwner(canonicalKind, canonicalId);
        return true;
    }
}

public enum DocumentRecoveryDecision
{
    Refuse = 0,
    Drain = 1,
    Journal = 2,
    Legacy = 3
}

public readonly record struct DocumentRecoveryOwner(string Kind, string Id);
