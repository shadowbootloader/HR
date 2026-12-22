using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HR.Services.Logging
{
    public enum AuditLogLevel
    {
        Debug = 0,
        Info = 1,
        Warning = 2,
        Error = 3
    }

    public sealed class AuditLogEvent
    {
        public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
        public string Level { get; init; } = nameof(AuditLogLevel.Info);
        public string Category { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public string? Actor { get; init; }
        public Dictionary<string, string?> Data { get; init; } = new(StringComparer.Ordinal);
    }

    public sealed class EncryptedLogEnvelope
    {
        public int V { get; set; } = 1;
        public string Alg { get; set; } = EncryptedAuditLogger.Algorithm;
        public string Kid { get; set; } = string.Empty;
        public string WrappedKey { get; set; } = string.Empty;
        public string Nonce { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;
        public string Ciphertext { get; set; } = string.Empty;
    }

    /// <summary>
    /// لاگ دقیق برنامه با رمز پاکتی RSA-OAEP + AES-GCM.
    /// برنامه فقط کلید عمومی را دارد؛ کلید خصوصی نزد مالک می‌ماند.
    /// </summary>
    public sealed class EncryptedAuditLogger : IDisposable
    {
        public const string Algorithm = "RSA-OAEP-SHA256+AES-256-GCM";
        public const string PublicKeyEnvironmentVariable = "HR_LOG_PUBLIC_KEY";
        public const string LogRootEnvironmentVariable = "HR_LOG_ROOT";
        public const string FileName = "hr-audit.elog";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly object _gate = new();
        private readonly string _logPath;
        private readonly RSA? _publicKey;
        private readonly string _keyId;
        private bool _disposed;

        public EncryptedAuditLogger(string? publicKeyPem = null, string? logRoot = null)
        {
            var root = ResolveLogRoot(logRoot);
            Directory.CreateDirectory(root);
            _logPath = Path.Combine(root, FileName);
            var pem = publicKeyPem ?? LoadPublicKeyPem();
            if (!string.IsNullOrWhiteSpace(pem))
            {
                _publicKey = RSA.Create();
                _publicKey.ImportFromPem(pem);
                _keyId = ComputeKeyId(_publicKey);
            }
            else
            {
                _keyId = "unconfigured";
            }
        }

        public string LogPath => _logPath;
        public bool HasPublicKey => _publicKey != null;
        public string KeyId => _keyId;

        public static string ResolveLogRoot(string? overridePath = null)
        {
            if (!string.IsNullOrWhiteSpace(overridePath))
                return Path.GetFullPath(overridePath.Trim());

            var fromEnv = Environment.GetEnvironmentVariable(LogRootEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(fromEnv))
                return Path.GetFullPath(fromEnv.Trim());

            var preferred = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "HRSuite",
                "logs");
            try
            {
                Directory.CreateDirectory(preferred);
                return preferred;
            }
            catch (Exception)
            {
                return Path.Combine(Path.GetTempPath(), "HRSuite", "logs");
            }
        }

        public static string? LoadPublicKeyPem()
        {
            var fromEnv = Environment.GetEnvironmentVariable(PublicKeyEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                if (fromEnv.Contains("BEGIN", StringComparison.Ordinal))
                    return fromEnv;
                if (File.Exists(fromEnv))
                    return File.ReadAllText(fromEnv);
            }

            var defaultPath = Path.Combine(ResolveLogRoot(), "owner-public.pem");
            return File.Exists(defaultPath) ? File.ReadAllText(defaultPath) : null;
        }

        public void Write(AuditLogEvent entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            ObjectDisposedException.ThrowIf(_disposed, this);

            var sanitized = Sanitize(entry);
            var json = JsonSerializer.Serialize(sanitized, JsonOptions);
            var line = _publicKey == null
                ? WritePlainFallback(json)
                : EncryptLine(json);

            lock (_gate)
            {
                File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _publicKey?.Dispose();
            _disposed = true;
        }

        private string EncryptLine(string json)
        {
            var aesKey = RandomNumberGenerator.GetBytes(32);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var plain = Encoding.UTF8.GetBytes(json);
            var cipher = new byte[plain.Length];
            var tag = new byte[16];
            using (var aes = new AesGcm(aesKey, 16))
                aes.Encrypt(nonce, plain, cipher, tag);

            var wrapped = _publicKey!.Encrypt(aesKey, RSAEncryptionPadding.OaepSHA256);
            CryptographicOperations.ZeroMemory(aesKey);

            var envelope = new EncryptedLogEnvelope
            {
                Kid = _keyId,
                WrappedKey = Convert.ToBase64String(wrapped),
                Nonce = Convert.ToBase64String(nonce),
                Tag = Convert.ToBase64String(tag),
                Ciphertext = Convert.ToBase64String(cipher)
            };
            return JsonSerializer.Serialize(envelope, JsonOptions);
        }

        private static string WritePlainFallback(string json)
        {
            // اگر کلید عمومی نصب نشده باشد، رویداد ساخت‌یافته بدون داده حساس نوشته می‌شود تا عملیات قطع نشود.
            return json;
        }

        private static AuditLogEvent Sanitize(AuditLogEvent entry)
        {
            var data = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var pair in entry.Data)
            {
                if (IsSensitiveKey(pair.Key))
                    continue;
                data[pair.Key] = Truncate(pair.Value, 500);
            }

            return new AuditLogEvent
            {
                TimestampUtc = entry.TimestampUtc == default ? DateTime.UtcNow : entry.TimestampUtc,
                Level = string.IsNullOrWhiteSpace(entry.Level) ? nameof(AuditLogLevel.Info) : entry.Level,
                Category = Truncate(entry.Category, 80) ?? string.Empty,
                Message = Truncate(entry.Message, 1000) ?? string.Empty,
                Actor = Truncate(entry.Actor, 100),
                Data = data
            };
        }

        private static bool IsSensitiveKey(string key)
        {
            var normalized = key.Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
            return normalized.Contains("password", StringComparison.Ordinal)
                || normalized.Contains("secret", StringComparison.Ordinal)
                || normalized.Contains("apikey", StringComparison.Ordinal)
                || normalized.Contains("token", StringComparison.Ordinal)
                || normalized.Contains("privatekey", StringComparison.Ordinal)
                || normalized.Contains("nationalcode", StringComparison.Ordinal)
                || normalized.Contains("connectionstring", StringComparison.Ordinal);
        }

        private static string ComputeKeyId(RSA rsa)
        {
            var bytes = rsa.ExportSubjectPublicKeyInfo();
            var hash = SHA256.HashData(bytes);
            return Convert.ToHexString(hash.AsSpan(0, 8));
        }

        private static string? Truncate(string? value, int max)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= max)
                return value;
            return value[..max];
        }
    }

    public static class EncryptedLogDecryptor
    {
        public static string DecryptLine(string envelopeJson, string privateKeyPem)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(envelopeJson);
            ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyPem);

            var envelope = JsonSerializer.Deserialize<EncryptedLogEnvelope>(envelopeJson, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }) ?? throw new InvalidOperationException("پاکت لاگ نامعتبر است.");

            using var rsa = RSA.Create();
            rsa.ImportFromPem(privateKeyPem);
            var aesKey = rsa.Decrypt(Convert.FromBase64String(envelope.WrappedKey), RSAEncryptionPadding.OaepSHA256);
            try
            {
                var nonce = Convert.FromBase64String(envelope.Nonce);
                var tag = Convert.FromBase64String(envelope.Tag);
                var cipher = Convert.FromBase64String(envelope.Ciphertext);
                var plain = new byte[cipher.Length];
                using var aes = new AesGcm(aesKey, 16);
                aes.Decrypt(nonce, cipher, tag, plain);
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(aesKey);
            }
        }

        public static IReadOnlyList<string> DecryptFile(string logPath, string privateKeyPem)
        {
            var lines = File.ReadAllLines(logPath);
            var result = new List<string>();
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                if (line.Contains("\"ciphertext\"", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("\"Ciphertext\"", StringComparison.Ordinal))
                    result.Add(DecryptLine(line, privateKeyPem));
                else
                    result.Add(line);
            }

            return result;
        }
    }

    public static class AppLog
    {
        private static readonly object Gate = new();
        private static EncryptedAuditLogger? _logger;

        public static EncryptedAuditLogger Current
        {
            get
            {
                lock (Gate)
                    return _logger ??= new EncryptedAuditLogger();
            }
        }

        public static void Use(EncryptedAuditLogger logger)
        {
            ArgumentNullException.ThrowIfNull(logger);
            lock (Gate)
            {
                _logger?.Dispose();
                _logger = logger;
            }
        }

        public static void ResetForTests()
        {
            lock (Gate)
            {
                _logger?.Dispose();
                _logger = null;
            }
        }

        public static void Debug(string category, string message, IDictionary<string, string?>? data = null)
            => Write(AuditLogLevel.Debug, category, message, data);

        public static void Info(string category, string message, IDictionary<string, string?>? data = null)
            => Write(AuditLogLevel.Info, category, message, data);

        public static void Warning(string category, string message, IDictionary<string, string?>? data = null)
            => Write(AuditLogLevel.Warning, category, message, data);

        public static void Error(string category, string message, Exception? exception = null, IDictionary<string, string?>? data = null)
        {
            var payload = data == null
                ? new Dictionary<string, string?>(StringComparer.Ordinal)
                : new Dictionary<string, string?>(data, StringComparer.Ordinal);
            if (exception != null)
            {
                payload["exceptionType"] = exception.GetType().FullName;
                payload["exceptionMessage"] = exception.Message;
            }

            Write(AuditLogLevel.Error, category, message, payload);
        }

        public static void Write(AuditLogLevel level, string category, string message, IDictionary<string, string?>? data = null)
        {
            try
            {
                Current.Write(new AuditLogEvent
                {
                    TimestampUtc = DateTime.UtcNow,
                    Level = level.ToString(),
                    Category = category,
                    Message = message,
                    Actor = TryActor(),
                    Data = data == null
                        ? new Dictionary<string, string?>(StringComparer.Ordinal)
                        : new Dictionary<string, string?>(data, StringComparer.Ordinal)
                });
            }
            catch (Exception)
            {
                // لاگ نباید جریان اصلی برنامه را بشکند.
            }
        }

        private static string? TryActor()
        {
            try
            {
                return Auth.AuthSession.ActorName;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
