namespace HR.Tests;

/// <summary>
/// Collection fixture for the legacy SQL suite.
/// HR_TEST_SQL alone never creates, drops, or alters a database.
/// Personnel is never a create, drop, alter, schema, or test target.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly DisposableSqlCatalog _catalog = new(
        SqlFixtureSafety.LegacyDatabasePrefix,
        "__HR_TEST_SQL_OWNER");

    public bool IsAvailable { get; private set; }
    public string? SkipReason { get; private set; }

    /// <summary>
    /// Connection string for the disposable HR_TEST_* catalog created by this fixture.
    /// The property name is retained for existing collection tests; the catalog is never Personnel.
    /// </summary>
    public string PersonnelConnection { get; private set; } = string.Empty;

    public string TestConnection => PersonnelConnection;

    public Task InitializeAsync()
        => InitializeFromConfigurationAsync(
            Environment.GetEnvironmentVariable(SqlFixtureSafety.LegacyOptInVariable),
            Environment.GetEnvironmentVariable(SqlFixtureSafety.LegacyConnectionVariable),
            Environment.GetEnvironmentVariable(SqlFixtureSafety.LegacyServerIdentityVariable));

    internal async Task InitializeFromConfigurationAsync(string? optIn, string? configured, string? expectedIdentity)
    {
        var decision = SqlFixtureSafety.EvaluateSetup(
            optIn,
            SqlFixtureSafety.LegacyOptInValue,
            configured,
            expectedIdentity);

        if (decision == SqlFixtureSetupDecision.SkipOffline)
        {
            IsAvailable = false;
            SkipReason = "SQL opt-in " + SqlFixtureSafety.LegacyOptInVariable +
                         " is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.";
            return;
        }

        if (decision == SqlFixtureSetupDecision.FailClosed)
        {
            throw new InvalidOperationException(
                "Legacy SQL fixture opt-in is enabled but configuration is missing or unsafe.");
        }

        try
        {
            await _catalog.InitializeAsync(configured!, expectedIdentity!);
            PersonnelConnection = _catalog.Connection
                ?? throw new InvalidOperationException("Disposable SQL test connection was not published.");
            SqlFixtureSafety.AssertTestConnectionString(PersonnelConnection, SqlFixtureSafety.LegacyDatabasePrefix);
            IsAvailable = true;
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            PersonnelConnection = string.Empty;
            try
            {
                await _catalog.DisposeAsync();
            }
            catch (Exception cleanupEx)
            {
                throw new InvalidOperationException(
                    "Legacy SQL fixture setup failed and fail-closed cleanup could not prove ownership. " +
                    ex.GetBaseException().Message + " | " + cleanupEx.GetBaseException().Message,
                    ex);
            }

            throw new InvalidOperationException(
                "Legacy SQL fixture setup failed after explicit opt-in: " + ex.GetBaseException().Message,
                ex);
        }
    }

    public Task DisposeAsync() => _catalog.DisposeAsync();
}
