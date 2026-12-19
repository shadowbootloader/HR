namespace HR.Tests;

public class DiLifetimeSqlFixtureSafetyTests
{
    [Fact]
    public void GeneratedDatabaseName_UsesRequiredPrefixAndUniqueToken()
    {
        var first = DiLifetimeSqlSafety.CreateUniqueDatabaseName();
        var second = DiLifetimeSqlSafety.CreateUniqueDatabaseName();

        Assert.NotEqual(first, second);
        DiLifetimeSqlSafety.ValidateDatabaseName(first);
        DiLifetimeSqlSafety.ValidateDatabaseName(second);
        Assert.StartsWith(DiLifetimeSqlSafety.DatabasePrefix, first, StringComparison.Ordinal);
        Assert.DoesNotContain(DiLifetimeSqlSafety.ProductionDatabaseName, first, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("[" + first + "]", DiLifetimeSqlSafety.QuoteValidatedDatabaseName(first));
    }

    [Theory]
    [InlineData("Personnel")]
    [InlineData("personnel")]
    [InlineData("master")]
    [InlineData("HR_DI_LIFETIME_")]
    [InlineData("HR_DI_LIFETIME_NOTAGUIDVALUE")]
    [InlineData("OTHER_HR_DI_LIFETIME_0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("HR_DI_LIFETIME_0123456789ABCDEF0123456789ABCDEG")]
    public void InvalidOrProductionDatabaseNames_AreRejected(string name)
    {
        var error = Assert.Throws<InvalidOperationException>(() => DiLifetimeSqlSafety.ValidateDatabaseName(name));
        Assert.Contains("HR_DI_LIFETIME_", error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => SqlFixtureSafety.ValidateDatabaseName("Personnel", SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Fact]
    public void ConnectionStringTargetingPersonnel_IsRejectedWithoutConnecting()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.ValidateConfiguredConnection(
                "Server=localhost;Database=Personnel;Trusted_Connection=True;TrustServerCertificate=True"));

        Assert.Contains("Personnel", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OfflineRun_WithoutOptIn_SkipsWithoutConnecting()
    {
        var decision = DiLifetimeSqlSafety.EvaluateSetup(optIn: null, connection: null, serverIdentity: null);
        Assert.Equal(DiLifetimeSqlSetupDecision.SkipOffline, decision);

        var ignoredLegacy = DiLifetimeSqlSafety.EvaluateSetup(
            optIn: " ",
            connection: "Server=localhost;Database=master;Trusted_Connection=True",
            serverIdentity: "LOCAL-SQL");
        Assert.Equal(DiLifetimeSqlSetupDecision.SkipOffline, ignoredLegacy);

        var ignoredHrTestSql = SqlFixtureSafety.EvaluateSetup(
            optIn: null,
            SqlFixtureSafety.LegacyOptInValue,
            connection: "Server=localhost;Database=master;Trusted_Connection=True",
            serverIdentity: "LOCAL-SQL");
        Assert.Equal(SqlFixtureSetupDecision.SkipOffline, ignoredHrTestSql);
    }

    [Fact]
    public void ExplicitOptIn_WithMissingOrUnsafeConfiguration_FailsClosed()
    {
        Assert.Equal(
            DiLifetimeSqlSetupDecision.FailClosed,
            DiLifetimeSqlSafety.EvaluateSetup(DiLifetimeSqlSafety.OptInValue, connection: null, serverIdentity: null));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.FailClosed,
            DiLifetimeSqlSafety.EvaluateSetup("yes", "Server=localhost;Database=master", "LOCAL-SQL"));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.FailClosed,
            DiLifetimeSqlSafety.EvaluateSetup(
                DiLifetimeSqlSafety.OptInValue,
                "Server=localhost;Database=Personnel;Trusted_Connection=True",
                "LOCAL-SQL"));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.FailClosed,
            DiLifetimeSqlSafety.EvaluateSetup(
                DiLifetimeSqlSafety.OptInValue,
                "Server=prod-sql,1433;Database=master;Trusted_Connection=True",
                "PROD-SQL"));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.Proceed,
            DiLifetimeSqlSafety.EvaluateSetup(
                DiLifetimeSqlSafety.OptInValue,
                "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True",
                "LOCAL-SQL"));
    }

    [Fact]
    public void CleanupTarget_RequiresOwnedPrefixedDatabaseAndMarker()
    {
        var owned = DiLifetimeSqlSafety.CreateUniqueDatabaseName();
        DiLifetimeSqlSafety.AssertCleanupTarget(owned, createdByThisFixture: true, owned, ownershipMarkerWritten: true);

        Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.AssertCleanupTarget("Personnel", true, "Personnel", true));
        Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.AssertCleanupTarget(owned, createdByThisFixture: false, owned, true));
        Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.AssertCleanupTarget(owned, createdByThisFixture: true, owned, ownershipMarkerWritten: false));
        Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.AssertCleanupTarget(owned, true, DiLifetimeSqlSafety.CreateUniqueDatabaseName(), true));
    }

    [Fact]
    public void SchemaBatches_ThatTargetPersonnel_AreSkippedOrRejected()
    {
        Assert.True(DiLifetimeSqlSafety.ShouldSkipSchemaBatch("USE [Personnel]"));
        Assert.True(DiLifetimeSqlSafety.ShouldSkipSchemaBatch("CREATE DATABASE [Personnel]"));
        Assert.True(DiLifetimeSqlSafety.ShouldSkipSchemaBatch("ALTER DATABASE [Personnel] SET READ_WRITE"));

        var owned = DiLifetimeSqlSafety.CreateUniqueDatabaseName();
        DiLifetimeSqlSafety.AssertSchemaBatchIsSafe("CREATE TABLE dbo.Employee (EmployeeId uniqueidentifier NOT NULL);", owned);

        var error = Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.AssertSchemaBatchIsSafe("SELECT * FROM [Personnel].dbo.Employee;", owned));
        Assert.Contains("Personnel", error.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.AssertSchemaBatchIsSafe("SELECT * FROM Personnel;", owned));
        Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.AssertSchemaBatchIsSafe("SELECT * FROM LinkedSrv.OtherDb.dbo.T;", owned));
        DiLifetimeSqlSafety.AssertSchemaBatchIsSafe("SELECT Personnel FROM Employees;", owned);
        DiLifetimeSqlSafety.AssertSchemaBatchIsSafe("SELECT e.Id FROM Employees AS Personnel;", owned);
    }

    [Fact]
    public void CurrentDbScript_UsesSharedScannerAndHasNoSurvivingUnsafeBatches()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        var owned = DiLifetimeSqlSafety.CreateUniqueDatabaseName();
        var shared = SqlFixtureSafety.SplitSqlBatches(script);
        var lifetime = DiLifetimeSqlSafety.SplitSqlBatches(script);
        Assert.Equal(shared.Count, lifetime.Count);

        var executed = 0;
        var skippedOperational = 0;
        foreach (var batch in lifetime)
        {
            if (DiLifetimeSqlSafety.ShouldSkipSchemaBatch(batch))
            {
                if (batch.Contains("INSERT [dbo].[AppUser]", StringComparison.OrdinalIgnoreCase) ||
                    batch.Contains("INSERT [dbo].[Employee]", StringComparison.OrdinalIgnoreCase))
                {
                    skippedOperational++;
                }

                continue;
            }

            DiLifetimeSqlSafety.AssertSchemaBatchIsSafe(batch, owned);
            executed++;
        }

        Assert.True(executed > 100);
        Assert.True(skippedOperational > 0);
        Assert.Contains(lifetime, batch => batch.Contains("CREATE TABLE", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(lifetime, batch => batch.Contains("INSERT [dbo].[Geo]", StringComparison.OrdinalIgnoreCase));
    }
}
