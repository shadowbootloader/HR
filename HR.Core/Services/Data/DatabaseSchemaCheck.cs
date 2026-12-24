using System.Data;
using System.Diagnostics;
using HR.Data;
using HR.Services.Logging;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;

namespace HR.Services.Data
{
    public enum DatabaseSchemaCheckStatus
    {
        UpToDate,
        Outdated,
        CouldNotCheck
    }

    public sealed class DatabaseSchemaCheckResult
    {
        public DatabaseSchemaCheckResult(
            DatabaseSchemaCheckStatus status,
            IReadOnlyList<string>? suspects = null,
            IReadOnlyList<string>? confirmedMissing = null,
            string? detail = null)
        {
            Status = status;
            Suspects = suspects ?? Array.Empty<string>();
            ConfirmedMissing = confirmedMissing ?? Array.Empty<string>();
            Detail = detail;
        }

        public DatabaseSchemaCheckStatus Status { get; }
        public IReadOnlyList<string> Suspects { get; }
        public IReadOnlyList<string> ConfirmedMissing { get; }
        public string? Detail { get; }

        public static DatabaseSchemaCheckResult UpToDate()
            => new(DatabaseSchemaCheckStatus.UpToDate);

        public static DatabaseSchemaCheckResult Outdated(IReadOnlyList<string> suspects, IReadOnlyList<string> confirmed)
            => new(DatabaseSchemaCheckStatus.Outdated, suspects, confirmed);

        public static DatabaseSchemaCheckResult CouldNotCheck(string detail, IReadOnlyList<string>? suspects = null)
            => new(DatabaseSchemaCheckStatus.CouldNotCheck, suspects, detail: detail);
    }

    public sealed class MappedSchemaTable
    {
        public MappedSchemaTable(string schema, string name, bool isView, IReadOnlyList<string> columns)
        {
            Schema = schema;
            Name = name;
            IsView = isView;
            Columns = columns;
        }

        public string Schema { get; }
        public string Name { get; }
        public bool IsView { get; }
        public IReadOnlyList<string> Columns { get; }
        public string QualifiedName => Schema + "." + Name;
    }

    public sealed class DatabaseCatalogColumn
    {
        public DatabaseCatalogColumn(string schema, string table, string column)
        {
            Schema = schema;
            Table = table;
            Column = column;
        }

        public string Schema { get; }
        public string Table { get; }
        public string Column { get; }
    }

    public interface IDatabaseSchemaReader
    {
        Task<IReadOnlyList<DatabaseCatalogColumn>> ReadCatalogAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Runs a read-only probe. Returns null when the object is readable, otherwise the SQL error number.
        /// </summary>
        Task<int?> ProbeAsync(string sql, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Read-only comparison of EF mapped tables and columns with the live catalog.
    /// Catalog rows are suspects only; missing objects are confirmed with error 208 or 207.
    /// </summary>
    public sealed class DatabaseSchemaChecker
    {
        public const int CommandTimeoutSeconds = 5;
        public static readonly TimeSpan OverallTimeout = TimeSpan.FromSeconds(5);

        private readonly IReadOnlyList<MappedSchemaTable> _expected;
        private readonly IDatabaseSchemaReader _reader;
        private readonly ILogger? _logger;

        public DatabaseSchemaChecker(
            IReadOnlyList<MappedSchemaTable> expected,
            IDatabaseSchemaReader reader,
            ILogger? logger = null)
        {
            _expected = expected ?? throw new ArgumentNullException(nameof(expected));
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
            _logger = logger;
        }

        public async Task<DatabaseSchemaCheckResult> CheckAsync(
            CancellationToken cancellationToken = default,
            TimeSpan? timeout = null)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout ?? OverallTimeout);
            try
            {
                var catalog = await _reader.ReadCatalogAsync(timeoutCts.Token).ConfigureAwait(false);
                var suspects = FindSuspects(_expected, catalog);
                if (suspects.Count == 0)
                {
                    Log(LogLevel.Information, "UpToDate", "mapped schema is present", null, null);
                    return DatabaseSchemaCheckResult.UpToDate();
                }

                LogSuspects(suspects);
                var confirmed = new List<string>();
                var pending = new Queue<SchemaSuspect>(suspects);
                var probedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (pending.Count > 0)
                {
                    timeoutCts.Token.ThrowIfCancellationRequested();
                    var suspect = pending.Dequeue();
                    var error = await _reader.ProbeAsync(suspect.ProbeSql, timeoutCts.Token).ConfigureAwait(false);
                    if (error is 208 or 207)
                    {
                        confirmed.Add(suspect.Name);
                        LogConfirmed(suspects, confirmed);
                        return DatabaseSchemaCheckResult.Outdated(
                            suspects.Select(item => item.Name).ToArray(),
                            confirmed);
                    }

                    if (error == null && suspect.IsMissingTable && probedTables.Add(suspect.Name))
                    {
                        var table = _expected.First(item =>
                            string.Equals(item.QualifiedName, suspect.Name, StringComparison.OrdinalIgnoreCase));
                        foreach (var column in table.Columns)
                        {
                            pending.Enqueue(new SchemaSuspect(
                                table.QualifiedName + "." + column,
                                BuildProbeSql(table.Schema, table.Name, column),
                                isMissingTable: false));
                        }
                    }
                }

                Log(LogLevel.Warning, "CouldNotCheck", "catalog suspects were not confirmed missing", suspects, confirmed);
                return DatabaseSchemaCheckResult.CouldNotCheck(
                    "suspects were not confirmed missing",
                    suspects.Select(item => item.Name).ToArray());
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Log(LogLevel.Warning, "CouldNotCheck", "schema check timed out", null, null);
                return DatabaseSchemaCheckResult.CouldNotCheck("timeout");
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warning, "CouldNotCheck", ex.GetBaseException().Message, null, null, ex);
                return DatabaseSchemaCheckResult.CouldNotCheck(ex.GetBaseException().Message);
            }
        }

