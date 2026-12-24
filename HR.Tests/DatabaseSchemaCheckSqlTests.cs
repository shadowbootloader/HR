using HR.Data;
using HR.Services.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Live SQL Server schema-check coverage on the existing disposable-database fixture.
/// Skipped when HR_TEST_SQL is unset. These tests are not run in the offline suite.
/// </summary>
[Collection("DatabaseSchemaCheckSql")]
public class DatabaseSchemaCheckSqlTests
{
    private readonly IsolatedLeaveSqlDatabase _sql;

    public DatabaseSchemaCheckSqlTests(IsolatedLeaveSqlDatabase sql) => _sql = sql;

    [SkippableFact]
    public async Task FreshInstall_IsUpToDate()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL schema check is skipped.");
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server is not available.");
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(_sql.ConnectionString);
        Assert.DoesNotContain("Personnel", _sql.ConnectionString, StringComparison.OrdinalIgnoreCase);

        var result = await CheckAsync(_sql.ConnectionString);
        Assert.Equal(DatabaseSchemaCheckStatus.UpToDate, result.Status);
    }

    [SkippableFact]
    public async Task DroppedColumnAndDroppedTable_AreOutdated()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL schema check is skipped.");
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server is not available.");
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(_sql.ConnectionString);

        await ExecuteAsync(_sql.ConnectionString, "ALTER TABLE [dbo].[AssessmentEvidence] DROP CONSTRAINT [CK_AssessmentEvidence_ContentVersion];");
        await ExecuteAsync(_sql.ConnectionString, "ALTER TABLE [dbo].[AssessmentEvidence] DROP CONSTRAINT [DF_AssessmentEvidence_ContentVersion];");
        await ExecuteAsync(_sql.ConnectionString, "ALTER TABLE [dbo].[AssessmentEvidence] DROP COLUMN [ContentVersion];");
        await ExecuteAsync(_sql.ConnectionString, "DROP TABLE [dbo].[AssessmentQualityFlag];");

        var result = await CheckAsync(_sql.ConnectionString);
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.Contains(result.ConfirmedMissing, name =>
            name.Contains("ContentVersion", StringComparison.OrdinalIgnoreCase)
            || name.Contains("AssessmentQualityFlag", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact]
    public async Task RestrictedSelectUser_IsNotOutdated()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL schema check is skipped.");
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server is not available.");
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(_sql.ConnectionString);

        const string login = "hr_schema_limited";
        const string password = "Schema-Limited-9x!";
        var master = new SqlConnectionStringBuilder(_sql.ConnectionString) { InitialCatalog = "master" };
        try
        {
            await ExecuteOnMasterAsync(master.ConnectionString,
                "IF SUSER_ID(N'" + login + "') IS NULL CREATE LOGIN [" + login + "] WITH PASSWORD = N'" + password + "', CHECK_POLICY = OFF;");
            await ExecuteAsync(_sql.ConnectionString, "CREATE USER [" + login + "] FOR LOGIN [" + login + "];");
        }
        catch (SqlException)
        {
            Skip.If(true, "Restricted SQL login could not be created.");
        }

        await ExecuteAsync(_sql.ConnectionString, "GRANT SELECT ON [dbo].[AppUser] TO [" + login + "];");
        var limited = new SqlConnectionStringBuilder(_sql.ConnectionString)
        {
            IntegratedSecurity = false,
            UserID = login,
            Password = password
        };

        try
        {
            var result = await CheckAsync(limited.ConnectionString);
            Assert.NotEqual(DatabaseSchemaCheckStatus.Outdated, result.Status);
        }
        finally
        {
            try { await ExecuteAsync(_sql.ConnectionString, "DROP USER [" + login + "];"); } catch (SqlException) { }
            try { await ExecuteOnMasterAsync(master.ConnectionString, "DROP LOGIN [" + login + "];"); } catch (SqlException) { }
        }
    }

    private static async Task<DatabaseSchemaCheckResult> CheckAsync(string connectionString)
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(connectionString, sql => sql.UseHierarchyId())
            .Options;
        await using var db = new PersonnelDbContext(options);
        var expected = DatabaseSchemaChecker.ReadMappedSchema(db.Model);
        var checker = new DatabaseSchemaChecker(expected, new SqlServerDatabaseSchemaReader(connectionString));
        return await checker.CheckAsync();
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        IsolatedLeaveSqlDatabase.AssertOpenThrowawayCatalog(connection.Database, connection.Database);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteOnMasterAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        Assert.Equal("master", connection.Database, StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition("DatabaseSchemaCheckSql", DisableParallelization = true)]
public sealed class DatabaseSchemaCheckSqlCollection : ICollectionFixture<IsolatedLeaveSqlDatabase>;
