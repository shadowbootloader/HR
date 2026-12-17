namespace HR.Services.Files;

/// <summary>
/// Compares a stored reference with a requested path.
/// Whitespace, slash direction, and case do not hide a match.
/// A blank, dash, absolute, or parent-segment value is not a reference.
/// </summary>
public static class JournalPath
{
    public static string? Canon(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        var text = path.Trim().Replace('\\', '/').Trim().Trim('/');
        if (text.Length == 0 || text == "—")
            return null;
        if (text.Contains("..", StringComparison.Ordinal) || text.Contains(':', StringComparison.Ordinal))
            return null;
        return text;
    }

    public static bool Same(string? stored, string? requested)
    {
        var left = Canon(stored);
        var right = Canon(requested);
        if (left == null || right == null)
            return false;
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