        public static IReadOnlyList<MappedSchemaTable> ReadMappedSchema(IModel model)
        {
            ArgumentNullException.ThrowIfNull(model);
            var tables = new Dictionary<string, MappedTableBuilder>(StringComparer.OrdinalIgnoreCase);
            foreach (var entity in model.GetEntityTypes())
            {
                var tableName = entity.GetTableName();
                var viewName = entity.GetViewName();
                var isView = string.IsNullOrWhiteSpace(tableName) && !string.IsNullOrWhiteSpace(viewName);
                var name = isView ? viewName : tableName;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var schema = (isView ? entity.GetViewSchema() : entity.GetSchema())
                    ?? model.GetDefaultSchema()
                    ?? "dbo";
                var key = schema + "." + name;
                if (!tables.TryGetValue(key, out var builder))
                {
                    builder = new MappedTableBuilder(schema, name, isView);
                    tables[key] = builder;
                }

                var store = isView
                    ? StoreObjectIdentifier.View(name, entity.GetViewSchema())
                    : StoreObjectIdentifier.Table(name, entity.GetSchema());
                foreach (var property in entity.GetProperties())
                {
                    var column = property.GetColumnName(store);
                    if (!string.IsNullOrWhiteSpace(column))
                        builder.Columns.Add(column);
                }
            }

            return tables.Values
                .Select(item => new MappedSchemaTable(item.Schema, item.Name, item.IsView, item.Columns.ToArray()))
                .ToArray();
        }

        public static string QuoteIdentifier(string name)
            => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";

        public static string BuildProbeSql(string schema, string table, string column)
            => "SELECT TOP (0) " + QuoteIdentifier(column) + " FROM " + QuoteIdentifier(schema) + "." + QuoteIdentifier(table);

        internal static List<SchemaSuspect> FindSuspects(
            IReadOnlyList<MappedSchemaTable> expected,
            IReadOnlyList<DatabaseCatalogColumn> catalog)
        {
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in catalog)
            {
                tables.Add(row.Schema + "." + row.Table);
                columns.Add(row.Schema + "." + row.Table + "." + row.Column);
            }

            var suspects = new List<SchemaSuspect>();
            foreach (var table in expected)
            {
                var probeColumn = table.Columns.Count > 0 ? table.Columns[0] : "1";
                if (!tables.Contains(table.QualifiedName))
                {
                    suspects.Add(new SchemaSuspect(
                        table.QualifiedName,
                        table.Columns.Count > 0
                            ? BuildProbeSql(table.Schema, table.Name, probeColumn)
                            : "SELECT TOP (0) 1 FROM " + QuoteIdentifier(table.Schema) + "." + QuoteIdentifier(table.Name),
                        isMissingTable: true));
                    continue;
                }

                foreach (var column in table.Columns)
                {
                    var qualified = table.QualifiedName + "." + column;
                    if (!columns.Contains(qualified))
                    {
                        suspects.Add(new SchemaSuspect(
                            qualified,
                            BuildProbeSql(table.Schema, table.Name, column),
                            isMissingTable: false));
                    }
                }
            }

