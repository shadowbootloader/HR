using System.Data.Common;
using System.Text;
using Microsoft.Data.SqlClient;

namespace HR.Tests;

/// <summary>
/// Allows <c>HR_TEST_SQL_RECOVERY</c> only for one plain database name on one allowlisted server.
/// The database allowlist is exact and case-sensitive:
/// <c>^HR_Recovery_Test(?:_[A-Za-z0-9]+)*$</c>.
/// <c>HR_Recovery_Test</c> and <c>HR_Recovery_Test_01</c> pass.
/// <c>hr_recovery_test</c>, <c>HR_Recovery_Prod</c>, <c>HR</c>, <c>TestDb</c>, and any quoted
/// or bracketed catalog do not. A repeated catalog key is always ambiguous, even when
/// both values are the same, so the last key never wins.
/// The server allowlist is fail-closed. <c>HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS</c> and
/// <c>HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES</c> must each contain at least one
/// non-empty entry. There is no default server and no default identity.
/// One server-target key is required. <c>Server</c>, <c>Data Source</c>, <c>Address</c>,
/// <c>Addr</c>, and <c>Network Address</c> are the same key, so any pair of them is ambiguous.
/// A direct target must match the server allowlist. A single leading <c>tcp:</c> is accepted
/// when the remainder or the whole value matches that allowlist. <c>admin:</c>, <c>np:</c>,
/// <c>lpc:</c>, any other letter protocol, and <c>tcp:tcp:</c> are rejected.
/// This type does not read or write <c>HR_TEST_SQL</c>.
/// </summary>
public static class RecoverySqlGuard
{
    public const string EnvironmentVariable = "HR_TEST_SQL_RECOVERY";
    public const string AllowedServersVariable = "HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS";
    public const string AllowedServerIdentitiesVariable = "HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES";

    private static readonly string[] SystemDatabases =
    {
        "master", "model", "msdb", "tempdb", "mssqlsystemresource", "resource", "distribution"
    };

    public static RecoveryIsolationTarget EnsureIsolated(
        string? connectionString,
        string? allowedServers,
        string? allowedServerIdentities)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY connection string is empty.");

