using HR.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Fail-closed SQL fixture for DI lifetime tests.
/// Never targets, drops, alters, or recreates the production database Personnel.
/// Lifecycle is owned by xUnit through <see cref="DiLifetimeSqlCollection"/>.
/// Abrupt testhost termination cannot guarantee cleanup.
/// </summary>
internal static class DiLifetimeSql
{
    private static DiLifetimeSqlFixture? _fixture;

    public static void Attach(DiLifetimeSqlFixture fixture) => _fixture = fixture;

    public static void Detach(DiLifetimeSqlFixture fixture)
    {
        if (ReferenceEquals(_fixture, fixture))
            _fixture = null;
    }

    public static Task<string> RequireConnectionAsync()
    {
        var fixture = _fixture
            ?? throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: DI lifetime SQL collection fixture is not initialized.");

        if (!fixture.IsOptedIn)
        {
            Skip.IfNot(false, fixture.SkipReason ?? "SQL-SERVER-REQUIRED: آزمون SQL عمر زمینه فعال نشده است.");
        }

        if (!fixture.IsReady || string.IsNullOrWhiteSpace(fixture.Connection))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: راه‌اندازی پایگاه آزمون عمر زمینه با شکست بسته متوقف شد.");
        }

        return Task.FromResult(fixture.Connection);
    }

    public static TrackingFactory CreateFactory(RecordingInterceptor? interceptor = null)
    {
        var connection = _fixture?.Connection
            ?? throw new InvalidOperationException("اتصال SQL آزمون عمر زمینه آماده نشده است.");
        DiLifetimeSqlSafety.AssertTestConnectionString(connection);
        return new TrackingFactory(() =>
        {
            var context = interceptor == null
                ? new TrackingContext(connection, useHierarchyId: true)
                : new TrackingContext(connection, useHierarchyId: true, interceptor);
            return context;
        });
    }

    public static string UseTempStorage()
    {
        var storage = Path.Combine(Path.GetTempPath(), "hr-di-sql-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storage);
        Environment.SetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable, storage);
        return storage;
    }

    public static void ClearTempStorage(string storage)
    {
        Environment.SetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable, null);
        if (Directory.Exists(storage))
            Directory.Delete(storage, recursive: true);
    }

    public static async Task EnsureSelfAssessmentCatalogAsync(string connection)
    {
        DiLifetimeSqlSafety.AssertTestConnectionString(connection);
        await using var db = Open(connection);
        await new HR.Services.Assessments.AssessmentService(db).EnsureSelfAssessmentAsync();
    }

    public static PersonnelDbContext Open(string connection)
    {
        DiLifetimeSqlSafety.AssertTestConnectionString(connection);
        return new PersonnelDbContext(new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(connection, sql => sql.UseHierarchyId())
            .Options);
    }
}

[CollectionDefinition("DiLifetimeSql", DisableParallelization = true)]
public sealed class DiLifetimeSqlCollection : ICollectionFixture<DiLifetimeSqlFixture>;

public sealed class DiLifetimeSqlFixture : IAsyncLifetime
{
    private readonly DisposableSqlCatalog _catalog = new(
        SqlFixtureSafety.LifetimeDatabasePrefix,
        "__HR_DI_LIFETIME_OWNER");
    private string? _tempStorage;

    public bool IsOptedIn { get; private set; }
    public bool IsReady { get; private set; }
    public string? SkipReason { get; private set; }
    public string? Connection { get; private set; }
    public string? DatabaseName => _catalog.DatabaseName;
    public bool CreatedByThisFixture => _catalog.CreatedByThisFixture;

    public async Task InitializeAsync()
    {
        DiLifetimeSql.Attach(this);
        await InitializeFromConfigurationAsync(
            Environment.GetEnvironmentVariable(DiLifetimeSqlSafety.OptInVariable),
            Environment.GetEnvironmentVariable(DiLifetimeSqlSafety.ConnectionVariable),
            Environment.GetEnvironmentVariable(DiLifetimeSqlSafety.ServerIdentityVariable));
    }

    internal async Task InitializeFromConfigurationAsync(string? optIn, string? configured, string? expectedIdentity)
    {
        var decision = DiLifetimeSqlSafety.EvaluateSetup(optIn, configured, expectedIdentity);

        if (decision == DiLifetimeSqlSetupDecision.SkipOffline)
        {
            IsOptedIn = false;
            IsReady = false;
            SkipReason = "SQL-SERVER-REQUIRED: متغیر " + DiLifetimeSqlSafety.OptInVariable +
                         " تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.";
            return;
        }

        IsOptedIn = true;
        if (decision == DiLifetimeSqlSetupDecision.FailClosed)
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: اجرای SQL عمر زمینه فعال شده اما پیکربندی آزمون ناقص یا ناامن است.");
        }

