namespace HR.Tests;

/// <summary>
/// Verify and reject must ignore a second click while a decision is saving.
/// </summary>
public class EvidenceReviewClickGuardSourceTests
{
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
}
