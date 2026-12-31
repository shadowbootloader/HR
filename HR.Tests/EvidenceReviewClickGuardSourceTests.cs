namespace HR.Tests;

/// <summary>
/// Verify and reject must ignore a second click while a decision is saving.
/// Other write handlers on the same page share that guard.
/// </summary>
public class EvidenceReviewClickGuardSourceTests
{
    private static readonly string[] WriteHandlers =
    [
        "SaveEvidence_Click",
        "LinkCriterion_Click",
        "SaveRequirement_Click",
        "SaveBarrier_Click",
        "ResolveBarrier_Click",
        "UpdateAssignmentStatusFromTagAsync",
        "AssignSubmit_Click",
        "AddDocLink_Click",
        "RemoveDocumentLink_Click",
        "ExpireOverdue_Click",
        "SyncEmployeeDocs_Click",
        "ReviewEvidenceFromTagAsync"
    ];

    private static readonly string[] WorkspaceWriteMethods =
    [
        "ExpireOverdueAssignmentsAsync",
        "AssignEvaluationAsync",
        "UpdateAssignmentStatusAsync",
        "RecordEvidenceAsync",
        "LinkEvidenceToCriterionAsync",
        "ReplaceEvidenceRequirementsAsync",
        "ReviewEvidenceAsync",
        "RecordBarrierFactorAsync",
        "ResolveBarrierFactorAsync",
        "AddDocumentLinkAsync",
        "SyncEmployeeDocumentsAsync",
        "RemoveDocumentLinkAsync"
    ];

    private static readonly string[] NamedWriteButtons =
    [
        "ExpireOverdueButton",
        "AssignSubmitButton",
        "SaveEvidenceButton",
        "LinkCriterionButton",
        "SaveRequirementButton",
        "SaveBarrierButton",
        "AddDocLinkButton",
        "SyncEmployeeDocsButton"
    ];

    private static readonly string[] RowWriteClicks =
    [
        "MarkAssignmentInProgress_Click",
        "MarkAssignmentAssigned_Click",
        "CancelAssignment_Click",
        "VerifyEvidence_Click",
        "RejectEvidence_Click",
        "ResolveBarrier_Click",
        "RemoveDocumentLink_Click"
    ];