        try
        {
            await _catalog.InitializeAsync(configured!, expectedIdentity!);
            Connection = _catalog.Connection;
            DiLifetimeSqlSafety.AssertTestConnectionString(Connection!);
            _tempStorage = DiLifetimeSql.UseTempStorage();
            IsReady = true;
        }
        catch (Exception ex)
        {
            IsReady = false;
            Connection = null;
            try
            {
                await DisposeAsync();
            }
            catch (Exception cleanupEx)
            {
                throw new InvalidOperationException(
                    "SQL-SERVER-REQUIRED: راه‌اندازی پایگاه آزمون شکست خورد و پاکسازی ایمن ممکن نبود. " +
                    ex.GetBaseException().Message + " | " + cleanupEx.GetBaseException().Message,
                    ex);
            }

            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: راه‌اندازی پایگاه آزمون عمر زمینه شکست خورد: " + ex.GetBaseException().Message,
                ex);
        }
    }

    public async Task DisposeAsync()
    {
        try
        {
            await _catalog.DisposeAsync();
        }
        finally
        {
            Connection = null;
            IsReady = false;
            if (!string.IsNullOrWhiteSpace(_tempStorage))
            {
                DiLifetimeSql.ClearTempStorage(_tempStorage);
                _tempStorage = null;
            }

            DiLifetimeSql.Detach(this);
        }
    }
}

internal enum DiLifetimeSqlSetupDecision
{
    SkipOffline,
    FailClosed,
    Proceed
}

internal static class DiLifetimeSqlSafety
{
    public const string DatabasePrefix = SqlFixtureSafety.LifetimeDatabasePrefix;
    public const string ProductionDatabaseName = SqlFixtureSafety.ProductionDatabaseName;
    public const string OptInVariable = SqlFixtureSafety.LifetimeOptInVariable;
    public const string OptInValue = SqlFixtureSafety.LifetimeOptInValue;
    public const string ConnectionVariable = SqlFixtureSafety.LifetimeConnectionVariable;
    public const string ServerIdentityVariable = SqlFixtureSafety.LifetimeServerIdentityVariable;

    public static DiLifetimeSqlSetupDecision EvaluateSetup(string? optIn, string? connection, string? serverIdentity)
        => SqlFixtureSafety.EvaluateSetup(optIn, OptInValue, connection, serverIdentity) switch
        {
            SqlFixtureSetupDecision.SkipOffline => DiLifetimeSqlSetupDecision.SkipOffline,
            SqlFixtureSetupDecision.FailClosed => DiLifetimeSqlSetupDecision.FailClosed,
            _ => DiLifetimeSqlSetupDecision.Proceed
        };

    public static string CreateUniqueDatabaseName()
        => SqlFixtureSafety.CreateUniqueDatabaseName(DatabasePrefix);

    public static void ValidateDatabaseName(string? name)
        => SqlFixtureSafety.ValidateDatabaseName(name, DatabasePrefix);

    public static string QuoteValidatedDatabaseName(string name)
        => SqlFixtureSafety.QuoteValidatedDatabaseName(name, DatabasePrefix);

    public static void ValidateConfiguredConnection(string connectionString)
        => SqlFixtureSafety.ValidateConfiguredConnection(connectionString);

    public static void ValidateExpectedServerIdentity(string identity)
        => SqlFixtureSafety.ValidateExpectedServerIdentity(identity);

    public static void ValidateLocalDataSource(string dataSource)
        => SqlFixtureSafety.ValidateLocalDataSource(dataSource);

    public static string BuildMasterConnection(string configured)
        => SqlFixtureSafety.BuildMasterConnection(configured);

    public static string BuildTestConnection(string configured, string databaseName)
        => SqlFixtureSafety.BuildTestConnection(configured, databaseName, DatabasePrefix);

    public static void AssertTestConnectionString(string connectionString)
        => SqlFixtureSafety.AssertTestConnectionString(connectionString, DatabasePrefix);

    public static void AssertServerIdentity(
        string expectedIdentity,
        string? serverName,
        string? serverProperty,
        string? machineName,
        string? instanceName = null)
        => SqlFixtureSafety.AssertServerIdentity(expectedIdentity, serverName, serverProperty, machineName, instanceName);

    public static void AssertConnectedServerIdentity(
        string expectedIdentity,
        string dataSource,
        string? serverName,
        string? serverProperty,
        string? machineName,
        string? instanceName = null,
        string? localMachineName = null)
        => SqlFixtureSafety.AssertConnectedServerIdentity(
            expectedIdentity,
            dataSource,
            serverName,
            serverProperty,
            machineName,
            instanceName,
            localMachineName);

    public static void AssertCleanupTarget(
        string? databaseName,
        bool createdByThisFixture,
        string? expectedName,
        bool ownershipMarkerWritten)
        => SqlFixtureSafety.AssertCleanupTarget(
            databaseName,
            DatabasePrefix,
            createdByThisFixture,
            expectedName,
            ownershipMarkerWritten);

    public static bool ShouldSkipSchemaBatch(string sql)
        => SqlFixtureSafety.ShouldSkipSchemaBatch(sql);

    public static IReadOnlyList<string> SplitSqlBatches(string script)
        => SqlFixtureSafety.SplitSqlBatches(script);

    public static void AssertSchemaBatchIsSafe(string sql, string databaseName)
        => SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, databaseName, DatabasePrefix);
}
