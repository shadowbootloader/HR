using System.Data;
using System.Data.Common;

namespace HR.Tests;

public class RecoverySqlGuardTests
{
    private const string Servers = ".";
    private const string Identities = "LOCAL";
    private const string Database = "Database=HR_Recovery_Test";

    private static RecoveryIsolationTarget Isolate(string? connectionString)
        => RecoverySqlGuard.EnsureIsolated(connectionString, Servers, Identities);

    [Theory]
    [InlineData("Server=.;Database=HR_Recovery_Test;Trusted_Connection=True;TrustServerCertificate=True")]
    [InlineData("Server=.;Initial Catalog=HR_Recovery_Test_01")]
    [InlineData("Server=.;Database=HR_Recovery_Test;Trusted_Connection=True;")]
    [InlineData("server=.;database=HR_Recovery_Test;Trusted_Connection=True")]
    [InlineData("Server=.;Database=  HR_Recovery_Test  ;Trusted_Connection=True")]
    public void Allows_only_the_plain_recovery_name(string connectionString)
    {
        var target = Isolate(connectionString);
        Assert.StartsWith("HR_Recovery_Test", target.Catalog, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "empty")]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("this is not a connection string", "malformed")]
    [InlineData("Server=.;Database", "malformed")]
    [InlineData("Server=.;Trusted_Connection=True;TrustServerCertificate=True", "missing")]
    [InlineData("Server=.;Database=;Trusted_Connection=True", "empty")]
    [InlineData("Server=.;Initial Catalog=   ;Trusted_Connection=True", "empty")]
    [InlineData("Server=.;Database=Personnel;Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Initial Catalog=PERSONNEL;Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=  personnel  ;Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=[Personnel];Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=[  Personnel  ];Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=\"Personnel\";Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Initial Catalog=\"  PERSONNEL  \";Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=[[Personnel]];Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=Personnel_Backup;Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=PersonnelTest;Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=MyPersonnel;Trusted_Connection=True", "Personnel")]
    [InlineData("Server=.;Database=Personnel;Initial Catalog=HR_Recovery_Test;Trusted_Connection=True", "ambiguous")]
    [InlineData("Server=.;Initial Catalog=HR_Recovery_Test;Database=Personnel;Trusted_Connection=True", "ambiguous")]
    [InlineData("Server=.;Database=HR_Recovery_Test;Initial Catalog=OtherDb;Trusted_Connection=True", "ambiguous")]
    [InlineData("Server=.;Database=Personnel;Database=HR_Recovery_Test;Trusted_Connection=True", "ambiguous")]
    [InlineData("Server=.;Database=HR_Recovery_Test;Database=HR_Recovery_Test;Trusted_Connection=True", "ambiguous")]
    [InlineData("Server=.;Database=master;Trusted_Connection=True", "system")]
    [InlineData("Server=.;Initial Catalog=MASTER;Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=[master];Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=model;Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=msdb;Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=tempdb;Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=\"tempdb\";Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=mssqlsystemresource;Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=resource;Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=distribution;Trusted_Connection=True", "system")]
    [InlineData("Server=.;Database=HR;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=HR_Prod;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=HR_Recovery_Prod;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=AppDb;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=TestDb;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=Staging;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=MyDb;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=SomeOtherDb;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=hr_recovery_test;Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=[HR_Recovery_Test];Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;Database=\"HR_Recovery_Test\";Trusted_Connection=True", "not an isolated recovery database")]
    [InlineData("Server=.;AttachDbFilename=C:\\temp\\Personnel.mdf;Trusted_Connection=True", "AttachDbFilename")]
    [InlineData("Server=.;Database=HR_Recovery_Test;AttachDbFilename=C:\\temp\\Personnel.mdf;Trusted_Connection=True", "AttachDbFilename")]
    [InlineData("Server=.;Initial File Name=C:\\temp\\Personnel.mdf;Database=HR_Recovery_Test;Trusted_Connection=True", "AttachDbFilename")]
    public void Rejects_unsafe_or_non_recovery_names(string? connectionString, string reason)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Isolate(connectionString));
        Assert.Contains(reason, error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(";")]
    [InlineData(" ; ; ")]
    public void Rejects_a_missing_server_allowlist(string? allowedServers)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated(Valid(), allowedServers, Identities));
        Assert.Contains(RecoverySqlGuard.AllowedServersVariable, error.Message);
        Assert.Contains("empty", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(";")]
    [InlineData(" ; ; ")]
    public void Rejects_a_missing_server_identity_allowlist(string? allowedIdentities)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated(Valid(), Servers, allowedIdentities));
        Assert.Contains(RecoverySqlGuard.AllowedServerIdentitiesVariable, error.Message);
        Assert.Contains("empty", error.Message);
    }

    [Theory]
    [InlineData("localhost", "Server=localhost")]
    [InlineData("LocalHost", "Server=LOCALHOST")]
    [InlineData(".", "server=.")]
    [InlineData("127.0.0.1", "Data Source=127.0.0.1")]
    [InlineData(@"localhost\SQLEXPRESS", @"Address=localhost\SQLEXPRESS")]
    public void Allows_a_direct_server_when_it_is_allowlisted(string allowedServers, string serverClause)
    {
        var target = RecoverySqlGuard.EnsureIsolated(
            serverClause + ";" + Database,
            allowedServers,
            Identities);
        Assert.Equal("HR_Recovery_Test", target.Catalog);
    }

    [Fact]
    public void Matches_server_allowlist_entries_without_regard_to_case()
    {
        var target = RecoverySqlGuard.EnsureIsolated(
            "Addr=MyHost;" + Database,
            " other ; myhost ",
            " Box ; box ");
        Assert.Equal("HR_Recovery_Test", target.Catalog);
        Assert.Contains(target.AllowedServerIdentities, entry =>
            string.Equals(entry, "box", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Rejects_a_direct_server_that_is_not_allowlisted()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated("Server=prod.example;" + Database, "localhost", Identities));
        Assert.Contains("not allowlisted", error.Message);
    }

    [Theory]
    [InlineData("myhost", "Server=tcp:myhost")]
    [InlineData("myhost", "Server=TCP:MyHost")]
    [InlineData("tcp:myhost", "Server=tcp:myhost")]
    [InlineData("TCP:MyHost", "Data Source=tcp:myhost")]
    public void Allows_one_tcp_prefix_when_the_target_is_allowlisted(string allowedServers, string serverClause)
    {
        RecoverySqlGuard.EnsureIsolated(serverClause + ";" + Database, allowedServers, Identities);
    }

    [Theory]
    [InlineData("other", "Server=tcp:myhost")]
    [InlineData("tcp:other", "Server=tcp:myhost")]
    public void Rejects_tcp_when_the_target_is_not_allowlisted(string allowedServers, string serverClause)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated(serverClause + ";" + Database, allowedServers, Identities));
        Assert.Contains("not allowlisted", error.Message);
    }

    [Theory]
    [InlineData("Server=tcp:")]
    [InlineData("Server=tcp:   ")]
    [InlineData("Server=TCP:")]
    [InlineData("Server=tcp:tcp:myhost")]
    [InlineData("Server=tcp:TCP:myhost")]
    [InlineData("Server=tcp:foo:myhost")]
    public void Rejects_a_malformed_tcp_target(string serverClause)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated(
                serverClause + ";" + Database,
                "myhost;tcp:myhost;foo:myhost",
                Identities));
        Assert.Contains("tcp", error.Message);
        Assert.Contains("malformed", error.Message);
    }

    [Theory]
    [InlineData("Server=admin:localhost")]
    [InlineData("Server=ADMIN:localhost")]
    [InlineData("Data Source=np:localhost")]
    [InlineData(@"Addr=np:\\.\pipe\SQL\query")]
    [InlineData("Network Address=lpc:localhost")]
    [InlineData("Server=LPC:localhost")]
    [InlineData("Server=foo:localhost")]
    [InlineData("Server=Foo:localhost")]
    public void Rejects_admin_np_lpc_and_unknown_protocols(string serverClause)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated(
                serverClause + ";" + Database,
                "localhost;admin:localhost;np:localhost;lpc:localhost;foo:localhost",
                Identities));
        Assert.Contains("protocol", error.Message);
    }

    [Fact]
    public void Rejects_a_missing_server_key()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated(Database, "localhost", Identities));
        Assert.Contains("server target is missing", error.Message);
    }

    [Fact]
    public void Rejects_an_empty_server_value()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated("Server=;" + Database, ".", Identities));
        Assert.Contains("server target is empty", error.Message);
    }

    [Theory]
    [InlineData("Server=a;Data Source=a")]
    [InlineData("Server=a;Data Source=b")]
    [InlineData("Server=a;Address=a")]
    [InlineData("Server=a;Addr=b")]
    [InlineData("Addr=a;Network Address=a")]
    [InlineData("Data Source=a;Data Source=a")]
    [InlineData("Server=a;Server=a")]
    [InlineData("Address=a;Network Address=a")]
    public void Rejects_duplicate_or_aliased_server_keys(string servers)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated(servers + ";" + Database, "a;b", Identities));
        Assert.Contains("server target is ambiguous", error.Message);
    }

    [Theory]
    [InlineData("Failover Partner=prod.example")]
    [InlineData("failover partner=prod.example")]
    [InlineData("FailoverPartner=prod.example")]
    [InlineData("Failover_Partner=prod.example")]
    public void Rejects_failover_partner(string clause)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Isolate(Valid(clause)));
        Assert.Contains("Failover Partner", error.Message);
        Assert.DoesNotContain("SPN", error.Message);
    }

    [Theory]
    [InlineData("Failover Partner SPN=spn")]
    [InlineData("FailoverPartnerSPN=spn")]
    [InlineData("Failover_Partner_SPN=spn")]
    public void Rejects_failover_partner_spn(string clause)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Isolate(Valid(clause)));
        Assert.Contains("Failover Partner SPN", error.Message);
    }

    [Theory]
    [InlineData("User Instance=true")]
    [InlineData("User Instance=TRUE")]
    [InlineData("User Instance=yes")]
    public void Rejects_an_enabled_user_instance(string clause)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Isolate(Valid(clause)));
        Assert.Contains("User Instance", error.Message);
    }

    [Theory]
    [InlineData("User Instance=false")]
    [InlineData("User Instance=no")]
    public void Allows_a_disabled_user_instance(string clause)
    {
        var target = Isolate(Valid(clause));
        Assert.Equal("HR_Recovery_Test", target.Catalog);
    }

    [Theory]
    [InlineData("Extended Properties=C:\\temp\\Personnel.mdf")]
    [InlineData("extended properties=C:\\temp\\Personnel.mdf")]
    public void Rejects_extended_properties_as_an_attach_path(string clause)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Isolate(Valid(clause)));
        Assert.Contains("AttachDbFilename", error.Message);
    }

    [Fact]
    public void Accepts_a_default_instance_identity()
    {
        RecoverySqlGuard.VerifyConnectedIdentity(
            new RecoveryServerIdentity("HR_Recovery_Test", "DevBox", "DEVBOX", null),
            "HR_Recovery_Test",
            ["devbox"]);
    }

    [Fact]
    public void Accepts_a_named_instance_identity_ignoring_case()
    {
        RecoverySqlGuard.VerifyConnectedIdentity(
            new RecoveryServerIdentity("HR_Recovery_Test", "devbox\\SQLEXPRESS", "DEVBOX", "sqlexpress"),
            "HR_Recovery_Test",
            [" other ", "DEVBOX\\SQLEXPRESS"]);
    }

    [Fact]
    public void Accepts_a_blank_instance_name_as_a_default_instance()
    {
        RecoverySqlGuard.VerifyConnectedIdentity(
            new RecoveryServerIdentity("HR_Recovery_Test", "DEVBOX", "DevBox", "   "),
            "HR_Recovery_Test",
            ["devbox"]);
    }

    [Theory]
    [InlineData("Personnel")]
    [InlineData("master")]
    [InlineData("HR_Recovery_Test_Other")]
    [InlineData("hr_recovery_test")]
    public void Rejects_a_database_name_that_is_not_the_expected_catalog(string databaseName)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.VerifyConnectedIdentity(
                new RecoveryServerIdentity(databaseName, "DEVBOX", "DEVBOX", null),
                "HR_Recovery_Test",
                ["DEVBOX"]));
        Assert.Contains("DB_NAME()", error.Message);
    }

    [Fact]
    public void Rejects_a_server_identity_that_is_not_allowlisted()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.VerifyConnectedIdentity(
                new RecoveryServerIdentity("HR_Recovery_Test", "DEVBOX", "DEVBOX", null),
                "HR_Recovery_Test",
                ["OTHER"]));
        Assert.Contains("not an allowed server identity", error.Message);
    }

    [Theory]
    [InlineData(null, "DEVBOX", "DEVBOX", "DB_NAME()")]
    [InlineData("   ", "DEVBOX", "DEVBOX", "DB_NAME()")]
    [InlineData("HR_Recovery_Test", null, "DEVBOX", "ServerName")]
    [InlineData("HR_Recovery_Test", "  ", "DEVBOX", "ServerName")]
    [InlineData("HR_Recovery_Test", "DEVBOX", null, "MachineName")]
    [InlineData("HR_Recovery_Test", "DEVBOX", "   ", "MachineName")]
    public void Rejects_a_missing_identity_field(string? database, string? server, string? machine, string reason)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.VerifyConnectedIdentity(
                new RecoveryServerIdentity(database, server, machine, null),
                "HR_Recovery_Test",
                ["DEVBOX"]));
        Assert.Contains(reason, error.Message);
        Assert.Contains("empty", error.Message);
    }

    [Fact]
    public void Rejects_an_empty_server_identity_allowlist_after_connect()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.VerifyConnectedIdentity(
                new RecoveryServerIdentity("HR_Recovery_Test", "DEVBOX", "DEVBOX", null),
                "HR_Recovery_Test",
                ["", "   "]));
        Assert.Contains(RecoverySqlGuard.AllowedServerIdentitiesVariable, error.Message);
    }

    [Theory]
    [InlineData("DEVBOX", "OTHER", null)]
    [InlineData("DEVBOX\\SQLEXPRESS", "DEVBOX", "OTHER")]
    [InlineData("OTHER\\SQLEXPRESS", "DEVBOX", "SQLEXPRESS")]
    [InlineData("DEVBOX\\SQLEXPRESS", "DEVBOX", null)]
    public void Rejects_a_machine_or_instance_that_does_not_compose_the_server_name(
        string serverName,
        string machineName,
        string? instanceName)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.VerifyConnectedIdentity(
                new RecoveryServerIdentity("HR_Recovery_Test", serverName, machineName, instanceName),
                "HR_Recovery_Test",
                [serverName]));
        Assert.Contains("does not match MachineName", error.Message);
    }

    [Fact]
    public async Task Closes_the_connection_and_skips_ddl_when_the_identity_check_fails()
    {
        var connection = new ProbeConnection();
        var ddl = false;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RecoverySqlGuard.ExecuteAfterVerifiedIdentityAsync(
                connection,
                _ => Task.FromResult(new RecoveryServerIdentity("Personnel", "DEVBOX", "DEVBOX", null)),
                "HR_Recovery_Test",
                ["DEVBOX"],
                _ =>
                {
                    ddl = true;
                    return Task.CompletedTask;
                }));

        Assert.Contains("DB_NAME()", error.Message);
        Assert.False(ddl);
        Assert.True(connection.Released);
    }

    [Fact]
    public async Task Closes_the_connection_and_skips_ddl_when_the_identity_read_fails()
    {
        var connection = new ProbeConnection();
        var ddl = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RecoverySqlGuard.ExecuteAfterVerifiedIdentityAsync(
                connection,
                _ => throw new InvalidOperationException("identity read failed"),
                "HR_Recovery_Test",
                ["DEVBOX"],
                _ =>
                {
                    ddl = true;
                    return Task.CompletedTask;
                }));

        Assert.False(ddl);
        Assert.True(connection.Released);
    }

    [Fact]
    public async Task Runs_ddl_only_after_the_connected_identity_matches()
    {
        var connection = new ProbeConnection();
        var ddl = false;
        await RecoverySqlGuard.ExecuteAfterVerifiedIdentityAsync(
            connection,
            _ => Task.FromResult(new RecoveryServerIdentity("HR_Recovery_Test", "DEVBOX\\SQLEXPRESS", "DEVBOX", "SQLEXPRESS")),
            "HR_Recovery_Test",
            ["devbox\\sqlexpress"],
            _ =>
            {
                ddl = true;
                return Task.CompletedTask;
            });

        Assert.True(ddl);
        Assert.False(connection.Released);
    }

    private static string Valid(string? extra = null)
        => extra == null
            ? "Server=.;" + Database + ";Trusted_Connection=True"
            : "Server=.;" + Database + ";" + extra + ";Trusted_Connection=True";

    private sealed class ProbeConnection : DbConnection
    {
        public bool Released { get; private set; }
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = "";
        public override string Database => "";
        public override string DataSource => "";
        public override string ServerVersion => "";
        public override ConnectionState State => ConnectionState.Open;
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() => Released = true;
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
            => throw new NotSupportedException();
        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Released = true;
            base.Dispose(disposing);
        }
    }
}
