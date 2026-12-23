using System.Security.Cryptography;
using System.Text;

namespace HR.Services.Files;

/// <summary>
/// v1 canonical relative paths and the applock resource from the W30 protocol.
/// ASCII A-Z is folded to a-z. No other character is rewritten.
/// </summary>
internal static class JournalPaths
{
    private static readonly HashSet<string> DeviceNames = new(StringComparer.Ordinal)
    {
        "con", "prn", "aux", "nul",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"
    };

    public static bool IsStaged(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        var normalized = path.Replace('\\', '/').Trim().TrimStart('/');
        return normalized.Equals("_staging", StringComparison.OrdinalIgnoreCase)
               || normalized.StartsWith("_staging/", StringComparison.OrdinalIgnoreCase);
    }

    public static string Normalize(string path)
        => path.Replace('\\', '/').Trim().TrimStart('/');

    public static bool TryCanonicalize(string? relative, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(relative))
            return false;

        var text = relative.Trim();
        if (text.StartsWith('/') || text.EndsWith('/') || text.StartsWith('\\') || text.EndsWith('\\'))
            return false;
        if (text.Length >= 2 && text[1] == ':')
            return false;
        if (text.StartsWith("//", StringComparison.Ordinal) || text.StartsWith("\\\\", StringComparison.Ordinal))
            return false;

        var folded = FoldAsciiLetters(text).Replace('\\', '/');
        if (folded.Length is < 1 or > 500)
            return false;
        if (folded.Contains("//", StringComparison.Ordinal))
            return false;

        var segments = folded.Split('/');
        if (segments.Length == 0)
            return false;
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment is "." or ".." || segment.EndsWith('.'))
                return false;
            if (IsDevice(segment))
                return false;
            foreach (var ch in segment)
            {
                if (!IsCanonicalChar(ch))
                    return false;
            }
        }

        canonical = folded;
        return true;
    }

    public static string LockResource(string canonical)
    {
        var prefixed = "hr-file:" + canonical;
        if (prefixed.Length <= 255)
            return prefixed;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return "hr-file#" + Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static void RejectStagedAddress(string? address)
    {
        if (IsStaged(address))
            throw new InvalidOperationException("A committed file address must not start with _staging/.");
    }

    private static string FoldAsciiLetters(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= 'A' and <= 'Z')
                chars[i] = (char)(chars[i] + 32);
        }
        return new string(chars);
    }

    private static bool IsCanonicalChar(char ch)
        => ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '/' or '_' or '.' or '-';

    private static bool IsDevice(string segment)
    {
        var stem = segment;
        var dot = segment.IndexOf('.');
        if (dot >= 0)
            stem = segment[..dot];
        return DeviceNames.Contains(stem);
    }
}

internal static class JournalSlots
{
    public static string ForPersonFile(Guid personFileId, char? certificateKind, Guid? certificateOwnerId)
    {
        var slot = certificateKind is char kind && certificateOwnerId is Guid owner && owner != Guid.Empty
            ? $"personfile:{personFileId:N}|{kind}:{owner:N}"
            : $"personfile:{personFileId:N}";
        if (slot.Length > 80)
            throw new InvalidOperationException("Journal slot is longer than 80 characters.");
        return slot;
    }

    public static bool TryPersonFileId(string slot, out Guid personFileId)
    {
        personFileId = Guid.Empty;
        const string prefix = "personfile:";
        if (!slot.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var rest = slot[prefix.Length..];
        var bar = rest.IndexOf('|');
        if (bar >= 0)
            rest = rest[..bar];
        return Guid.TryParseExact(rest, "N", out personFileId);
    }

    public static bool TryCertificate(string slot, out char kind, out Guid ownerId)
    {
        kind = default;
        ownerId = Guid.Empty;
        var bar = slot.IndexOf('|');
        if (bar < 0 || bar + 3 >= slot.Length || slot[bar + 2] != ':')
            return false;
        kind = slot[bar + 1];
        return kind is 'e' or 'c' or 'l' or 's'
               && Guid.TryParseExact(slot[(bar + 3)..], "N", out ownerId);
    }
}
