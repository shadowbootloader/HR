using System.Diagnostics;
using System.Text.RegularExpressions;
using HR.Data;
using HR.Services.Data;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HR.Tests;

public class DatabaseSchemaCheckTests : IDisposable
{
    private readonly RecordingAuditLogger _audit = new();

    public DatabaseSchemaCheckTests()
    {
        EncryptedAudit.ResetForTests();
        EncryptedAudit.Current = _audit;
        DatabaseSchemaCheckHost.ResetForTests();
    }

    public void Dispose()
    {
        DatabaseSchemaCheckHost.ResetForTests();
        EncryptedAudit.ResetForTests();
    }

    [Fact]
    public async Task UpToDate_WhenCatalogContainsEveryMappedName()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.UpToDate, result.Status);
        Assert.Empty(result.Suspects);
        Assert.Equal(0, reader.ProbeCount);
        Assert.Equal(1, reader.CatalogReads);
    }

    [Fact]
    public async Task MissingTable_IsOutdated_AfterProbeConfirms208()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.Contains("dbo.AssessmentAttempt", result.Suspects);
        Assert.Contains("dbo.AssessmentAttempt", result.ConfirmedMissing);
    }

    [Fact]
    public async Task MissingColumn_InExistingTable_IsOutdated_AfterProbeConfirms207()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveColumn("dbo", "AssessmentEvidence", "ContentVersion");
        reader.ProbeErrors["dbo.AssessmentEvidence.ContentVersion"] = 207;
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.Contains("dbo.AssessmentEvidence.ContentVersion", result.ConfirmedMissing);
    }

    [Fact]
    public async Task MissingTableAndColumn_AreBothSuspects_AndFirstConfirmationIsEnough()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "EmployeeSupplement");
        reader.RemoveColumn("dbo", "EvaluationCycle", "LifecycleStatus");
        reader.ProbeErrors["dbo.EmployeeSupplement"] = 208;
        reader.ProbeErrors["dbo.EvaluationCycle.LifecycleStatus"] = 207;
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.Contains("dbo.EmployeeSupplement", result.Suspects);
        Assert.Contains("dbo.EvaluationCycle.LifecycleStatus", result.Suspects);
        Assert.NotEmpty(result.ConfirmedMissing);
        Assert.True(reader.ProbeCount >= 1);
    }

    [Fact]
    public async Task ExtraDatabaseObjects_AreIgnored()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.Add("dbo", "ExtraTable", "ExtraColumn");
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.UpToDate, result.Status);
    }

    [Fact]
    public async Task NamesThatDifferOnlyByCase_AreUpToDate()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected, upper: true);
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.UpToDate, result.Status);
        Assert.Equal(0, reader.ProbeCount);
    }

    [Fact]
    public async Task CatalogHidesObjects_PermissionProbe_IsNotOutdated()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAppeal");
        reader.ProbeErrors["dbo.AssessmentAppeal"] = 229;
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.NotEqual(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.Contains("dbo.AssessmentAppeal", result.Suspects);
        Assert.Empty(result.ConfirmedMissing);
    }

    [Fact]
    public async Task CheckException_IsCouldNotCheck_AndIsLogged()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { CatalogError = new InvalidOperationException("catalog failed") };
        var result = await new DatabaseSchemaChecker(expected, reader, new RecordingLogger()).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
        Assert.Contains(_audit.Entries, entry =>
            entry.Category == "HR.Database" && entry.Operation == "SchemaCheck" && entry.Outcome == "CouldNotCheck");
    }

    [Fact]
    public async Task CheckTimeout_IsCouldNotCheck_AndIsLogged()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { Delay = TimeSpan.FromSeconds(2) };
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync(timeout: TimeSpan.FromMilliseconds(50));
        Assert.Equal(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
        Assert.Contains(_audit.Entries, entry =>
            entry.Operation == "SchemaCheck" && (entry.Message ?? "").Contains("timed out", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ConnectionFailure_IsNotOutdated()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { CatalogError = new InvalidOperationException("server was not found") };
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
        Assert.NotEqual(DatabaseSchemaCheckStatus.Outdated, result.Status);
    }

    [Fact]
    public async Task OutdatedMessage_HasNoObjectNames_AndLogHasThem()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.DoesNotContain("AssessmentAttempt", DatabaseSchemaLogin.OutdatedDatabaseMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ContentVersion", DatabaseSchemaLogin.OutdatedDatabaseMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Invalid object", DatabaseSchemaLogin.OutdatedDatabaseMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("HR/DB/DbUpgrade.sql", DatabaseSchemaLogin.OutdatedDatabaseMessage, StringComparison.Ordinal);
        Assert.Contains(_audit.Entries, entry =>
            (entry.Message ?? "").Contains("AssessmentAttempt", StringComparison.OrdinalIgnoreCase)
            || (entry.Context != null && entry.Context.Values.Any(value => value.Contains("AssessmentAttempt", StringComparison.OrdinalIgnoreCase))));
    }

    [Fact]
    public async Task Check_RunsOnce_AcrossTwoLoginWindows()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        var checker = new DatabaseSchemaChecker(expected, reader);
        DatabaseSchemaCheckHost.Start(checker);
        DatabaseSchemaCheckHost.Start(checker);
        var first = await DatabaseSchemaCheckHost.WaitAsync();
        var second = await DatabaseSchemaCheckHost.WaitAsync();
        Assert.Equal(1, DatabaseSchemaCheckHost.StartCount);
        Assert.Equal(DatabaseSchemaCheckStatus.UpToDate, first.Status);
        Assert.Equal(first.Status, second.Status);
        Assert.Equal(1, reader.CatalogReads);
    }

    [Fact]
    public async Task Submission_WaitsForRunningCheck_AndWritesNothingWhenOutdated()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        reader.Delay = TimeSpan.FromMilliseconds(150);
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));

        var writes = 0;
        var submitted = LoginSchemaSubmission.SubmitAsync(() => writes++);
        await Task.Delay(20);
        Assert.Equal(0, writes);
        var allowed = await submitted;
        Assert.False(allowed);
        Assert.Equal(0, writes);
    }

    [Fact]
    public async Task SubmissionWait_IsBounded_AndThenContinues()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { Delay = TimeSpan.FromSeconds(5) };
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        var started = Stopwatch.StartNew();
        var writes = 0;
        var allowed = await LoginSchemaSubmission.SubmitAsync(() => writes++, TimeSpan.FromMilliseconds(80));
        started.Stop();
        Assert.True(allowed);
        Assert.Equal(1, writes);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(2), "wait was not bounded: " + started.Elapsed);
    }

    [Fact]
    public async Task PrepareFailure_ConnectionMessage_IsKept_WhenCheckIsNotOutdated()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { CatalogError = new InvalidOperationException("down") };
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        var decision = await LoginSchemaSubmission.ResolvePrepareFailureAsync();
        Assert.Equal(LoginSchemaSubmission.ConnectionFailureMessage, decision.Message);
        Assert.False(decision.DisableSubmit == false && decision.Outdated);
        Assert.True(decision.DisableSubmit);
        Assert.False(decision.Outdated);
    }

    [Fact]
    public async Task PrepareFailure_OutdatedWins_OverConnectionMessage()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveColumn("dbo", "EmployeeSupplement", "MatrixManagerEmployeeId");
        reader.ProbeErrors["dbo.EmployeeSupplement.MatrixManagerEmployeeId"] = 207;
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        var decision = await LoginSchemaSubmission.ResolvePrepareFailureAsync();
        Assert.True(decision.Outdated);
        Assert.Equal(DatabaseSchemaLogin.OutdatedDatabaseMessage, decision.Message);
        Assert.DoesNotContain("اتصال به پایگاه برقرار نشد", decision.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ClosedWindow_DoesNotClaimASecondMessage()
    {
        Assert.False(DatabaseSchemaLogin.ShouldShowOutdatedMessage(windowOpen: false));
        Assert.True(DatabaseSchemaLogin.ShouldShowOutdatedMessage(windowOpen: true));
        Assert.False(DatabaseSchemaLogin.ShouldShowOutdatedMessage(windowOpen: true));
    }

    [Fact]
    public void MappedSchema_UsesRelationalColumnNames()
    {
        using var db = CreateModelContext();
        var mapped = DatabaseSchemaChecker.ReadMappedSchema(db.Model);
        var address = Assert.Single(mapped, table => table.Name.Equals("Address", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(address.Columns, column => column.Equals("Address", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(address.Columns, column => column.Equals("AddressText", StringComparison.OrdinalIgnoreCase));
        var sacrifice = Assert.Single(mapped, table => table.Name.Equals("SacrificeRecord", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(sacrifice.Columns, column => column.Equals("RelatedPersonID", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MappedNames_AreCreatedByFreshInstallAndUpgradeScripts()
    {
        using var db = CreateModelContext();
        var mapped = DatabaseSchemaChecker.ReadMappedSchema(db.Model);
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        var upgrade = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "DB", "DbUpgrade.sql")).Replace("''", "'", StringComparison.Ordinal);
        var fresh = ParseScriptSchema(script);
        // DbUpgrade.sql upgrades an existing catalog; original tables stay in place.
        var upgraded = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (table, columns) in SqlUpgradeAndCompensationRegressionTests.OriginalCreateColumns)
            upgraded[table] = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);
        foreach (var (table, columns) in ParseScriptSchema(upgrade))
        {
            if (!upgraded.TryGetValue(table, out var have))
            {
                have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                upgraded[table] = have;
            }
            have.UnionWith(columns);
        }

        AssertCovered(mapped, fresh, "DbScript.sql");
        AssertCovered(mapped, upgraded, "DbUpgrade.sql");
        Assert.Contains("CONSTRAINT [DF_AssessmentEvidence_ContentVersion]", script, StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT [CK_AssessmentEvidence_ContentVersion]", script, StringComparison.Ordinal);
    }

    [Fact]
    public void ProbeSql_QuotesModelNames()
    {
        var sql = DatabaseSchemaChecker.BuildProbeSql("dbo", "Assessment]Attempt", "Col]umn");
        Assert.Equal("SELECT TOP (0) [Col]]umn] FROM [dbo].[Assessment]]Attempt]", sql);
        Assert.StartsWith("SELECT TOP (0)", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPDATE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ALTER", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExpectedListAndCompare_Cost_IsMeasured()
    {
        using var db = CreateModelContext();
        _ = db.Model;
        var expectedWatch = Stopwatch.StartNew();
        var expected = DatabaseSchemaChecker.ReadMappedSchema(db.Model);
        expectedWatch.Stop();
        var catalog = expected.SelectMany(table => table.Columns.Select(column =>
            new DatabaseCatalogColumn(table.Schema, table.Name, column))).ToList();
        var compareWatch = Stopwatch.StartNew();
        var suspects = DatabaseSchemaChecker.FindSuspects(expected, catalog);
        compareWatch.Stop();
        Assert.Empty(suspects);
        Assert.True(expected.Count > 0);
        Console.WriteLine("expectedMs=" + expectedWatch.Elapsed.TotalMilliseconds.ToString("0.###"));
        Console.WriteLine("compareMs=" + compareWatch.Elapsed.TotalMilliseconds.ToString("0.###"));
        Console.WriteLine("tables=" + expected.Count + " columns=" + catalog.Count);
    }

    [Fact]
    public void AppAndLogin_WireTheSchemaCheck()
    {
        var app = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "App.xaml.cs"));
        var login = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "LoginWindow.xaml.cs"));
        Assert.Contains("DatabaseSchemaCheckHost.Start(_dbContextFactory, _logger);", app, StringComparison.Ordinal);
        Assert.Contains("await AssessmentCatalogBootstrap.RunAsync(factory);", app, StringComparison.Ordinal);
        Assert.Contains("DatabaseSchemaLogin.IsOutdatedAsync()", login, StringComparison.Ordinal);
        Assert.Contains("اتصال به پایگاه برقرار نشد. اسکریپت ارتقای HR/DB/DbUpgrade.sql را اجرا کنید.", login, StringComparison.Ordinal);
        var submit = login.IndexOf("SubmitButton_Click", StringComparison.Ordinal);
        var wait = login.IndexOf("TryCloseIfOutdatedAsync", submit, StringComparison.Ordinal);
        var create = login.IndexOf("CreateInitialAdminAsync", StringComparison.Ordinal);
        var loginCall = login.IndexOf("LoginAsync", StringComparison.Ordinal);
        Assert.True(wait > submit && wait < create && wait < loginCall);
    }

    private static IReadOnlyList<MappedSchemaTable> SampleSchema()
        =>
        [
            new MappedSchemaTable("dbo", "AssessmentAttempt", false, ["AttemptId", "ResponseDisposition"]),
            new MappedSchemaTable("dbo", "AssessmentEvidence", false, ["EvidenceId", "ContentVersion"]),
            new MappedSchemaTable("dbo", "EmployeeSupplement", false, ["EmployeeSupplementId", "MatrixManagerEmployeeId"]),
            new MappedSchemaTable("dbo", "EvaluationCycle", false, ["Id", "LifecycleStatus"]),
            new MappedSchemaTable("dbo", "AssessmentAppeal", false, ["AppealId", "DeadlineAt"])
        ];

    private static PersonnelDbContext CreateModelContext()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(
                "Server=127.0.0.1,1;Database=HR_Schema_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1;Pooling=false",
                sql => sql.UseHierarchyId())
            .Options;
        return new PersonnelDbContext(options);
    }

    private static void AssertCovered(
        IReadOnlyList<MappedSchemaTable> mapped,
        Dictionary<string, HashSet<string>> script,
        string scriptName)
    {
        var missing = new List<string>();
        foreach (var table in mapped)
        {
            if (!script.TryGetValue(table.Name, out var columns))
            {
                missing.Add(scriptName + " missing table " + table.QualifiedName);
                continue;
            }

            foreach (var column in table.Columns)
            {
                if (!columns.Contains(column))
                    missing.Add(scriptName + " missing " + table.Name + "." + column);
            }
        }

        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    private static Dictionary<string, HashSet<string>> ParseScriptSchema(string sql)
    {
        var tables = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var pattern = new Regex(@"CREATE TABLE \[dbo\]\.\[(?<table>[^\]]+)\]\s*\(", RegexOptions.IgnoreCase);
        foreach (Match match in pattern.Matches(sql))
        {
            var table = match.Groups["table"].Value;
            var start = match.Index + match.Length;
            var depth = 1;
            var i = start;
            while (i < sql.Length && depth > 0)
            {
                if (sql[i] == '(') depth++;
                else if (sql[i] == ')') depth--;
                i++;
            }

            var body = sql[start..(i - 1)];
            if (!tables.TryGetValue(table, out var cols))
            {
                cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                tables[table] = cols;
            }

            foreach (var raw in body.Split('\n'))
            {
                var line = raw.Trim().TrimEnd(',');
                if (line.Length == 0 || line.StartsWith("CONSTRAINT", StringComparison.OrdinalIgnoreCase))
                    continue;
                var column = Regex.Match(line, @"^\[(?<column>[^\]]+)\]\s+(\[|AS\b)", RegexOptions.IgnoreCase);
                if (column.Success)
                    cols.Add(column.Groups["column"].Value);
            }
        }

        foreach (var added in ParseAddedColumns(sql))
        {
            if (!tables.TryGetValue(added.Table, out var cols))
            {
                cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                tables[added.Table] = cols;
            }
            cols.Add(added.Column);
        }

        return tables;
    }

    private static List<(string Table, string Column)> ParseAddedColumns(string sql)
    {
        var added = new List<(string Table, string Column)>();
        foreach (Match match in Regex.Matches(sql, @"COL_LENGTH\(N'dbo\.(?<table>[^']+)', N'(?<column>[^']+)'\)", RegexOptions.IgnoreCase))
            added.Add((match.Groups["table"].Value, match.Groups["column"].Value));
        foreach (Match match in Regex.Matches(sql, @"ALTER TABLE \[dbo\]\.\[(?<table>[^\]]+)\]\s+ADD \[(?<column>[^\]]+)\]", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            added.Add((match.Groups["table"].Value, match.Groups["column"].Value));
        return added;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx was not found.");
    }

    private sealed class FakeSchemaReader : IDatabaseSchemaReader
    {
        private readonly List<DatabaseCatalogColumn> _rows = new();
        public Dictionary<string, int> ProbeErrors { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Exception? CatalogError { get; set; }
        public TimeSpan Delay { get; set; }
        public int CatalogReads { get; private set; }
        public int ProbeCount { get; private set; }

        public static FakeSchemaReader FromExpected(IReadOnlyList<MappedSchemaTable> expected, bool upper = false)
        {
            var reader = new FakeSchemaReader();
            foreach (var table in expected)
            {
                foreach (var column in table.Columns)
                    reader.Add(table.Schema, table.Name, column, upper);
            }
            return reader;
        }

        public void Add(string schema, string table, string column, bool upper = false)
        {
            if (upper)
            {
                schema = schema.ToUpperInvariant();
                table = table.ToUpperInvariant();
                column = column.ToUpperInvariant();
            }
            _rows.Add(new DatabaseCatalogColumn(schema, table, column));
        }

        public void RemoveTable(string schema, string table)
            => _rows.RemoveAll(row =>
                row.Schema.Equals(schema, StringComparison.OrdinalIgnoreCase)
                && row.Table.Equals(table, StringComparison.OrdinalIgnoreCase));

        public void RemoveColumn(string schema, string table, string column)
            => _rows.RemoveAll(row =>
                row.Schema.Equals(schema, StringComparison.OrdinalIgnoreCase)
                && row.Table.Equals(table, StringComparison.OrdinalIgnoreCase)
                && row.Column.Equals(column, StringComparison.OrdinalIgnoreCase));

        public async Task<IReadOnlyList<DatabaseCatalogColumn>> ReadCatalogAsync(CancellationToken cancellationToken)
        {
            CatalogReads++;
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, cancellationToken);
            if (CatalogError != null)
                throw CatalogError;
            return _rows.ToArray();
        }

        public Task<int?> ProbeAsync(string sql, CancellationToken cancellationToken)
        {
            ProbeCount++;
            var from = Regex.Match(sql, @"FROM \[([^\]]+)\]\.\[([^\]]+)\]", RegexOptions.IgnoreCase);
            var column = Regex.Match(sql, @"SELECT TOP \(0\) \[([^\]]+)\]", RegexOptions.IgnoreCase);
            Assert.True(from.Success, sql);
            var tableKey = from.Groups[1].Value + "." + from.Groups[2].Value;
            if (ProbeErrors.TryGetValue(tableKey, out var tableError))
                return Task.FromResult<int?>(tableError);
            if (column.Success)
            {
                var columnKey = tableKey + "." + column.Groups[1].Value;
                if (ProbeErrors.TryGetValue(columnKey, out var columnError))
                    return Task.FromResult<int?>(columnError);
            }

            return Task.FromResult<int?>(null);
        }
    }

    private sealed class RecordingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }

    private sealed class RecordingLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
    }
}

internal static class LoginSchemaSubmission
{
    public const string ConnectionFailureMessage =
        "اتصال به پایگاه برقرار نشد. اسکریپت ارتقای HR/DB/DbUpgrade.sql را اجرا کنید.";

    public static async Task<bool> SubmitAsync(Action write, TimeSpan? timeout = null)
    {
        if (await DatabaseSchemaLogin.IsOutdatedAsync(timeout))
            return false;
        write();
        return true;
    }

    public static async Task<(bool Outdated, bool DisableSubmit, string Message)> ResolvePrepareFailureAsync()
    {
        if (await DatabaseSchemaLogin.IsOutdatedAsync())
            return (true, true, DatabaseSchemaLogin.OutdatedDatabaseMessage);
        return (false, true, ConnectionFailureMessage);
    }
}
