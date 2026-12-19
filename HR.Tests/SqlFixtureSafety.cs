using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace HR.Tests;

internal enum SqlFixtureSetupDecision
{
    SkipOffline,
    FailClosed,
    Proceed
}

/// <summary>
/// Shared fail-closed policy for SQL test fixtures.
/// Validation methods never open a SQL connection.
/// </summary>
internal static class SqlFixtureSafety
{
    public const string ProductionDatabaseName = "Personnel";
    public const string LegacyDatabasePrefix = "HR_TEST_";
    public const string LifetimeDatabasePrefix = "HR_DI_LIFETIME_";

    public const string LegacyOptInVariable = "HR_TEST_SQL_OPT_IN";
    public const string LegacyOptInValue = "CREATE_DISPOSABLE_HR_TEST_DATABASE";
    public const string LegacyConnectionVariable = "HR_TEST_SQL";
    public const string LegacyServerIdentityVariable = "HR_TEST_SQL_SERVER_IDENTITY";

    public const string LifetimeOptInVariable = "HR_DI_LIFETIME_SQL_OPT_IN";
    public const string LifetimeOptInValue = "CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE";
    public const string LifetimeConnectionVariable = "HR_DI_LIFETIME_SQL";
    public const string LifetimeServerIdentityVariable = "HR_DI_LIFETIME_SQL_SERVER_IDENTITY";

    private static readonly Regex LegacyNamePattern = new(
        "^HR_TEST_[0-9A-F]{32}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex LifetimeNamePattern = new(
        "^HR_DI_LIFETIME_[0-9A-F]{32}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex InstanceNamePattern = new(
        "^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex LocalDbAutomaticIdentityPattern = new(
        "^LOCALDB#[A-Z0-9]{1,128}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> OperationalSeedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppUser",
        "UserRole",
        "Employee",
        "EmployeeSupplement",
        "EmployeeSelfAssessment",
        "Department",
        "Document",
        "PersonFile",
        "AssessmentAttempt",
        "AssessmentAnswer",
        "AssessmentAssignment"
    };

    public static SqlFixtureSetupDecision EvaluateSetup(
        string? optIn,
        string requiredOptInValue,
        string? connection,
        string? serverIdentity)
    {
        if (string.IsNullOrWhiteSpace(optIn))
            return SqlFixtureSetupDecision.SkipOffline;

        if (!string.Equals(optIn.Trim(), requiredOptInValue, StringComparison.Ordinal))
            return SqlFixtureSetupDecision.FailClosed;

        if (string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(serverIdentity))
            return SqlFixtureSetupDecision.FailClosed;

        try
        {
            ValidateConfiguredConnection(connection);
            ValidateExpectedServerIdentity(serverIdentity);
            return SqlFixtureSetupDecision.Proceed;
        }
        catch (InvalidOperationException)
        {
            return SqlFixtureSetupDecision.FailClosed;
        }
    }

    public static string CreateUniqueDatabaseName(string prefix)
    {
        var name = prefix + Guid.NewGuid().ToString("N").ToUpperInvariant();
        ValidateDatabaseName(name, prefix);
        return name;
    }

