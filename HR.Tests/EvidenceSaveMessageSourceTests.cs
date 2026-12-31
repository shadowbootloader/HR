namespace HR.Tests;

/// <summary>
/// Every evidence-page save must pass its success message through ReloadAsync
/// so the following reload does not wipe the confirmation. A user-started
/// reload still calls ReloadAsync with no message and clears the status.
/// </summary>
public class EvidenceSaveMessageSourceTests
{
    private static readonly string[] SaveHandlers =
    [
        "ExpireOverdue_Click",
        "AssignSubmit_Click",
        "UpdateAssignmentStatusFromTagAsync",
        "SaveEvidence_Click",
        "LinkCriterion_Click",
        "SaveRequirement_Click",
        "ReviewEvidenceFromTagAsync",
        "SaveBarrier_Click",
        "ResolveBarrier_Click",
        "AddDocLink_Click",
        "SyncEmployeeDocs_Click",
        "RemoveDocumentLink_Click"
    ];

    private static readonly string[] UserReloadCallers =
    [
        "Refresh_Click",
        "ExecFilter_Changed",
        "ExecSearch_TextChanged",
        "ExecStatusPill_Click",
        "EvFilter_SelectionChanged",
        "EvFilter_Changed",
        "EvSearch_TextChanged"
    ];

    [Fact]
    public void SaveHandlers_PassTheSuccessMessageThroughReloadAsync()
    {
        var code = ReadPageCode();
        foreach (var handler in SaveHandlers)
        {
            var body = MethodBody(code, handler);
            Assert.Contains("await ReloadAsync(", body);
            Assert.DoesNotContain("await ReloadAsync();", body);
            Assert.DoesNotContain("StatusText.Text = statusMessage", body);
        }
    }

    [Fact]
    public void SaveHandlers_DoNotSetASuccessMessageBeforeAReloadThatClearsIt()
    {
        var code = ReadPageCode();
        foreach (var handler in SaveHandlers)
        {
            var body = MethodBody(code, handler);
            var reloadAt = body.IndexOf("await ReloadAsync(", StringComparison.Ordinal);
            Assert.True(reloadAt >= 0, handler + " must reload after a successful save.");
            var beforeReload = body[..reloadAt];
            Assert.DoesNotContain("StatusText.Text =", beforeReload);
        }
    }

    [Fact]
    public void ReloadAsync_KeepsASaveMessage_AndClearsOnAUserStartedReload()
    {
        var code = ReadPageCode();
        var reload = ReloadAsyncBodies(code);

        Assert.Contains("string? successMessage", reload);
        Assert.Contains("AssessmentEvidenceReloadStatus.AtStart(successMessage)", reload);
        Assert.Contains("AssessmentEvidenceReloadStatus.AfterLoad(", reload);
        Assert.DoesNotContain("StatusText.Text = string.Empty;", reload);

        foreach (var caller in UserReloadCallers)
        {
            var body = MethodBody(code, caller);
            Assert.Contains("ReloadAsync", body);
            Assert.DoesNotContain("ReloadAsync(\"", body);
        }

        Assert.Contains("await ReloadAsync();", MethodBody(code, "Refresh_Click"));
        Assert.Contains("Schedule(ReloadAsync)", code);
    }

    [Fact]
    public void Refresh_Click_DoesNothingWhileASaveHoldsTheGuard()
    {
        var body = MethodBody(ReadPageCode(), "Refresh_Click");
        var busyCheck = body.IndexOf("if (_reviewGuard.IsBusy) return;", StringComparison.Ordinal);
        var reload = body.IndexOf("await ReloadAsync();", StringComparison.Ordinal);

        Assert.True(busyCheck >= 0, "Refresh_Click must read the save guard and return while a save is running.");
        Assert.True(reload > busyCheck, "Refresh_Click must still reload after the busy check.");
        Assert.DoesNotContain("TryBegin", body);
        Assert.DoesNotContain(".End()", body);
        Assert.DoesNotContain("RefreshButton.IsEnabled", body);
    }

    [Fact]
    public void SyncSuccessMessage_DoesNotNameDocumentLinkService()
    {
        var body = MethodBody(ReadPageCode(), "SyncEmployeeDocs_Click");
        Assert.Contains("همگام‌سازی مستندات انجام شد (", body);
        Assert.Contains("سند فعال).", body);
        Assert.DoesNotContain("DocumentLinkService", body);
        Assert.Contains("await ReloadAsync($\"همگام‌سازی مستندات انجام شد (", body);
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

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private static string ReadPageCode()
        => File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "AssessmentEvidenceExecutionPage.xaml.cs"));

    private static string ReloadAsyncBodies(string code)
    {
        var bodies = EnumerateMethods(code)
            .Where(method => method.Name == "ReloadAsync")
            .Select(method => method.Body)
            .ToList();
        Assert.NotEmpty(bodies);
        return string.Join("\n", bodies);
    }

    private static string MethodBody(string code, string methodName)
    {
        foreach (var method in EnumerateMethods(code))
        {
            if (method.Name == methodName)
                return method.Body;
        }

        throw new InvalidOperationException(methodName + " was not found.");
    }

    private static List<(string Name, string Body)> EnumerateMethods(string code)
    {
        var methods = new List<(string Name, string Body)>();
        var searchFrom = 0;
        while (true)
        {
            var marker = code.IndexOf("private ", searchFrom, StringComparison.Ordinal);
            if (marker < 0)
                break;

            var lineEnd = code.IndexOf('\n', marker);
            if (lineEnd < 0)
                lineEnd = code.Length;
            var header = code[marker..lineEnd];
            var paren = header.IndexOf('(');
            var assign = header.IndexOf('=');
            if (paren < 0 || (assign >= 0 && assign < paren))
            {
                searchFrom = marker + 8;
                continue;
            }

            var nameEnd = paren;
            var nameStart = nameEnd - 1;
            while (nameStart >= 0 && (char.IsLetterOrDigit(header[nameStart]) || header[nameStart] == '_'))
                nameStart--;
            nameStart++;
            if (nameStart >= nameEnd)
            {
                searchFrom = marker + 8;
                continue;
            }

            var name = header[nameStart..nameEnd];
            var brace = code.IndexOf('{', marker);
            var arrow = code.IndexOf("=>", marker, StringComparison.Ordinal);
            if (arrow >= 0 && (brace < 0 || arrow < brace) && arrow < code.IndexOf('\n', lineEnd + 1 < code.Length ? lineEnd + 1 : lineEnd))
            {
                var end = code.IndexOf(';', arrow);
                methods.Add((name, code[marker..(end + 1)]));
                searchFrom = end + 1;
                continue;
            }

            if (brace < 0)
                break;

            var depth = 0;
            var i = brace;
            for (; i < code.Length; i++)
            {
                if (code[i] == '{')
                    depth++;
                else if (code[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        i++;
                        break;
                    }
                }
            }

            methods.Add((name, code[marker..i]));
            searchFrom = i;
        }

        return methods;
    }
}
