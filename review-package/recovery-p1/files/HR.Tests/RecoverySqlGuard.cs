using Microsoft.Data.SqlClient;

namespace HR.Tests;

/// <summary>
/// Isolated recovery migrations must name a database other than Personnel.
/// </summary>
public static class RecoverySqlGuard
{
    public const string EnvironmentVariable = "HR_TEST_SQL_RECOVERY";

    public static void EnsureIsolated(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY is empty.");

        var builder = new SqlConnectionStringBuilder(connectionString);
        var name = builder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(name)
            || name.Equals("Personnel", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "HR_TEST_SQL_RECOVERY must name a database other than Personnel.");
        }
    }
}
