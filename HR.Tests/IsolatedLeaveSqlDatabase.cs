using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace HR.Tests;

/// <summary>
/// Opt-in SQL Server helper for leave concurrency tests. Creates a unique
/// database and never opens, creates, or drops <c>Personnel</c> or <c>HRSmoke</c>.
/// The LocalDB instance name may be <c>(localdb)\HRSmoke</c>; only the catalog is restricted.
/// Schema is applied from <c>DbScript.sql</c> against the throwaway catalog.
/// Initialization is a no-op unless <c>HR_TEST_SQL</c> is set.
/// </summary>
public sealed class IsolatedLeaveSqlDatabase : IAsyncLifetime
{
    public const string NamePrefix = "HRLeaveConc_";
    public const string DocumentedThrowawayPrefix = "HR_LEAVE_CONCURRENCY_";

    private static readonly Regex SafeName = new(
        "^HRLeaveConc_[0-9a-f]{32}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DocumentedThrowawayName = new(
        "^HR_LEAVE_CONCURRENCY_[A-Za-z0-9_]+$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> ForbiddenCatalogs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Personnel",
        "HRSmoke",
        "master",
        "model",
        "msdb",
        "tempdb"
    };

    public bool IsAvailable { get; private set; }
    public string? SkipReason { get; private set; }
    public string DatabaseName { get; private set; } = string.Empty;
    public string ConnectionString { get; private set; } = string.Empty;

    public static string CreateUniqueDatabaseName()
        => NamePrefix + Guid.NewGuid().ToString("N");

    public static void EnsureSafeDatabaseName(string? name)
    {
        var catalog = UnwrapCatalog(name);
        if (string.IsNullOrWhiteSpace(catalog)
            || IsForbiddenCatalog(catalog)
            || !SafeName.IsMatch(catalog))
        {
            throw new InvalidOperationException(
                "Isolated leave SQL tests refuse Personnel, HRSmoke, system catalogs, and any non-unique database name.");
        }
    }

