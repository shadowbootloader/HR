using System.Text.Json;

namespace HR.Services.Logging
{
    /// <summary>
    /// تنظیمات لاگ رمزنگاری‌شده را جدا از پایگاه Personnel روی دیسک محلی نگه می‌دارد.
    /// فقط کلید عمومی ذخیره می‌شود.
    /// </summary>
    public sealed class EncryptedLogStore
    {
        public const string EnvironmentVariable = "HR_ENCRYPTED_LOGS";
        public const string SettingsFileName = "logging-settings.json";
        public const string PublicKeyFileName = "public.pem";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private readonly string _root;
        private readonly object _gate = new();

        public EncryptedLogStore(string? rootPath = null)
        {
            _root = ResolveRoot(rootPath);
        }

        public string RootPath => _root;

        public string LogDirectory => Path.Combine(_root, "records");

        public static string ResolveRoot(string? overridePath = null)
        {
            if (!string.IsNullOrWhiteSpace(overridePath))
                return Path.GetFullPath(overridePath.Trim());

            var fromEnv = Environment.GetEnvironmentVariable(EnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(fromEnv))
                return Path.GetFullPath(fromEnv.Trim());

            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
                local = Path.Combine(Path.GetTempPath(), "HRSuite");
            return Path.Combine(local, "HRSuite", "encrypted-logs");
        }

        public EncryptedLogSettings LoadSettings()
        {
            lock (_gate)
            {
                EnsureRoot();
                var settings = new EncryptedLogSettings();
                var path = Path.Combine(_root, SettingsFileName);
                if (File.Exists(path))
                {
                    try
                    {
                        var loaded = JsonSerializer.Deserialize<EncryptedLogSettings>(File.ReadAllText(path), JsonOptions);
                        if (loaded != null)
                            settings = loaded;
                    }
                    catch (Exception)
                    {
                        settings = new EncryptedLogSettings();
                    }
                }

                var pemPath = Path.Combine(_root, PublicKeyFileName);
                if (File.Exists(pemPath))
                    settings.PublicKeyPem = File.ReadAllText(pemPath);

                if (settings.RetentionDays <= 0)
                    settings.RetentionDays = 90;
                if (settings.MaxFileBytes < 4096)
                    settings.MaxFileBytes = 8L * 1024 * 1024;
                if (settings.QueueCapacity < 16)
                    settings.QueueCapacity = 4096;
                return settings;
            }
        }

        public void SaveSettings(EncryptedLogSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            lock (_gate)
            {
                EnsureRoot();
                if (!string.IsNullOrWhiteSpace(settings.PublicKeyPem))
                    EncryptedLogCrypto.RejectPrivateKeyMaterial(settings.PublicKeyPem);

                var persisted = new EncryptedLogSettings
                {
                    Enabled = settings.Enabled,
                    RetentionDays = settings.RetentionDays <= 0 ? 90 : settings.RetentionDays,
                    MaxFileBytes = settings.MaxFileBytes < 4096 ? 8L * 1024 * 1024 : settings.MaxFileBytes,
                    QueueCapacity = settings.QueueCapacity < 16 ? 4096 : settings.QueueCapacity
                };
                File.WriteAllText(Path.Combine(_root, SettingsFileName), JsonSerializer.Serialize(persisted, JsonOptions));

                var pemPath = Path.Combine(_root, PublicKeyFileName);
                if (string.IsNullOrWhiteSpace(settings.PublicKeyPem))
                {
                    if (File.Exists(pemPath))
                        File.Delete(pemPath);
                    return;
                }

                using var rsa = EncryptedLogCrypto.ImportPublicKey(settings.PublicKeyPem);
                File.WriteAllText(pemPath, settings.PublicKeyPem.Trim() + Environment.NewLine);
                TryRestrictFile(pemPath);
            }
        }

        public (int FileCount, long TotalBytes) MeasureLogs()
        {
            lock (_gate)
            {
                if (!Directory.Exists(LogDirectory))
                    return (0, 0);

                var files = Directory.GetFiles(LogDirectory, "*.elog.jsonl");
                long total = 0;
                foreach (var file in files)
                {
                    try { total += new FileInfo(file).Length; }
                    catch (Exception) { }
                }

                return (files.Length, total);
            }
        }

        private void EnsureRoot()
        {
            Directory.CreateDirectory(_root);
            Directory.CreateDirectory(LogDirectory);
        }

        private static void TryRestrictFile(string path)
        {
            try
            {
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (Exception)
            {
            }
        }
    }
}
