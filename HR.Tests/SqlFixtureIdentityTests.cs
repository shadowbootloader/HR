namespace HR.Tests;

/// <summary>
/// Offline regression coverage for residual I-1 machine-identity validation.
/// These tests never open a SQL connection.
/// </summary>
public class SqlFixtureIdentityTests
{
    [Theory]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData(".")]
    [InlineData("(local)")]
    [InlineData("(LOCAL)")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("[::1]")]
    [InlineData("0:0:0:0:0:0:0:1")]
    [InlineData(@"localhost\SQLEXPRESS")]
    [InlineData(@".\SQLEXPRESS")]
    [InlineData(@"(local)\SQLEXPRESS")]
    [InlineData(@"127.0.0.1\MSSQLSERVER")]
    [InlineData(@"(localdb)\MSSQLLocalDB")]
    [InlineData("localhost,1433")]
    [InlineData("tcp:localhost")]
    public void LocalAliases_AreRejectedAsExpectedServerIdentity(string identity)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.ValidateExpectedServerIdentity(identity));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));

        Assert.Equal(
            SqlFixtureSetupDecision.FailClosed,
            SqlFixtureSafety.EvaluateSetup(
                SqlFixtureSafety.LegacyOptInValue,
                SqlFixtureSafety.LegacyOptInValue,
                "Server=localhost;Database=master;Trusted_Connection=True",
                identity));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.FailClosed,
            DiLifetimeSqlSafety.EvaluateSetup(
                DiLifetimeSqlSafety.OptInValue,
                "Server=127.0.0.1;Database=master;Trusted_Connection=True",
                identity));

        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity(identity, identity, identity, "DEVBOX", null));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertInitializationServerIdentity(
                identity,
                "localhost",
                "DEVBOX",
                "DEVBOX",
                "DEVBOX",
                null,
                "DEVBOX"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupServerIdentity(
                identity,
                "127.0.0.1,1433",
                "DEVBOX",
                "DEVBOX",
                "DEVBOX",
                null,
                "DEVBOX"));
    }

    [Fact]
    public void RealMachineIdentity_IsAcceptedWhenReportedFieldsAgree()
    {
        SqlFixtureSafety.ValidateExpectedServerIdentity("DEVBOX");
        SqlFixtureSafety.ValidateExpectedServerIdentity(@"DEVBOX\SQLEXPRESS");
        SqlFixtureSafety.AssertServerIdentity("DEVBOX", "DEVBOX", "devbox", "DEVBOX", null);
        SqlFixtureSafety.AssertServerIdentity(@"DEVBOX\SQLEXPRESS", @"devbox\sqlexpress", @"DEVBOX\SQLEXPRESS", "DEVBOX", "SQLEXPRESS");
        SqlFixtureSafety.AssertConnectedServerIdentity(
            "DEVBOX",
            "localhost",
            "DEVBOX",
            "DEVBOX",
            "DEVBOX",
            null,
            "DEVBOX");
        SqlFixtureSafety.AssertConnectedServerIdentity(
            @"DEVBOX\SQLEXPRESS",
            @"localhost\SQLEXPRESS",
            @"DEVBOX\SQLEXPRESS",
            @"DEVBOX\SQLEXPRESS",
            "DEVBOX",
            "SQLEXPRESS",
            "DEVBOX");
    }

    [Theory]
    [InlineData("DEVBOX", "OTHERBOX", "OTHERBOX", "OTHERBOX", null)]
    [InlineData(@"DEVBOX\SQLEXPRESS", @"OTHERBOX\SQLEXPRESS", @"OTHERBOX\SQLEXPRESS", "OTHERBOX", "SQLEXPRESS")]
    [InlineData("DEVBOX", "DEVBOX", "DEVBOX", "OTHERBOX", null)]
    [InlineData(@"DEVBOX\SQLEXPRESS", @"DEVBOX\SQLEXPRESS", @"DEVBOX\SQLEXPRESS", "OTHERBOX", "SQLEXPRESS")]
    public void MismatchingMachineOrServerIdentity_IsRejected(
        string expected,
        string serverName,
        string serverProperty,
        string machineName,
        string? instanceName)
    {
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity(expected, serverName, serverProperty, machineName, instanceName));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertInitializationServerIdentity(
                expected,
                "localhost",
                serverName,
                serverProperty,
                machineName,
                instanceName,
                "DEVBOX"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupServerIdentity(
                expected,
                "127.0.0.1",
                serverName,
                serverProperty,
                machineName,
                instanceName,
                "DEVBOX"));
    }

    [Fact]
    public void LocalDbNamedAndAutomaticIdentities_AreMatchedStrictly()
    {
        SqlFixtureSafety.AssertServerIdentity(
            @"DEVBOX\MSSQLLocalDB",
            @"DEVBOX\MSSQLLocalDB",
            @"DEVBOX\MSSQLLocalDB",
            "DEVBOX",
            "MSSQLLocalDB");
        SqlFixtureSafety.AssertConnectedServerIdentity(
            @"DEVBOX\MSSQLLocalDB",
            @"(localdb)\MSSQLLocalDB",
            @"DEVBOX\MSSQLLocalDB",
            @"DEVBOX\MSSQLLocalDB",
            "DEVBOX",
            "MSSQLLocalDB",
            "DEVBOX");

        SqlFixtureSafety.AssertServerIdentity(
            "LOCALDB#A1B2C3D4",
            "LOCALDB#A1B2C3D4",
            "LOCALDB#A1B2C3D4",
            "DEVBOX",
            "MSSQLLocalDB");
        SqlFixtureSafety.AssertConnectedServerIdentity(
            "LOCALDB#A1B2C3D4",
            @"(localdb)\MSSQLLocalDB",
            "LOCALDB#A1B2C3D4",
            "LOCALDB#A1B2C3D4",
            "DEVBOX",
            "MSSQLLocalDB",
            "DEVBOX");

        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity(
                @"DEVBOX\MSSQLLocalDB",
                @"OTHERBOX\MSSQLLocalDB",
                @"OTHERBOX\MSSQLLocalDB",
                "OTHERBOX",
                "MSSQLLocalDB"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertConnectedServerIdentity(
                "LOCALDB#A1B2C3D4",
                @"(localdb)\MSSQLLocalDB",
                "LOCALDB#A1B2C3D4",
                "LOCALDB#A1B2C3D4",
                "OTHERBOX",
                "MSSQLLocalDB",
                "DEVBOX"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.ValidateExpectedServerIdentity(@"(localdb)\MSSQLLocalDB"));
    }

    [Theory]
    [InlineData("DEVBOX", "LOCALHOST", "DEVBOX", "DEVBOX", null)]
    [InlineData("DEVBOX", "DEVBOX", "LOCALHOST", "DEVBOX", null)]
    [InlineData("DEVBOX", "DEVBOX", "DEVBOX", "LOCALHOST", null)]
    [InlineData("DEVBOX", "REWRITTEN", "DEVBOX", "DEVBOX", null)]
    [InlineData("DEVBOX", "DEVBOX", "REWRITTEN", "DEVBOX", null)]
    [InlineData(@"DEVBOX\SQLEXPRESS", @"DEVBOX\SQLEXPRESS", @"DEVBOX\OTHER", "DEVBOX", "SQLEXPRESS")]
    public void RewrittenOrMismatchedServerNameFields_AreRejected(
        string expected,
        string serverName,
        string serverProperty,
        string machineName,
        string? instanceName)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity(expected, serverName, serverProperty, machineName, instanceName));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertInitializationServerIdentity(
                expected, "localhost", serverName, serverProperty, machineName, instanceName, "DEVBOX"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupServerIdentity(
                expected, "localhost,1433", serverName, serverProperty, machineName, instanceName, "DEVBOX"));
    }

    [Theory]
    [InlineData("localhost,1433", "localhost", "REMOTEBOX", "REMOTEBOX", "REMOTEBOX")]
    [InlineData("127.0.0.1,1433", "DEVBOX", "REMOTEBOX", "REMOTEBOX", "REMOTEBOX")]
    [InlineData("localhost", "localhost", "DEVBOX", "DEVBOX", "DEVBOX")]
    [InlineData("127.0.0.1", "127.0.0.1", "REMOTEBOX", "REMOTEBOX", "REMOTEBOX")]
    [InlineData("[::1],1433", "DEVBOX", "REMOTEBOX", "REMOTEBOX", "REMOTEBOX")]
    [InlineData(@"localhost\SQLEXPRESS", @"DEVBOX\SQLEXPRESS", @"REMOTEBOX\SQLEXPRESS", @"REMOTEBOX\SQLEXPRESS", "REMOTEBOX")]
    public void LoopbackTunnelOrPortForward_FailsClosed(
        string dataSource,
        string expectedIdentity,
        string serverName,
        string serverProperty,
        string machineName)
    {
        var instanceName = expectedIdentity.Contains('\\', StringComparison.Ordinal) ||
                           serverName.Contains('\\', StringComparison.Ordinal)
            ? "SQLEXPRESS"
            : null;

        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertInitializationServerIdentity(
                expectedIdentity,
                dataSource,
                serverName,
                serverProperty,
                machineName,
                instanceName,
                "DEVBOX"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupServerIdentity(
                expectedIdentity,
                dataSource,
                serverName,
                serverProperty,
                machineName,
                instanceName,
                "DEVBOX"));
    }

    [Theory]
    [InlineData(null, "DEVBOX", "DEVBOX", null)]
    [InlineData("DEVBOX", null, "DEVBOX", null)]
    [InlineData("DEVBOX", "DEVBOX", null, null)]
    [InlineData("", "DEVBOX", "DEVBOX", null)]
    [InlineData("DEVBOX", "", "DEVBOX", null)]
    [InlineData("DEVBOX", "DEVBOX", "", null)]
    [InlineData("   ", "DEVBOX", "DEVBOX", null)]
    [InlineData("DEVBOX", "   ", "DEVBOX", null)]
    [InlineData("DEVBOX", "DEVBOX", "   ", null)]
    [InlineData("DEVBOX", "DEVBOX", "DEVBOX", "   ")]
    public void MissingOrWhitespaceIdentityFields_AreRejected(
        string? serverName,
        string? serverProperty,
        string? machineName,
        string? instanceName)
    {
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity("DEVBOX", serverName, serverProperty, machineName, instanceName));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertInitializationServerIdentity(
                "DEVBOX", "localhost", serverName, serverProperty, machineName, instanceName, "DEVBOX"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupServerIdentity(
                "DEVBOX", "localhost", serverName, serverProperty, machineName, instanceName, "DEVBOX"));
    }

    [Fact]
    public void AmbiguousInstanceIdentity_IsRejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity(@"DEVBOX\SQLEXPRESS", @"DEVBOX\SQLEXPRESS", @"DEVBOX\SQLEXPRESS", "DEVBOX", null));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity("DEVBOX", "DEVBOX", "DEVBOX", "DEVBOX", "SQLEXPRESS"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertServerIdentity(@"DEVBOX\SQLEXPRESS", @"DEVBOX\SQLEXPRESS", @"DEVBOX\SQLEXPRESS", "DEVBOX", "OTHER"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.ValidateExpectedServerIdentity(" "));
    }

    [Fact]
    public void InitializationAndCleanup_EnforceIdenticalIdentityRules()
    {
        SqlFixtureSafety.AssertInitializationServerIdentity(
            "DEVBOX", "localhost,1433", "DEVBOX", "DEVBOX", "DEVBOX", null, "DEVBOX");
        SqlFixtureSafety.AssertCleanupServerIdentity(
            "DEVBOX", "localhost,1433", "DEVBOX", "DEVBOX", "DEVBOX", null, "DEVBOX");

        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertInitializationServerIdentity(
                "localhost", "localhost", "DEVBOX", "DEVBOX", "DEVBOX", null, "DEVBOX"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupServerIdentity(
                "localhost", "localhost", "DEVBOX", "DEVBOX", "DEVBOX", null, "DEVBOX"));

        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertInitializationServerIdentity(
                "DEVBOX", "127.0.0.1,1433", "REMOTEBOX", "REMOTEBOX", "REMOTEBOX", null, "DEVBOX"));
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertCleanupServerIdentity(
                "DEVBOX", "127.0.0.1,1433", "REMOTEBOX", "REMOTEBOX", "REMOTEBOX", null, "DEVBOX"));

        var catalog = File.ReadAllText(Path.Combine(FindTestsRoot(), "DisposableSqlCatalog.cs"));
        Assert.Contains("await ReadAndAssertServerAsync(master, _expectedServerIdentity)", catalog, StringComparison.Ordinal);
        Assert.Contains("AssertConnectedServerIdentity", catalog, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(catalog, "await ReadAndAssertServerAsync(master, _expectedServerIdentity)"));
        var safety = File.ReadAllText(Path.Combine(FindTestsRoot(), "SqlFixtureSafety.cs"));
        Assert.DoesNotContain("IsAllowlistedLocalHost(actualMachine)", safety, StringComparison.Ordinal);
        Assert.DoesNotContain("IsAllowlistedLocalHost(expectedMachine)", safety, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpectedRealIdentity_StillAllowsLoopbackDataSource()
    {
        Assert.Equal(
            SqlFixtureSetupDecision.Proceed,
            SqlFixtureSafety.EvaluateSetup(
                SqlFixtureSafety.LegacyOptInValue,
                SqlFixtureSafety.LegacyOptInValue,
                "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True",
                "DEVBOX"));
        Assert.Equal(
            DiLifetimeSqlSetupDecision.Proceed,
            DiLifetimeSqlSafety.EvaluateSetup(
                DiLifetimeSqlSafety.OptInValue,
                "Server=127.0.0.1,1433;Database=master;Trusted_Connection=True;TrustServerCertificate=True",
                @"DEVBOX\SQLEXPRESS"));
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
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
