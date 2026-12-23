using System.Text.Json.Serialization;

namespace HR.Services.Logging
{
    /// <summary>
    /// پاکت رمزشدهٔ یک رکورد لاگ. سرآیند بیرونی فقط نسخه، اثر انگشت کلید، سطل زمانی و شماره ترتیب دارد.
    /// </summary>
    public sealed class EncryptedLogEnvelope
    {
        public const int CurrentSchemaVersion = 1;

        [JsonPropertyName("v")]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonPropertyName("keyId")]
        public string KeyId { get; set; } = string.Empty;

        [JsonPropertyName("bucket")]
        public string Bucket { get; set; } = string.Empty;

        [JsonPropertyName("seq")]
        public long Sequence { get; set; }

        [JsonPropertyName("cek")]
        public string WrappedCek { get; set; } = string.Empty;

        [JsonPropertyName("nonce")]
        public string Nonce { get; set; } = string.Empty;

        [JsonPropertyName("tag")]
        public string Tag { get; set; } = string.Empty;

        [JsonPropertyName("ct")]
        public string Ciphertext { get; set; } = string.Empty;
    }

    /// <summary>
    /// محمولهٔ ساخت‌یافته که پیش از نوشتن روی دیسک رمز می‌شود.
    /// </summary>
    public sealed class EncryptedAuditPayload
    {
        public string EventId { get; set; } = string.Empty;
        public DateTime TimestampUtc { get; set; }
        public string Level { get; set; } = "Information";
        public string Category { get; set; } = string.Empty;
        public string? ActorUser { get; set; }
        public string? ActorRole { get; set; }
        public string? Operation { get; set; }
        public string? EntityType { get; set; }
        public string? EntityId { get; set; }
        public string? CorrelationId { get; set; }
        public long? DurationMs { get; set; }
        public string? Outcome { get; set; }
        public string? Message { get; set; }
        public Dictionary<string, string>? Context { get; set; }
        public string? ExceptionType { get; set; }
        public string? ExceptionMessage { get; set; }
        public string? StackTrace { get; set; }
    }

    public sealed class EncryptedAuditWrite
    {
        public string Level { get; set; } = "Information";
        public string Category { get; set; } = "HR";
        public string? Operation { get; set; }
        public string? EntityType { get; set; }
        public string? EntityId { get; set; }
        public string? CorrelationId { get; set; }
        public long? DurationMs { get; set; }
        public string? Outcome { get; set; }
        public string? Message { get; set; }
        public IReadOnlyDictionary<string, string>? Context { get; set; }
        public Exception? Exception { get; set; }
        public string? ActorUser { get; set; }
        public string? ActorRole { get; set; }
    }

    public sealed class EncryptedLogSettings
    {
        public bool Enabled { get; set; } = true;
        public string? PublicKeyPem { get; set; }
        public int RetentionDays { get; set; } = 90;
        public long MaxFileBytes { get; set; } = 8L * 1024 * 1024;
        public int QueueCapacity { get; set; } = 4096;
    }

    public sealed class EncryptedLoggingStatus
    {
        public const string MissingPublicKeyText = "لاگ رمزنگاری‌شده: کلید عمومی تنظیم نشده — غیرفعال";
        public const string DisabledText = "لاگ رمزنگاری‌شده: غیرفعال";
        public const string ActiveText = "لاگ رمزنگاری‌شده: فعال";

        public bool Enabled { get; init; }
        public bool HasPublicKey { get; init; }
        public bool IsOperational { get; init; }
        public string StatusText { get; init; } = MissingPublicKeyText;
        public string? KeyId { get; init; }
        public string LogFolder { get; init; } = string.Empty;
        public int RotatedFileCount { get; init; }
        public long TotalBytes { get; init; }
        public long QueuedCount { get; init; }
        public long DroppedCount { get; init; }
        public long WrittenCount { get; init; }
        public string? LastError { get; init; }
    }
}
