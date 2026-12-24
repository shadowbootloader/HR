using HR.Data;
using HR.Services.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Live SQL Server schema-check coverage on the existing disposable-database fixture.
/// Skipped when HR_TEST_SQL is unset. These tests are not run in the offline suite.
/// Destructive cases use their own throwaway catalog so they cannot affect the others.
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
    public async Task EmptyDatabase_IsEmpty()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL schema check is skipped.");

        var empty = await CreateEmptyDatabaseAsync();
        try
        {
            IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(empty.ConnectionString);
            Assert.DoesNotContain("Personnel", empty.ConnectionString, StringComparison.OrdinalIgnoreCase);

            var result = await CheckAsync(empty.ConnectionString);
            Assert.Equal(DatabaseSchemaCheckStatus.Empty, result.Status);
        }
        finally
        {
            await DropThrowawayDatabaseAsync(empty.DatabaseName);
        }
    }

    [SkippableFact]
    public async Task DroppedColumn_IsOutdated()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL schema check is skipped.");

        var sql = await OpenOwnDatabaseAsync();
        try
        {
            IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(sql.ConnectionString);
            Assert.DoesNotContain("Personnel", sql.ConnectionString, StringComparison.OrdinalIgnoreCase);

            var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
            Assert.Contains("CONSTRAINT [CK_AssessmentEvidence_ContentVersion]", script, StringComparison.Ordinal);
            Assert.Contains("CONSTRAINT [DF_AssessmentEvidence_ContentVersion]", script, StringComparison.Ordinal);

            await ExecuteAsync(sql.ConnectionString, """
                IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_AssessmentEvidence_ContentVersion' AND parent_object_id = OBJECT_ID(N'dbo.AssessmentEvidence'))
                    ALTER TABLE [dbo].[AssessmentEvidence] DROP CONSTRAINT [CK_AssessmentEvidence_ContentVersion];
                """);

            var defaultName = await ReadDefaultConstraintNameAsync(sql.ConnectionString, "AssessmentEvidence", "ContentVersion");
            if (!string.IsNullOrWhiteSpace(defaultName))
            {
                await ExecuteAsync(
                    sql.ConnectionString,
                    "ALTER TABLE [dbo].[AssessmentEvidence] DROP CONSTRAINT [" + defaultName.Replace("]", "]]", StringComparison.Ordinal) + "];");
            }

            await ExecuteAsync(sql.ConnectionString, "ALTER TABLE [dbo].[AssessmentEvidence] DROP COLUMN [ContentVersion];");

            var result = await CheckAsync(sql.ConnectionString);
            Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
            Assert.Contains(result.ConfirmedMissing, name =>
                name.Equals("dbo.AssessmentEvidence.ContentVersion", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await sql.DisposeAsync();
        }
    }

    [SkippableFact]
    public async Task DroppedTable_IsOutdated()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL schema check is skipped.");

        var sql = await OpenOwnDatabaseAsync();
        try
        {
            IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(sql.ConnectionString);
            Assert.DoesNotContain("Personnel", sql.ConnectionString, StringComparison.OrdinalIgnoreCase);

            await ExecuteAsync(sql.ConnectionString, "DROP TABLE [dbo].[AssessmentQualityFlag];");

            var result = await CheckAsync(sql.ConnectionString);
            Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
            Assert.Contains(result.ConfirmedMissing, name =>
                name.Equals("dbo.AssessmentQualityFlag", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await sql.DisposeAsync();
        }
    }

    [SkippableFact]
    public async Task RestrictedSelectUser_IsNotOutdated()
    {
        Skip.If(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HR_TEST_SQL")),
            "HR_TEST_SQL is unset; SQL schema check is skipped.");
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server is not available.");
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(_sql.ConnectionString);
        Assert.DoesNotContain("Personnel", _sql.ConnectionString, StringComparison.OrdinalIgnoreCase);

        var login = "hrsc" + Guid.NewGuid().ToString("N");
        var password = "Sc-" + Guid.NewGuid().ToString("N") + "!aA1";
        var master = new SqlConnectionStringBuilder(_sql.ConnectionString) { InitialCatalog = "master" };
        var loginCreated = false;
        var userCreated = false;
        var completed = false;
        try
        {
            await ExecuteOnMasterAsync(
                master.ConnectionString,
                "CREATE LOGIN [" + login + "] WITH PASSWORD = N'" + password.Replace("'", "''", StringComparison.Ordinal) + "', CHECK_POLICY = OFF;");
            loginCreated = true;
            await ExecuteAsync(_sql.ConnectionString, "CREATE USER [" + login + "] FOR LOGIN [" + login + "];");
            userCreated = true;
            await ExecuteAsync(_sql.ConnectionString, "GRANT SELECT ON [dbo].[AppUser] TO [" + login + "];");

            var limited = new SqlConnectionStringBuilder(_sql.ConnectionString)
            {
                IntegratedSecurity = false,
                UserID = login,
                Password = password
            };

            try
            {
                await using var probe = new SqlConnection(limited.ConnectionString);
                await probe.OpenAsync();
                IsolatedLeaveSqlDatabase.AssertOpenThrowawayCatalog(probe.Database, _sql.DatabaseName);
            }
            catch (SqlException ex)
            {
                Skip.If(true, "Restricted SQL login could not connect: " + ex.GetBaseException().Message);
            }

            var result = await CheckAsync(limited.ConnectionString);
            Assert.Equal(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
            Assert.NotEmpty(result.Suspects);
            Assert.Empty(result.ConfirmedMissing);
            completed = true;
        }
        finally
        {
            SqlConnection.ClearAllPools();
            if (userCreated)
            {
                try { await ExecuteAsync(_sql.ConnectionString, "DROP USER [" + login + "];"); } catch (SqlException) { }
            }

            if (loginCreated)
            {
                try
                {
                    await ExecuteOnMasterAsync(master.ConnectionString, "DROP LOGIN [" + login + "];");
                }
                catch (Exception ex)
                {
                    if (completed)
                    {
                        throw new InvalidOperationException(
                            "DROP LOGIN failed for " + login + ". Remove the login by hand.",
                            ex);
                    }
                }
            }
        }
    }

    private static async Task<IsolatedLeaveSqlDatabase> OpenOwnDatabaseAsync()
    {
        var sql = new IsolatedLeaveSqlDatabase();
        await sql.InitializeAsync();
        if (!sql.IsAvailable)
        {
            await sql.DisposeAsync();
            Skip.IfNot(false, sql.SkipReason ?? "SQL Server is not available.");
        }

        IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(sql.DatabaseName);
        IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(sql.ConnectionString);
        return sql;
    }

    private static async Task<(string ConnectionString, string DatabaseName)> CreateEmptyDatabaseAsync()
    {
        var configured = Environment.GetEnvironmentVariable("HR_TEST_SQL");
        Skip.If(string.IsNullOrWhiteSpace(configured),
            "HR_TEST_SQL is unset; SQL schema check is skipped.");

        var databaseName = IsolatedLeaveSqlDatabase.CreateUniqueDatabaseName();
        IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(databaseName);
        var master = new SqlConnectionStringBuilder(configured) { InitialCatalog = "master" };
        try
        {
            await ExecuteOnMasterAsync(master.ConnectionString, "CREATE DATABASE [" + databaseName + "];");
            var builder = new SqlConnectionStringBuilder(configured)
            {
                InitialCatalog = databaseName,
                MultipleActiveResultSets = true
            };
            IsolatedLeaveSqlDatabase.EnsureSafeConnectionString(builder.ConnectionString);
            return (builder.ConnectionString, databaseName);
        }
        catch (Exception ex)
        {
            await DropThrowawayDatabaseAsync(databaseName);
            Skip.IfNot(false, "Empty throwaway database could not be created: " + ex.GetBaseException().Message);
            throw;
        }
    }

    private static async Task DropThrowawayDatabaseAsync(string databaseName)
    {
        var configured = Environment.GetEnvironmentVariable("HR_TEST_SQL");
        if (string.IsNullOrWhiteSpace(configured) || string.IsNullOrWhiteSpace(databaseName))
            return;

        IsolatedLeaveSqlDatabase.EnsureSafeDatabaseName(databaseName);
        var master = new SqlConnectionStringBuilder(configured) { InitialCatalog = "master" };
        try
        {
            await ExecuteOnMasterAsync(
                master.ConnectionString,
                "IF DB_ID(N'" + databaseName + "') IS NOT NULL BEGIN ALTER DATABASE [" + databaseName
                + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [" + databaseName + "]; END");
        }
        catch (SqlException)
        {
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

    private static async Task<string?> ReadDefaultConstraintNameAsync(string connectionString, string table, string column)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        IsolatedLeaveSqlDatabase.AssertOpenThrowawayCatalog(connection.Database, connection.Database);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT dc.name
            FROM sys.default_constraints AS dc
            INNER JOIN sys.columns AS c
                ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
            WHERE dc.parent_object_id = OBJECT_ID(@table) AND c.name = @column;
            """;
        command.Parameters.Add(new SqlParameter("@table", "dbo." + table));
        command.Parameters.Add(new SqlParameter("@column", column));
        var value = await command.ExecuteScalarAsync();
        return value as string;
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
