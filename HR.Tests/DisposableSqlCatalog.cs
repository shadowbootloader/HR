using Microsoft.Data.SqlClient;

namespace HR.Tests;

/// <summary>
/// Creates and later drops one uniquely named disposable catalog.
/// Never drops, alters, or creates Personnel. Cleanup is fail-closed.
/// Abrupt testhost termination cannot guarantee drop; leftover catalogs keep the unique prefix.
/// </summary>
internal sealed class DisposableSqlCatalog
{
    private readonly string _prefix;
    private readonly string _markerTable;
    private readonly Guid _fixtureInstanceId = Guid.NewGuid();
    private string? _databaseName;
    private string? _masterConnection;
    private string? _testConnection;
    private string? _expectedServerIdentity;
    private string? _serverFingerprint;
    private bool _createdByThisFixture;
    private bool _ownershipMarkerWritten;

    public DisposableSqlCatalog(string prefix, string markerTable)
    {
        _prefix = prefix;
        if (markerTable is not ("__HR_TEST_SQL_OWNER" or "__HR_DI_LIFETIME_OWNER"))
            throw new InvalidOperationException("Unknown ownership marker table.");
        _markerTable = markerTable;
    }

    public bool CreatedByThisFixture => _createdByThisFixture;
    public bool OwnershipMarkerWritten => _ownershipMarkerWritten;
    public string? DatabaseName => _databaseName;
    public string? Connection => _testConnection;
    public Guid FixtureInstanceId => _fixtureInstanceId;

    public async Task InitializeAsync(string configuredConnection, string expectedIdentity)
    {
        SqlFixtureSafety.ValidateConfiguredConnection(configuredConnection);
        SqlFixtureSafety.ValidateExpectedServerIdentity(expectedIdentity);

        _expectedServerIdentity = expectedIdentity.Trim();
        _masterConnection = SqlFixtureSafety.BuildMasterConnection(configuredConnection);

        await using var master = new SqlConnection(_masterConnection);
        await master.OpenAsync();
        SqlFixtureSafety.AssertOpenCatalog(master, "master", _prefix);
        _serverFingerprint = await ReadAndAssertServerAsync(master, _expectedServerIdentity);

        _databaseName = SqlFixtureSafety.CreateUniqueDatabaseName(_prefix);
        SqlFixtureSafety.ValidateDatabaseName(_databaseName, _prefix);
        SqlFixtureSafety.AssertNoCollision(await DatabaseExistsAsync(master, _databaseName));

        await ExecuteAsync(master, "CREATE DATABASE " + SqlFixtureSafety.QuoteValidatedDatabaseName(_databaseName, _prefix) + ";");
        _createdByThisFixture = true;

        try
        {
            _testConnection = SqlFixtureSafety.BuildTestConnection(configuredConnection, _databaseName, _prefix);
            await WriteOwnershipMarkerAsync();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                SqlFixtureSafety.DescribeMarkerWriteFailure(
                    _databaseName,
                    _prefix,
                    _expectedServerIdentity,
                    _serverFingerprint,
                    ex.GetBaseException().Message),
                ex);
        }

