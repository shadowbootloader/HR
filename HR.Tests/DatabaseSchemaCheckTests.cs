using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Text.RegularExpressions;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Data;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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
        var ui = AttachLogin();
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        reader.HoldCatalog = NewHold();
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));

        var writes = 0;
        DatabaseSchemaLogin.BeginSubmit();
        var submitted = DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.Equal(0, writes);
        reader.HoldCatalog.TrySetResult();
        var gate = await submitted;
        DatabaseSchemaLogin.EndSubmit();
        if (!gate.BlockSignIn)
            writes++;
        Assert.True(gate.BlockSignIn);
        Assert.Equal(0, writes);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task SubmissionWait_IsBounded_AndThenContinues()
    {
        AttachLogin();
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { HoldCatalog = NewHold() };
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        var started = Stopwatch.StartNew();
        var writes = 0;
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync(TimeSpan.FromMilliseconds(80));
        started.Stop();
        if (!gate.BlockSignIn)
            writes++;
        Assert.False(gate.BlockSignIn);
        Assert.Equal(1, writes);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(2), "wait was not bounded: " + started.Elapsed);
        reader.HoldCatalog.TrySetResult();
    }

    [Fact]
    public async Task PrepareFailure_ConnectionMessage_IsKept_WhenCheckIsNotOutdated()
    {
        AttachLogin();
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { CatalogError = new InvalidOperationException("down") };
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        var decision = await DatabaseSchemaLogin.HandlePrepareFailureAsync();
        Assert.Equal(DatabaseSchemaLogin.ConnectionFailureMessage, decision.Message);
        Assert.False(decision.BlockSignIn);
    }

    [Fact]
    public async Task PrepareFailure_OutdatedWins_OverConnectionMessage()
    {
        var ui = AttachLogin();
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveColumn("dbo", "EmployeeSupplement", "MatrixManagerEmployeeId");
        reader.ProbeErrors["dbo.EmployeeSupplement.MatrixManagerEmployeeId"] = 207;
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        var decision = await DatabaseSchemaLogin.HandlePrepareFailureAsync();
        Assert.True(decision.BlockSignIn);
        Assert.Equal(DatabaseSchemaLogin.OutdatedDatabaseMessage, decision.Message);
        Assert.DoesNotContain("اتصال به پایگاه برقرار نشد", decision.Message, StringComparison.Ordinal);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task ClosedWindow_DoesNotClaimASecondMessage()
    {
        var ui = AttachLogin();
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));

        var first = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        var second = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(first.BlockSignIn);
        Assert.True(second.BlockSignIn);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task TwoCallersInSameLoginSession_ShowOnceAndCloseOnce()
    {
        var ui = AttachLogin();
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));

        var first = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        var second = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(first.BlockSignIn);
        Assert.True(second.BlockSignIn);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task FirstCallerMessageThrows_SecondCallerStillClosesOnce()
    {
        var ui = AttachLogin();
        ui.ShowError = new InvalidOperationException("message failed");
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));

        var first = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(first.BlockSignIn);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);

        ui.ShowError = null;
        var second = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(second.BlockSignIn);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task FirstCloseThrows_LaterCallerCloses()
    {
        var ui = AttachLogin();
        ui.CloseFailuresRemaining = 1;
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));

        var first = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(first.BlockSignIn);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);

        var second = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(second.BlockSignIn);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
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
        Assert.Contains("DatabaseSchemaLogin.StartWatching", app, StringComparison.Ordinal);
        Assert.Contains("FindMessageOwner", app, StringComparison.Ordinal);
        Assert.Contains("window.IsActive", app, StringComparison.Ordinal);
        Assert.Contains("window.IsLoaded && window.IsVisible", app, StringComparison.Ordinal);
        Assert.Contains("DatabaseSchemaLogin.HandleSubmitGateAsync()", login, StringComparison.Ordinal);
        Assert.Contains("DatabaseSchemaLogin.HandlePrepareFailureAsync()", login, StringComparison.Ordinal);
        Assert.Contains("decision.Message", login, StringComparison.Ordinal);
        Assert.Contains("HR/DB/DbUpgrade.sql", DatabaseSchemaLogin.ConnectionFailureMessage, StringComparison.Ordinal);
        var submit = login.IndexOf("SubmitButton_Click", StringComparison.Ordinal);
        var wait = login.IndexOf("HandleSubmitGateAsync", submit, StringComparison.Ordinal);
        var create = login.IndexOf("CreateInitialAdminAsync", StringComparison.Ordinal);
        var loginCall = login.IndexOf("LoginAsync", StringComparison.Ordinal);
        Assert.True(wait > submit && wait < create && wait < loginCall);
    }

    [Fact]
    public async Task LateResult_AtLoginWindow_ShowsMessageAndCloses()
    {
        var ui = AttachLogin();
        var reader = StartBlockedOutdated();
        DatabaseSchemaLogin.StartWatching(ui);
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync(TimeSpan.Zero);
        Assert.False(gate.BlockSignIn);
        reader.HoldCatalog!.TrySetResult();
        await ui.WaitForCloseAsync();
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
        Assert.Equal(DatabaseSchemaLogin.OutdatedDatabaseMessage, ui.LastMessage);
    }

    [Fact]
    public async Task LateResult_AfterSignIn_ShowsMessage_AndDoesNotClose()
    {
        var ui = AttachLogin();
        var reader = StartBlockedOutdated();
        DatabaseSchemaLogin.StartWatching(ui);
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync(TimeSpan.Zero);
        Assert.False(gate.BlockSignIn);
        DatabaseSchemaLogin.NotifySignedIn();
        reader.HoldCatalog!.TrySetResult();
        await DatabaseSchemaCheckHost.WaitForCompletionAsync();
        Assert.Equal(0, ui.ShowCount);
        DatabaseSchemaLogin.NotifyMainWindowShown();
        await ui.WaitForShowAsync();
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);
    }

    [Fact]
    public async Task LateResult_DuringSave_WaitsUntilSaveEnds_IncludingFailure()
    {
        var ui = AttachSignedIn();
        var reader = StartBlockedOutdated();
        DatabaseSchemaLogin.StartWatching(ui);
        var save = DatabaseSaveActivity.Enter();
        reader.HoldCatalog!.TrySetResult();
        await DatabaseSchemaCheckHost.WaitForCompletionAsync();
        Assert.Equal(0, ui.ShowCount);
        save.Dispose();
        await ui.WaitForShowAsync();
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);

        DatabaseSchemaCheckHost.ResetForTests();
        EncryptedAudit.Current = _audit;
        ui = AttachSignedIn();
        reader = StartBlockedOutdated();
        DatabaseSchemaLogin.StartWatching(ui);
        save = DatabaseSaveActivity.Enter();
        reader.HoldCatalog!.TrySetResult();
        await DatabaseSchemaCheckHost.WaitForCompletionAsync();
        Assert.Equal(0, ui.ShowCount);
        try
        {
            throw new InvalidOperationException("save failed");
        }
        catch (InvalidOperationException)
        {
        }
        finally
        {
            save.Dispose();
        }

        await ui.WaitForShowAsync();
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);
    }

    [Fact]
    public async Task LateResult_DuringSuccessfulSubmit_WaitsThenShowsWithoutClosing()
    {
        var ui = AttachLogin();
        var reader = StartBlockedOutdated();
        DatabaseSchemaLogin.StartWatching(ui);
        DatabaseSchemaLogin.BeginSubmit();
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync(TimeSpan.Zero);
        Assert.False(gate.BlockSignIn);
        reader.HoldCatalog!.TrySetResult();
        await DatabaseSchemaCheckHost.WaitForCompletionAsync();
        Assert.Equal(0, ui.ShowCount);
        DatabaseSchemaLogin.NotifySignedIn();
        DatabaseSchemaLogin.NotifyMainWindowShown();
        DatabaseSchemaLogin.EndSubmit();
        await ui.WaitForShowAsync();
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);
    }

    [Fact]
    public async Task LateResult_DuringFailedSubmit_WaitsThenShowsAndCloses()
    {
        var ui = AttachLogin();
        var reader = StartBlockedOutdated();
        DatabaseSchemaLogin.StartWatching(ui);
        DatabaseSchemaLogin.BeginSubmit();
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync(TimeSpan.Zero);
        Assert.False(gate.BlockSignIn);
        reader.HoldCatalog!.TrySetResult();
        await DatabaseSchemaCheckHost.WaitForCompletionAsync();
        Assert.Equal(0, ui.ShowCount);
        DatabaseSchemaLogin.EndSubmit();
        await ui.WaitForCloseAsync();
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task TwoCallersRacing_ShowOnlyOneMessage()
    {
        var ui = AttachLogin();
        ui.HoldShow = NewHold();
        var reader = StartBlockedOutdated();
        DatabaseSchemaLogin.StartWatching(ui);
        var submit = DatabaseSchemaLogin.HandleSubmitGateAsync();
        reader.HoldCatalog!.TrySetResult();
        await ui.WaitForShowAsync();
        ui.HoldShow.TrySetResult();
        var gate = await submit;
        await ui.WaitForCloseAsync();
        Assert.True(gate.BlockSignIn);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task LaterLoginWindow_AfterLogout_ShowsMessageAndCloses()
    {
        var ui = AttachLogin();
        var reader = StartBlockedOutdated();
        DatabaseSchemaLogin.StartWatching(ui);
        DatabaseSchemaLogin.NotifySignedIn();
        DatabaseSchemaLogin.NotifyMainWindowShown();
        reader.HoldCatalog!.TrySetResult();
        await ui.WaitForShowAsync();
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);

        DatabaseSchemaLogin.NotifyLoginShown();
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(gate.BlockSignIn);
        Assert.Equal(2, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task LateUpToDate_ShowsNothing()
    {
        var ui = AttachLogin();
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.HoldCatalog = NewHold();
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        DatabaseSchemaLogin.StartWatching(ui);
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync(TimeSpan.Zero);
        Assert.False(gate.BlockSignIn);
        reader.HoldCatalog.TrySetResult();
        await DatabaseSchemaCheckHost.WaitForCompletionAsync();
        Assert.NotNull(DatabaseSchemaLogin.WatchTask);
        await DatabaseSchemaLogin.WatchTask!;
        Assert.Equal(0, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);
    }

    [Fact]
    public async Task LateCouldNotCheck_ShowsNothing()
    {
        var ui = AttachLogin();
        var expected = SampleSchema();
        var reader = new FakeSchemaReader
        {
            CatalogError = new InvalidOperationException("down"),
            HoldCatalog = NewHold()
        };
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        DatabaseSchemaLogin.StartWatching(ui);
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync(TimeSpan.Zero);
        Assert.False(gate.BlockSignIn);
        reader.HoldCatalog.TrySetResult();
        await DatabaseSchemaCheckHost.WaitForCompletionAsync();
        Assert.NotNull(DatabaseSchemaLogin.WatchTask);
        await DatabaseSchemaLogin.WatchTask!;
        Assert.Equal(0, ui.ShowCount);
        Assert.Equal(0, ui.CloseCount);
    }

    [Fact]
    public async Task EmptyDatabase_IsEmpty_WhenCatalogHasNoUserObjectsAndCoreTablesReturn208()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { ProbeDefault = 208, CanObserveCatalog = true };
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Empty, result.Status);
        Assert.False(result.EmptinessUnknown);
        Assert.Equal(DatabaseSchemaLogin.EmptyDatabaseMessage, DatabaseSchemaLogin.MessageFor(result));
        Assert.Contains("HR/DB/DbScript.sql", DatabaseSchemaLogin.EmptyDatabaseMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("DbUpgrade.sql", DatabaseSchemaLogin.EmptyDatabaseMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MetadataNotReadable_UsesUnknownEmptyMessage()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { ProbeDefault = 208, CanObserveCatalog = false };
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.True(result.EmptinessUnknown);
        Assert.True(DatabaseSchemaLogin.BlocksSignIn(result));
        Assert.Equal(DatabaseSchemaLogin.UnknownEmptyDatabaseMessage, DatabaseSchemaLogin.MessageFor(result));
        Assert.Contains("HR/DB/DbUpgrade.sql", DatabaseSchemaLogin.UnknownEmptyDatabaseMessage, StringComparison.Ordinal);
        Assert.Contains("HR/DB/DbScript.sql", DatabaseSchemaLogin.UnknownEmptyDatabaseMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyCheckTimeout_UsesUnknownEmptyMessage()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader
        {
            ProbeDefault = 208,
            HoldEmptyConfirm = NewHold()
        };
        var result = await new DatabaseSchemaChecker(expected, reader)
            .CheckAsync(timeout: TimeSpan.FromMilliseconds(250));
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.True(result.EmptinessUnknown);
        Assert.True(DatabaseSchemaLogin.BlocksSignIn(result));
        Assert.Equal(DatabaseSchemaLogin.UnknownEmptyDatabaseMessage, DatabaseSchemaLogin.MessageFor(result));
        Assert.NotEqual(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
        Assert.NotEqual(DatabaseSchemaCheckStatus.Empty, result.Status);
    }

    [Fact]
    public async Task RestrictedCatalogue_IsNotReportedEmpty()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { ProbeDefault = 229, CanObserveCatalog = false };
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.NotEqual(DatabaseSchemaCheckStatus.Empty, result.Status);
        Assert.Equal(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
    }

    [Fact]
    public async Task RestrictedCatalogue_WithHidden208_FallsBackToBehind_WhenCatalogCannotBeObserved()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { ProbeDefault = 208, CanObserveCatalog = false };
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.NotEqual(DatabaseSchemaCheckStatus.Empty, result.Status);
    }

    [Fact]
    public async Task ForeignTablesOnly_StayBehind()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { ProbeDefault = 208 };
        reader.Add("dbo", "OtherApp", "Id");
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.False(result.EmptinessUnknown);
        Assert.Equal(DatabaseSchemaLogin.OutdatedDatabaseMessage, DatabaseSchemaLogin.MessageFor(result));
    }

    [Fact]
    public async Task PartlyMissingHrTables_StayBehind()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.False(result.EmptinessUnknown);
        Assert.Equal(DatabaseSchemaLogin.OutdatedDatabaseMessage, DatabaseSchemaLogin.MessageFor(result));
    }

    [Fact]
    public async Task SomeCoreTablesPresent_StayBehind()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { ProbeDefault = 208 };
        reader.PresentProbeTables.Add("dbo.Employee");
        var result = await new DatabaseSchemaChecker(expected, reader).CheckAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.False(result.EmptinessUnknown);
        Assert.Equal(DatabaseSchemaLogin.OutdatedDatabaseMessage, DatabaseSchemaLogin.MessageFor(result));
    }

    [Fact]
    public async Task EmptyCheckTimeout_FallsBackToBehind()
    {
        var expected = SampleSchema();
        var reader = new FakeSchemaReader
        {
            ProbeDefault = 208,
            HoldEmptyConfirm = NewHold()
        };
        var result = await new DatabaseSchemaChecker(expected, reader)
            .CheckAsync(timeout: TimeSpan.FromMilliseconds(250));
        Assert.Equal(DatabaseSchemaCheckStatus.Outdated, result.Status);
        Assert.NotEqual(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
        Assert.NotEqual(DatabaseSchemaCheckStatus.Empty, result.Status);
    }

    [Fact]
    public async Task EmptyDatabase_BlocksSignIn_LikeBehind()
    {
        var ui = AttachLogin();
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { ProbeDefault = 208 };
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(gate.BlockSignIn);
        Assert.Equal(DatabaseSchemaLogin.EmptyDatabaseMessage, gate.Message);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
    }

    [Fact]
    public async Task UnknownEmptyDatabase_BlocksSignIn_LikeBehind()
    {
        var ui = AttachLogin();
        var expected = SampleSchema();
        var reader = new FakeSchemaReader { ProbeDefault = 208, CanObserveCatalog = false };
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync();
        Assert.True(gate.BlockSignIn);
        Assert.Equal(DatabaseSchemaLogin.UnknownEmptyDatabaseMessage, gate.Message);
        Assert.Equal(1, ui.ShowCount);
        Assert.Equal(1, ui.CloseCount);
        Assert.Equal(DatabaseSchemaLogin.UnknownEmptyDatabaseMessage, ui.LastMessage);
    }

    [Fact]
    public async Task SetupFailure_IsLoggedOnce_WhenWaiterIsPresent()
    {
        DatabaseSchemaCheckHost.Start(new ThrowingDbContextFactory());
        var result = await DatabaseSchemaCheckHost.WaitAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
        Assert.Equal(1, SetupFailureLogs());
        Assert.DoesNotContain(_audit.Entries, entry =>
            (entry.Message ?? "").Contains("Password", StringComparison.OrdinalIgnoreCase)
            || (entry.Message ?? "").Contains("Database=Personnel", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SetupFailure_IsLoggedOnce_WhenNobodyIsWaiting()
    {
        DatabaseSchemaCheckHost.Start(new ThrowingDbContextFactory());
        var running = DatabaseSchemaCheckHost.RunningTask;
        Assert.NotNull(running);
        var result = await running!;
        Assert.Equal(DatabaseSchemaCheckStatus.CouldNotCheck, result.Status);
        Assert.Equal(1, SetupFailureLogs());
        var waited = await DatabaseSchemaCheckHost.WaitAsync();
        Assert.Equal(DatabaseSchemaCheckStatus.CouldNotCheck, waited.Status);
        Assert.Equal(1, SetupFailureLogs());
    }

    [Fact]
    public async Task Sqlite_TransactionDisposedWithoutCommit_ClearsBusy()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open(DatabaseSaveActivityInterceptor.Instance);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
        }

        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task DisposedTransaction_WithLiveConnection_ClearsBusy_OnTransactionDisposed()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var wrapper = new PreserveConnectionInterceptor();
        await using var db = OpenWithSaveActivity(store, wrapper);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            Assert.True(DatabaseSaveActivity.IsBusy);
            Assert.NotNull(wrapper.Last);
            Assert.NotNull(wrapper.Last!.Connection);
        }

        Assert.NotNull(wrapper.Last);
        Assert.NotNull(wrapper.Last!.Connection);
        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task Sqlite_TransactionDisposedEvent_ClearsBusy_WithAppRegistration()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = OpenWithSaveActivity(store);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            Assert.True(DatabaseSaveActivity.IsBusy);
        }

        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task Sqlite_FailedMultiRowSave_ClearsBusy()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open(DatabaseSaveActivityInterceptor.Instance);
        db.AppUsers.Add(NewUser("same-user"));
        db.AppUsers.Add(NewUser("same-user"));
        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task Sqlite_FailedSaveInsideExplicitTransaction_ThenDispose_ClearsBusy()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open(DatabaseSaveActivityInterceptor.Instance);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.AppUsers.Add(NewUser("dup-user"));
            db.AppUsers.Add(NewUser("dup-user"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        }

        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task Sqlite_Commit_ClearsBusy()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open(DatabaseSaveActivityInterceptor.Instance);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.AppUsers.Add(NewUser("commit-user"));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task Sqlite_ExplicitRollback_ClearsBusy()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open(DatabaseSaveActivityInterceptor.Instance);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.AppUsers.Add(NewUser("rollback-user"));
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task Sqlite_OverlappingTransactions_StayBusyUntilBothEnd()
    {
        await using var firstStore = await SqlitePersonnelStore.CreateAsync();
        await using var secondStore = await SqlitePersonnelStore.CreateAsync();
        await using var first = firstStore.Open(DatabaseSaveActivityInterceptor.Instance);
        await using var second = secondStore.Open(DatabaseSaveActivityInterceptor.Instance);
        await using var firstTx = await first.Database.BeginTransactionAsync();
        await using var secondTx = await second.Database.BeginTransactionAsync();
        Assert.True(DatabaseSaveActivity.IsBusy);

        await firstTx.DisposeAsync();
        Assert.True(DatabaseSaveActivity.IsBusy);

        await secondTx.CommitAsync();
        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task Sqlite_WaitUntilIdle_CompletesAfterDisposeWithoutCommit()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open(DatabaseSaveActivityInterceptor.Instance);
        var transaction = await db.Database.BeginTransactionAsync();
        Assert.True(DatabaseSaveActivity.IsBusy);

        var wait = DatabaseSaveActivity.WaitUntilIdleAsync();
        await transaction.DisposeAsync();
        await wait.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    [Fact]
    public async Task Sqlite_WaitStartedDuringSaveInsideTransaction_CompletesAfterDispose()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open(DatabaseSaveActivityInterceptor.Instance);
        Task wait;
        await using (var t = await db.Database.BeginTransactionAsync())
        {
            using (DatabaseSaveActivity.Enter())
                wait = DatabaseSaveActivity.WaitUntilIdleAsync();
        }

        Assert.False(DatabaseSaveActivity.IsBusy);
        await wait.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Sqlite_WaitStartedDuringFailedSaveInsideTransaction_CompletesAfterDispose()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open(DatabaseSaveActivityInterceptor.Instance);
        Task wait;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.AppUsers.Add(NewUser("wait-dup"));
            db.AppUsers.Add(NewUser("wait-dup"));
            wait = DatabaseSaveActivity.WaitUntilIdleAsync();
            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        }

        Assert.False(DatabaseSaveActivity.IsBusy);
        await wait.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task SubmitStartingAfterWatcherReadyCheck_DoesNotDeadlock_AndShowsOnce()
    {
        var ui = AttachLogin();
        var reader = StartBlockedOutdated();
        var submitStarted = new TaskCompletionSource<Task<DatabaseSchemaLoginDecision>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        DatabaseSchemaLogin.AfterWatcherReadyForTests = () =>
        {
            DatabaseSchemaLogin.BeginSubmit();
            submitStarted.TrySetResult(DatabaseSchemaLogin.HandleSubmitGateAsync());
            return Task.CompletedTask;
        };
        DatabaseSchemaLogin.StartWatching(ui);
        reader.HoldCatalog!.TrySetResult();

        var submit = await submitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var gate = await submit.WaitAsync(TimeSpan.FromSeconds(5));
        DatabaseSchemaLogin.EndSubmit();
        Assert.NotNull(DatabaseSchemaLogin.WatchTask);
        await DatabaseSchemaLogin.WatchTask!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(gate.BlockSignIn);
        Assert.Equal(1, ui.ShowCount);
        Assert.True(ui.CloseCount >= 1);
    }

    [Fact]
    public async Task SaveInterceptor_ReleasesCount_OnSuccessFailureAndCancel()
    {
        var interceptor = DatabaseSaveActivityInterceptor.Instance;
        interceptor.SavingChanges(null!, default);
        Assert.True(DatabaseSaveActivity.IsBusy);
        interceptor.SavedChanges(null!, 1);
        Assert.False(DatabaseSaveActivity.IsBusy);

        interceptor.SavingChanges(null!, default);
        interceptor.SaveChangesFailed(null!);
        Assert.False(DatabaseSaveActivity.IsBusy);

        interceptor.SavingChanges(null!, default);
        interceptor.SaveChangesCanceled(null!);
        Assert.False(DatabaseSaveActivity.IsBusy);

        await interceptor.SavingChangesAsync(null!, default);
        Assert.True(DatabaseSaveActivity.IsBusy);
        await interceptor.SaveChangesFailedAsync(null!, CancellationToken.None);
        Assert.False(DatabaseSaveActivity.IsBusy);
    }

    private static AppUser NewUser(string username)
        => new()
        {
            AppUserId = Guid.NewGuid(),
            Username = username,
            DisplayName = username,
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        };

    private FakeUi AttachLogin()
    {
        var ui = new FakeUi();
        DatabaseSchemaLogin.AttachUi(ui);
        DatabaseSchemaLogin.NotifyLoginShown();
        return ui;
    }

    private FakeUi AttachSignedIn()
    {
        var ui = AttachLogin();
        DatabaseSchemaLogin.NotifySignedIn();
        DatabaseSchemaLogin.NotifyMainWindowShown();
        return ui;
    }

    private static FakeSchemaReader StartBlockedOutdated()
    {
        var expected = SampleSchema();
        var reader = FakeSchemaReader.FromExpected(expected);
        reader.RemoveTable("dbo", "AssessmentAttempt");
        reader.ProbeErrors["dbo.AssessmentAttempt"] = 208;
        reader.HoldCatalog = NewHold();
        DatabaseSchemaCheckHost.Start(new DatabaseSchemaChecker(expected, reader));
        return reader;
    }

    private static TaskCompletionSource NewHold()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int SetupFailureLogs()
        => _audit.Entries.Count(entry =>
            entry.Category == "HR.Database"
            && entry.Operation == "SchemaCheck"
            && entry.Outcome == "CouldNotCheck"
            && (entry.Message ?? "").Contains("setup failed", StringComparison.Ordinal));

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

    [Fact]
    public void DisposableSqlCatalog_ConvertsPersonnelDbIdToInt()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Tests", "DisposableSqlCatalog.cs"));
        Assert.Contains("CONVERT(int, DB_ID(@productionName))", source, StringComparison.Ordinal);
        Assert.Contains("reader.GetInt32(4)", source, StringComparison.Ordinal);
        Assert.Contains("SQL instance contains a Personnel catalog", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetInt16(4)", source, StringComparison.Ordinal);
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
        public TaskCompletionSource? HoldCatalog { get; set; }
        public TaskCompletionSource? HoldEmptyConfirm { get; set; }
        public int? ProbeDefault { get; set; }
        public bool CanObserveCatalog { get; set; } = true;
        public bool? HasUserObjects { get; set; }
        public HashSet<string> PresentProbeTables { get; } = new(StringComparer.OrdinalIgnoreCase);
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
            if (HoldCatalog != null)
                await HoldCatalog.Task.WaitAsync(cancellationToken);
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
            if (PresentProbeTables.Contains(tableKey))
                return Task.FromResult<int?>(null);
            if (ProbeErrors.TryGetValue(tableKey, out var tableError))
                return Task.FromResult<int?>(tableError);
            if (column.Success)
            {
                var columnKey = tableKey + "." + column.Groups[1].Value;
                if (ProbeErrors.TryGetValue(columnKey, out var columnError))
                    return Task.FromResult<int?>(columnError);
            }

            if (ProbeDefault != null)
                return Task.FromResult(ProbeDefault);
            return Task.FromResult<int?>(null);
        }

        public async Task<bool> HasUserTablesOrViewsAsync(CancellationToken cancellationToken)
        {
            if (HoldEmptyConfirm != null)
                await HoldEmptyConfirm.Task.WaitAsync(cancellationToken);
            return HasUserObjects ?? _rows.Count > 0;
        }

        public Task<bool> CanObserveCatalogAsync(CancellationToken cancellationToken)
            => Task.FromResult(CanObserveCatalog);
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

    private sealed class FakeUi : IDatabaseSchemaLoginUi
    {
        private readonly TaskCompletionSource _shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ShowCount { get; private set; }
        public int CloseCount { get; private set; }
        public string? LastMessage { get; private set; }
        public TaskCompletionSource? HoldShow { get; set; }
        public Exception? ShowError { get; set; }
        public int CloseFailuresRemaining { get; set; }

        public async Task ShowMessageAsync(string message)
        {
            ShowCount++;
            LastMessage = message;
            _shown.TrySetResult();
            if (ShowError != null)
                throw ShowError;
            if (HoldShow != null)
                await HoldShow.Task;
        }

        public Task CloseLoginAsync()
        {
            if (CloseFailuresRemaining > 0)
            {
                CloseFailuresRemaining--;
                throw new InvalidOperationException("close failed");
            }

            CloseCount++;
            _closed.TrySetResult();
            return Task.CompletedTask;
        }

        public Task WaitForShowAsync() => _shown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        public Task WaitForCloseAsync() => _closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class ThrowingDbContextFactory : IDbContextFactory<PersonnelDbContext>
    {
        public PersonnelDbContext CreateDbContext()
            => throw new InvalidOperationException("factory failed");

        public Task<PersonnelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("factory failed");
    }

    private static OfflinePersonnelDbContext OpenWithSaveActivity(
        SqlitePersonnelStore store,
        params IInterceptor[] extra)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(store.Connection);
        if (extra.Length > 0)
            builder.AddInterceptors(extra);
        DatabaseSaveActivityOptions.Register(builder);
        return new OfflinePersonnelDbContext(builder.Options);
    }

    private sealed class PreserveConnectionInterceptor : DbTransactionInterceptor
    {
        public DbTransaction? Last { get; private set; }

        public override DbTransaction TransactionStarted(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result)
        {
            Last = new ConnectionPreservingTransaction(result);
            return Last;
        }

        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default)
        {
            Last = new ConnectionPreservingTransaction(result);
            return ValueTask.FromResult(Last);
        }
    }

    private sealed class ConnectionPreservingTransaction : DbTransaction
    {
        private readonly DbTransaction _inner;
        private readonly DbConnection _connection;

        public ConnectionPreservingTransaction(DbTransaction inner)
        {
            _inner = inner;
            _connection = inner.Connection ?? throw new InvalidOperationException("Transaction has no connection.");
        }

        protected override DbConnection DbConnection => _connection;
        public override IsolationLevel IsolationLevel => _inner.IsolationLevel;

        public override void Commit() => _inner.Commit();
        public override void Rollback() => _inner.Rollback();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Dispose();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}