    /// <summary>
    /// Fail-closed connection-string guard. Parses with <see cref="SqlConnectionStringBuilder"/>
    /// so <c>(localdb)\HRSmoke</c> is allowed as DataSource while Personnel, HRSmoke, empty,
    /// and system catalogs remain forbidden as InitialCatalog.
    /// </summary>
    public static void EnsureSafeConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Isolated leave SQL tests refuse an empty connection string.");
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Isolated leave SQL connection string is invalid.", ex);
        }

        if (!string.IsNullOrWhiteSpace(builder.AttachDBFilename))
        {
            throw new InvalidOperationException(
                "Isolated leave SQL tests refuse AttachDbFilename connection strings.");
        }

        EnsureSafeCatalog(builder.InitialCatalog);
    }

    public static void EnsureSafeCatalog(string? catalog)
    {
        var name = UnwrapCatalog(catalog);
        if (string.IsNullOrWhiteSpace(name)
            || IsForbiddenCatalog(name)
            || !IsDedicatedThrowawayCatalog(name))
        {
            throw new InvalidOperationException(
                "Isolated leave SQL tests refuse Personnel, HRSmoke, empty, default, and system catalogs; the InitialCatalog must use a dedicated unique throwaway prefix.");
        }
    }

    public static IReadOnlyList<string> PrepareExecutableSchemaBatches()
        => SqlFixtureSafety.LoadExecutableSchemaBatches();

    public static void AssertSchemaBatchIsSafe(string sql, string databaseName)
    {
        EnsureSafeDatabaseName(databaseName);
        SqlFixtureSafety.AssertSchemaSqlIsSafe(sql);
    }

    public static void AssertOpenThrowawayCatalog(string? openCatalog, string expectedDatabaseName)
    {
        EnsureSafeDatabaseName(expectedDatabaseName);
        EnsureSafeCatalog(openCatalog);
        if (!string.Equals(UnwrapCatalog(openCatalog), expectedDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Open SQL catalog does not match the isolated leave throwaway database.");
        }
    }

    public async Task InitializeAsync()
    {
        var configured = Environment.GetEnvironmentVariable("HR_TEST_SQL");
        if (string.IsNullOrWhiteSpace(configured))
        {
            IsAvailable = false;
            SkipReason = "متغیر HR_TEST_SQL تنظیم نشده؛ آزمون پایگاه رد می‌شود.";
            return;
        }

        var databaseName = CreateUniqueDatabaseName();
        EnsureSafeDatabaseName(databaseName);

        var masterBuilder = new SqlConnectionStringBuilder(configured)
        {
            InitialCatalog = "master"
        };

        try
        {
            await using (var connection = new SqlConnection(masterBuilder.ConnectionString))
            {
                await connection.OpenAsync();
                await ExecuteAsync(connection, "CREATE DATABASE [" + databaseName + "];");
            }

            var databaseBuilder = new SqlConnectionStringBuilder(configured)
            {
                InitialCatalog = databaseName,
                MultipleActiveResultSets = true
            };
            EnsureSafeDatabaseName(databaseBuilder.InitialCatalog);
            EnsureSafeConnectionString(databaseBuilder.ConnectionString);
            await ApplySchemaAsync(databaseBuilder.ConnectionString, databaseName);

            DatabaseName = databaseName;
            ConnectionString = databaseBuilder.ConnectionString;
            IsAvailable = true;
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            SkipReason = "پایگاه آزمون یکتای مرخصی ساخته نشد: " + ex.GetBaseException().Message;
            await TryDropAsync(configured, databaseName);
        }
    }

    public async Task DisposeAsync()
    {
        var configured = Environment.GetEnvironmentVariable("HR_TEST_SQL");
        if (string.IsNullOrWhiteSpace(configured) || string.IsNullOrWhiteSpace(DatabaseName))
            return;

        await TryDropAsync(configured, DatabaseName);
    }

    private static async Task TryDropAsync(string configured, string databaseName)
    {
        try
        {
            EnsureSafeDatabaseName(databaseName);
            var masterBuilder = new SqlConnectionStringBuilder(configured)
            {
                InitialCatalog = "master"
            };
            await using var connection = new SqlConnection(masterBuilder.ConnectionString);
            await connection.OpenAsync();
            await ExecuteAsync(connection, $@"
IF DB_ID(N'{databaseName}') IS NOT NULL
BEGIN
    ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [{databaseName}];
END");
        }
        catch
        {
            // Best-effort cleanup of the unique test database only.
        }
    }

    private static async Task ApplySchemaAsync(string connectionString, string databaseName)
    {
        EnsureSafeDatabaseName(databaseName);
        EnsureSafeConnectionString(connectionString);

        var batches = PrepareExecutableSchemaBatches();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        AssertOpenThrowawayCatalog(connection.Database, databaseName);

        foreach (var sql in batches)
        {
            AssertSchemaBatchIsSafe(sql, databaseName);
            await ExecuteOnThrowawayAsync(connection, databaseName, sql);
        }
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteOnThrowawayAsync(SqlConnection connection, string databaseName, string sql)
    {
        AssertOpenThrowawayCatalog(connection.Database, databaseName);
        await ExecuteAsync(connection, sql);
    }

    private static bool IsForbiddenCatalog(string catalog)
        => ForbiddenCatalogs.Contains(catalog);

    private static bool IsDedicatedThrowawayCatalog(string catalog)
        => SafeName.IsMatch(catalog) || DocumentedThrowawayName.IsMatch(catalog);

    private static string UnwrapCatalog(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var value = name.Trim();
        if (value.Length >= 2 && value[0] == '[' && value[^1] == ']')
            return value[1..^1].Replace("]]", "]", StringComparison.Ordinal);
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        return value;
    }
}

[CollectionDefinition("LeaveConcurrencySql", DisableParallelization = true)]
public sealed class LeaveConcurrencySqlCollection : ICollectionFixture<IsolatedLeaveSqlDatabase>;
