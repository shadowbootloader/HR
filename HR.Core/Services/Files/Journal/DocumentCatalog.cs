using HR.Data.Entities;

namespace HR.Services.Files;

/// <summary>
/// Reference-transaction catalog rules. A live Document row is never retargeted onto a new path.
/// A new path gets a new row when no live row already stores it. The old row is marked deleted
/// only when no live reference still stores the old path.
/// </summary>
internal static class DocumentCatalog
{
    internal readonly record struct Plan(Document? Insert, IReadOnlyList<Document> Retire);

    public static bool SamePath(string? left, string? right)
        => !string.IsNullOrWhiteSpace(left)
           && !string.IsNullOrWhiteSpace(right)
           && string.Equals(JournalPaths.Normalize(left), JournalPaths.Normalize(right), StringComparison.OrdinalIgnoreCase);

    public static bool AnyReference(string path, IEnumerable<string?> references)
        => references.Any(candidate => SamePath(candidate, path));

    public static Plan Build(
        IEnumerable<Document> documents,
        ReferenceCommit commit,
        string canonical,
        bool pendingStillReferenced,
        byte? documentTypeId,
        DateTime createdAt,
        string? createdBy)
    {
        var rows = documents as IList<Document> ?? documents.ToList();
        Document? insert = null;
        var liveAtCanonical = rows.Any(document => !document.IsDeleted && SamePath(document.StoredRelativePath, canonical));
        if (!liveAtCanonical)
        {
            if (documentTypeId == null)
                throw new InvalidOperationException("Document type is missing.");

            insert = new Document
            {
                DocumentId = Guid.NewGuid(),
                EmployeeId = commit.EmployeeId,
                DocumentTypeId = documentTypeId.Value,
                OriginalFileName = Trim(commit.OriginalFileName, 260),
                StoredRelativePath = canonical,
                ContentType = Trim(commit.ContentType, 127),
                SizeBytes = commit.SizeBytes,
                Sha256 = commit.ContentHash,
                CreatedAt = createdAt,
                CreatedBy = string.IsNullOrEmpty(createdBy) ? null : Trim(createdBy, 100),
                IsDeleted = false
            };
        }

        if (string.IsNullOrWhiteSpace(commit.PendingDeletePath))
            return new Plan(insert, Array.Empty<Document>());

        var previous = JournalPaths.Normalize(commit.PendingDeletePath);
        if (SamePath(previous, canonical) || pendingStillReferenced)
            return new Plan(insert, Array.Empty<Document>());

        var retire = rows
            .Where(document => !document.IsDeleted && SamePath(document.StoredRelativePath, previous))
            .ToList();
        return new Plan(insert, retire);
    }

    private static string Trim(string? value, int max)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        return value.Length <= max ? value : value[..max];
    }
}
