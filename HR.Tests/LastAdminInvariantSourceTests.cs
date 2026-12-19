namespace HR.Tests;

/// <summary>
/// Offline source proofs that the last-admin invariant is enforced in AuthService
/// and that UsersPage reloads after a rejected mutation. These tests do not execute SQL.
/// </summary>
public class LastAdminInvariantSourceTests
{
    [Fact]
    public void AssignRolesSetActiveAndDelete_UseTheAdminMutationGateAndSerializableTransaction()
    {
        foreach (var method in new[] { "AssignRolesAsync", "UpdateRolesAndDisplayNameAsync", "SetActiveAsync", "DeleteUserAsync" })
        {
            var body = MethodBody("HR.Core/Services/Auth/AuthService.cs", method);
            Assert.Contains("ExecuteAdminSensitiveMutationAsync", body);
        }

        var helper = MethodBody(
            "HR.Core/Services/Auth/AuthService.cs",
            "ExecuteAdminSensitiveMutationAsync",
            "private static async Task ExecuteAdminSensitiveMutationAsync");
        var wait = IndexOf(helper, "AdminMutationGate.WaitAsync");
        var begin = IndexOf(helper, "BeginTransactionAsync(IsolationLevel.Serializable)");
        var applock = IndexOf(helper, "AcquireSqlServerAdminMutationLockAsync");
        var action = IndexOf(helper, "await action()");
        var commit = IndexOf(helper, "CommitAsync");
        var release = IndexOf(helper, "AdminMutationGate.Release");

        Assert.True(wait < begin, "The process gate must be acquired before the serializable transaction.");
        Assert.True(begin < applock, "The SQL Server application lock must be taken inside the transaction.");
        Assert.True(applock < action, "The last-admin recount must run after the mutation lock.");
        Assert.True(action < commit, "The mutation must commit only after the recount and write succeed.");
        Assert.True(commit < release, "The process gate must be released after commit.");
    }

    [Fact]
    public void SqlServerLock_UsesTransactionOwnedExclusiveAppLock()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Auth", "AuthService.cs"));
        Assert.Contains("sp_getapplock", source);
        Assert.Contains("@LockOwner = N'Transaction'", source);
        Assert.Contains("@LockMode = N'Exclusive'", source);
        Assert.Contains("HR.Auth.LastActiveAdmin", source);
        Assert.Contains("IsSqlServer()", source);
    }

    [Fact]
    public void UsersPage_RejectedRoleActiveAndDeleteMutations_ReloadPersistedStateAndShowTheError()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "UsersPage.xaml.cs"));

        Assert.Contains("await auth.UpdateRolesAndDisplayNameAsync(_selectedId.Value, new[] { SelectedRole() }, DisplayNameBox.Text);", source);
        Assert.Contains("await ShowMutationErrorAsync(ex, _selectedId);", source);
        Assert.Contains("await ShowMutationErrorAsync(ex, row.Id);", source);
        Assert.Contains("await ReloadCoreAsync();", source);
        Assert.Contains("SetFormMode(row);", source);
        Assert.Contains("StatusText.Text = error.Message;", source);

        var save = HandlerBody(source, "SaveChanges_Click");
        Assert.Contains("UpdateRolesAndDisplayNameAsync", save);
        Assert.DoesNotContain("AssignRolesAsync", save);
        Assert.DoesNotContain("UpdateDisplayNameAsync", save);
        Assert.Contains("ShowMutationErrorAsync", save);

        var toggle = HandlerBody(source, "ToggleActive_Click");
        Assert.Contains("ShowMutationErrorAsync", toggle);
        Assert.DoesNotContain("StatusText.Text = _selectedActive ? \"کاربر غیرفعال شد.\"", toggle.Split("catch")[1]);

        var delete = HandlerBody(source, "DeleteRow_Click");
        Assert.Contains("ShowMutationErrorAsync", delete);
    }

    private static string MethodBody(string relativePath, string methodName, string? signature = null)
    {
        var source = File.ReadAllText(Path.Combine(new[] { FindRepoRoot() }.Concat(relativePath.Split('/')).ToArray()));
        var start = source.IndexOf(signature ?? methodName + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, methodName + " was not found.");
        var brace = source.IndexOf('{', start);
        Assert.True(brace > start, "Could not find the body of " + methodName + ".");
        var depth = 0;
        for (var i = brace; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source[brace..(i + 1)];
            }
        }

        throw new InvalidOperationException("Could not bound " + methodName + ".");
    }

    private static string HandlerBody(string source, string methodName)
    {
        var start = source.IndexOf(methodName + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, methodName + " was not found.");
        var next = source.IndexOf("\n        private ", start + methodName.Length, StringComparison.Ordinal);
        Assert.True(next > start, "Could not bound " + methodName + ".");
        return source[start..next];
    }

    private static int IndexOf(string body, string value)
    {
        var index = body.IndexOf(value, StringComparison.Ordinal);
        Assert.True(index >= 0, "Expected to find: " + value);
        return index;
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
