namespace HR.Services.Files;

/// <summary>
/// SQL Server fencing text. Renewal does not assign LeaseVersion.
/// Every state change matches the owner, the version, and an unexpired lease.
/// </summary>
internal static class JournalLeaseSql
{
    public const string Claim = """
        UPDATE DocumentOperationGroup
        SET LeaseOwner = {0},
            LeaseUntil = DATEADD(minute, 2, SYSUTCDATETIME()),
            LeaseVersion = LeaseVersion + 1
        WHERE GroupId = {1}
          AND [Open] = 1
          AND RowVersion = {2}
          AND (LeaseUntil IS NULL OR LeaseOwner IS NULL OR LeaseUntil <= SYSUTCDATETIME())
        """;

    public const string Renew = """
        UPDATE DocumentOperationGroup
        SET LeaseUntil = DATEADD(minute, 2, SYSUTCDATETIME())
        WHERE GroupId = {0}
          AND LeaseOwner = {1}
          AND LeaseVersion = {2}
          AND LeaseUntil > SYSUTCDATETIME()
        """;

    public const string ItemUpdate = """
        UPDATE i
        SET i.State = {0},
            i.AttemptCount = {1},
            i.LastError = {2},
            i.FinalRelativePath = {3},
            i.PendingDeletePath = {4}
        FROM DocumentOperationItem AS i
        INNER JOIN DocumentOperationGroup AS g ON g.GroupId = i.GroupId
        WHERE i.ItemId = {5}
          AND g.LeaseOwner = {6}
          AND g.LeaseVersion = {7}
          AND g.LeaseUntil > SYSUTCDATETIME()
        """;

    public const string CloseGroup = """
        UPDATE g
        SET g.[Open] = 0
        FROM DocumentOperationGroup AS g
        WHERE g.GroupId = {0}
          AND g.LeaseOwner = {1}
          AND g.LeaseVersion = {2}
          AND g.LeaseUntil > SYSUTCDATETIME()
          AND NOT EXISTS (
              SELECT 1 FROM DocumentOperationItem AS i
              WHERE i.GroupId = g.GroupId AND i.State <> N'Completed')
        """;

    public static string RenewSetClause()
    {
        var setAt = Renew.IndexOf("SET", StringComparison.Ordinal);
        var whereAt = Renew.IndexOf("WHERE", StringComparison.Ordinal);
        return Renew[setAt..whereAt];
    }
}
