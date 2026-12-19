using System.Text.RegularExpressions;
using HR.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Fail-closed SQL fixture for DI lifetime tests.
/// Never targets, drops, alters, or recreates the production database Personnel.
/// </summary>
internal static class DiLifetimeSql
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DiLifetimeSqlFixture? _fixture;
    private static bool _processExitRegistered;

    public static async Task<string> RequireConnectionAsync()
    {
        var fixture = await EnsureFixtureAsync();
        if (!fixture.IsOptedIn)
        {
            Skip.IfNot(false, fixture.SkipReason ?? "SQL-SERVER-REQUIRED: آزمون SQL عمر زمینه فعال نشده است.");
        }

        if (!fixture.IsReady || string.IsNullOrWhiteSpace(fixture.Connection))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: راه‌اندازی پایگاه آزمون عمر زمینه با شکست بسته متوقف شد.");
        }

        return fixture.Connection;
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

    private static async Task<DiLifetimeSqlFixture> EnsureFixtureAsync()
    {
        if (_fixture != null) return _fixture;
        await Gate.WaitAsync();
        try
        {
            if (_fixture != null) return _fixture;

            var fixture = new DiLifetimeSqlFixture();
            await fixture.InitializeAsync();
            _fixture = fixture;
            RegisterProcessExitCleanup();
            return fixture;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static void RegisterProcessExitCleanup()
    {
        if (_processExitRegistered) return;
        _processExitRegistered = true;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                _fixture?.DisposeAsync().GetAwaiter().GetResult();
            }
            catch
            {
                // Fail-closed cleanup already refuses uncertain targets; process exit cannot recover further.
            }
        };
    }
}

public sealed class DiLifetimeSqlFixture : IAsyncLifetime
{
    private readonly Guid _fixtureInstanceId = Guid.NewGuid();
    private string? _databaseName;
    private string? _masterConnection;
    private string? _expectedServerIdentity;
    private bool _createdByThisFixture;
    private bool _ownershipMarkerWritten;

    public bool IsOptedIn { get; private set; }
    public bool IsReady { get; private set; }
    public string? SkipReason { get; private set; }
    public string? Connection { get; private set; }
    public string? DatabaseName => _databaseName;
    public bool CreatedByThisFixture => _createdByThisFixture;

    public async Task InitializeAsync()
    {
        var optIn = Environment.GetEnvironmentVariable(DiLifetimeSqlSafety.OptInVariable);
        var configured = Environment.GetEnvironmentVariable(DiLifetimeSqlSafety.ConnectionVariable);
        var expectedIdentity = Environment.GetEnvironmentVariable(DiLifetimeSqlSafety.ServerIdentityVariable);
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

        DiLifetimeSqlSafety.ValidateConfiguredConnection(configured!);
        DiLifetimeSqlSafety.ValidateExpectedServerIdentity(expectedIdentity!);

        _expectedServerIdentity = expectedIdentity!.Trim();
        _masterConnection = DiLifetimeSqlSafety.BuildMasterConnection(configured!);

        try
        {
            await using var master = new SqlConnection(_masterConnection);
            await master.OpenAsync();
            DiLifetimeSqlSafety.AssertOpenCatalog(master, "master");
            await AssertIsolatedServerAsync(master, _expectedServerIdentity);

            _databaseName = DiLifetimeSqlSafety.CreateUniqueDatabaseName();
            DiLifetimeSqlSafety.ValidateDatabaseName(_databaseName);
            if (await DatabaseExistsAsync(master, _databaseName))
            {
                throw new InvalidOperationException(
                    "SQL-SERVER-REQUIRED: پایگاه آزمون تولیدشده از قبل وجود دارد؛ ایجاد پایگاه رد شد.");
            }

            await ExecuteAsync(master, "CREATE DATABASE " + DiLifetimeSqlSafety.QuoteValidatedDatabaseName(_databaseName) + ";");
            _createdByThisFixture = true;

            Connection = DiLifetimeSqlSafety.BuildTestConnection(configured!, _databaseName);
            await WriteOwnershipMarkerAsync();
            await ApplySchemaAsync();
            await SeedSelfAssessmentLevelsAsync();
            DiLifetimeSql.UseTempStorage();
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
        if (!_createdByThisFixture)
            return;

        if (string.IsNullOrWhiteSpace(_databaseName) ||
            string.IsNullOrWhiteSpace(_masterConnection) ||
            string.IsNullOrWhiteSpace(_expectedServerIdentity))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: هویت پاکسازی پایگاه آزمون نامشخص است؛ هیچ تغییری اعمال نشد.");
        }

        DiLifetimeSqlSafety.AssertCleanupTarget(
            _databaseName,
            _createdByThisFixture,
            _databaseName,
            _ownershipMarkerWritten);

        await using var master = new SqlConnection(_masterConnection);
        await master.OpenAsync();
        DiLifetimeSqlSafety.AssertOpenCatalog(master, "master");
        await AssertIsolatedServerAsync(master, _expectedServerIdentity);

        if (!await DatabaseExistsAsync(master, _databaseName))
        {
            _createdByThisFixture = false;
            _ownershipMarkerWritten = false;
            Connection = null;
            IsReady = false;
            return;
        }

        await AssertOwnershipMarkerAsync();

        var quoted = DiLifetimeSqlSafety.QuoteValidatedDatabaseName(_databaseName);
        await ExecuteAsync(master, "ALTER DATABASE " + quoted + " SET SINGLE_USER WITH ROLLBACK IMMEDIATE;");
        await ExecuteAsync(master, "DROP DATABASE " + quoted + ";");

        if (await DatabaseExistsAsync(master, _databaseName))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: حذف پایگاه آزمون تأیید نشد؛ وضعیت سرور نامشخص است.");
        }

