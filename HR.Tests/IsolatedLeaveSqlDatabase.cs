using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using HR.Data;

namespace HR.Tests;

/// <summary>
/// Opt-in SQL Server helper for leave concurrency tests. Creates a unique
/// database and never opens, creates, or drops <c>Personnel</c> or <c>HRSmoke</c>.
/// Initialization is a no-op unless <c>HR_TEST_SQL</c> is set.
/// </summary>
public sealed class IsolatedLeaveSqlDatabase : IAsyncLifetime
{
    public const string NamePrefix = "HRLeaveConc_";

    private static readonly Regex SafeName = new(
        "^HRLeaveConc_[0-9a-f]{32}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public bool IsAvailable { get; private set; }
    public string? SkipReason { get; private set; }
    public string DatabaseName { get; private set; } = string.Empty;
    public string ConnectionString { get; private set; } = string.Empty;

    public static string CreateUniqueDatabaseName()
        => NamePrefix + Guid.NewGuid().ToString("N");

    public static void EnsureSafeDatabaseName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)
            || name.Equals("Personnel", StringComparison.OrdinalIgnoreCase)
            || name.Equals("HRSmoke", StringComparison.OrdinalIgnoreCase)
            || !SafeName.IsMatch(name))
        {
            throw new InvalidOperationException(
                "Isolated leave SQL tests refuse Personnel, HRSmoke, and any non-unique database name.");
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

            var options = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(databaseBuilder.ConnectionString, sql => sql.UseHierarchyId())
                .Options;
            await using (var db = new PersonnelDbContext(options))
                await db.Database.EnsureCreatedAsync();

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

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition("LeaveConcurrencySql")]
public sealed class LeaveConcurrencySqlCollection : ICollectionFixture<IsolatedLeaveSqlDatabase>;
