using Microsoft.Data.SqlClient;

namespace HR.Services.Files;

internal enum JournalUniqueConflictKind
{
    IdempotencyKey = 1,
    OpenOwner = 2
}

/// <summary>
/// Classifies SQL Server unique-index failures for the two journal indexes.
/// 2601 is a unique index violation. 2627 is a unique constraint violation.
/// The index name in the message decides which race lost.
/// </summary>
internal static class JournalUniqueConflict
{
    internal const string IdempotencyIndex = "IX_DocumentOperationGroup_IdempotencyKey";
    internal const string OpenOwnerIndex = "UX_DocumentOperationGroup_Owner_Open";

    internal static bool TryClassify(Exception exception, out JournalUniqueConflictKind kind)
    {
        kind = default;
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is not SqlException sql)
                continue;
            if (sql.Number != 2601 && sql.Number != 2627)
                continue;
            if (sql.Message.Contains(IdempotencyIndex, StringComparison.Ordinal))
            {
                kind = JournalUniqueConflictKind.IdempotencyKey;
                return true;
            }
            if (sql.Message.Contains(OpenOwnerIndex, StringComparison.Ordinal))
            {
                kind = JournalUniqueConflictKind.OpenOwner;
                return true;
            }
        }
        return false;
    }
}
