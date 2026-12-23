namespace HR.Tests;

public class SqlFixtureSafetyTests
{
    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost,1433")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1,1433")]
    [InlineData("::1")]
    [InlineData("[::1]")]
    [InlineData("[::1],1433")]
    [InlineData("(local)")]
    [InlineData(".")]
    [InlineData(@".\SQLEXPRESS")]
    [InlineData(@"localhost\SQLEXPRESS")]
    [InlineData(@"127.0.0.1\MSSQLSERVER")]
    [InlineData(@"(localdb)\MSSQLLocalDB")]
    [InlineData("tcp:localhost,1433")]
    [InlineData("tcp:127.0.0.1,1433")]
    [InlineData(@"np:\\.\pipe\sql\query")]
    [InlineData(@"np:\\localhost\pipe\MSSQL$SQLEXPRESS\sql\query")]
    public void LocalInstanceAllowlist_AcceptsExplicitLoopbackAndLocalDb(string dataSource)
    {
        SqlFixtureSafety.ValidateLocalDataSource(dataSource);
        SqlFixtureSafety.ValidateConfiguredConnection(
            "Server=" + dataSource + ";Database=master;Trusted_Connection=True;TrustServerCertificate=True");
    }

    [Theory]
    [InlineData("prod-sql")]
    [InlineData("prod-sql,1433")]
    [InlineData("sql.example.com")]
    [InlineData("10.0.0.8")]
    [InlineData("192.168.1.20,1433")]
    [InlineData("tcp:db.internal,1433")]
    [InlineData(@"SERVER01\SQLEXPRESS")]
    [InlineData("isolated-di-lifetime")]
    [InlineData("(localdb)")]
    [InlineData(@"np:\\remote\pipe\sql\query")]
    [InlineData("admin:localhost")]
    public void RemoteHostAndUnrecognizedAlias_AreRejectedBeforeAnyConnection(string dataSource)
    {
        var error = Assert.Throws<InvalidOperationException>(() => SqlFixtureSafety.ValidateLocalDataSource(dataSource));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));

        Assert.Equal(
            SqlFixtureSetupDecision.FailClosed,
            SqlFixtureSafety.EvaluateSetup(
                SqlFixtureSafety.LegacyOptInValue,
                SqlFixtureSafety.LegacyOptInValue,
                "Server=" + dataSource + ";Database=master;Trusted_Connection=True",
                "LOCAL-SQL"));
    }

    [Fact]
    public void HrTestSqlAlone_DoesNotOptInDestructiveLifecycle()
    {
        Assert.Equal(
            SqlFixtureSetupDecision.SkipOffline,
            SqlFixtureSafety.EvaluateSetup(
                optIn: null,
                SqlFixtureSafety.LegacyOptInValue,
                "Server=localhost;Database=master;Trusted_Connection=True",
                "LOCAL-SQL"));
        Assert.Equal(
            SqlFixtureSetupDecision.FailClosed,
            SqlFixtureSafety.EvaluateSetup(
                "yes",
                SqlFixtureSafety.LegacyOptInValue,
                "Server=localhost;Database=master;Trusted_Connection=True",
                "LOCAL-SQL"));
    }

    [Theory]
    [InlineData("Server=localhost;Database=Personnel;Trusted_Connection=True")]
    [InlineData("Server=localhost;Initial Catalog=personnel;Trusted_Connection=True")]
    [InlineData("Server=localhost;Database=[Personnel];Trusted_Connection=True")]
    [InlineData("Data Source=127.0.0.1;Initial Catalog=PERSONNEL;Trusted_Connection=True")]
    public void PersonnelCatalog_InConnectionString_IsRejected(string connectionString)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.ValidateConfiguredConnection(connectionString));
        Assert.Contains("Personnel", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("DROP DATABASE [HR_TEST_0123456789ABCDEF0123456789ABCDEF]")]
    [InlineData("ALTER DATABASE Personnel SET SINGLE_USER")]
    [InlineData("CREATE DATABASE [Personnel]")]
    [InlineData("USE [Personnel]")]
    [InlineData("USE master")]
    [InlineData("SELECT 1; USE [HR_TEST_0123456789ABCDEF0123456789ABCDEF]")]
    public void DatabaseMutationAndUse_AreRejected(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Theory]
    [InlineData("EXEC('DROP DATABASE Personnel')")]
    [InlineData("EXECUTE ('SELECT 1')")]
    [InlineData("EXEC sp_executesql N'SELECT 1'")]
    [InlineData("EXEC(@sql)")]
    [InlineData("EXECUTE @stmt")]
    public void DynamicSql_IsRejected(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LifetimeDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LifetimeDatabasePrefix));
    }

    [Theory]
    [InlineData("SELECT * FROM Personnel.dbo.Employee")]
    [InlineData("SELECT * FROM [Personnel].[dbo].[Employee]")]
    [InlineData("SELECT * FROM \"Personnel\".dbo.Employee")]
    [InlineData("SELECT * FROM Personnel..Employee")]
    [InlineData("SELECT * FROM [personnel]..[Employee]")]
    [InlineData("SELECT * FROM mixed.Personnel.dbo.Employee")]
    [InlineData("SELECT * FROM [sqlhost].[Personnel].[dbo].[Employee]")]
    public void QuotedAndUnquotedPersonnelReferences_AreRejected(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
        Assert.Contains("Personnel", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("USE [HRSmoke]")]
    [InlineData("CREATE DATABASE [HRSmoke]")]
    [InlineData("SELECT * FROM HRSmoke.dbo.Employee")]
    [InlineData("SELECT * FROM [HRSmoke].[dbo].[LeaveRecord]")]
    public void QuotedAndUnquotedHrSmokeReferences_AreRejected(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
        Assert.Contains("HRSmoke", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LoadExecutableSchemaBatches_OmitsPersonnelDatabaseSetup()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        var batches = SqlFixtureSafety.LoadExecutableSchemaBatches();
        Assert.Equal(batches, SqlFixtureSafety.PrepareExecutableSchemaBatches(script));
        Assert.True(batches.Count > 100);

        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        foreach (var batch in batches)
        {
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, owned, SqlFixtureSafety.LegacyDatabasePrefix);
            Assert.DoesNotContain("USE [Personnel]", batch, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CREATE DATABASE [Personnel]", batch, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void PersonnelCodeColumn_IsNotTreatedAsCatalogReference()
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(
            "CREATE TABLE dbo.EmployeeSupplement (PersonnelCode nvarchar(20) NOT NULL);",
            owned,
            SqlFixtureSafety.LegacyDatabasePrefix);
    }

    [Fact]
    public void ServerIdentity_MatchAndMismatch_AreDistinguished()
    {
        SqlFixtureSafety.AssertServerIdentity("Local-SQL", "LOCAL-SQL", "local-sql", "LOCAL-SQL", null);
        SqlFixtureSafety.AssertServerIdentity(@"HOST\SQLEXPRESS", @"host\sqlexpress", @"HOST\SQLEXPRESS", "HOST", "SQLEXPRESS");

        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity("EXPECTED", "OTHER", "OTHER", "OTHER", null));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity("EXPECTED", "EXPECTED", "EXPECTED", "", null));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerFingerprint("A|B|C|D", "A|B|C|CHANGED"));
    }

    [Fact]
    public void OwnershipMarker_FailClosed_WhenMissingMismatchedOrForeign()
    {
        var id = Guid.NewGuid();
        var name = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertOwnershipMarker(id, name, id, name, 1);

        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertOwnershipMarker(id, name, null, null, 0));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertOwnershipMarker(id, name, Guid.NewGuid(), name, 1));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertOwnershipMarker(id, name, id, SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix), 1));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertOwnershipMarker(id, name, id, name, 2));
    }

    [Fact]
    public void Collision_AbortsWithoutReuse()
    {
        SqlFixtureSafety.AssertNoCollision(false);
        Assert.Throws<InvalidOperationException>(() => SqlFixtureSafety.AssertNoCollision(true));
    }

    [Fact]
    public async Task OptInFailure_IsNotSwallowedAsSkippedTests()
    {
        var legacy = new SqlServerFixture();
        var skip = legacy.InitializeFromConfigurationAsync(null, "Server=localhost;Database=master", "LOCAL-SQL");
        await skip;
        Assert.False(legacy.IsAvailable);
        Assert.Contains("HR_TEST_SQL_OPT_IN", legacy.SkipReason, StringComparison.Ordinal);

        var legacyOptIn = new SqlServerFixture();
        var legacyError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            legacyOptIn.InitializeFromConfigurationAsync(
                SqlFixtureSafety.LegacyOptInValue,
                "Server=prod-sql;Database=master;Trusted_Connection=True",
                "PROD-SQL"));
        Assert.Contains("unsafe", legacyError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(legacyOptIn.IsAvailable);

        var lifetime = new DiLifetimeSqlFixture();
        await lifetime.InitializeFromConfigurationAsync(null, null, null);
        Assert.False(lifetime.IsOptedIn);

        var lifetimeOptIn = new DiLifetimeSqlFixture();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            lifetimeOptIn.InitializeFromConfigurationAsync(
                DiLifetimeSqlSafety.OptInValue,
                "Server=10.1.2.3;Database=master;Trusted_Connection=True",
                "REMOTE"));
        Assert.False(lifetimeOptIn.IsReady);
    }

    [Fact]
    public void GoSplitter_IgnoresGoInsideCommentsAndStrings()
    {
        var script = """
            SELECT 1
            GO
            SELECT 'line
            GO
            still string'
            GO
            -- GO
            SELECT 2
            GO 2
            SELECT 3
            """;
        var batches = SqlFixtureSafety.SplitSqlBatches(script);
        Assert.Equal(4, batches.Count);
        Assert.Contains("SELECT 1", batches[0], StringComparison.Ordinal);
        Assert.Contains("still string", batches[1], StringComparison.Ordinal);
        Assert.Contains("-- GO", batches[2], StringComparison.Ordinal);
        Assert.Contains("SELECT 2", batches[2], StringComparison.Ordinal);
        Assert.Contains("SELECT 3", batches[3], StringComparison.Ordinal);
    }

    [Fact]
    public void CurrentDbScript_HasNoSurvivingUnsafeBatches()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var executed = 0;
        foreach (var batch in SqlFixtureSafety.SplitSqlBatches(script))
        {
            if (SqlFixtureSafety.ShouldSkipSchemaBatch(batch))
                continue;
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, owned, SqlFixtureSafety.LegacyDatabasePrefix);
            executed++;
        }

        Assert.True(executed > 100);
        Assert.DoesNotContain("LastPersonnel.sql", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CurrentDbScript_ContainsIdempotentRecoveryR1JournalSchema()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        var batches = SqlFixtureSafety.SplitSqlBatches(script);
        Assert.NotEmpty(batches);

        foreach (var table in new[]
        {
            "DocumentStorageControl",
            "DocumentOperationGroup",
            "DocumentOperationItem",
            "DocumentOperationAlert",
            "DocumentOperationAudit"
        })
        {
            Assert.Contains("OBJECT_ID(N'dbo." + table + "'", script, StringComparison.Ordinal);
            Assert.Contains("CREATE TABLE [dbo].[" + table + "]", script, StringComparison.Ordinal);
        }

        Assert.Contains("CK_DocumentStorageControl_Singleton", script, StringComparison.Ordinal);
        Assert.Contains("CK_DocumentStorageControl_SchemaVersion", script, StringComparison.Ordinal);
        Assert.Contains("CK_DocumentOperationGroup_OwnerKind", script, StringComparison.Ordinal);
        Assert.Contains("CK_DocumentOperationItem_Kind", script, StringComparison.Ordinal);
        Assert.Contains("CK_DocumentOperationItem_State", script, StringComparison.Ordinal);
        Assert.Contains("CK_DocumentOperationAudit_Action", script, StringComparison.Ordinal);
        Assert.Contains("UX_DocumentOperationGroup_Owner_Open", script, StringComparison.Ordinal);
        Assert.Contains("IX_DocumentOperationGroup_Claim", script, StringComparison.Ordinal);
        Assert.Contains("IX_DocumentOperationGroup_IdempotencyKey", script, StringComparison.Ordinal);
        Assert.Contains("IX_DocumentOperationItem_GroupId_Slot", script, StringComparison.Ordinal);
        Assert.Contains("FK_DocumentOperationItem_DocumentOperationGroup_GroupId", script, StringComparison.Ordinal);
        Assert.Contains("[Open] = 1", script, StringComparison.Ordinal);
        Assert.Contains("INSERT INTO [dbo].[DocumentStorageControl]", script, StringComparison.Ordinal);
        Assert.Contains("[FeatureEnabled]", script, StringComparison.Ordinal);
        Assert.Contains("VALUES (1, 1, 0)", script, StringComparison.Ordinal);

        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        foreach (var batch in batches)
        {
            if (SqlFixtureSafety.ShouldSkipSchemaBatch(batch))
                continue;
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, owned, SqlFixtureSafety.LegacyDatabasePrefix);
            Assert.DoesNotContain("\nGO", batch, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ExtendedPropertyExec_IsAllowlisted()
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(
            "EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'جنسیت'",
            owned,
            SqlFixtureSafety.LegacyDatabasePrefix);
    }
}
