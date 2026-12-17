namespace HR.Services.Files;

/// <summary>Canonical relative path used when comparing committed references.</summary>
public static class JournalPath
{
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        var text = path.Trim().Replace('\\', '/').Trim('/');
        return text.Length == 0 ? null : text;
    }
}