    public static void ValidateDatabaseName(string? name, string prefix)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            IsProductionDatabaseName(name) ||
            IsSystemDatabaseName(name) ||
            !NamePatternFor(prefix).IsMatch(name))
        {
            throw new InvalidOperationException(
                "SQL fixture database name must use prefix " + prefix + " and a 32-character unique token.");
        }
    }

    public static string QuoteValidatedDatabaseName(string name, string prefix)
    {
        ValidateDatabaseName(name, prefix);
        return "[" + name + "]";
    }

    public static void AssertNoCollision(bool databaseExists)
    {
        if (databaseExists)
        {
            throw new InvalidOperationException(
                "Generated test database name already exists; creation aborted without drop or reuse.");
        }
    }

    public static void ValidateConfiguredConnection(string connectionString)
    {
        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("SQL test connection string is invalid.", ex);
        }

        ValidateConnectionDestinations(builder, requireAllowlistedDataSource: true);

        AssertNotProductionCatalog(builder.InitialCatalog);
        if (!string.IsNullOrWhiteSpace(builder.InitialCatalog) &&
            !string.Equals(builder.InitialCatalog, "master", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "SQL test connection strings may target master or omit the catalog; other catalogs are rejected.");
        }
    }

    /// <summary>
    /// Rejects failover, attach-file, context, and multi-destination keys before any connection is opened.
    /// SqlConnectionStringBuilder maps Server, Data Source, Addr, Address, and Network Address onto DataSource,
    /// and maps Initial File Name onto AttachDBFilename.
    /// </summary>
    public static void ValidateConnectionDestinations(
        SqlConnectionStringBuilder builder,
        bool requireAllowlistedDataSource)
    {
        if (HasContextConnection(builder))
        {
            throw new InvalidOperationException("Context Connection is not allowed for SQL test fixtures.");
        }

        if (requireAllowlistedDataSource && string.IsNullOrWhiteSpace(builder.DataSource))
        {
            throw new InvalidOperationException("SQL test server is not specified.");
        }

        if (!string.IsNullOrWhiteSpace(builder.DataSource))
            ValidateLocalDataSource(builder.DataSource);

        if (!string.IsNullOrWhiteSpace(builder.FailoverPartner))
        {
            throw new InvalidOperationException(
                "Failover Partner is not allowed for SQL test fixtures; alternate destinations are rejected before connect.");
        }

        if (!string.IsNullOrWhiteSpace(builder.AttachDBFilename))
        {
            throw new InvalidOperationException("AttachDbFilename is not allowed for SQL test fixtures.");
        }

        if (builder.UserInstance)
        {
            throw new InvalidOperationException("User Instance attach destinations are not allowed for SQL test fixtures.");
        }

        if (builder.MultiSubnetFailover)
        {
            throw new InvalidOperationException(
                "MultiSubnetFailover is not allowed for SQL test fixtures; unvalidated multi-subnet destinations are rejected.");
        }

        if (builder.ApplicationIntent == ApplicationIntent.ReadOnly)
        {
            throw new InvalidOperationException(
                "ApplicationIntent=ReadOnly is not allowed for SQL test fixtures; secondary routing is rejected.");
        }
    }

    public static SqlConnectionStringBuilder ParseAndSanitizeConfiguredConnection(string connectionString)
    {
        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("SQL test connection string is invalid.", ex);
        }

        ValidateConnectionDestinations(builder, requireAllowlistedDataSource: true);
        ClearUnvalidatedDestinations(builder);
        ValidateConnectionDestinations(builder, requireAllowlistedDataSource: true);
        return builder;
    }

    public static void ClearUnvalidatedDestinations(SqlConnectionStringBuilder builder)
    {
        builder.FailoverPartner = string.Empty;
        builder.AttachDBFilename = string.Empty;
        builder.UserInstance = false;
        builder.MultiSubnetFailover = false;
        if (builder.ContainsKey("Context Connection"))
            builder["Context Connection"] = false;
        if (builder.ApplicationIntent == ApplicationIntent.ReadOnly)
            builder.ApplicationIntent = ApplicationIntent.ReadWrite;
    }

    private static bool HasContextConnection(SqlConnectionStringBuilder builder)
    {
        if (!builder.ContainsKey("Context Connection"))
            return false;

        var value = builder["Context Connection"];
        if (value is bool flag)
            return flag;
        return bool.TryParse(Convert.ToString(value), out var parsed) && parsed;
    }

    public static void ValidateLocalDataSource(string dataSource)
    {
        if (string.IsNullOrWhiteSpace(dataSource))
        {
            throw new InvalidOperationException("SQL test data source is empty.");
        }

        var value = dataSource.Trim();
        if (value.Contains(',', StringComparison.Ordinal) && value.StartsWith("np:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Named-pipe SQL data sources cannot include a TCP port.");
        }

        if (value.StartsWith("np:", StringComparison.OrdinalIgnoreCase))
        {
            ValidateLocalNamedPipe(value[3..].Trim());
            return;
        }

        if (value.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
            value = value[4..].Trim();
        else if (value.StartsWith("lpc:", StringComparison.OrdinalIgnoreCase))
            value = value[4..].Trim();
        else if (value.StartsWith("admin:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Admin SQL protocol aliases are not allowlisted.");

        SplitHostPort(value, out var hostAndInstance, out var port);
        if (port != null && (port < 1 || port > 65535))
        {
            throw new InvalidOperationException("SQL test port is outside the valid range.");
        }

        SplitHostInstance(hostAndInstance, out var host, out var instance);
        host = UnwrapIpv6(host);

        if (IsLocalDbHost(host))
        {
            if (string.IsNullOrWhiteSpace(instance) || !InstanceNamePattern.IsMatch(instance))
            {
                throw new InvalidOperationException("LocalDB data sources must use (localdb)\\InstanceName.");
            }

            return;
        }

        if (!IsAllowlistedLocalHost(host))
        {
            throw new InvalidOperationException(
                "SQL test data source '" + dataSource + "' is not an allowlisted local or loopback instance.");
        }

        if (!string.IsNullOrWhiteSpace(instance) && !InstanceNamePattern.IsMatch(instance))
        {
            throw new InvalidOperationException("SQL named instance contains unrecognized characters.");
        }
    }

    public static void ValidateExpectedServerIdentity(string identity)
    {
        if (string.IsNullOrWhiteSpace(identity) || identity.Trim().Length < 2)
        {
            throw new InvalidOperationException("Expected SQL server identity must be set explicitly.");
        }

        var value = identity.Trim();
        if (value.Contains(',', StringComparison.Ordinal) ||
            value.Contains('/', StringComparison.Ordinal) ||
            value.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("lpc:", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("np:", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("admin:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Expected SQL server identity must be the real SQL Server name, not a protocol, port, or pipe alias.");
        }

        SplitHostInstance(value, out var host, out var instance);
        host = UnwrapIpv6(host);
        if (IsRejectedExpectedIdentityHost(host))
        {
            throw new InvalidOperationException(
                "Expected SQL server identity cannot use a local alias such as localhost, ., (local), 127.0.0.1, ::1, or (localdb). Supply the real SERVERPROPERTY('ServerName') / @@SERVERNAME value.");
        }

        if (string.IsNullOrWhiteSpace(host) ||
            (host.Trim().Length < 2 && !IsLocalDbAutomaticIdentity(host)))
        {
            throw new InvalidOperationException("Expected SQL server identity machine name is missing or unverifiable.");
        }

        if (!string.IsNullOrWhiteSpace(instance) && !InstanceNamePattern.IsMatch(instance))
        {
            throw new InvalidOperationException("Expected SQL server identity instance name contains unrecognized characters.");
        }

        if (IsLocalDbAutomaticIdentity(host) && !string.IsNullOrWhiteSpace(instance))
        {
            throw new InvalidOperationException(
                "LocalDB automatic identity LOCALDB#... cannot include a separate instance suffix.");
        }
    }

    public static string BuildMasterConnection(string configured)
    {
        ValidateConfiguredConnection(configured);
        var builder = ParseAndSanitizeConfiguredConnection(configured);
        builder.InitialCatalog = "master";
        ClearUnvalidatedDestinations(builder);
        AssertNotProductionCatalog(builder.InitialCatalog);
        ValidateConnectionDestinations(builder, requireAllowlistedDataSource: true);
        if (!string.IsNullOrWhiteSpace(builder.FailoverPartner) ||
            !string.IsNullOrWhiteSpace(builder.AttachDBFilename) ||
            HasContextConnection(builder) ||
            builder.MultiSubnetFailover)
        {
            throw new InvalidOperationException(
                "Master connection retained an unvalidated destination after sanitization.");
        }

        return builder.ConnectionString;
    }

    public static string BuildTestConnection(string configured, string databaseName, string prefix)
    {
        ValidateConfiguredConnection(configured);
        ValidateDatabaseName(databaseName, prefix);
        var builder = ParseAndSanitizeConfiguredConnection(configured);
        builder.InitialCatalog = databaseName;
        builder.MultipleActiveResultSets = true;
        ClearUnvalidatedDestinations(builder);
        AssertNotProductionCatalog(builder.InitialCatalog);
        ValidateDatabaseName(builder.InitialCatalog, prefix);
        ValidateConnectionDestinations(builder, requireAllowlistedDataSource: true);
        if (!string.IsNullOrWhiteSpace(builder.FailoverPartner) ||
            !string.IsNullOrWhiteSpace(builder.AttachDBFilename) ||
            HasContextConnection(builder) ||
            builder.MultiSubnetFailover)
        {
            throw new InvalidOperationException(
                "Test connection retained an unvalidated destination after sanitization.");
        }

        return builder.ConnectionString;
    }

    public static void AssertTestConnectionString(string connectionString, string prefix)
    {
        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("SQL test connection string is invalid.", ex);
        }

        ValidateConnectionDestinations(builder, requireAllowlistedDataSource: true);
        AssertNotProductionCatalog(builder.InitialCatalog);
        ValidateDatabaseName(builder.InitialCatalog, prefix);
        if (!string.IsNullOrWhiteSpace(builder.FailoverPartner))
        {
            throw new InvalidOperationException(
                "Published SQL test connection still contains a Failover Partner destination.");
        }
    }

    public static void AssertOpenCatalog(SqlConnection connection, string expectedCatalog, string prefix)
    {
        if (IsProductionDatabaseName(connection.Database))
        {
            throw new InvalidOperationException("Open SQL connection catalog is Personnel; operation aborted.");
        }

        if (!string.Equals(expectedCatalog, "master", StringComparison.OrdinalIgnoreCase))
            ValidateDatabaseName(expectedCatalog, prefix);

        if (!string.Equals(connection.Database, expectedCatalog, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Open SQL catalog does not match the fixture target.");
        }
    }

    public static void AssertNotProductionCatalog(string? catalog)
    {
        if (IsProductionDatabaseName(catalog))
        {
            throw new InvalidOperationException("Database Personnel is never a SQL fixture target or fallback.");
        }
    }

    public static bool IsProductionDatabaseName(string? name)
        => string.Equals(UnwrapIdentifier(name), ProductionDatabaseName, StringComparison.OrdinalIgnoreCase);

    public static string NormalizeIdentity(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var trimmed = value.Trim();
        if (trimmed.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("lpc:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[4..].Trim();
        }

        return trimmed.ToUpperInvariant();
    }

    public static string BuildServerFingerprint(
        string? serverName,
        string? serverProperty,
        string? machineName,
        string? instanceName)
    {
        return string.Join(
            "|",
            NormalizeIdentity(serverName),
            NormalizeIdentity(serverProperty),
            NormalizeIdentity(machineName),
            NormalizeIdentity(instanceName));
    }

    public static void AssertServerIdentity(
        string expectedIdentity,
        string? serverName,
        string? serverProperty,
        string? machineName,
        string? instanceName)
    {
        ValidateExpectedServerIdentity(expectedIdentity);
        RequireReportedIdentityField(serverName, "@@SERVERNAME");
        RequireReportedIdentityField(serverProperty, "SERVERPROPERTY('ServerName')");
        RequireReportedIdentityField(machineName, "SERVERPROPERTY('MachineName')");
        if (instanceName != null && instanceName.Length > 0 && string.IsNullOrWhiteSpace(instanceName))
        {
            throw new InvalidOperationException("SQL instance identity is whitespace; identity is unverifiable.");
        }

        var expected = NormalizeServerIdentity(expectedIdentity);
        var reportedServerName = NormalizeServerIdentity(serverName);
        var reportedServerProperty = NormalizeServerIdentity(serverProperty);
        var reportedMachine = NormalizeMachineIdentity(machineName);
        var reportedInstance = string.IsNullOrWhiteSpace(instanceName)
            ? string.Empty
            : NormalizeIdentity(instanceName);

        if (!string.Equals(reportedServerName, reportedServerProperty, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "SQL @@SERVERNAME disagrees with SERVERPROPERTY('ServerName'); rewritten or spoofed identity is rejected.");
        }

        if (!string.Equals(expected, reportedServerProperty, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("SQL server identity does not match the expected value.");
        }

        if (IsRejectedExpectedIdentityHost(reportedMachine) ||
            IsRejectedExpectedIdentityHost(MachinePart(reportedServerName)) ||
            IsRejectedExpectedIdentityHost(MachinePart(reportedServerProperty)) ||
            IsRejectedExpectedIdentityHost(MachinePart(expected)))
        {
            throw new InvalidOperationException(
                "SQL machine identity cannot be proven with a local alias such as localhost, ., (local), 127.0.0.1, or ::1.");
        }

        var expectedMachine = MachinePart(expected);
        var serverMachine = MachinePart(reportedServerProperty);
        var localDbAutomatic = IsLocalDbAutomaticIdentity(reportedServerProperty);
        if (localDbAutomatic)
        {
            if (!IsLocalDbAutomaticIdentity(expected) ||
                !IsLocalDbAutomaticIdentity(reportedServerName) ||
                IsLocalDbAutomaticIdentity(reportedMachine))
            {
                throw new InvalidOperationException(
                    "LocalDB automatic identity is incomplete or inconsistent with SERVERPROPERTY('MachineName').");
            }
        }
        else if (!string.Equals(reportedMachine, expectedMachine, StringComparison.Ordinal) ||
                 !string.Equals(reportedMachine, serverMachine, StringComparison.Ordinal) ||
                 !string.Equals(expectedMachine, serverMachine, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("SQL machine identity does not match the expected server identity.");
        }

        AssertInstanceIdentity(expected, reportedServerProperty, reportedInstance, localDbAutomatic);
    }

    /// <summary>
    /// Shared initialize/cleanup identity gate. Connection strings may use loopback
    /// hosts, but the answering server must report this computer's real machine name.
    /// </summary>
    public static void AssertConnectedServerIdentity(
        string expectedIdentity,
        string dataSource,
        string? serverName,
        string? serverProperty,
        string? machineName,
        string? instanceName,
        string? localMachineName = null)
    {
        AssertServerIdentity(expectedIdentity, serverName, serverProperty, machineName, instanceName);
        ValidateLocalDataSource(dataSource);

        var localMachine = NormalizeMachineIdentity(
            string.IsNullOrWhiteSpace(localMachineName) ? Environment.MachineName : localMachineName);
        if (string.IsNullOrWhiteSpace(localMachine) || IsRejectedExpectedIdentityHost(localMachine))
        {
            throw new InvalidOperationException(
                "Local machine identity is missing or is a local alias; SQL fixture identity cannot be verified.");
        }

        var reportedMachine = NormalizeMachineIdentity(machineName);
        if (!string.Equals(reportedMachine, localMachine, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "SQL machine identity does not match this computer; loopback tunnels, port forwards, and redirected local aliases are rejected.");
        }
    }

    public static void AssertInitializationServerIdentity(
        string expectedIdentity,
        string dataSource,
        string? serverName,
        string? serverProperty,
        string? machineName,
        string? instanceName,
        string? localMachineName = null)
        => AssertConnectedServerIdentity(
            expectedIdentity,
            dataSource,
            serverName,
            serverProperty,
            machineName,
            instanceName,
            localMachineName);

    public static void AssertCleanupServerIdentity(
        string expectedIdentity,
        string dataSource,
        string? serverName,
        string? serverProperty,
        string? machineName,
        string? instanceName,
        string? localMachineName = null)
        => AssertConnectedServerIdentity(
            expectedIdentity,
            dataSource,
            serverName,
            serverProperty,
            machineName,
            instanceName,
            localMachineName);

    public static void AssertServerFingerprint(string expectedFingerprint, string actualFingerprint)
    {
        if (string.IsNullOrWhiteSpace(expectedFingerprint) ||
            string.IsNullOrWhiteSpace(actualFingerprint) ||
            !string.Equals(expectedFingerprint, actualFingerprint, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("SQL server fingerprint changed; cleanup refused.");
        }
    }

    public static void AssertCleanupTarget(
        string? databaseName,
        string prefix,
        bool createdByThisFixture,
        string? expectedName,
        bool ownershipMarkerWritten)
    {
        if (!createdByThisFixture || !ownershipMarkerWritten)
        {
            throw new InvalidOperationException(
                DescribeCleanupRefusal(
                    databaseName,
                    prefix,
                    createdByThisFixture,
                    ownershipMarkerWritten,
                    serverIdentity: null,
                    serverFingerprint: null));
        }

        ValidateDatabaseName(databaseName, prefix);
        ValidateDatabaseName(expectedName, prefix);
        if (!string.Equals(databaseName, expectedName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Cleanup database name does not match the name created by this fixture.");
        }
    }

    public static void AssertOwnershipMarker(
        Guid expectedInstanceId,
        string expectedDatabaseName,
        Guid? markerInstanceId,
        string? markerDatabaseName,
        int markerRowCount)
    {
        if (markerRowCount != 1 || markerInstanceId == null || string.IsNullOrWhiteSpace(markerDatabaseName))
        {
            throw new InvalidOperationException("Ownership marker is missing or not unique; drop refused.");
        }

        if (markerInstanceId.Value != expectedInstanceId ||
            !string.Equals(markerDatabaseName, expectedDatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Ownership marker does not match this fixture instance; drop refused.");
        }
    }

    public static string DescribeCleanupRefusal(
        string? databaseName,
        string prefix,
        bool createdByThisFixture,
        bool ownershipMarkerWritten,
        string? serverIdentity,
        string? serverFingerprint)
    {
        var name = string.IsNullOrWhiteSpace(databaseName) ? "(unnamed)" : databaseName.Trim();
        var identity = string.IsNullOrWhiteSpace(serverIdentity) ? "(unrecorded)" : serverIdentity.Trim();
        var fingerprint = string.IsNullOrWhiteSpace(serverFingerprint) ? "(unrecorded)" : serverFingerprint.Trim();
        var state = "createdByThisFixture=" + createdByThisFixture +
                    "; ownershipMarkerWritten=" + ownershipMarkerWritten +
                    "; prefix=" + prefix;
        return "Cleanup refused; disposable catalog left untouched. " +
               "database=" + name +
               "; serverIdentity=" + identity +
               "; serverFingerprint=" + fingerprint +
               "; state={" + state + "}. " +
               "Ownership was not verified, so the catalog was not dropped.";
    }

    public static string DescribeMarkerWriteFailure(
        string databaseName,
        string prefix,
        string? serverIdentity,
        string? serverFingerprint,
        string failure)
    {
        ValidateDatabaseName(databaseName, prefix);
        return "Ownership marker write failed after CREATE DATABASE. " +
               DescribeCleanupRefusal(
                   databaseName,
                   prefix,
                   createdByThisFixture: true,
                   ownershipMarkerWritten: false,
                   serverIdentity,
                   serverFingerprint) +
               " Marker failure: " + failure;
    }

    public static IReadOnlyList<string> SplitSqlBatches(string script)
    {
        AssertSqlLexicalFormIsClosed(script);
        var batches = new List<string>();
        var current = new StringBuilder();
        var i = 0;
        while (i < script.Length)
        {
            if (TrySkipCommentOrString(script, ref i, current))
                continue;

            if (IsGoBatchSeparator(script, i, out var separatorLength))
            {
                var batch = current.ToString().Trim();
                if (batch.Length > 0)
                    batches.Add(batch);
                current.Clear();
                i += separatorLength;
                continue;
            }

            current.Append(script[i]);
            i++;
        }

        var last = current.ToString().Trim();
        if (last.Length > 0)
            batches.Add(last);
        return batches;
    }

    public static bool ShouldSkipSchemaBatch(string sql)
    {
        AssertSqlLexicalFormIsClosed(sql);
        var stripped = StripCommentsAndStrings(sql);
        if (string.IsNullOrWhiteSpace(stripped))
            return true;

        if (IsStandaloneDatabaseSetupBatch(stripped) || IsOperationalSeedBatch(sql, stripped))
            return true;

        return false;
    }

    /// <summary>
    /// Fail-closed schema-batch scanner. This is not a complete T-SQL parser.
    /// It tokenizes comments, strings, and quoted identifiers, then rejects a
    /// bounded set of catalog, mutation, backup/restore, attach/detach, and
    /// remote-rowset constructs. Ambiguous or unclosed lexical forms are rejected.
    /// </summary>
    public static void AssertSchemaBatchIsSafe(string sql, string databaseName, string prefix)
    {
        ValidateDatabaseName(databaseName, prefix);
        AssertSqlLexicalFormIsClosed(sql);
        var withoutComments = StripComments(sql);
        var stripped = StripCommentsAndStrings(sql);

        if (ContainsDatabaseLevelMutation(stripped) ||
            ContainsUseStatement(stripped) ||
            ContainsUnsafeDynamicSql(withoutComments) ||
            ContainsProductionCatalogReference(stripped) ||
            ContainsBackupRestoreOrAttachDetach(stripped) ||
            ContainsBackupRestoreOrAttachDetach(withoutComments) ||
            ContainsRemoteRowsetConstruct(stripped) ||
            ContainsRemoteRowsetConstruct(withoutComments))
        {
            throw new InvalidOperationException(
                "Schema batch still targets Personnel, switches catalog, mutates a database, uses unsafe dynamic SQL, or contains backup/restore/attach/rowset constructs.");
        }
    }

    public static void AssertSqlLexicalFormIsClosed(string sql)
    {
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                i += 2;
                while (i < sql.Length && sql[i] != '\n')
                    i++;
                continue;
            }

            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                i += 2;
                var closed = false;
                while (i < sql.Length)
                {
                    if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                    {
                        throw new InvalidOperationException(
                            "SQL batch contains nested or ambiguous block comments; scanner fails closed.");
                    }

                    if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/')
                    {
                        i += 2;
                        closed = true;
                        break;
                    }

                    i++;
                }

                if (!closed)
                {
                    throw new InvalidOperationException(
                        "SQL batch contains an unclosed block comment; scanner fails closed.");
                }

                continue;
            }

            if (c == '\'')
            {
                i++;
                var closed = false;
                while (i < sql.Length)
                {
                    if (sql[i] == '\'')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '\'')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        closed = true;
                        break;
                    }

                    i++;
                }

                if (!closed)
                {
                    throw new InvalidOperationException(
                        "SQL batch contains an unclosed string literal; scanner fails closed.");
                }

                continue;
            }

            if (c == '[')
            {
                i++;
                var closed = false;
                while (i < sql.Length)
                {
                    if (sql[i] == ']')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == ']')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        closed = true;
                        break;
                    }

                    i++;
                }

                if (!closed)
                {
                    throw new InvalidOperationException(
                        "SQL batch contains an unclosed bracket identifier; scanner fails closed.");
                }

                continue;
            }

            if (c == '"')
            {
                i++;
                var closed = false;
                while (i < sql.Length)
                {
                    if (sql[i] == '"')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        closed = true;
                        break;
                    }

                    i++;
                }

                if (!closed)
                {
                    throw new InvalidOperationException(
                        "SQL batch contains an unclosed quoted identifier; scanner fails closed.");
                }

                continue;
            }

            i++;
        }
    }

    public static string FindDbScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "HR", "DB", "DbScript.sql");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException("DbScript.sql was not found.");
    }

    public static string ReadDbScript(string path)
    {
        using var reader = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
        var script = reader.ReadToEnd();
        if (string.IsNullOrWhiteSpace(script) || !script.Contains("CREATE TABLE", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Schema script could not be read or is not a valid schema script.");
        }

        return script;
    }

    public static string StripCommentsAndStrings(string sql)
    {
        AssertSqlLexicalFormIsClosed(sql);
        var withoutComments = StripComments(sql);
        var builder = new StringBuilder(withoutComments.Length);
        for (var i = 0; i < withoutComments.Length; i++)
        {
            var c = withoutComments[i];
            if (c == '\'')
            {
                builder.Append('\'');
                builder.Append('\'');
                i++;
                while (i < withoutComments.Length)
                {
                    if (withoutComments[i] == '\'')
                    {
                        if (i + 1 < withoutComments.Length && withoutComments[i + 1] == '\'')
                        {
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                continue;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    public static string StripComments(string sql)
    {
        AssertSqlLexicalFormIsClosed(sql);
        var builder = new StringBuilder(sql.Length);
        for (var i = 0; i < sql.Length; i++)
        {
            var c = sql[i];
            if (c == '\'')
            {
                builder.Append(c);
                i++;
                while (i < sql.Length)
                {
                    builder.Append(sql[i]);
                    if (sql[i] == '\'')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '\'')
                        {
                            builder.Append(sql[i + 1]);
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '[')
            {
                builder.Append(c);
                i++;
                while (i < sql.Length)
                {
                    builder.Append(sql[i]);
                    if (sql[i] == ']')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == ']')
                        {
                            builder.Append(sql[i + 1]);
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '"')
            {
                builder.Append(c);
                i++;
                while (i < sql.Length)
                {
                    builder.Append(sql[i]);
                    if (sql[i] == '"')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '"')
                        {
                            builder.Append(sql[i + 1]);
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                i += 2;
                while (i < sql.Length && sql[i] != '\n')
                    i++;
                if (i < sql.Length)
                    builder.Append('\n');
                continue;
            }

            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/'))
                    i++;
                i++;
                builder.Append(' ');
                continue;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static Regex NamePatternFor(string prefix)
    {
        if (string.Equals(prefix, LegacyDatabasePrefix, StringComparison.Ordinal))
            return LegacyNamePattern;
        if (string.Equals(prefix, LifetimeDatabasePrefix, StringComparison.Ordinal))
            return LifetimeNamePattern;
        throw new InvalidOperationException("Unknown SQL fixture database prefix.");
    }

    private static bool IsSystemDatabaseName(string name)
        => string.Equals(name, "master", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(name, "model", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(name, "msdb", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(name, "tempdb", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowlistedLocalHost(string host)
    {
        var normalized = UnwrapIpv6(host).Trim();
        return normalized.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("::1", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("(local)", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals(".", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRejectedExpectedIdentityHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return true;

        var normalized = UnwrapIpv6(host).Trim();
        if (normalized.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("(local)", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals(".", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("(localdb)", StringComparison.OrdinalIgnoreCase) ||
            IsAllowlistedLocalHost(normalized))
        {
            return true;
        }

        if (IPAddress.TryParse(normalized, out var address) &&
            (IPAddress.IsLoopback(address) ||
             address.Equals(IPAddress.Any) ||
             address.Equals(IPAddress.IPv6Any)))
        {
            return true;
        }

        return false;
    }

    private static bool IsLocalDbAutomaticIdentity(string? identity)
    {
        if (string.IsNullOrWhiteSpace(identity))
            return false;

        var normalized = NormalizeServerIdentity(identity);
        return LocalDbAutomaticIdentityPattern.IsMatch(normalized);
    }

    private static void RequireReportedIdentityField(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("SQL server identity is incomplete: " + fieldName + " is missing.");
        }
    }

    private static string NormalizeServerIdentity(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var trimmed = value.Trim();
        SplitHostInstance(trimmed, out var host, out var instance);
        host = UnwrapIpv6(host).ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(instance))
            return host;
        return host + "\\" + instance.ToUpperInvariant();
    }

    private static string NormalizeMachineIdentity(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        return UnwrapIpv6(value.Trim()).ToUpperInvariant();
    }

    private static void AssertInstanceIdentity(
        string expected,
        string reportedServerProperty,
        string reportedInstance,
        bool localDbAutomatic)
    {
        var expectedInstance = InstancePart(expected);
        var serverInstance = InstancePart(reportedServerProperty);

        if (localDbAutomatic)
        {
            if (!string.IsNullOrWhiteSpace(expectedInstance) || !string.IsNullOrWhiteSpace(serverInstance))
            {
                throw new InvalidOperationException(
                    "LocalDB automatic identity LOCALDB#... cannot include a named-instance suffix.");
            }

            if (!string.IsNullOrWhiteSpace(reportedInstance) && !InstanceNamePattern.IsMatch(reportedInstance))
            {
                throw new InvalidOperationException("SQL instance identity contains unrecognized characters.");
            }

            return;
        }

        if (!string.Equals(expectedInstance, serverInstance, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("SQL instance identity does not match the expected server identity.");
        }

        if (string.IsNullOrWhiteSpace(expectedInstance))
        {
            if (!string.IsNullOrWhiteSpace(reportedInstance))
            {
                throw new InvalidOperationException(
                    "SQL instance identity is present for a default-instance expected identity; identity is ambiguous.");
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(reportedInstance) ||
            !string.Equals(reportedInstance, expectedInstance, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("SQL instance identity does not match the expected server identity.");
        }
    }

    private static bool IsLocalDbHost(string host)
        => host.Equals("(localdb)", StringComparison.OrdinalIgnoreCase);

    private static void ValidateLocalNamedPipe(string pipe)
    {
        var value = pipe.Trim();
        if (value.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(@"\\localhost\pipe\", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(@"\\127.0.0.1\pipe\", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        throw new InvalidOperationException("Named-pipe SQL data source is not a local pipe.");
    }

    private static void SplitHostPort(string value, out string hostAndInstance, out int? port)
    {
        port = null;
        hostAndInstance = value;
        if (value.StartsWith("[", StringComparison.Ordinal))
        {
            var close = value.IndexOf(']');
            if (close < 0)
                throw new InvalidOperationException("IPv6 SQL data source is malformed.");
            if (close + 1 < value.Length && value[close + 1] == ',')
            {
                hostAndInstance = value[..(close + 1)];
                port = ParsePort(value[(close + 2)..]);
            }

            return;
        }

        var comma = value.LastIndexOf(',');
        if (comma < 0)
            return;

        var maybePort = value[(comma + 1)..].Trim();
        if (maybePort.Length == 0 || !maybePort.All(char.IsDigit))
            throw new InvalidOperationException("SQL data source port is not numeric.");

        hostAndInstance = value[..comma].Trim();
        port = ParsePort(maybePort);
    }

    private static int ParsePort(string text)
    {
        if (!int.TryParse(text.Trim(), out var port))
            throw new InvalidOperationException("SQL data source port is not numeric.");
        return port;
    }

    private static void SplitHostInstance(string hostAndInstance, out string host, out string? instance)
    {
        var slash = hostAndInstance.IndexOf('\\');
        if (slash < 0)
        {
            host = hostAndInstance.Trim();
            instance = null;
            return;
        }

        host = hostAndInstance[..slash].Trim();
        instance = hostAndInstance[(slash + 1)..].Trim();
        if (instance.Contains('\\', StringComparison.Ordinal) || instance.Length == 0)
            throw new InvalidOperationException("SQL named instance is malformed.");
    }

    private static string UnwrapIpv6(string host)
    {
        var value = host.Trim();
        if (value.StartsWith("[", StringComparison.Ordinal) && value.EndsWith("]", StringComparison.Ordinal) && value.Length >= 2)
            return value[1..^1];
        return value;
    }

    private static string UnwrapIdentifier(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;
        var value = name.Trim();
        if (value.Length >= 2 && value[0] == '[' && value[^1] == ']')
            return value[1..^1].Replace("]]", "]", StringComparison.Ordinal);
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        return value;
    }

    private static string MachinePart(string identity)
    {
        var slash = identity.IndexOf('\\');
        return slash < 0 ? identity : identity[..slash];
    }

    private static string InstancePart(string identity)
    {
        var slash = identity.IndexOf('\\');
        return slash < 0 ? string.Empty : identity[(slash + 1)..];
    }

    private static bool TrySkipCommentOrString(string script, ref int index, StringBuilder current)
    {
        if (index + 1 < script.Length && script[index] == '-' && script[index + 1] == '-')
        {
            while (index < script.Length && script[index] != '\n')
            {
                current.Append(script[index]);
                index++;
            }

            return true;
        }

        if (index + 1 < script.Length && script[index] == '/' && script[index + 1] == '*')
        {
            current.Append(script[index]);
            current.Append(script[index + 1]);
            index += 2;
            while (index + 1 < script.Length && !(script[index] == '*' && script[index + 1] == '/'))
            {
                current.Append(script[index]);
                index++;
            }

            if (index < script.Length)
            {
                current.Append(script[index]);
                index++;
            }

            if (index < script.Length)
            {
                current.Append(script[index]);
                index++;
            }

            return true;
        }

        if (script[index] == '\'')
        {
            current.Append(script[index]);
            index++;
            while (index < script.Length)
            {
                current.Append(script[index]);
                if (script[index] == '\'')
                {
                    if (index + 1 < script.Length && script[index + 1] == '\'')
                    {
                        current.Append(script[index + 1]);
                        index += 2;
                        continue;
                    }

                    index++;
                    break;
                }

                index++;
            }

            return true;
        }

        return false;
    }

    private static bool IsGoBatchSeparator(string script, int index, out int length)
    {
        length = 0;
        if (index > 0 && script[index - 1] != '\n' && script[index - 1] != '\r')
            return false;

        var i = index;
        while (i < script.Length && (script[i] == ' ' || script[i] == '\t'))
            i++;
        if (i + 1 >= script.Length)
            return false;
        if (!((script[i] == 'G' || script[i] == 'g') && (script[i + 1] == 'O' || script[i + 1] == 'o')))
            return false;
        if (i + 2 < script.Length && IsIdentifierChar(script[i + 2]))
            return false;

        i += 2;
        while (i < script.Length && (script[i] == ' ' || script[i] == '\t'))
            i++;
        while (i < script.Length && char.IsDigit(script[i]))
            i++;

        while (i < script.Length && (script[i] == ' ' || script[i] == '\t'))
            i++;
        if (i < script.Length && script[i] != '\r' && script[i] != '\n')
            return false;

        if (i < script.Length && script[i] == '\r')
            i++;
        if (i < script.Length && script[i] == '\n')
            i++;

        length = i - index;
        return true;
    }

    private static bool IsIdentifierChar(char c)
        => char.IsLetterOrDigit(c) || c is '_' or '@' or '#' or '$';

    private static bool IsStandaloneDatabaseSetupBatch(string stripped)
    {
        var compact = Regex.Replace(stripped, @"\s+", " ").Trim();
        if (compact.Length == 0)
            return true;

        if (Regex.IsMatch(compact, @"^USE\s+(\[master\]|master|\[Personnel\]|Personnel|""Personnel"")\s*;?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return true;

        if (Regex.IsMatch(compact, @"^(CREATE|ALTER|DROP)\s+DATABASE\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) &&
            !ContainsNonDatabaseSetupStatement(compact))
            return true;

        if (compact.Contains("sp_fulltext_database", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("sp_db_vardecimal_storage_format", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("QUERY_STORE", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("FULLTEXTSERVICEPROPERTY", StringComparison.OrdinalIgnoreCase))
        {
            return !ContainsNonDatabaseSetupStatement(compact);
        }

        return false;
    }

    private static bool ContainsNonDatabaseSetupStatement(string compact)
    {
        return Regex.IsMatch(
            compact,
            @"\b(CREATE\s+TABLE|INSERT\s+|ALTER\s+TABLE|CREATE\s+SCHEMA|CREATE\s+VIEW|CREATE\s+PROC)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool IsOperationalSeedBatch(string original, string stripped)
    {
        foreach (var table in OperationalSeedTables)
        {
            if (Regex.IsMatch(original, @"INSERT\s+\[dbo\]\.\[" + table + @"\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                Regex.IsMatch(stripped, @"SET\s+IDENTITY_INSERT\s+\[dbo\]\.\[" + table + @"\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsDatabaseLevelMutation(string stripped)
        => Regex.IsMatch(stripped, @"\b(DROP|ALTER|CREATE)\s+DATABASE\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
           Regex.IsMatch(stripped, @"\bSINGLE_USER\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool ContainsUseStatement(string stripped)
        => Regex.IsMatch(stripped, @"\bUSE\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool ContainsBackupRestoreOrAttachDetach(string stripped)
        => Regex.IsMatch(stripped, @"\bRESTORE\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
           Regex.IsMatch(stripped, @"\bBACKUP\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
           Regex.IsMatch(stripped, @"\bsp_detach_db\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
           Regex.IsMatch(stripped, @"\bsp_attach_db\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
           Regex.IsMatch(stripped, @"\bsp_attach_single_file_db\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool ContainsRemoteRowsetConstruct(string sql)
        => Regex.IsMatch(sql, @"\bOPENROWSET\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
           Regex.IsMatch(sql, @"\bOPENDATASOURCE\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
           Regex.IsMatch(sql, @"\bOPENQUERY\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool ContainsUnsafeDynamicSql(string withoutComments)
    {
        if (Regex.IsMatch(withoutComments, @"\bsp_executesql\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            Regex.IsMatch(withoutComments, @"\bsp_sqlexec\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return true;

        var matches = Regex.Matches(withoutComments, @"\bEXEC(UTE)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (Match match in matches)
        {
            var rest = withoutComments[(match.Index + match.Length)..].TrimStart();
            if (rest.StartsWith("(", StringComparison.Ordinal) ||
                rest.StartsWith("@", StringComparison.Ordinal) ||
                rest.StartsWith("'", StringComparison.Ordinal) ||
                rest.StartsWith("N'", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!Regex.IsMatch(
                    rest,
                    @"^(\[sys\]|sys)\s*\.\s*(\[sp_addextendedproperty\]|sp_addextendedproperty)\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsProductionCatalogReference(string stripped)
    {
        var tokens = TokenizeIdentifiers(stripped);
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!IsProductionDatabaseName(tokens[i].Value))
                continue;

            var next = NextSignificant(stripped, tokens[i].End);
            if (next == '.')
                return true;

            var previous = PreviousSignificant(stripped, tokens[i].Start);
            if (previous == '.')
                return true;

            var before = stripped[..tokens[i].Start];
            if (Regex.IsMatch(before, @"\bUSE\s+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                Regex.IsMatch(before, @"\b(CREATE|ALTER|DROP)\s+DATABASE\s+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return true;
            }
        }

        return false;
    }

    private static List<(string Value, int Start, int End)> TokenizeIdentifiers(string sql)
    {
        var tokens = new List<(string Value, int Start, int End)>();
        for (var i = 0; i < sql.Length; i++)
        {
            var c = sql[i];
            if (c == '[')
            {
                var start = i;
                i++;
                var builder = new StringBuilder();
                while (i < sql.Length)
                {
                    if (sql[i] == ']')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == ']')
                        {
                            builder.Append(']');
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    builder.Append(sql[i]);
                    i++;
                }

                if (i >= sql.Length || sql[i] != ']')
                {
                    throw new InvalidOperationException(
                        "SQL batch contains an unclosed bracket identifier; scanner fails closed.");
                }

                tokens.Add((builder.ToString(), start, Math.Min(i + 1, sql.Length)));
                continue;
            }

            if (c == '"')
            {
                var start = i;
                i++;
                var builder = new StringBuilder();
                while (i < sql.Length)
                {
                    if (sql[i] == '"')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '"')
                        {
                            builder.Append('"');
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    builder.Append(sql[i]);
                    i++;
                }

                if (i >= sql.Length || sql[i] != '"')
                {
                    throw new InvalidOperationException(
                        "SQL batch contains an unclosed quoted identifier; scanner fails closed.");
                }

                tokens.Add((builder.ToString(), start, Math.Min(i + 1, sql.Length)));
                continue;
            }

            if (IsIdentifierStart(c))
            {
                var start = i;
                i++;
                while (i < sql.Length && IsIdentifierChar(sql[i]))
                    i++;
                tokens.Add((sql[start..i], start, i));
                i--;
            }
        }

        return tokens;
    }

    private static bool IsIdentifierStart(char c)
        => char.IsLetter(c) || c is '_' or '@' or '#';

    private static char? NextSignificant(string sql, int index)
    {
        for (var i = index; i < sql.Length; i++)
        {
            if (!char.IsWhiteSpace(sql[i]))
                return sql[i];
        }

        return null;
    }

    private static char? PreviousSignificant(string sql, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (!char.IsWhiteSpace(sql[i]))
                return sql[i];
        }

        return null;
    }
}
