using System.Reflection;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Xunit;

namespace HR.Tests;

/// <summary>
/// Offline checks for TASK-DI-SQL-FIXTURE-HARDENING-002 findings I-1, N-1, I-3, and I-4.
/// These tests never open a SQL connection.
/// </summary>
public class SqlFixtureHardeningTests
{
    [Theory]
    [InlineData("Server=localhost;Failover Partner=prod-sql,1433;Database=master;Trusted_Connection=True")]
    [InlineData("Server=localhost;FailoverPartner=prod-sql;Database=master;Trusted_Connection=True")]
    [InlineData("Data Source=127.0.0.1;Failover Partner=localhost;Database=master;Trusted_Connection=True")]
    [InlineData("Server=localhost;Failover Partner=10.0.0.8;Database=master;Trusted_Connection=True")]
    public void FailoverPartner_IsRejectedBeforeAnyConnection(string connectionString)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.ValidateConfiguredConnection(connectionString));
        Assert.Contains("Failover Partner", error.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(
            SqlFixtureSetupDecision.FailClosed,
            SqlFixtureSafety.EvaluateSetup(
                SqlFixtureSafety.LegacyOptInValue,
                SqlFixtureSafety.LegacyOptInValue,
                connectionString,
                "LOCAL-SQL"));

        Assert.Throws<InvalidOperationException>(() => SqlFixtureSafety.BuildMasterConnection(connectionString));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.BuildTestConnection(
                connectionString,
                SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix),
                SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Theory]
    [InlineData("Addr=prod-sql;Database=master;Trusted_Connection=True")]
    [InlineData("Address=sql.example.com;Database=master;Trusted_Connection=True")]
    [InlineData("Network Address=10.0.0.8,1433;Database=master;Trusted_Connection=True")]
    [InlineData("Data Source=SERVER01\\SQLEXPRESS;Database=master;Trusted_Connection=True")]
    [InlineData("Server=localhost;Initial File Name=C:\\temp\\hr.mdf;Database=master;Trusted_Connection=True")]
    [InlineData("Server=localhost;AttachDbFilename=C:\\temp\\hr.mdf;Database=master;Trusted_Connection=True")]
    [InlineData("Context Connection=true")]
    [InlineData("Server=localhost;MultiSubnetFailover=True;Database=master;Trusted_Connection=True")]
    [InlineData("Server=localhost;User Instance=True;Database=master;Trusted_Connection=True")]
    [InlineData("Server=localhost;ApplicationIntent=ReadOnly;Database=master;Trusted_Connection=True")]
    public void UnsafeConnectionAliasesAndDestinations_AreRejectedBeforeAnyConnection(string connectionString)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.ValidateConfiguredConnection(connectionString));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        Assert.Equal(
            SqlFixtureSetupDecision.FailClosed,
            SqlFixtureSafety.EvaluateSetup(
                SqlFixtureSafety.LifetimeOptInValue,
                SqlFixtureSafety.LifetimeOptInValue,
                connectionString,
                "LOCAL-SQL"));
    }

    [Fact]
    public void BuiltConnections_CannotPreserveFailoverOrAttachDestinations()
    {
        const string configured = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True";
        var master = SqlFixtureSafety.BuildMasterConnection(configured);
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var test = SqlFixtureSafety.BuildTestConnection(configured, owned, SqlFixtureSafety.LegacyDatabasePrefix);

        AssertSanitizedLocalConnection(master, "master");
        AssertSanitizedLocalConnection(test, owned);
        SqlFixtureSafety.AssertTestConnectionString(test, SqlFixtureSafety.LegacyDatabasePrefix);
    }

    [Fact]
    public void AuthSessionAndDiLifetimeSql_DisableParallelization()
    {
        var assembly = typeof(SqlFixtureSafety).Assembly;
        var behavior = assembly.GetCustomAttribute<CollectionBehaviorAttribute>();
        Assert.NotNull(behavior);
        Assert.True(behavior!.DisableTestParallelization);

        var auth = typeof(SqlServerCollection).GetCustomAttribute<CollectionDefinitionAttribute>();
        Assert.NotNull(auth);
        Assert.True(auth!.DisableParallelization);

        var lifetime = typeof(DiLifetimeSqlCollection).GetCustomAttribute<CollectionDefinitionAttribute>();
        Assert.NotNull(lifetime);
        Assert.True(lifetime!.DisableParallelization);
    }

    [Fact]
    public void XunitRunnerConfig_DisablesCollectionParallelization()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "xunit.runner.json");
        Assert.True(File.Exists(path), "xunit.runner.json must be copied to the test output.");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Assert.False(document.RootElement.GetProperty("parallelizeAssembly").GetBoolean());
        Assert.False(document.RootElement.GetProperty("parallelizeTestCollections").GetBoolean());
    }

    [Fact]
    public void SourceCollections_DeclareDisableParallelization()
    {
        var testsRoot = FindTestsRoot();
        var auth = File.ReadAllText(Path.Combine(testsRoot, "EmployeeDepartmentFlowTests.cs"));
        var lifetime = File.ReadAllText(Path.Combine(testsRoot, "DiLifetimeSqlFixture.cs"));
        var assemblyInfo = File.ReadAllText(Path.Combine(testsRoot, "AssemblyInfo.cs"));
        Assert.Contains("[CollectionDefinition(\"AuthSession\", DisableParallelization = true)]", auth, StringComparison.Ordinal);
        Assert.Contains("[CollectionDefinition(\"DiLifetimeSql\", DisableParallelization = true)]", lifetime, StringComparison.Ordinal);
        Assert.Contains("DisableTestParallelization = true", assemblyInfo, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkerWriteFailure_RecordsCatalogIdentityAndLeavesDropRefused()
    {
        var name = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var message = SqlFixtureSafety.DescribeMarkerWriteFailure(
            name,
            SqlFixtureSafety.LegacyDatabasePrefix,
            "LOCAL-SQL",
            "LOCAL-SQL|LOCAL-SQL|LOCAL-SQL|",
            "marker insert failed");

        Assert.Contains(name, message, StringComparison.Ordinal);
        Assert.Contains("LOCAL-SQL", message, StringComparison.Ordinal);
        Assert.Contains("ownershipMarkerWritten=False", message, StringComparison.Ordinal);
        Assert.Contains("createdByThisFixture=True", message, StringComparison.Ordinal);
        Assert.Contains("left untouched", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("marker insert failed", message, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP DATABASE", message, StringComparison.OrdinalIgnoreCase);

        var cleanup = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupTarget(
                name,
                SqlFixtureSafety.LegacyDatabasePrefix,
                createdByThisFixture: true,
                expectedName: name,
                ownershipMarkerWritten: false));
        Assert.Contains(name, cleanup.Message, StringComparison.Ordinal);
        Assert.Contains("left untouched", cleanup.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Ownership was not verified", cleanup.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingOrForeignMarker_StillRefusesDrop()
    {
        var id = Guid.NewGuid();
        var name = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LifetimeDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertOwnershipMarker(id, name, null, null, 0));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertOwnershipMarker(id, name, id, name, 0));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupTarget(
                name,
                SqlFixtureSafety.LifetimeDatabasePrefix,
                createdByThisFixture: true,
                expectedName: name,
                ownershipMarkerWritten: false));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupTarget(
                name,
                SqlFixtureSafety.LifetimeDatabasePrefix,
                createdByThisFixture: false,
                expectedName: name,
                ownershipMarkerWritten: true));
    }

    [Theory]
    [InlineData("RESTORE DATABASE [HR_TEST_0123456789ABCDEF0123456789ABCDEF] FROM DISK = N'C:\\x.bak'")]
    [InlineData("RESTORE LOG foo FROM DISK = N'C:\\x.trn'")]
    [InlineData("BACKUP DATABASE master TO DISK = N'C:\\x.bak'")]
    [InlineData("BACKUP LOG master TO DISK = N'C:\\x.trn'")]
    [InlineData("EXEC sp_detach_db N'Personnel'")]
    [InlineData("EXECUTE sp_attach_db @dbname = N'Personnel'")]
    [InlineData("EXEC sp_attach_single_file_db @dbname = N'Personnel'")]
    [InlineData("SELECT * FROM OPENROWSET('SQLNCLI', 'Server=prod-sql;Trusted_Connection=yes;', 'SELECT 1')")]
    [InlineData("SELECT * FROM OPENDATASOURCE('SQLNCLI', 'Data Source=prod-sql;Integrated Security=SSPI').master.dbo.sysdatabases")]
    [InlineData("SELECT * FROM OPENQUERY(Linked, 'SELECT 1')")]
    public void BackupRestoreAttachAndRowsetConstructs_AreRejected(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Theory]
    [InlineData("SELECT 1 -- RESTORE DATABASE Personnel\nRESTORE DATABASE Personnel FROM DISK = N'x'")]
    [InlineData("SELECT 1 /* hide */ BACKUP DATABASE Personnel TO DISK = N'x'")]
    [InlineData("SELECT 1 /* outer /* inner */ still */ RESTORE DATABASE Personnel FROM DISK = N'x'")]
    [InlineData("DROP /*x*/ DATABASE Personnel")]
    public void CommentObfuscatedBackupRestore_FailsClosed(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Theory]
    [InlineData("/* /* nested */ */ SELECT 1")]
    [InlineData("SELECT 1 /* outer /* inner */ still */")]
    public void BalancedNestedBlockComments_AreAccepted(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix);
    }

    [Theory]
    [InlineData("SELECT [RESTORE], [BACKUP], [OPENQUERY]")]
    [InlineData("SELECT \"OPENDATASOURCE\"")]
    public void ForbiddenTokensInsideIdentifiers_AreStillRejectedFailClosed(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(
                sql + "; RESTORE DATABASE Personnel FROM DISK = N'x'",
                owned,
                SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Theory]
    [InlineData("SELECT 'RESTORE DATABASE Personnel'")]
    [InlineData("SELECT N'BACKUP DATABASE Personnel'")]
    [InlineData("SELECT 'it''s OPENROWSET hidden'")]
    public void ForbiddenWordsInsideStringLiterals_AreNotFalsePositiveStatements(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(
                sql + "; RESTORE DATABASE Personnel FROM DISK = N'x'",
                owned,
                SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Theory]
    [InlineData("EXEC('RESTORE DATABASE Personnel FROM DISK = N''x''')")]
    [InlineData("EXECUTE ('BACKUP DATABASE Personnel TO DISK = N''x''')")]
    [InlineData("EXEC sp_executesql N'SELECT 1'")]
    [InlineData("EXEC sp_sqlexec 'SELECT 1'")]
    [InlineData("EXEC(@sql)")]
    [InlineData("SELECT * FROM OPENROWSET('SQLNCLI', 'Server=localhost;', 'SELECT 1')")]
    public void DynamicSqlAndRemoteRowset_AreRejected(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LifetimeDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LifetimeDatabasePrefix));
    }

    [Theory]
    [InlineData("SELECT * FROM Personnel.dbo.Employee")]
    [InlineData("SELECT * FROM [Personnel].[dbo].[Employee]")]
    [InlineData("SELECT * FROM \"Personnel\".dbo.Employee")]
    [InlineData("SELECT * FROM personnel.dbo.Employee")]
    [InlineData("SELECT * FROM Personnel . dbo . Employee")]
    [InlineData("SELECT * FROM Personnel/*split*/.dbo.Employee")]
    [InlineData("SELECT * FROM [Personnel] /*split*/ . [dbo] . [Employee]")]
    [InlineData("SELECT * FROM Personnel..Employee")]
    [InlineData("SELECT * FROM mixed.Personnel.dbo.Employee")]
    [InlineData("SELECT * FROM [sqlhost].[Personnel].[dbo].[Employee]")]
    [InlineData("SELECT * FROM sqlhost.Personnel.dbo.Employee")]
    public void CatalogQualifiedPersonnelNames_AreRejected(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
        Assert.Contains("Personnel", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("SELECT 'unclosed")]
    [InlineData("SELECT N'unclosed")]
    [InlineData("SELECT 1 /* unclosed")]
    [InlineData("SELECT [unclosed")]
    [InlineData("SELECT \"unclosed")]
    public void UnclosedLexicalForms_FailClosed(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
        Assert.Contains("fails closed", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<InvalidOperationException>(() => SqlFixtureSafety.SplitSqlBatches(sql + "\nGO\nSELECT 1"));
    }

    [Fact]
    public void SafeBatch_WithCommentOnlyKeywords_IsAccepted()
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(
            "CREATE TABLE dbo.Employee (EmployeeId uniqueidentifier NOT NULL); -- RESTORE is documented here",
            owned,
            SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(
            "CREATE TABLE dbo.EmployeeSupplement (PersonnelCode nvarchar(20) NOT NULL);",
            owned,
            SqlFixtureSafety.LegacyDatabasePrefix);
    }

    private static void AssertSanitizedLocalConnection(string connectionString, string catalog)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        Assert.Equal(catalog, builder.InitialCatalog);
        Assert.True(string.IsNullOrWhiteSpace(builder.FailoverPartner));
        Assert.True(string.IsNullOrWhiteSpace(builder.AttachDBFilename));
        Assert.False(builder.ContainsKey("Context Connection") && Convert.ToBoolean(builder["Context Connection"]));
        Assert.False(builder.MultiSubnetFailover);
        Assert.False(builder.UserInstance);
        SqlFixtureSafety.ValidateLocalDataSource(builder.DataSource);
    }

    private static string FindTestsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "HR.Tests", "SqlFixtureSafety.cs");
            if (File.Exists(candidate))
                return Path.Combine(dir.FullName, "HR.Tests");
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.Tests source directory was not found.");
    }
}
