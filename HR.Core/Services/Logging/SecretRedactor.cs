using System.Text;
using System.Text.RegularExpressions;

namespace HR.Services.Logging
{
    /// <summary>
    /// پیش از رمزنگاری، رازها و الگوهای حساس را از متن لاگ پاک می‌کند.
    /// </summary>
    public static class SecretRedactor
    {
        public const string Mask = "***";

        private static readonly Regex NamedSecret = new(
            @"(?i)(password|passwd|pwd|secret|token|api[_-]?key|authorization|bearer|connectionstring)\s*([=:])\s*([^\s;,""']+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ConnectionPassword = new(
            @"(?i)(Password|Pwd)\s*=\s*[^;]*",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex Bearer = new(
            @"(?i)\bBearer\s+[A-Za-z0-9\-._~+/]+=*",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex NationalIdLabeled = new(
            @"(کد\s*ملی|national\s*id|nationalcode)\s*[:#=]?\s*\d{10}",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "password", "passwd", "pwd", "secret", "token", "apiKey", "api_key",
            "authorization", "connectionString", "privateKey", "resume", "resumeText"
        };

        public static string Redact(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return value ?? string.Empty;

            var text = ConnectionPassword.Replace(value, "$1=" + Mask);
            text = NamedSecret.Replace(text, "$1$2" + Mask);
            text = Bearer.Replace(text, "Bearer " + Mask);
            text = NationalIdLabeled.Replace(text, "$1 " + Mask);
            return text;
        }

        public static Dictionary<string, string>? RedactContext(IReadOnlyDictionary<string, string>? context)
        {
            if (context == null || context.Count == 0)
                return null;

            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in context)
            {
                if (SensitiveKeys.Contains(pair.Key))
                    copy[pair.Key] = Mask;
                else
                    copy[pair.Key] = Redact(pair.Value);
            }

            return copy;
        }

        public static EncryptedAuditPayload RedactPayload(EncryptedAuditPayload payload)
        {
            ArgumentNullException.ThrowIfNull(payload);
            payload.Message = Redact(payload.Message);
            payload.ExceptionMessage = Redact(payload.ExceptionMessage);
            payload.StackTrace = Redact(payload.StackTrace);
            payload.ActorUser = Redact(payload.ActorUser);
            payload.Context = RedactContext(payload.Context);
            return payload;
        }

        public static bool ContainsSensitivePlaintext(ReadOnlySpan<byte> raw, params string[] needles)
        {
            if (needles == null || needles.Length == 0)
                return false;

            var text = Encoding.UTF8.GetString(raw);
            foreach (var needle in needles)
            {
                if (!string.IsNullOrEmpty(needle) && text.Contains(needle, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
