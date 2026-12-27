namespace HR.Tests;

/// <summary>
/// The evidence page must show plain Persian document labels, and a failed
/// history load must keep a save confirmation that is still on screen.
/// History still ignores a result that belongs to an older list.
/// </summary>
public class EvidenceHistoryStatusSourceTests
{
    [Fact]
    public void DocumentLabels_UsePlainPersian_AndDoNotNameDocumentLinkService()
    {
        var xaml = ReadPageXaml();
        var code = ReadPageCode();

        Assert.Contains("شامل اسناد پرونده و پیوندهای معتبر شواهد ارزیابی", xaml);
        Assert.Contains("همگام‌سازی فایل پرونده", xaml);
        Assert.DoesNotContain("DocumentLinkService", xaml);
        Assert.DoesNotContain("شامل اسناد پرونده (DocumentLinkService)", xaml);
        Assert.DoesNotContain("همگام‌سازی فایل پرونده با DocumentLinkService", xaml);
        Assert.DoesNotContain("DocumentLinkService", code);
        Assert.DoesNotContain("ToolTip=", xaml);
    }

    [Fact]
    public void ToggleEvidenceHistory_Click_KeepsAVisibleSuccessMessageWhenHistoryFails()
    {
        var body = MethodBody(ReadPageCode(), "ToggleEvidenceHistory_Click");
        var catchAt = body.IndexOf("catch (Exception ex)", StringComparison.Ordinal);
        Assert.True(catchAt >= 0, "ToggleEvidenceHistory_Click must still catch a failed history load.");
        var catchBody = body[catchAt..];

        Assert.Contains("AssessmentEvidenceReloadStatus.AfterHistoryError(", catchBody);
        Assert.Contains("StatusText.Text", catchBody);
        Assert.Contains("_statusSuccessMessage", catchBody);
        Assert.Contains("ex.Message", catchBody);
        Assert.DoesNotContain("StatusText.Text = ex.Message;", catchBody);

        var applyAt = catchBody.IndexOf("AssessmentEvidenceHistoryLoad.ShouldApply(", StringComparison.Ordinal);
        var statusAt = catchBody.IndexOf("AssessmentEvidenceReloadStatus.AfterHistoryError(", StringComparison.Ordinal);
        Assert.True(applyAt >= 0, "A failed history load must still ignore a stale result.");
        Assert.True(statusAt > applyAt, "The combined status must be written only after the stale-result check.");
    }

    [Fact]
    public void ReloadAsync_RecordsTheSuccessMessageThatHistoryMayKeep()
    {
        var reload = ReloadAsyncBodies(ReadPageCode());
        Assert.Contains("_statusSuccessMessage", reload);
        Assert.Contains("successMessage", reload);
        Assert.Contains("AssessmentEvidenceReloadStatus.AtStart(successMessage)", reload);
        Assert.Contains("AssessmentEvidenceReloadStatus.AfterLoad(", reload);
    }

    [Fact]
    public void ToggleEvidenceHistory_Click_ReadsReloadVersion_AndDoesNotIncreaseIt()
    {
        var code = ReadPageCode();
        var history = MethodBody(code, "ToggleEvidenceHistory_Click");
        var reload = ReloadAsyncBodies(code);

        Assert.Contains("var pageVersion = _reloadVersion;", history);
        Assert.Contains("_reloadVersion", history);
        Assert.DoesNotContain("++_reloadVersion", history);
        Assert.DoesNotContain("_reloadVersion++", history);
        Assert.DoesNotContain("_reloadVersion =", history);
        Assert.Contains("++_reloadVersion", reload);
        Assert.Contains("HistoryLoadVersion", history);
        Assert.Contains("AssessmentEvidenceHistoryLoad.ShouldApply(", history);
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

    private static string ReadPageXaml()
        => File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "AssessmentEvidenceExecutionPage.xaml"));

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
