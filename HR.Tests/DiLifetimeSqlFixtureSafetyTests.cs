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
        Assert.Contains("HR_DI_LIFETIME_", error.Message);
    }

    [Fact]
    public void ConnectionStringTargetingPersonnel_IsRejectedWithoutConnecting()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.ValidateConfiguredConnection(
                "Server=isolated-di-lifetime;Database=Personnel;Trusted_Connection=True;TrustServerCertificate=True"));

        Assert.Contains("Personnel", error.Message);
    }

    [Fact]
    public void OfflineRun_WithoutOptIn_SkipsWithoutConnecting()
    {
        var decision = DiLifetimeSqlSafety.EvaluateSetup(optIn: null, connection: null, serverIdentity: null);
        Assert.Equal(DiLifetimeSqlSetupDecision.SkipOffline, decision);

        var ignoredLegacy = DiLifetimeSqlSafety.EvaluateSetup(
            optIn: " ",
            connection: "Server=isolated-di-lifetime;Database=master;Trusted_Connection=True",
            serverIdentity: "ISOLATED-SQL");
        Assert.Equal(DiLifetimeSqlSetupDecision.SkipOffline, ignoredLegacy);
    }

    [Fact]
    public void ExplicitOptIn_WithMissingOrUnsafeConfiguration_FailsClosed()
    {
        Assert.Equal(
            DiLifetimeSqlSetupDecision.FailClosed,
            DiLifetimeSqlSafety.EvaluateSetup(DiLifetimeSqlSafety.OptInValue, connection: null, serverIdentity: null));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.FailClosed,
            DiLifetimeSqlSafety.EvaluateSetup("yes", "Server=isolated-di-lifetime;Database=master", "ISOLATED-SQL"));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.FailClosed,
            DiLifetimeSqlSafety.EvaluateSetup(
                DiLifetimeSqlSafety.OptInValue,
                "Server=isolated-di-lifetime;Database=Personnel;Trusted_Connection=True",
                "ISOLATED-SQL"));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.Proceed,
            DiLifetimeSqlSafety.EvaluateSetup(
                DiLifetimeSqlSafety.OptInValue,
                "Server=isolated-di-lifetime;Database=master;Trusted_Connection=True;TrustServerCertificate=True",
                "ISOLATED-SQL"));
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
        Assert.Contains("Personnel", error.Message);
    }
}