        var servers = ParseAllowlist(allowedServers, AllowedServersVariable);
        var identities = ParseAllowlist(allowedServerIdentities, AllowedServerIdentitiesVariable);
        var pairs = ParsePairs(connectionString);
        RejectForbiddenKeys(pairs);
        var server = RequireSingleServer(pairs, servers);

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY connection string is malformed.", ex);
        }

        RejectForbiddenBuilder(builder, server);
        var catalog = RequireSingleCatalog(pairs, builder);
        return new RecoveryIsolationTarget(catalog, identities.ToArray());
    }

    /// <summary>
    /// Confirms the open session is the isolated catalog on an allowlisted instance.
    /// <paramref name="actual"/>.<see cref="RecoveryServerIdentity.DatabaseName"/> must equal
    /// <paramref name="expectedCatalog"/> with <see cref="StringComparison.Ordinal"/>, the same
    /// case-sensitive rule as the catalog allowlist.
    /// A default instance (<see cref="RecoveryServerIdentity.InstanceName"/> null or blank) is
    /// consistent only when <c>ServerName</c> equals <c>MachineName</c>. A named instance is
    /// consistent only when <c>ServerName</c> equals <c>MachineName\InstanceName</c>. Those two
    /// comparisons use <see cref="StringComparison.OrdinalIgnoreCase"/>. <c>ServerName</c> must
    /// also belong to <paramref name="allowedServerIdentities"/>. An allowlisted name does not
    /// excuse a machine or instance mismatch.
    /// </summary>
    public static void VerifyConnectedIdentity(
        RecoveryServerIdentity actual,
        string expectedCatalog,
        IReadOnlyCollection<string> allowedServerIdentities)
    {
        if (string.IsNullOrWhiteSpace(expectedCatalog))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY database name is empty.");

        var database = actual.DatabaseName?.Trim();
        if (string.IsNullOrEmpty(database))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY DB_NAME() is empty.");

        if (!string.Equals(database, expectedCatalog.Trim(), StringComparison.Ordinal))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY DB_NAME() does not match the isolated database.");

        var serverName = actual.ServerName?.Trim();
        if (string.IsNullOrEmpty(serverName))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY ServerName is empty.");

        var machineName = actual.MachineName?.Trim();
        if (string.IsNullOrEmpty(machineName))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY MachineName is empty.");

        var instanceName = string.IsNullOrWhiteSpace(actual.InstanceName) ? null : actual.InstanceName.Trim();
        var composed = instanceName == null ? machineName : machineName + "\\" + instanceName;
        if (!string.Equals(serverName, composed, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY ServerName does not match MachineName and InstanceName.");

        if (!HasAllowlistEntry(allowedServerIdentities))
            throw new InvalidOperationException(AllowedServerIdentitiesVariable + " is empty.");
        if (!MatchesAllowlist(serverName, allowedServerIdentities))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY ServerName is not an allowed server identity.");
    }

    public static async Task VerifyConnectedIdentityAsync(
        DbConnection connection,
        string expectedCatalog,
        IReadOnlyCollection<string> allowedServerIdentities,
        CancellationToken cancellationToken = default)
    {
        var actual = await ReadServerIdentityAsync(connection, cancellationToken);
        VerifyConnectedIdentity(actual, expectedCatalog, allowedServerIdentities);
    }

    public static async Task<RecoveryServerIdentity> ReadServerIdentityAsync(
        DbConnection connection,
        CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                DB_NAME(),
                CONVERT(nvarchar(128), SERVERPROPERTY(N'ServerName')),
                CONVERT(nvarchar(128), SERVERPROPERTY(N'MachineName')),
                CONVERT(nvarchar(128), SERVERPROPERTY(N'InstanceName'))
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server identity is missing.");

        return new RecoveryServerIdentity(
            ReadString(reader, 0),
            ReadString(reader, 1),
            ReadString(reader, 2),
            ReadString(reader, 3));
    }

    /// <summary>
    /// Runs <paramref name="ddl"/> only after the identity check passes.
    /// On any failure the connection is closed and disposed and <paramref name="ddl"/> is not called.
    /// </summary>
    public static async Task ExecuteAfterVerifiedIdentityAsync(
        DbConnection connection,
        Func<CancellationToken, Task<RecoveryServerIdentity>> readIdentity,
        string expectedCatalog,
        IReadOnlyCollection<string> allowedServerIdentities,
        Func<CancellationToken, Task> ddl,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actual = await readIdentity(cancellationToken);
            VerifyConnectedIdentity(actual, expectedCatalog, allowedServerIdentities);
        }
        catch
        {
            await CloseConnectionAsync(connection);
            throw;
        }

        await ddl(cancellationToken);
    }

    private static async Task CloseConnectionAsync(DbConnection connection)
    {
        try
        {
            await connection.CloseAsync();
        }
        catch
        {
            // The identity failure must remain the exception the caller observes.
        }

        try
        {
            await connection.DisposeAsync();
        }
        catch
        {
            // Disposal is best-effort after the identity failure has already been recorded.
        }
    }

    private static string? ReadString(DbDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : Convert.ToString(reader.GetValue(ordinal));

    private static bool HasAllowlistEntry(IReadOnlyCollection<string>? allowed)
    {
        if (allowed == null)
            return false;
        foreach (var entry in allowed)
        {
            if (!string.IsNullOrWhiteSpace(entry))
                return true;
        }
        return false;
    }

    private static bool MatchesAllowlist(string value, IReadOnlyCollection<string> allowed)
    {
        foreach (var entry in allowed)
        {
            if (string.IsNullOrWhiteSpace(entry))
                continue;
            if (string.Equals(value, entry.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static HashSet<string> ParseAllowlist(string? text, string variable)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException(variable + " is empty.");

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(';'))
        {
            var item = part.Trim();
            if (item.Length > 0)
                set.Add(item);
        }
        if (set.Count == 0)
            throw new InvalidOperationException(variable + " is empty.");
        return set;
    }

    private static void RejectForbiddenKeys(List<(string Key, ParsedValue Value)> pairs)
    {
        foreach (var pair in pairs)
        {
            var folded = FoldKey(pair.Key);
            if (folded is "attachdbfilename" or "initialfilename" or "extendedproperties")
                throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not set AttachDbFilename.");
            if (folded == "failoverpartnerspn")
                throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not set Failover Partner SPN.");
            if (folded == "failoverpartner")
                throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not set Failover Partner.");
            if (folded == "userinstance" && IsEnabled(pair.Value.Raw))
                throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not set User Instance.");
        }
    }

    private static void RejectForbiddenBuilder(SqlConnectionStringBuilder builder, string server)
    {
        if (!string.IsNullOrEmpty(builder.FailoverPartner))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not set Failover Partner.");
        if (!string.IsNullOrWhiteSpace(builder.FailoverPartnerSPN))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not set Failover Partner SPN.");
        if (builder.UserInstance)
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not set User Instance.");
        if (!string.IsNullOrEmpty(builder.AttachDBFilename))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not set AttachDbFilename.");
        if (!string.Equals(builder.DataSource.Trim(), server, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server target is ambiguous.");
    }

    private static string RequireSingleServer(List<(string Key, ParsedValue Value)> pairs, HashSet<string> allowed)
    {
        var servers = pairs.Where(pair => IsServerKey(pair.Key)).ToList();
        if (servers.Count == 0)
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server target is missing.");
        if (servers.Count > 1)
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server target is ambiguous.");

        var server = servers[0].Value.Raw.Trim();
        if (server.Length == 0)
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server target is empty.");

        if (IsProtocol(server, "admin") || IsProtocol(server, "np") || IsProtocol(server, "lpc"))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server protocol is not allowed.");

        if (IsProtocol(server, "tcp"))
        {
            var remainder = server[4..].Trim();
            if (remainder.Length == 0 || IsProtocol(remainder, "tcp") || IsLetterProtocol(remainder))
                throw new InvalidOperationException("HR_TEST_SQL_RECOVERY tcp server target is malformed.");
            if (!allowed.Contains(remainder) && !allowed.Contains(server))
                throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server is not allowlisted.");
            return server;
        }

        if (IsLetterProtocol(server))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server protocol is not allowed.");

        if (!allowed.Contains(server))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY server is not allowlisted.");
        return server;
    }

    private static string RequireSingleCatalog(
        List<(string Key, ParsedValue Value)> pairs,
        SqlConnectionStringBuilder builder)
    {
        var catalogs = pairs.Where(pair => IsCatalogKey(pair.Key)).Select(pair => pair.Value).ToList();
        if (catalogs.Count == 0)
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY database name is missing.");
        if (catalogs.Count > 1)
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY database name is ambiguous.");

        var token = catalogs[0];
        if (string.IsNullOrWhiteSpace(token.Raw))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY database name is empty.");

        var normalized = NormalizeIdentifier(token.Raw.Trim());
        if (string.IsNullOrWhiteSpace(normalized))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY database name is empty.");

        if (normalized.Contains("personnel", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY database name must not contain Personnel.");

        if (SystemDatabases.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY must not use a system database.");

        var catalog = token.Raw.Trim();
        if (token.Quoted || !IsAllowedRecoveryName(catalog))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY database name is not an isolated recovery database.");

        if (!string.Equals(builder.InitialCatalog, catalog, StringComparison.Ordinal))
            throw new InvalidOperationException("HR_TEST_SQL_RECOVERY database name is ambiguous.");

        return catalog;
    }

    private static bool IsAllowedRecoveryName(string name)
        => System.Text.RegularExpressions.Regex.IsMatch(
            name,
            "^HR_Recovery_Test(?:_[A-Za-z0-9]+)*$");

    private static bool IsCatalogKey(string key)
    {
        var folded = FoldKey(key);
        return folded is "database" or "initialcatalog";
    }

    private static bool IsServerKey(string key)
    {
        var folded = FoldKey(key);
        return folded is "datasource" or "server" or "address" or "addr" or "networkaddress";
    }

    private static bool IsEnabled(string raw)
    {
        var text = raw.Trim();
        return text.Equals("true", StringComparison.OrdinalIgnoreCase)
            || text.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProtocol(string value, string name)
        => value.Length > name.Length
            && value[name.Length] == ':'
            && value.StartsWith(name, StringComparison.OrdinalIgnoreCase);

    private static bool IsLetterProtocol(string value)
    {
        var colon = value.IndexOf(':');
        if (colon <= 0)
            return false;
        for (var i = 0; i < colon; i++)
        {
            if (!char.IsAsciiLetter(value[i]))
                return false;
        }
        return true;
    }

    private static string FoldKey(string key)
    {
        var trimmed = key.Trim();
        var builder = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || ch is '_' or '-')
                continue;
            builder.Append(char.ToLowerInvariant(ch));
        }
        return builder.ToString();
    }

    private static string NormalizeIdentifier(string value)
    {
        var current = value.Trim();
        while (current.Length >= 2)
        {
            if (current[0] == '[' && current[^1] == ']')
            {
                current = current[1..^1].Replace("]]", "]", StringComparison.Ordinal).Trim();
                continue;
            }
            if (current[0] == '"' && current[^1] == '"')
            {
                current = current[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal).Trim();
                continue;
            }
            break;
        }
        return current.Trim();
    }

    private static List<(string Key, ParsedValue Value)> ParsePairs(string text)
    {
        var pairs = new List<(string Key, ParsedValue Value)>();
        var index = 0;
        while (index < text.Length)
        {
            while (index < text.Length && (text[index] == ';' || char.IsWhiteSpace(text[index])))
                index++;
            if (index >= text.Length)
                break;

            var equals = text.IndexOf('=', index);
            if (equals < 0)
                throw new InvalidOperationException("HR_TEST_SQL_RECOVERY connection string is malformed.");

            var key = text[index..equals];
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("HR_TEST_SQL_RECOVERY connection string is malformed.");

            index = equals + 1;
            while (index < text.Length && char.IsWhiteSpace(text[index]))
                index++;

            string raw;
            var quoted = false;
            if (index < text.Length && text[index] is '"' or '\'')
            {
                quoted = true;
                raw = ReadQuoted(text, ref index, text[index]);
                while (index < text.Length && char.IsWhiteSpace(text[index]))
                    index++;
                if (index < text.Length && text[index] != ';')
                    throw new InvalidOperationException("HR_TEST_SQL_RECOVERY connection string is malformed.");
                if (index < text.Length && text[index] == ';')
                    index++;
            }
            else
            {
                var semicolon = text.IndexOf(';', index);
                if (semicolon < 0)
                {
                    raw = text[index..].Trim();
                    index = text.Length;
                }
                else
                {
                    raw = text[index..semicolon].Trim();
                    index = semicolon + 1;
                }
            }

            pairs.Add((key, new ParsedValue(raw, quoted)));
        }
        return pairs;
    }

    private static string ReadQuoted(string text, ref int index, char quote)
    {
        index++;
        var builder = new StringBuilder();
        while (index < text.Length)
        {
            if (text[index] == quote)
            {
                if (index + 1 < text.Length && text[index + 1] == quote)
                {
                    builder.Append(quote);
                    index += 2;
                    continue;
                }
                index++;
                return builder.ToString();
            }
            builder.Append(text[index]);
            index++;
        }
        throw new InvalidOperationException("HR_TEST_SQL_RECOVERY connection string is malformed.");
    }

    private readonly record struct ParsedValue(string Raw, bool Quoted);
}

public readonly record struct RecoveryIsolationTarget(
    string Catalog,
    IReadOnlyList<string> AllowedServerIdentities);

public sealed record RecoveryServerIdentity(
    string? DatabaseName,
    string? ServerName,
    string? MachineName,
    string? InstanceName);