    [Fact]
    public void ReviewHandler_GuardsBeforeTheFirstAwait_AndXamlDisablesTheButtons()
    {
        var root = FindRepoRoot();
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentEvidenceExecutionPage.xaml.cs"));
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentEvidenceExecutionPage.xaml"));

        var start = code.IndexOf("private async Task ReviewEvidenceFromTagAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "ReviewEvidenceFromTagAsync was not found.");
        var next = code.IndexOf("private async void SaveBarrier_Click", start, StringComparison.Ordinal);
        Assert.True(next > start, "Could not bound ReviewEvidenceFromTagAsync.");
        var body = code[start..next];

        var firstAwait = body.IndexOf("await ", StringComparison.Ordinal);
        Assert.True(firstAwait >= 0, "ReviewEvidenceFromTagAsync must still await the save.");
        var beforeAwait = body[..firstAwait];
        Assert.Contains("TryBegin", beforeAwait);
        Assert.Contains("finally", body);
        Assert.Contains(".End()", body);

        Assert.Contains("IsEnabled=\"{Binding ReviewActionsEnabled}\"", xaml);
        Assert.Contains("VerifyEvidence_Click", xaml);
        Assert.Contains("RejectEvidence_Click", xaml);
    }

    [Fact]
    public void WriteHandlers_TakeTheGuardBeforeTheFirstAwait_AndReleaseItInFinally()
    {
        var code = ReadPageCode();
        foreach (var handler in WriteHandlers)
        {
            var body = MethodBody(code, handler);
            var firstAwait = body.IndexOf("await ", StringComparison.Ordinal);
            Assert.True(firstAwait >= 0, handler + " must still await the save.");
            Assert.Contains("TryBegin", body[..firstAwait]);
            var finallyAt = body.IndexOf("finally", StringComparison.Ordinal);
            Assert.True(finallyAt >= 0, handler + " must release the guard in finally.");
            Assert.Contains(".End()", body[finallyAt..]);
        }
    }

    [Fact]
    public void WriteButtons_AreCoveredByTheBusyState_AndReadActionsStayUsable()
    {
        var root = FindRepoRoot();
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentEvidenceExecutionPage.xaml.cs"));
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentEvidenceExecutionPage.xaml"));
        var apply = MethodBody(code, "ApplyWriteGuard");

        foreach (var button in NamedWriteButtons)
        {
            Assert.Contains("x:Name=\"" + button + "\"", xaml);
            Assert.Contains(button + ".IsEnabled", apply);
        }

        Assert.Contains("AssignSubmitButton.IsEnabled = canManage", code);
        Assert.Contains("SaveEvidenceButton.IsEnabled = canManage || snapshot.CanAttachOwnEvidence", code);
        Assert.Contains("SaveBarrierButton.IsEnabled = canManage", code);
        Assert.Contains("AddDocLinkButton.IsEnabled = canManage", code);
        Assert.Contains("SyncEmployeeDocsButton.IsEnabled = canManage", code);
        Assert.Contains("ExpireOverdueButton.Visibility = canManage", code);

        foreach (var click in RowWriteClicks)
        {
            var markup = ButtonMarkup(xaml, click);
            Assert.True(
                markup.Contains("IsEnabled=\"{Binding ReviewActionsEnabled}\"", StringComparison.Ordinal)
                    || markup.Contains("IsEnabled=\"{Binding WriteActionsEnabled}\"", StringComparison.Ordinal),
                click + " must bind IsEnabled to the page write guard.");
            Assert.Contains("Visibility=", markup);
        }

        Assert.DoesNotContain("RefreshButton.IsEnabled", apply);
        Assert.DoesNotContain("BackButton.IsEnabled", apply);
        Assert.DoesNotContain("IsEnabled=\"{Binding WriteActionsEnabled}\"", ButtonMarkup(xaml, "ToggleEvidenceHistory_Click"));
        Assert.DoesNotContain("IsEnabled=\"{Binding ReviewActionsEnabled}\"", ButtonMarkup(xaml, "ToggleEvidenceHistory_Click"));
        Assert.Contains("ApplyWriteGuard()", MethodBody(code, "ApplySnapshot"));
        Assert.Contains("WriteActionsEnabled", apply);
        Assert.Contains("ReviewActionsEnabled", apply);
    }

    [Fact]
    public void WorkspaceWriteCalls_StayInsideAGuardedHandler()
    {
        var code = ReadPageCode();
        var foundWrites = new HashSet<string>(StringComparer.Ordinal);
        foreach (var method in EnumerateMethods(code))
        {
            var writes = WorkspaceWriteMethods.Where(name => method.Body.Contains("_workspace." + name, StringComparison.Ordinal)).ToList();
            if (writes.Count == 0)
                continue;

            foreach (var write in writes)
                foundWrites.Add(write);

            Assert.Contains(method.Name, WriteHandlers);
            var firstAwait = method.Body.IndexOf("await ", StringComparison.Ordinal);
            Assert.True(firstAwait >= 0, method.Name + " must await the workspace write.");
            Assert.Contains("TryBegin", method.Body[..firstAwait]);
            var finallyAt = method.Body.IndexOf("finally", StringComparison.Ordinal);
            Assert.True(finallyAt >= 0, method.Name + " calls " + string.Join(", ", writes) + " without releasing the guard in finally.");
            Assert.Contains(".End()", method.Body[finallyAt..]);
        }

        Assert.Equal(WorkspaceWriteMethods.OrderBy(name => name), foundWrites.OrderBy(name => name));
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

    private static string ButtonMarkup(string xaml, string clickHandler)
    {
        var click = "Click=\"" + clickHandler + "\"";
        var clickAt = xaml.IndexOf(click, StringComparison.Ordinal);
        Assert.True(clickAt >= 0, clickHandler + " was not found in XAML.");
        var start = xaml.LastIndexOf("<Button", clickAt, StringComparison.Ordinal);
        Assert.True(start >= 0, "Button markup for " + clickHandler + " was not found.");
        var end = xaml.IndexOf('>', clickAt);
        Assert.True(end > start, "Button markup for " + clickHandler + " was not closed.");
        return xaml[start..(end + 1)];
    }
}