            return suspects;
        }

        private void LogSuspects(List<SchemaSuspect> suspects)
        {
            var names = string.Join(", ", suspects.Select(item => item.Name));
            Log(LogLevel.Warning, "Suspects", names, suspects, null);
        }

        private void LogConfirmed(List<SchemaSuspect> suspects, List<string> confirmed)
        {
            Log(
                LogLevel.Error,
                "Outdated",
                "confirmed missing: " + string.Join(", ", confirmed),
                suspects,
                confirmed);
        }

        private void Log(
            LogLevel level,
            string outcome,
            string message,
            List<SchemaSuspect>? suspects,
            List<string>? confirmed,
            Exception? exception = null)
        {
            var context = new Dictionary<string, string>();
            if (suspects != null)
                context["suspects"] = string.Join(", ", suspects.Select(item => item.Name));
            if (confirmed != null)
                context["confirmed"] = string.Join(", ", confirmed);

            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = level == LogLevel.Error ? "Error" : level == LogLevel.Warning ? "Warning" : "Information",
                Category = "HR.Database",
                Operation = "SchemaCheck",
                Outcome = outcome,
                Message = message,
                Exception = exception,
                Context = context.Count == 0 ? null : context
            });

            if (exception != null)
                _logger?.Log(level, exception, "Database schema check {Outcome}: {Message}", outcome, message);
            else
                _logger?.Log(level, "Database schema check {Outcome}: {Message}", outcome, message);
        }

        internal sealed class SchemaSuspect
        {
            public SchemaSuspect(string name, string probeSql, bool isMissingTable)
            {
                Name = name;
                ProbeSql = probeSql;
                IsMissingTable = isMissingTable;
            }

            public string Name { get; }
            public string ProbeSql { get; }
            public bool IsMissingTable { get; }
        }

        private sealed class MappedTableBuilder
        {
            public MappedTableBuilder(string schema, string name, bool isView)
            {
                Schema = schema;
                Name = name;
                IsView = isView;
            }

            public string Schema { get; }
            public string Name { get; }
            public bool IsView { get; }
            public HashSet<string> Columns { get; } = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    public sealed class SqlServerDatabaseSchemaReader : IDatabaseSchemaReader
    {
        private readonly string _connectionString;

        public SqlServerDatabaseSchemaReader(string connectionString)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
            var builder = new SqlConnectionStringBuilder(connectionString)
            {
                ConnectTimeout = DatabaseSchemaChecker.CommandTimeoutSeconds
            };
            _connectionString = builder.ConnectionString;
        }

        public async Task<IReadOnlyList<DatabaseCatalogColumn>> ReadCatalogAsync(CancellationToken cancellationToken)
        {
            var rows = new List<DatabaseCatalogColumn>();
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = DatabaseSchemaChecker.CommandTimeoutSeconds;
            command.CommandText = """
                SELECT s.name, o.name, c.name
                FROM sys.objects AS o
                INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id
                INNER JOIN sys.columns AS c ON c.object_id = o.object_id
                WHERE o.type IN (N'U', N'V')
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add(new DatabaseCatalogColumn(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }

            return rows;
        }

        public async Task<int?> ProbeAsync(string sql, CancellationToken cancellationToken)
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = DatabaseSchemaChecker.CommandTimeoutSeconds;
            command.CommandText = sql;
            try
            {
                await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SchemaOnly, cancellationToken)
                    .ConfigureAwait(false);
                return null;
            }
            catch (SqlException ex)
            {
                return ex.Number;
            }
        }
    }

    /// <summary>
    /// Once-per-process schema check. Login windows share the same result.
    /// </summary>
    public static class DatabaseSchemaCheckHost
    {
        public static readonly TimeSpan LoginWaitLimit = TimeSpan.FromSeconds(6);

        private static readonly object Gate = new();
        private static Task<DatabaseSchemaCheckResult>? _running;
        private static int _startCount;
        private static int _messageClaimed;
        private static bool _disabled;

        public static int StartCount => _startCount;

        public static void ResetForTests()
        {
            lock (Gate)
            {
                _running = null;
                _startCount = 0;
                _messageClaimed = 0;
                _disabled = false;
            }
        }

        public static void DisableForTests()
        {
            lock (Gate)
            {
                _disabled = true;
                _running = Task.FromResult(DatabaseSchemaCheckResult.UpToDate());
            }
        }

        public static void Start(IDbContextFactory<PersonnelDbContext> factory, ILogger? logger = null)
        {
            ArgumentNullException.ThrowIfNull(factory);
            lock (Gate)
            {
                if (_disabled || _running != null)
                    return;
                _startCount++;
                _running = Task.Run(() => RunAsync(factory, logger));
            }
        }

        public static void Start(DatabaseSchemaChecker checker)
        {
            ArgumentNullException.ThrowIfNull(checker);
            lock (Gate)
            {
                if (_disabled || _running != null)
                    return;
                _startCount++;
                _running = Task.Run(() => checker.CheckAsync());
            }
        }

        public static async Task<DatabaseSchemaCheckResult> WaitAsync(TimeSpan? timeout = null)
        {
            Task<DatabaseSchemaCheckResult>? running;
            lock (Gate)
                running = _running;

            if (running == null)
                return DatabaseSchemaCheckResult.CouldNotCheck("schema check was not started");

            var limit = timeout ?? LoginWaitLimit;
            var completed = await Task.WhenAny(running, Task.Delay(limit)).ConfigureAwait(false);
            if (completed != running)
            {
                EncryptedAudit.Write(new EncryptedAuditWrite
                {
                    Level = "Warning",
                    Category = "HR.Database",
                    Operation = "SchemaCheck",
                    Outcome = "CouldNotCheck",
                    Message = "schema check wait timed out"
                });
                return DatabaseSchemaCheckResult.CouldNotCheck("wait timed out");
            }

            try
            {
                return await running.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                EncryptedAudit.Failure("HR.Database", "SchemaCheck", ex);
                return DatabaseSchemaCheckResult.CouldNotCheck(ex.GetBaseException().Message);
            }
        }

        public static bool TryClaimOutdatedMessage()
            => Interlocked.Exchange(ref _messageClaimed, 1) == 0;

        private static async Task<DatabaseSchemaCheckResult> RunAsync(
            IDbContextFactory<PersonnelDbContext> factory,
            ILogger? logger)
        {
            var started = Stopwatch.GetTimestamp();
            await using var db = await factory.CreateDbContextAsync().ConfigureAwait(false);
            var expectedStarted = Stopwatch.GetTimestamp();
            var expected = DatabaseSchemaChecker.ReadMappedSchema(db.Model);
            var expectedMs = Stopwatch.GetElapsedTime(expectedStarted).TotalMilliseconds;
            var connectionString = db.Database.GetConnectionString() ?? PersonnelConnection.Resolve();
            var checker = new DatabaseSchemaChecker(
                expected,
                new SqlServerDatabaseSchemaReader(connectionString),
                logger);
            var compareStarted = Stopwatch.GetTimestamp();
            var result = await checker.CheckAsync().ConfigureAwait(false);
            var compareMs = Stopwatch.GetElapsedTime(compareStarted).TotalMilliseconds;
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = "HR.Database",
                Operation = "SchemaCheckTiming",
                Outcome = result.Status.ToString(),
                Context = new Dictionary<string, string>
                {
                    ["expectedMs"] = expectedMs.ToString("0.###"),
                    ["compareMs"] = compareMs.ToString("0.###"),
                    ["totalMs"] = Stopwatch.GetElapsedTime(started).TotalMilliseconds.ToString("0.###")
                }
            });
            return result;
        }
    }

    /// <summary>
    /// Login decisions that WPF can apply without embedding schema logic in the window.
    /// </summary>
    public static class DatabaseSchemaLogin
    {
        public const string OutdatedDatabaseMessage =
            "پایگاه داده نیاز به به‌روزرسانی دارد. مدیر سامانه باید ابتدا از پایگاه داده نسخه پشتیبان تهیه کند و سپس اسکریپت HR/DB/DbUpgrade.sql را اجرا کند.";

        public static async Task<bool> IsOutdatedAsync(TimeSpan? timeout = null)
        {
            var result = await DatabaseSchemaCheckHost.WaitAsync(timeout).ConfigureAwait(false);
            return result.Status == DatabaseSchemaCheckStatus.Outdated;
        }

        public static bool ShouldShowOutdatedMessage(bool windowOpen)
            => windowOpen && DatabaseSchemaCheckHost.TryClaimOutdatedMessage();
    }
}