        _createdByThisFixture = false;
        _ownershipMarkerWritten = false;
        Connection = null;
        IsReady = false;
    }

    private async Task AssertIsolatedServerAsync(SqlConnection master, string expectedIdentity)
    {
        DiLifetimeSqlSafety.AssertOpenCatalog(master, "master");

        await using var command = master.CreateCommand();
        command.CommandText = """
            SELECT
                CONVERT(nvarchar(256), @@SERVERNAME),
                CONVERT(nvarchar(256), SERVERPROPERTY('ServerName')),
                CONVERT(nvarchar(256), SERVERPROPERTY('MachineName')),
                DB_ID(N'Personnel');
            """;
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: هویت سرور SQL خوانده نشد؛ هیچ پایگاهی ساخته نشد.");
        }

        var serverName = reader.IsDBNull(0) ? null : reader.GetString(0);
        var serverProperty = reader.IsDBNull(1) ? null : reader.GetString(1);
        var machineName = reader.IsDBNull(2) ? null : reader.GetString(2);
        var personnelId = reader.IsDBNull(3) ? (int?)null : reader.GetInt32(3);

        DiLifetimeSqlSafety.AssertServerIdentity(expectedIdentity, serverName, serverProperty, machineName);
        if (personnelId != null)
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: نمونه SQL شامل پایگاه Personnel است و جداسازی آزمون تأیید نشد؛ هیچ تغییری اعمال نشد.");
        }
    }

    private static async Task<bool> DatabaseExistsAsync(SqlConnection master, string databaseName)
    {
        DiLifetimeSqlSafety.ValidateDatabaseName(databaseName);
        DiLifetimeSqlSafety.AssertOpenCatalog(master, "master");
        await using var command = master.CreateCommand();
        command.CommandText = "SELECT DB_ID(@name);";
        command.Parameters.Add(new SqlParameter("@name", databaseName));
        var result = await command.ExecuteScalarAsync();
        return result != null && result != DBNull.Value;
    }

    private async Task WriteOwnershipMarkerAsync()
    {
        if (!_createdByThisFixture || string.IsNullOrWhiteSpace(_databaseName) || string.IsNullOrWhiteSpace(Connection))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: مالکیت پایگاه آزمون قبل از نوشتن نشانگر تأیید نشد.");
        }

        DiLifetimeSqlSafety.ValidateDatabaseName(_databaseName);
        await using var connection = new SqlConnection(Connection);
        await connection.OpenAsync();
        DiLifetimeSqlSafety.AssertOpenCatalog(connection, _databaseName);
        await ExecuteAsync(connection, """
            CREATE TABLE dbo.__HR_DI_LIFETIME_OWNER
            (
                FixtureInstanceId uniqueidentifier NOT NULL PRIMARY KEY,
                DatabaseName nvarchar(128) NOT NULL,
                CreatedAtUtc datetime2 NOT NULL
            );
            """);
        await using var insert = connection.CreateCommand();
        insert.CommandText = """
            INSERT INTO dbo.__HR_DI_LIFETIME_OWNER (FixtureInstanceId, DatabaseName, CreatedAtUtc)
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
            string.IsNullOrWhiteSpace(_databaseName) || string.IsNullOrWhiteSpace(Connection))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: نشانگر مالکیت پایگاه آزمون موجود نیست؛ حذف انجام نشد.");
        }

        DiLifetimeSqlSafety.ValidateDatabaseName(_databaseName);
        await using var connection = new SqlConnection(Connection);
        await connection.OpenAsync();
        DiLifetimeSqlSafety.AssertOpenCatalog(connection, _databaseName);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT FixtureInstanceId, DatabaseName
            FROM dbo.__HR_DI_LIFETIME_OWNER;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: نشانگر مالکیت پایگاه آزمون خوانده نشد؛ حذف انجام نشد.");
        }

        var markerId = reader.GetGuid(0);
        var markerName = reader.GetString(1);
        if (await reader.ReadAsync())
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: نشانگر مالکیت پایگاه آزمون یکتا نیست؛ حذف انجام نشد.");
        }

        if (markerId != _fixtureInstanceId ||
            !string.Equals(markerName, _databaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: نشانگر مالکیت با نمونه جاری fixture مطابقت ندارد؛ حذف انجام نشد.");
        }
    }

    private async Task ApplySchemaAsync()
    {
        if (string.IsNullOrWhiteSpace(Connection) || string.IsNullOrWhiteSpace(_databaseName))
        {
            throw new InvalidOperationException("SQL-SERVER-REQUIRED: اتصال پایگاه آزمون برای اعمال اسکیما آماده نیست.");
        }

        var script = ReadScript(FindScript());
        var batches = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        await using var connection = new SqlConnection(Connection);
        await connection.OpenAsync();
        DiLifetimeSqlSafety.AssertOpenCatalog(connection, _databaseName);

        foreach (var batch in batches)
        {
            var sql = batch.Trim();
            if (sql.Length == 0 || DiLifetimeSqlSafety.ShouldSkipSchemaBatch(sql))
                continue;

            DiLifetimeSqlSafety.AssertSchemaBatchIsSafe(sql, _databaseName);
            await ExecuteAsync(connection, sql);
        }
    }

    private async Task SeedSelfAssessmentLevelsAsync()
    {
        if (string.IsNullOrWhiteSpace(Connection) || string.IsNullOrWhiteSpace(_databaseName))
        {
            throw new InvalidOperationException("SQL-SERVER-REQUIRED: اتصال پایگاه آزمون برای بذر سطح خودارزیابی آماده نیست.");
        }

        await using var connection = new SqlConnection(Connection);
        await connection.OpenAsync();
        DiLifetimeSqlSafety.AssertOpenCatalog(connection, _databaseName);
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
        if (string.Equals(connection.Database, DiLifetimeSqlSafety.ProductionDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: اتصال جاری Personnel است؛ هیچ دستوری اجرا نشد.");
        }

        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static string ReadScript(string path)
    {
        using var reader = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
        var script = reader.ReadToEnd();
        if (string.IsNullOrWhiteSpace(script) || !script.Contains("CREATE TABLE", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: اسکریپت اسکیما خوانده نشد یا قالب آن نامعتبر است.");
        }

        return script;
    }

    private static string FindScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var dbScript = Path.Combine(dir.FullName, "HR", "DB", "DbScript.sql");
            if (File.Exists(dbScript)) return dbScript;
            dir = dir.Parent;
        }

        throw new FileNotFoundException("DbScript.sql پیدا نشد.");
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
    public const string DatabasePrefix = "HR_DI_LIFETIME_";
    public const string ProductionDatabaseName = "Personnel";
    public const string OptInVariable = "HR_DI_LIFETIME_SQL_OPT_IN";
    public const string OptInValue = "CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE";
    public const string ConnectionVariable = "HR_DI_LIFETIME_SQL";
    public const string ServerIdentityVariable = "HR_DI_LIFETIME_SQL_SERVER_IDENTITY";

    private static readonly Regex DatabaseNamePattern = new(
        "^HR_DI_LIFETIME_[0-9A-F]{32}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ProductionUsePattern = new(
        @"\bUSE\s+(\[Personnel\]|Personnel)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ProductionThreePartPattern = new(
        @"\[Personnel\]\s*\.",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static DiLifetimeSqlSetupDecision EvaluateSetup(string? optIn, string? connection, string? serverIdentity)
    {
        if (string.IsNullOrWhiteSpace(optIn))
            return DiLifetimeSqlSetupDecision.SkipOffline;

        if (!string.Equals(optIn.Trim(), OptInValue, StringComparison.Ordinal))
            return DiLifetimeSqlSetupDecision.FailClosed;

        if (string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(serverIdentity))
            return DiLifetimeSqlSetupDecision.FailClosed;

        try
        {
            ValidateConfiguredConnection(connection);
            ValidateExpectedServerIdentity(serverIdentity);
            return DiLifetimeSqlSetupDecision.Proceed;
        }
        catch (InvalidOperationException)
        {
            return DiLifetimeSqlSetupDecision.FailClosed;
        }
    }

    public static string CreateUniqueDatabaseName()
    {
        var name = DatabasePrefix + Guid.NewGuid().ToString("N").ToUpperInvariant();
        ValidateDatabaseName(name);
        return name;
    }

    public static void ValidateDatabaseName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            string.Equals(name, ProductionDatabaseName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "master", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "model", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "msdb", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "tempdb", StringComparison.OrdinalIgnoreCase) ||
            !DatabaseNamePattern.IsMatch(name))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: نام پایگاه آزمون باید پیشوند HR_DI_LIFETIME_ و توکن یکتای ۳۲ نویسه‌ای داشته باشد.");
        }
    }

    public static string QuoteValidatedDatabaseName(string name)
    {
        ValidateDatabaseName(name);
        return "[" + name + "]";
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
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: رشته اتصال آزمون SQL نامعتبر است.", ex);
        }

        if (string.IsNullOrWhiteSpace(builder.DataSource))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: سرور SQL آزمون مشخص نشده است.");
        }

        if (!string.IsNullOrWhiteSpace(builder.AttachDBFilename))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: AttachDbFilename برای آزمون عمر زمینه مجاز نیست.");
        }

        AssertNotProductionCatalog(builder.InitialCatalog);
        if (!string.IsNullOrWhiteSpace(builder.InitialCatalog) &&
            !string.Equals(builder.InitialCatalog, "master", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: رشته اتصال آزمون فقط می‌تواند به master اشاره کند یا کاتالوگ نداشته باشد.");
        }
    }

    public static void ValidateExpectedServerIdentity(string identity)
    {
        if (string.IsNullOrWhiteSpace(identity) || identity.Trim().Length < 2)
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: هویت سرور آزمون باید به‌صورت صریح تنظیم شود.");
        }
    }

    public static string BuildMasterConnection(string configured)
    {
        ValidateConfiguredConnection(configured);
        var builder = new SqlConnectionStringBuilder(configured)
        {
            InitialCatalog = "master"
        };
        AssertNotProductionCatalog(builder.InitialCatalog);
        return builder.ConnectionString;
    }

    public static string BuildTestConnection(string configured, string databaseName)
    {
        ValidateConfiguredConnection(configured);
        ValidateDatabaseName(databaseName);
        var builder = new SqlConnectionStringBuilder(configured)
        {
            InitialCatalog = databaseName,
            MultipleActiveResultSets = true
        };
        AssertNotProductionCatalog(builder.InitialCatalog);
        return builder.ConnectionString;
    }

    public static void AssertTestConnectionString(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        AssertNotProductionCatalog(builder.InitialCatalog);
        ValidateDatabaseName(builder.InitialCatalog);
    }

    public static void AssertOpenCatalog(SqlConnection connection, string expectedCatalog)
    {
        if (string.Equals(connection.Database, ProductionDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: اتصال بازشده به Personnel است؛ عملیات متوقف شد.");
        }

        if (!string.Equals(expectedCatalog, "master", StringComparison.OrdinalIgnoreCase))
            ValidateDatabaseName(expectedCatalog);

        if (!string.Equals(connection.Database, expectedCatalog, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: کاتالوگ اتصال با هدف مجاز fixture مطابقت ندارد.");
        }
    }

    public static void AssertServerIdentity(
        string expectedIdentity,
        string? serverName,
        string? serverProperty,
        string? machineName)
    {
        if (string.IsNullOrWhiteSpace(serverName) || string.IsNullOrWhiteSpace(machineName))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: هویت سرور SQL ناقص است؛ هیچ پایگاهی ساخته نشد.");
        }

        var expected = expectedIdentity.Trim();
        var matchesServer = string.Equals(serverName.Trim(), expected, StringComparison.OrdinalIgnoreCase);
        var matchesProperty = !string.IsNullOrWhiteSpace(serverProperty) &&
                              string.Equals(serverProperty.Trim(), expected, StringComparison.OrdinalIgnoreCase);
        if (!matchesServer && !matchesProperty)
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: هویت سرور SQL با مقدار مورد انتظار مطابقت ندارد؛ هیچ پایگاهی ساخته نشد.");
        }
    }

    public static void AssertCleanupTarget(
        string? databaseName,
        bool createdByThisFixture,
        string? expectedName,
        bool ownershipMarkerWritten)
    {
        if (!createdByThisFixture || !ownershipMarkerWritten)
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: پاکسازی فقط برای پایگاه ساخته‌شده توسط همین fixture مجاز است.");
        }

        ValidateDatabaseName(databaseName);
        ValidateDatabaseName(expectedName);
        if (!string.Equals(databaseName, expectedName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: نام پایگاه پاکسازی با نام تولیدشده همین fixture یکی نیست.");
        }
    }

    public static bool ShouldSkipSchemaBatch(string sql)
    {
        if (sql.Contains("CREATE DATABASE", StringComparison.OrdinalIgnoreCase)) return true;
        if (sql.Contains("ALTER DATABASE", StringComparison.OrdinalIgnoreCase)) return true;
        if (sql.Contains("sp_fulltext_database", StringComparison.OrdinalIgnoreCase)) return true;
        if (sql.Contains("sp_db_vardecimal_storage_format", StringComparison.OrdinalIgnoreCase)) return true;
        if (sql.Contains("QUERY_STORE", StringComparison.OrdinalIgnoreCase)) return true;
        if (Regex.IsMatch(sql, @"^\s*USE\s+(\[master\]|master|\[Personnel\]|Personnel)\s*;?\s*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline))
            return true;
        return false;
    }

    public static void AssertSchemaBatchIsSafe(string sql, string databaseName)
    {
        ValidateDatabaseName(databaseName);
        if (ProductionUsePattern.IsMatch(sql) ||
            ProductionThreePartPattern.IsMatch(sql) ||
            sql.Contains("CREATE DATABASE", StringComparison.OrdinalIgnoreCase) ||
            sql.Contains("ALTER DATABASE", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(sql, @"\bUSE\s+\[?(master|Personnel)\]?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: اسکریپت اسکیما هنوز به Personnel یا دستور سطح پایگاه اشاره می‌کند؛ اجرا متوقف شد.");
        }
    }

    public static void AssertNotProductionCatalog(string? catalog)
    {
        if (string.Equals(catalog, ProductionDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "SQL-SERVER-REQUIRED: پایگاه Personnel هرگز هدف یا fallback آزمون عمر زمینه نیست.");
        }
    }
}
