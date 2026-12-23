using System.Security.Cryptography;
using System.Text;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.Extensions.Logging;

namespace HR.Tests;

[Collection("AuthSession")]
public class EncryptedLoggingTests : IDisposable
{
    private readonly string _root;
    private readonly RSA _owner;
    private readonly RSA _other;
    private readonly string _ownerPublicPem;
    private readonly string _ownerPrivatePem;

    public EncryptedLoggingTests()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        _root = Path.Combine(Path.GetTempPath(), "hr-elog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _owner = RSA.Create(3072);
        _other = RSA.Create(3072);
        _ownerPublicPem = _owner.ExportRSAPublicKeyPem();
        _ownerPrivatePem = _owner.ExportPkcs8PrivateKeyPem();
    }

    public void Dispose()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        _owner.Dispose();
        _other.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (Exception) { }
    }

    [Fact]
    public void HybridRoundtrip_EncryptThenDecrypt_RestoresStructuredPayload()
    {
        var payload = SamplePayload("roundtrip");
        var keyId = EncryptedLogCrypto.ComputeKeyId(_owner);
        var envelope = EncryptedLogCrypto.Encrypt(payload, _owner, keyId, 1, "2026-12-22");
        var restored = EncryptedLogCrypto.Decrypt(envelope, _owner);

        Assert.Equal(payload.EventId, restored.EventId);
        Assert.Equal("roundtrip", restored.Message);
        Assert.Equal("HR.Tests", restored.Category);
        Assert.False(string.IsNullOrWhiteSpace(envelope.WrappedCek));
        Assert.False(string.IsNullOrWhiteSpace(envelope.Nonce));
        Assert.False(string.IsNullOrWhiteSpace(envelope.Tag));
        Assert.False(string.IsNullOrWhiteSpace(envelope.Ciphertext));
    }

    [Fact]
    public async Task DiskEnvelope_DoesNotLeakPlaintextSecretsNamesEmailsOrExceptionText()
    {
        using var logger = CreateLogger(withKey: true);
        logger.Write(new EncryptedAuditWrite
        {
            Category = "HR.Tests",
            Operation = "LeakCheck",
            Message = "password=SuperSecret123 email=secret.user@examplecorp.com",
            ActorUser = "secret.user",
            EntityId = "emp-secret-id",
            Exception = new InvalidOperationException("national-id-failure for Secret Person"),
            Context = new Dictionary<string, string>
            {
                ["password"] = "SuperSecret123",
                ["displayName"] = "Secret Person"
            }
        });
        await logger.FlushAsync();

        var raw = ReadAllLogBytes(logger);
        Assert.NotEmpty(raw);
        Assert.False(SecretRedactor.ContainsSensitivePlaintext(
            raw,
            "SuperSecret123",
            "secret.user@examplecorp.com",
            "Secret Person",
            "national-id-failure",
            "secret.user",
            "emp-secret-id"));
        Assert.DoesNotContain("password=SuperSecret123", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
    }

    [Fact]
    public void TamperedCiphertextTagOrNonce_FailsAesGcmAuthentication()
    {
        var envelope = EncryptedLogCrypto.Encrypt(SamplePayload("tamper"), _owner, EncryptedLogCrypto.ComputeKeyId(_owner), 7, "2026-12-22");

        Assert.ThrowsAny<CryptographicException>(() => EncryptedLogCrypto.Decrypt(Flip(envelope, nameof(EncryptedLogEnvelope.Ciphertext)), _owner));
        Assert.ThrowsAny<CryptographicException>(() => EncryptedLogCrypto.Decrypt(Flip(envelope, nameof(EncryptedLogEnvelope.Tag)), _owner));
        Assert.ThrowsAny<CryptographicException>(() => EncryptedLogCrypto.Decrypt(Flip(envelope, nameof(EncryptedLogEnvelope.Nonce)), _owner));
    }

    [Fact]
    public void WrongPrivateKey_IsRejected_AndKeyIdRoutesToMatchingOwner()
    {
        var ownerId = EncryptedLogCrypto.ComputeKeyId(_owner);
        var otherId = EncryptedLogCrypto.ComputeKeyId(_other);
        Assert.NotEqual(ownerId, otherId);

        var envelope = EncryptedLogCrypto.Encrypt(SamplePayload("route"), _owner, ownerId, 3, "2026-12-22");
        Assert.Equal(ownerId, envelope.KeyId);
        Assert.Throws<CryptographicException>(() => EncryptedLogCrypto.Decrypt(envelope, _other));
        Assert.Equal("route", EncryptedLogCrypto.Decrypt(envelope, _owner).Message);
    }

    [Fact]
    public void ImportPrivateKey_IsRejectedByWorkspaceAndCrypto()
    {
        SignInAdmin();
        using var logger = CreateLogger(withKey: false);
        var workspace = new EncryptedLoggingWorkspaceService(new EncryptedLogStore(_root), logger);

        var rejected = Assert.Throws<InvalidOperationException>(() => workspace.ImportPublicKey(_ownerPrivatePem));
        Assert.Equal(EncryptedLoggingWorkspaceService.PrivateKeyRejectedMessage, rejected.Message);
        Assert.Throws<CryptographicException>(() => EncryptedLogCrypto.ImportPublicKey(_ownerPrivatePem));
        Assert.Throws<CryptographicException>(() => EncryptedLogCrypto.RejectPrivateKeyMaterial(_ownerPrivatePem));
    }

    [Fact]
    public async Task MissingPublicKey_DoesNotWritePlaintextLogsToDisk()
    {
        using var logger = CreateLogger(withKey: false);
        Assert.Equal(EncryptedLoggingStatus.MissingPublicKeyText, logger.GetStatus().StatusText);

        logger.Write(new EncryptedAuditWrite
        {
            Category = "HR.Tests",
            Operation = "NoKey",
            Message = "plaintext-must-never-land",
            ActorUser = "hidden-user"
        });
        await logger.FlushAsync();

        var records = Path.Combine(_root, "records");
        var files = Directory.Exists(records) ? Directory.GetFiles(records, "*.elog.jsonl") : Array.Empty<string>();
        Assert.Empty(files);
        if (Directory.Exists(_root))
        {
            foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                Assert.DoesNotContain("plaintext-must-never-land", text, StringComparison.Ordinal);
                Assert.DoesNotContain("hidden-user", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void SecretRedactor_MasksPasswordsTokensAndConnectionPasswords()
    {
        var redacted = SecretRedactor.Redact("password=abc123 token=tok_live api_key=xyz Password=DbSecret;User=sa");
        Assert.DoesNotContain("abc123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("tok_live", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("xyz", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("DbSecret", redacted, StringComparison.Ordinal);
        Assert.Contains(SecretRedactor.Mask, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoggerProvider_ForwardsILoggerCallsIntoEncryptedStore()
    {
        using var logger = CreateLogger(withKey: true);
        using var factory = LoggerFactory.Create(builder =>
        {
            builder.ClearProviders();
            builder.AddProvider(new EncryptedLogProvider(logger));
            builder.SetMinimumLevel(LogLevel.Information);
        });

        factory.CreateLogger("HR.Tests.Provider").LogInformation("provider-secret-message");
        await logger.FlushAsync();

        var payloads = DecryptAll(logger, _owner);
        Assert.Contains(payloads, item => item.Message == "provider-secret-message" && item.Category == "HR.Tests.Provider");
        var raw = ReadAllLogBytes(logger);
        Assert.DoesNotContain("provider-secret-message", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
    }

    [Fact]
    public async Task QueueFlushAndSizeRotation_WritesMultipleEnvelopeFiles()
    {
        var store = new EncryptedLogStore(_root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = _ownerPublicPem,
            MaxFileBytes = 4096,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        for (var i = 0; i < 12; i++)
        {
            logger.Write(new EncryptedAuditWrite
            {
                Category = "HR.Tests",
                Operation = "Rotate",
                Message = "rotate-" + i
            });
        }

        await logger.FlushAsync();
        var files = Directory.GetFiles(store.LogDirectory, "*.elog.jsonl");
        Assert.True(files.Length >= 2, "size rotation should create more than one envelope file");
        Assert.True(logger.GetStatus().WrittenCount >= 12);
        Assert.Equal(12, DecryptAll(logger, _owner).Count);
    }

    [Fact]
    public async Task WriteAndConfirmAsync_ReturnsTrueWhenEnvelopeReachesDisk()
    {
        using var logger = CreateLogger(withKey: true);
        var confirmed = await logger.WriteAndConfirmAsync(new EncryptedAuditWrite
        {
            Category = "HR.Tests",
            Operation = "Confirm",
            Message = "confirm-ok"
        });
        Assert.True(confirmed);
        Assert.True(logger.GetStatus().WrittenCount >= 1);
        Assert.Contains(DecryptAll(logger, _owner), item => item.Message == "confirm-ok");
    }

    [Fact]
    public async Task WriteAndConfirmAsync_ReturnsFalseWhenLoggingDisabledOrKeyMissing()
    {
        using var missing = CreateLogger(withKey: false);
        Assert.False(await missing.WriteAndConfirmAsync(new EncryptedAuditWrite
        {
            Category = "HR.Tests",
            Operation = "NoKeyConfirm"
        }));

        var store = new EncryptedLogStore(_root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = false,
            PublicKeyPem = _ownerPublicPem,
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var disabled = new EncryptedAuditLoggerService(store);
        Assert.False(await disabled.WriteAndConfirmAsync(new EncryptedAuditWrite
        {
            Category = "HR.Tests",
            Operation = "DisabledConfirm"
        }));
    }

    [Fact]
    public void FullQueue_WaitMode_IncrementsDroppedCount()
    {
        var store = new EncryptedLogStore(_root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = _ownerPublicPem,
            QueueCapacity = 16,
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        Directory.CreateDirectory(store.LogDirectory);
        var fifo = Path.Combine(store.LogDirectory, $"audit-{DateTime.UtcNow:yyyyMMdd}.elog.jsonl");
        var start = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "mkfifo",
            ArgumentList = { fifo }
        };
        using (var process = System.Diagnostics.Process.Start(start)!)
            process.WaitForExit(5000);

        try
        {
            logger.Write(new EncryptedAuditWrite { Category = "HR.Tests", Operation = "Stall", Message = "stall" });
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (logger.GetStatus().QueuedCount < 1 && DateTime.UtcNow < deadline)
                Thread.Sleep(10);

            for (var i = 0; i < 32; i++)
            {
                logger.Write(new EncryptedAuditWrite
                {
                    Category = "HR.Tests",
                    Operation = "Fill",
                    Message = "fill-" + i
                });
            }

            Assert.True(logger.GetStatus().DroppedCount > 0);
        }
        finally
        {
            try
            {
                using var reader = new FileStream(fifo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public void Workspace_RequiresAdminToImport_AndReportsMissingKeyStatus()
    {
        using var logger = CreateLogger(withKey: false);
        var workspace = new EncryptedLoggingWorkspaceService(new EncryptedLogStore(_root), logger);
        Assert.Throws<UnauthorizedAccessException>(() => workspace.LoadStatus());

        SignIn(AppRoles.Hr);
        var status = workspace.LoadStatus();
        Assert.Equal(EncryptedLoggingStatus.MissingPublicKeyText, status.StatusText);
        Assert.Throws<UnauthorizedAccessException>(() => workspace.ImportPublicKey(_ownerPublicPem));

        SignInAdmin();
        workspace.ImportPublicKey(_ownerPublicPem);
        var ready = workspace.LoadStatus();
        Assert.True(ready.HasPublicKey);
        Assert.Equal(EncryptedLogCrypto.ComputeKeyId(_owner), ready.KeyId);
        Assert.Equal(EncryptedLoggingStatus.ActiveText, ready.StatusText);
    }

    [Fact]
    public void Repository_DoesNotContainCommittedPrivateKeys()
    {
        var root = FindRepoRoot();
        foreach (var file in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}HR.Tests{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;

            var name = Path.GetFileName(file);
            Assert.False(name.Equals("private.pem", StringComparison.OrdinalIgnoreCase));
            if (file.EndsWith(".pem", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var text = File.ReadAllText(file);
                Assert.DoesNotContain("BEGIN PRIVATE KEY", text, StringComparison.Ordinal);
                Assert.DoesNotContain("BEGIN RSA PRIVATE KEY", text, StringComparison.Ordinal);
                Assert.DoesNotContain("BEGIN ENCRYPTED PRIVATE KEY", text, StringComparison.Ordinal);
            }
        }
    }

    private EncryptedAuditLoggerService CreateLogger(bool withKey)
    {
        var store = new EncryptedLogStore(_root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = withKey ? _ownerPublicPem : null,
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        return new EncryptedAuditLoggerService(store);
    }

    private static EncryptedAuditPayload SamplePayload(string message) => new()
    {
        EventId = Guid.NewGuid().ToString("N"),
        TimestampUtc = DateTime.UtcNow,
        Level = "Information",
        Category = "HR.Tests",
        Operation = "Sample",
        Message = message,
        Outcome = "success"
    };

    private static EncryptedLogEnvelope Flip(EncryptedLogEnvelope source, string field)
    {
        var clone = new EncryptedLogEnvelope
        {
            SchemaVersion = source.SchemaVersion,
            KeyId = source.KeyId,
            Bucket = source.Bucket,
            Sequence = source.Sequence,
            WrappedCek = source.WrappedCek,
            Nonce = source.Nonce,
            Tag = source.Tag,
            Ciphertext = source.Ciphertext
        };

        var value = field switch
        {
            nameof(EncryptedLogEnvelope.Ciphertext) => clone.Ciphertext,
            nameof(EncryptedLogEnvelope.Tag) => clone.Tag,
            _ => clone.Nonce
        };
        var bytes = Convert.FromBase64String(value);
        bytes[0] ^= 0x01;
        var flipped = Convert.ToBase64String(bytes);
        if (field == nameof(EncryptedLogEnvelope.Ciphertext)) clone.Ciphertext = flipped;
        else if (field == nameof(EncryptedLogEnvelope.Tag)) clone.Tag = flipped;
        else clone.Nonce = flipped;
        return clone;
    }

    private static byte[] ReadAllLogBytes(EncryptedAuditLoggerService logger)
    {
        if (!Directory.Exists(logger.Store.LogDirectory))
            return Array.Empty<byte>();
        using var stream = new MemoryStream();
        foreach (var file in Directory.GetFiles(logger.Store.LogDirectory, "*.elog.jsonl"))
        {
            var bytes = File.ReadAllBytes(file);
            stream.Write(bytes, 0, bytes.Length);
        }

        return stream.ToArray();
    }

    private static List<EncryptedAuditPayload> DecryptAll(EncryptedAuditLoggerService logger, RSA privateKey)
    {
        var list = new List<EncryptedAuditPayload>();
        foreach (var file in Directory.GetFiles(logger.Store.LogDirectory, "*.elog.jsonl"))
        {
            foreach (var line in File.ReadLines(file))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                list.Add(EncryptedLogCrypto.Decrypt(EncryptedLogCrypto.DeserializeEnvelope(line), privateKey));
            }
        }

        return list;
    }

    private static void SignInAdmin() => SignIn(AppRoles.Admin);

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            UserId = Guid.NewGuid(),
            Username = "tester",
            DisplayName = "Tester",
            Roles = new[] { role }
        });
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
