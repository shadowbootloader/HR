using System.Data;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace HR.Tests;

public class RecoveryJournalSqlMigrationTests
{
    [SkippableFact]
    public async Task Migrate_up_down_and_up_again_on_the_isolated_database()
    {
        var configured = Environment.GetEnvironmentVariable(RecoverySqlGuard.EnvironmentVariable);
        Skip.If(string.IsNullOrWhiteSpace(configured), "HR_TEST_SQL_RECOVERY is unset.");
        var allowedServers = Environment.GetEnvironmentVariable(RecoverySqlGuard.AllowedServersVariable);
        var allowedIdentities = Environment.GetEnvironmentVariable(RecoverySqlGuard.AllowedServerIdentitiesVariable);
        var target = RecoverySqlGuard.EnsureIsolated(configured, allowedServers, allowedIdentities);

        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(configured, sql => sql.UseHierarchyId())
            .Options;

        await using (var db = new PersonnelDbContext(options))
        {
            var connection = db.Database.GetDbConnection();
            await connection.OpenAsync();
            await RecoverySqlGuard.ExecuteAfterVerifiedIdentityAsync(
                connection,
                cancellation => RecoverySqlGuard.ReadServerIdentityAsync(connection, cancellation),
                target.Catalog,
                target.AllowedServerIdentities,
                async _ =>
                {
                    await db.Database.ExecuteSqlRawAsync("""
                        IF OBJECT_ID(N'dbo.PreExistingSentinel', N'U') IS NULL
                            CREATE TABLE dbo.PreExistingSentinel (Id int NOT NULL CONSTRAINT PK_PreExistingSentinel PRIMARY KEY);
                        """);

                    await db.Database.MigrateAsync();
                    await AssertJournalSchemaAsync(db);

                    var migrator = db.GetService<IMigrator>();
                    await migrator.MigrateAsync(Migration.InitialDatabase);
                    Assert.False(await TableExistsAsync(db, "DocumentStorageControl"));
                    Assert.False(await TableExistsAsync(db, "DocumentOperationGroup"));
                    Assert.False(await TableExistsAsync(db, "DocumentOperationItem"));
                    Assert.False(await TableExistsAsync(db, "DocumentOperationAlert"));
                    Assert.False(await TableExistsAsync(db, "DocumentOperationAudit"));
                    Assert.True(await TableExistsAsync(db, "PreExistingSentinel"));

                    await db.Database.MigrateAsync();
                    await AssertJournalSchemaAsync(db);
                    Assert.True(await TableExistsAsync(db, "PreExistingSentinel"));
                });
        }
    }

    private static async Task AssertJournalSchemaAsync(PersonnelDbContext db)
    {
        foreach (var table in new[]
        {
            "DocumentStorageControl",
            "DocumentOperationGroup",
            "DocumentOperationItem",
            "DocumentOperationAlert",
            "DocumentOperationAudit"
        })
        {
            Assert.True(await TableExistsAsync(db, table), table);
        }

        var row = await db.DocumentStorageControls.SingleAsync();
        Assert.Equal(1, row.Id);
        Assert.Equal(1, row.SchemaVersion);
        Assert.False(row.FeatureEnabled);

        Assert.True(await ConstraintExistsAsync(db, "CK_DocumentStorageControl_Singleton"));
        Assert.True(await ConstraintExistsAsync(db, "CK_DocumentStorageControl_SchemaVersion"));
        Assert.True(await ConstraintExistsAsync(db, "CK_DocumentOperationGroup_OwnerKind"));
        Assert.True(await ConstraintExistsAsync(db, "CK_DocumentOperationItem_Kind"));
        Assert.True(await ConstraintExistsAsync(db, "CK_DocumentOperationItem_State"));
        Assert.True(await ConstraintExistsAsync(db, "CK_DocumentOperationAudit_Action"));
        Assert.True(await IndexExistsAsync(db, "UX_DocumentOperationGroup_Owner_Open"));
        Assert.True(await IndexExistsAsync(db, "IX_DocumentOperationGroup_Claim"));
        Assert.True(await IndexExistsAsync(db, "IX_DocumentOperationGroup_IdempotencyKey"));
        Assert.True(await IndexExistsAsync(db, "IX_DocumentOperationItem_GroupId_Slot"));
        Assert.True(await IndexExistsAsync(db, "IX_DocumentOperationAlert_ResolvedAt"));

        var rowVersionType = await ColumnTypeAsync(db, "DocumentOperationGroup", "RowVersion");
        Assert.True(
            string.Equals(rowVersionType, "timestamp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rowVersionType, "rowversion", StringComparison.OrdinalIgnoreCase),
            $"DocumentOperationGroup.RowVersion type was '{rowVersionType}', expected timestamp or rowversion.");
        Assert.Equal("datetime2", await ColumnTypeAsync(db, "DocumentOperationGroup", "LeaseUntil"));
        Assert.Equal("bigint", await ColumnTypeAsync(db, "DocumentOperationGroup", "LeaseVersion"));
    }

    private static async Task<bool> TableExistsAsync(PersonnelDbContext db, string name)
        => await CountAsync(db, "SELECT COUNT(*) FROM sys.tables WHERE name = @name", name) == 1;

    private static async Task<bool> ConstraintExistsAsync(PersonnelDbContext db, string name)
        => await CountAsync(db, "SELECT COUNT(*) FROM sys.check_constraints WHERE name = @name", name) == 1;

    private static async Task<bool> IndexExistsAsync(PersonnelDbContext db, string name)
        => await CountAsync(db, "SELECT COUNT(*) FROM sys.indexes WHERE name = @name", name) == 1;

    private static async Task<string> ColumnTypeAsync(PersonnelDbContext db, string table, string column)
    {
        var connection = await OpenAsync(db);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DATA_TYPE
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = @table AND COLUMN_NAME = @column
            """;
        var tableParameter = command.CreateParameter();
        tableParameter.ParameterName = "@table";
        tableParameter.Value = table;
        command.Parameters.Add(tableParameter);
        var columnParameter = command.CreateParameter();
        columnParameter.ParameterName = "@column";
        columnParameter.Value = column;
        command.Parameters.Add(columnParameter);
        var result = await command.ExecuteScalarAsync();
        return Convert.ToString(result) ?? string.Empty;
    }

    private static async Task<int> CountAsync(PersonnelDbContext db, string sql, string name)
    {
        var connection = await OpenAsync(db);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@name";
        parameter.Value = name;
        command.Parameters.Add(parameter);
        var result = await command.ExecuteScalarAsync();
        return Convert.ToInt32(result);
    }

    private static async Task<System.Data.Common.DbConnection> OpenAsync(PersonnelDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();
        return connection;
    }
}
