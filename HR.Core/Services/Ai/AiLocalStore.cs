using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HR.Services.Ai
{
    /// <summary>
    /// ذخیره محلی تنظیمات هوش مصنوعی و مهارت‌های تأییدشده رزومه.
    /// به پایگاه Personnel وابسته نیست و کلید API را رمز می‌کند.
    /// </summary>
    public sealed class AiLocalStore
    {
        public const string EnvironmentVariable = "HR_AI_DATA";
        private const string SettingsFileName = "ai-settings.json";
        private const string SecretFileName = "ai-api-key.bin";
        private const string MasterKeyFileName = "ai-master.key";
        private const string ResumeCacheFileName = "resume-skills.json";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private readonly string _root;
        private readonly object _gate = new();

        public AiLocalStore(string? rootPath = null)
        {
            _root = ResolveRoot(rootPath);
        }

        public string RootPath => _root;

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
            return Path.Combine(local, "HRSuite", "ai");
        }

        public AiConnectionSettings LoadSettings()
        {
            lock (_gate)
            {
                EnsureRoot();
                var settings = new AiConnectionSettings();
                var path = Path.Combine(_root, SettingsFileName);
                if (File.Exists(path))
                {
                    try
                    {
                        var loaded = JsonSerializer.Deserialize<AiConnectionSettings>(File.ReadAllText(path), JsonOptions);
                        if (loaded != null)
                            settings = loaded;
                    }
                    catch (Exception)
                    {
                        settings = new AiConnectionSettings();
                    }
                }

                settings.ApiKey = ReadApiKeyUnlocked();
                settings.TimeoutSeconds = settings.NormalizedTimeoutSeconds;
                return settings;
            }
        }

        public void SaveSettings(AiConnectionSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            lock (_gate)
            {
                EnsureRoot();
                var persisted = new AiConnectionSettings
                {
                    Enabled = settings.Enabled,
                    BaseUrl = settings.NormalizedBaseUrl,
                    ModelName = (settings.ModelName ?? string.Empty).Trim(),
                    TimeoutSeconds = settings.NormalizedTimeoutSeconds
                };
                File.WriteAllText(Path.Combine(_root, SettingsFileName), JsonSerializer.Serialize(persisted, JsonOptions));
                WriteApiKeyUnlocked(settings.ApiKey);
            }
        }

        public IReadOnlyList<ResumeApprovedSkillRecord> LoadApprovedSkills(Guid employeeId)
        {
            lock (_gate)
            {
                var all = ReadResumeCacheUnlocked();
                return all.Where(item => item.EmployeeId == employeeId).ToList();
            }
        }

        public IReadOnlyList<ResumeApprovedSkillRecord> LoadAllApprovedSkills()
        {
            lock (_gate)
            {
                return ReadResumeCacheUnlocked();
            }
        }

        public void SaveApprovedSkills(Guid employeeId, IReadOnlyList<ResumeApprovedSkillRecord> skills)
        {
            ArgumentNullException.ThrowIfNull(skills);
            lock (_gate)
            {
                EnsureRoot();
                var all = ReadResumeCacheUnlocked()
                    .Where(item => item.EmployeeId != employeeId)
                    .ToList();
                foreach (var skill in skills)
                {
                    all.Add(new ResumeApprovedSkillRecord
                    {
                        EmployeeId = employeeId,
                        Name = skill.Name,
                        Category = skill.Category,
                        ProficiencyLevel = skill.ProficiencyLevel,
                        CompetencyCode = skill.CompetencyCode,
                        VerificationStatus = skill.VerificationStatus,
                        EvidenceType = skill.EvidenceType,
                        ApprovedAtUtc = skill.ApprovedAtUtc == default ? DateTime.UtcNow : skill.ApprovedAtUtc
                    });
                }

                File.WriteAllText(Path.Combine(_root, ResumeCacheFileName), JsonSerializer.Serialize(all, JsonOptions));
            }
        }

        private List<ResumeApprovedSkillRecord> ReadResumeCacheUnlocked()
        {
            EnsureRoot();
            var path = Path.Combine(_root, ResumeCacheFileName);
            if (!File.Exists(path))
                return new List<ResumeApprovedSkillRecord>();

            try
            {
                return JsonSerializer.Deserialize<List<ResumeApprovedSkillRecord>>(File.ReadAllText(path), JsonOptions)
                    ?? new List<ResumeApprovedSkillRecord>();
            }
            catch (Exception)
            {
                return new List<ResumeApprovedSkillRecord>();
            }
        }

        private string? ReadApiKeyUnlocked()
        {
            var path = Path.Combine(_root, SecretFileName);
            if (!File.Exists(path))
                return null;

            try
            {
                var payload = File.ReadAllBytes(path);
                var plain = Unprotect(payload);
                return string.IsNullOrWhiteSpace(plain) ? null : plain;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void WriteApiKeyUnlocked(string? apiKey)
        {
            var path = Path.Combine(_root, SecretFileName);
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                if (File.Exists(path))
                    File.Delete(path);
                return;
            }

            File.WriteAllBytes(path, Protect(apiKey.Trim()));
            TryRestrictFile(path);
        }

        private byte[] Protect(string plain)
        {
            var key = LoadOrCreateMasterKey();
            var nonce = RandomNumberGenerator.GetBytes(12);
            var plainBytes = Encoding.UTF8.GetBytes(plain);
            var cipher = new byte[plainBytes.Length];
            var tag = new byte[16];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plainBytes, cipher, tag);
            var packed = new byte[nonce.Length + tag.Length + cipher.Length];
            Buffer.BlockCopy(nonce, 0, packed, 0, nonce.Length);
            Buffer.BlockCopy(tag, 0, packed, nonce.Length, tag.Length);
            Buffer.BlockCopy(cipher, 0, packed, nonce.Length + tag.Length, cipher.Length);
            return packed;
        }

        private string Unprotect(byte[] packed)
        {
            if (packed.Length < 28)
                throw new CryptographicException("بسته کلید نامعتبر است.");

            var key = LoadOrCreateMasterKey();
            var nonce = packed.AsSpan(0, 12);
            var tag = packed.AsSpan(12, 16);
            var cipher = packed.AsSpan(28);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }

        private byte[] LoadOrCreateMasterKey()
        {
            EnsureRoot();
            var path = Path.Combine(_root, MasterKeyFileName);
            if (File.Exists(path))
            {
                var existing = File.ReadAllBytes(path);
                if (existing.Length == 32)
                    return existing;
            }

            var created = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(path, created);
            TryRestrictFile(path);
            return created;
        }

        private void EnsureRoot()
        {
            Directory.CreateDirectory(_root);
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
                // محدودیت دسترسی بهترین تلاش است و نباید ذخیره تنظیمات را بشکند.
            }
        }
    }

    public sealed class ResumeApprovedSkillRecord
    {
        public Guid EmployeeId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public int ProficiencyLevel { get; set; } = 3;
        public string? CompetencyCode { get; set; }
        public string VerificationStatus { get; set; } = SkillVerificationStatuses.Claimed;
        public string? EvidenceType { get; set; }
        public DateTime ApprovedAtUtc { get; set; }
    }
}