        await ApplySchemaAsync();
        await SeedSelfAssessmentLevelsAsync();
    }

    public async Task DisposeAsync()
    {
        if (!_createdByThisFixture)
            return;

        if (string.IsNullOrWhiteSpace(_databaseName) ||
            string.IsNullOrWhiteSpace(_masterConnection) ||
            string.IsNullOrWhiteSpace(_expectedServerIdentity) ||
            string.IsNullOrWhiteSpace(_serverFingerprint))
        {
            throw new InvalidOperationException(
                "SQL fixture cleanup identity is incomplete; no database was changed.");
        }

        if (!_ownershipMarkerWritten)
        {
            throw new InvalidOperationException(
                SqlFixtureSafety.DescribeCleanupRefusal(
                    _databaseName,
                    _prefix,
                    _createdByThisFixture,
                    _ownershipMarkerWritten,
                    _expectedServerIdentity,
                    _serverFingerprint));
        }

        SqlFixtureSafety.ValidateExpectedServerIdentity(_expectedServerIdentity);
        SqlFixtureSafety.AssertCleanupTarget(
            _databaseName,
            _prefix,
            _createdByThisFixture,
            _databaseName,
            _ownershipMarkerWritten);

        await using var master = new SqlConnection(_masterConnection);
        await master.OpenAsync();
        SqlFixtureSafety.AssertOpenCatalog(master, "master", _prefix);
        var fingerprint = await ReadAndAssertServerAsync(master, _expectedServerIdentity);
        SqlFixtureSafety.AssertServerFingerprint(_serverFingerprint, fingerprint);

        if (!await DatabaseExistsAsync(master, _databaseName))
        {
            ClearOwnership();
            return;
        }

        await AssertOwnershipMarkerAsync();

        var quoted = SqlFixtureSafety.QuoteValidatedDatabaseName(_databaseName, _prefix);
        await ExecuteAsync(master, "ALTER DATABASE " + quoted + " SET SINGLE_USER WITH ROLLBACK IMMEDIATE;");
        await ExecuteAsync(master, "DROP DATABASE " + quoted + ";");

        if (await DatabaseExistsAsync(master, _databaseName))
        {
            throw new InvalidOperationException("Owned test database drop could not be confirmed.");
        }

        ClearOwnership();
    }

    private async Task<string> ReadAndAssertServerAsync(SqlConnection master, string expectedIdentity)
    {
        SqlFixtureSafety.AssertOpenCatalog(master, "master", _prefix);
        await using var command = master.CreateCommand();
        command.CommandText = """
            SELECT
                CONVERT(nvarchar(256), @@SERVERNAME),
                CONVERT(nvarchar(256), SERVERPROPERTY('ServerName')),
                CONVERT(nvarchar(256), SERVERPROPERTY('MachineName')),
                CONVERT(nvarchar(256), SERVERPROPERTY('InstanceName')),
                DB_ID(@productionName);
            """;
        command.Parameters.Add(new SqlParameter("@productionName", SqlFixtureSafety.ProductionDatabaseName));
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            throw new InvalidOperationException("SQL server identity could not be read; no database was created.");
        }

        var serverName = reader.IsDBNull(0) ? null : reader.GetString(0);
        var serverProperty = reader.IsDBNull(1) ? null : reader.GetString(1);
        var machineName = reader.IsDBNull(2) ? null : reader.GetString(2);
        var instanceName = reader.IsDBNull(3) ? null : reader.GetString(3);
        var personnelId = reader.IsDBNull(4) ? (int?)null : reader.GetInt32(4);

        SqlFixtureSafety.AssertConnectedServerIdentity(
            expectedIdentity,
            master.DataSource,
            serverName,
            serverProperty,
            machineName,
            instanceName);
        if (personnelId != null)
        {
            throw new InvalidOperationException(
                "SQL instance contains a Personnel catalog; fixture isolation was not confirmed and no change was made.");
        }

        return SqlFixtureSafety.BuildServerFingerprint(serverName, serverProperty, machineName, instanceName);
    }

    private async Task<bool> DatabaseExistsAsync(SqlConnection master, string databaseName)
    {
        SqlFixtureSafety.ValidateDatabaseName(databaseName, _prefix);
        SqlFixtureSafety.AssertOpenCatalog(master, "master", _prefix);
        await using var command = master.CreateCommand();
        command.CommandText = "SELECT DB_ID(@name);";
        command.Parameters.Add(new SqlParameter("@name", databaseName));
        var result = await command.ExecuteScalarAsync();
        return result != null && result != DBNull.Value;
    }

    private async Task WriteOwnershipMarkerAsync()
    {
        if (!_createdByThisFixture || string.IsNullOrWhiteSpace(_databaseName) || string.IsNullOrWhiteSpace(_testConnection))
        {
            throw new InvalidOperationException("Ownership cannot be recorded before the fixture creates the catalog.");
        }

        SqlFixtureSafety.ValidateDatabaseName(_databaseName, _prefix);
        await using var connection = new SqlConnection(_testConnection);
        await connection.OpenAsync();
        SqlFixtureSafety.AssertOpenCatalog(connection, _databaseName, _prefix);
        await ExecuteAsync(connection, $"""
            CREATE TABLE dbo.{_markerTable}
            (
                FixtureInstanceId uniqueidentifier NOT NULL PRIMARY KEY,
                DatabaseName nvarchar(128) NOT NULL,
                CreatedAtUtc datetime2 NOT NULL
            );
            """);
        await using var insert = connection.CreateCommand();
        insert.CommandText = $"""
            INSERT INTO dbo.{_markerTable} (FixtureInstanceId, DatabaseName, CreatedAtUtc)
            VALUES (@id, @name, SYSUTCDATETIME());
            """;
        insert.Parameters.Add(new SqlParameter("@id", _fixtureInstanceId));
        insert.Parameters.Add(new SqlParameter("@name", _databaseName));
        await insert.ExecuteNonQueryAsync();
        _ownershipMarkerWritten = true;
    }

    private async Task AssertOwnershipMarkerAsync()
    {
        if (!_createdByThisFixture || !_ownershipMarkerWritten ||
            string.IsNullOrWhiteSpace(_databaseName) || string.IsNullOrWhiteSpace(_testConnection))
        {
            throw new InvalidOperationException(
                SqlFixtureSafety.DescribeCleanupRefusal(
                    _databaseName,
                    _prefix,
                    _createdByThisFixture,
                    _ownershipMarkerWritten,
                    _expectedServerIdentity,
                    _serverFingerprint));
        }

        SqlFixtureSafety.ValidateDatabaseName(_databaseName, _prefix);
        await using var connection = new SqlConnection(_testConnection);
        await connection.OpenAsync();
        SqlFixtureSafety.AssertOpenCatalog(connection, _databaseName, _prefix);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT FixtureInstanceId, DatabaseName
            FROM dbo.{_markerTable};
            """;
        await using var reader = await command.ExecuteReaderAsync();
        Guid? markerId = null;
        string? markerName = null;
        var rows = 0;
        while (await reader.ReadAsync())
        {
            rows++;
            if (rows == 1)
            {
                markerId = reader.GetGuid(0);
                markerName = reader.GetString(1);
            }
        }

        SqlFixtureSafety.AssertOwnershipMarker(_fixtureInstanceId, _databaseName, markerId, markerName, rows);
    }

    private async Task ApplySchemaAsync()
    {
        if (string.IsNullOrWhiteSpace(_testConnection) || string.IsNullOrWhiteSpace(_databaseName))
        {
            throw new InvalidOperationException("Test catalog connection is not ready for schema apply.");
        }

        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        // Both SqlServerFixture and DiLifetimeSqlFixture share this catalog path and
        // therefore the same lexical scanner for GO splitting and batch safety checks.
        var batches = SqlFixtureSafety.SplitSqlBatches(script);
        await using var connection = new SqlConnection(_testConnection);
        await connection.OpenAsync();
        SqlFixtureSafety.AssertOpenCatalog(connection, _databaseName, _prefix);

        foreach (var batch in batches)
        {
            var sql = batch.Trim();
            if (sql.Length == 0 || SqlFixtureSafety.ShouldSkipSchemaBatch(sql))
                continue;

            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, _databaseName, _prefix);
            await ExecuteAsync(connection, sql);
        }
    }

    private async Task SeedSelfAssessmentLevelsAsync()
    {
        if (string.IsNullOrWhiteSpace(_testConnection) || string.IsNullOrWhiteSpace(_databaseName))
        {
            throw new InvalidOperationException("Test catalog connection is not ready for self-assessment seed.");
        }

        await using var connection = new SqlConnection(_testConnection);
        await connection.OpenAsync();
        SqlFixtureSafety.AssertOpenCatalog(connection, _databaseName, _prefix);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @id uniqueidentifier = (SELECT AssessmentId FROM Assessment WHERE Code = N'self-sliders');
            IF @id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM AssessmentLevel WHERE AssessmentId = @id)
            BEGIN
                INSERT INTO AssessmentLevel (LevelId, AssessmentId, MinScore, MaxScore, Label, ColorHex, MinInclusive, MaxInclusive)
                VALUES
                    (NEWID(), @id, 0, 25, N'نیازمند بهبود فوری', N'#EF4444', 1, 0),
                    (NEWID(), @id, 25, 50, N'نیاز به توسعه', N'#FB7185', 1, 0),
                    (NEWID(), @id, 50, 75, N'قابل قبول', N'#FBBF24', 1, 0),
                    (NEWID(), @id, 75, 100, N'قوی', N'#34D399', 1, 1);
            END
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        if (SqlFixtureSafety.IsProductionDatabaseName(connection.Database))
        {
            throw new InvalidOperationException("Open SQL connection catalog is Personnel; no command was executed.");
        }

        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private void ClearOwnership()
    {
        _createdByThisFixture = false;
        _ownershipMarkerWritten = false;
        _testConnection = null;
    }
}
