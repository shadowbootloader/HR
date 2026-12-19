using System.Text.RegularExpressions;
using HR.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

internal static class DiLifetimeSql
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string? _connection;
    private static string? _skipReason;
    private static bool _initialized;

    public static async Task<string> RequireConnectionAsync()
    {
        await EnsureInitializedAsync();
        Skip.IfNot(_connection != null, _skipReason ?? "SQL-SERVER-REQUIRED: SQL Server آماده نیست.");
        return _connection!;
    }

    public static TrackingFactory CreateFactory(RecordingInterceptor? interceptor = null)
    {
        var connection = _connection ?? throw new InvalidOperationException("اتصال SQL آماده نشده است.");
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
        await using var db = Open(connection);
        await new HR.Services.Assessments.AssessmentService(db).EnsureSelfAssessmentAsync();
    }

    public static PersonnelDbContext Open(string connection)
        => new(new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(connection, sql => sql.UseHierarchyId())
            .Options);

    private static async Task EnsureInitializedAsync()
    {
        if (_initialized) return;
        await Gate.WaitAsync();
        try
        {
            if (_initialized) return;
            _initialized = true;

            var configured = Environment.GetEnvironmentVariable("HR_TEST_SQL");
            if (string.IsNullOrWhiteSpace(configured))
            {
                _skipReason = "SQL-SERVER-REQUIRED: متغیر HR_TEST_SQL تنظیم نشده است.";
                return;
            }

            try
            {
                var master = new SqlConnectionStringBuilder(configured) { InitialCatalog = "master" }.ConnectionString;
                await using var connection = new SqlConnection(master);
                await connection.OpenAsync();
                await ExecuteAsync(connection, """
                    IF DB_ID(N'Personnel') IS NOT NULL
                    BEGIN
                        ALTER DATABASE Personnel SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                        DROP DATABASE Personnel;
                    END
                    CREATE DATABASE Personnel;
                    """);

                var script = File.ReadAllText(FindScript());
                var batches = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                foreach (var batch in batches)
                {
                    var sql = batch.Trim();
                    if (sql.Length == 0 || ShouldSkip(sql)) continue;
                    await ExecuteAsync(connection, sql);
                }

                _connection = new SqlConnectionStringBuilder(configured)
                {
                    InitialCatalog = "Personnel",
                    MultipleActiveResultSets = true
                }.ConnectionString;
                await SeedSelfAssessmentLevelsAsync(connection);
                UseTempStorage();
            }
            catch (Exception ex)
            {
                _skipReason = "SQL-SERVER-REQUIRED: " + ex.GetBaseException().Message;
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task SeedSelfAssessmentLevelsAsync(SqlConnection masterConnection)
    {
        await using var command = masterConnection.CreateCommand();
        command.CommandText = """
            USE [Personnel];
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
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static bool ShouldSkip(string sql)
    {
        if (sql.Contains("CREATE DATABASE", StringComparison.OrdinalIgnoreCase)) return true;
        if (sql.Contains("ALTER DATABASE", StringComparison.OrdinalIgnoreCase)) return true;
        if (sql.Contains("sp_fulltext_database", StringComparison.OrdinalIgnoreCase)) return true;
        if (sql.Contains("sp_db_vardecimal_storage_format", StringComparison.OrdinalIgnoreCase)) return true;
        if (sql.Contains("QUERY_STORE", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string FindScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var dbScript = Path.Combine(dir.FullName, "HR", "DB", "DbScript.sql");
            if (File.Exists(dbScript)) return dbScript;
            var lastPersonnel = Path.Combine(dir.FullName, "HR", "DB", "LastPersonnel.sql");
            if (File.Exists(lastPersonnel)) return lastPersonnel;
            dir = dir.Parent;
        }

        throw new FileNotFoundException("DbScript.sql پیدا نشد.");
    }
}
