using System.Text.Json.Serialization;

namespace HR.Services.Ai
{
    /// <summary>
    /// تنظیمات اتصال به هر نقطه پایانی سازگار با OpenAI (Ollama، LM Studio، vLLM، OpenAI و مشابه).
    /// کلید API هرگز در گزارش یا متن وضعیت نوشته نمی‌شود.
    /// </summary>
    public sealed class AiConnectionSettings
    {
        public const int DefaultTimeoutSeconds = 20;
        public const int MinTimeoutSeconds = 3;
        public const int MaxTimeoutSeconds = 120;

        public bool Enabled { get; set; }
        public string BaseUrl { get; set; } = string.Empty;
        public string ModelName { get; set; } = string.Empty;
        public string? ApiKey { get; set; }
        public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

        public bool IsConfigured
            => Enabled
               && !string.IsNullOrWhiteSpace(BaseUrl)
               && !string.IsNullOrWhiteSpace(ModelName);

        public int NormalizedTimeoutSeconds
        {
            get
            {
                if (TimeoutSeconds < MinTimeoutSeconds)
                    return MinTimeoutSeconds;
                if (TimeoutSeconds > MaxTimeoutSeconds)
                    return MaxTimeoutSeconds;
                return TimeoutSeconds;
            }
        }

        public string NormalizedBaseUrl
        {
            get
            {
                var value = (BaseUrl ?? string.Empty).Trim().TrimEnd('/');
                return value;
            }
        }

        public AiConnectionSettings CloneWithoutSecret()
            => new()
            {
                Enabled = Enabled,
                BaseUrl = BaseUrl,
                ModelName = ModelName,
                ApiKey = string.IsNullOrWhiteSpace(ApiKey) ? null : "***",
                TimeoutSeconds = TimeoutSeconds
            };

        public override string ToString()
            => $"Enabled={Enabled}; BaseUrl={NormalizedBaseUrl}; Model={ModelName}; Timeout={NormalizedTimeoutSeconds}s; ApiKey={(string.IsNullOrWhiteSpace(ApiKey) ? "(none)" : "(set)")}";
    }

    public enum AiConnectionMode
    {
        Offline = 0,
        Connected = 1
    }

    public sealed class AiConnectionStatus
    {
        public const string OfflinePillText = "هوش مصنوعی: حالت آفلاین / بدون مدل (منطق داخلی فعال)";

        public AiConnectionMode Mode { get; init; } = AiConnectionMode.Offline;
        public bool IsConnected => Mode == AiConnectionMode.Connected;
        public string? ModelName { get; init; }
        public string PillText { get; init; } = OfflinePillText;
        public string Detail { get; init; } = "مدل پیکربندی نشده یا در دسترس نیست. منطق داخلی فعال است.";
        public DateTime CheckedAtUtc { get; init; } = DateTime.UtcNow;

        public static AiConnectionStatus Offline(string? detail = null)
            => new()
            {
                Mode = AiConnectionMode.Offline,
                PillText = OfflinePillText,
                Detail = string.IsNullOrWhiteSpace(detail)
                    ? "مدل پیکربندی نشده یا در دسترس نیست. منطق داخلی فعال است."
                    : detail.Trim()
            };

        public static AiConnectionStatus Connected(string modelName)
        {
            var model = string.IsNullOrWhiteSpace(modelName) ? "مدل" : modelName.Trim();
            return new AiConnectionStatus
            {
                Mode = AiConnectionMode.Connected,
                ModelName = model,
                PillText = "هوش مصنوعی: متصل به " + model,
                Detail = "مدل پاسخ‌گو است. پیشنهادهای هوش مصنوعی پس از بازبینی انسانی اعمال می‌شوند."
            };
        }
    }

    public sealed class AiChatMessage
    {
        public string Role { get; init; } = "user";
        public string Content { get; init; } = string.Empty;
    }

    public sealed class AiChatRequest
    {
        public string? Model { get; init; }
        public IReadOnlyList<AiChatMessage> Messages { get; init; } = Array.Empty<AiChatMessage>();
        public double Temperature { get; init; } = 0.1;
        public int? MaxTokens { get; init; } = 1200;
    }

    public sealed class AiChatResult
    {
        public bool Succeeded { get; init; }
        public string Content { get; init; } = string.Empty;
        public string? Error { get; init; }
        public bool UsedFallback { get; init; }
        public AiConnectionStatus Status { get; init; } = AiConnectionStatus.Offline();

        public static AiChatResult Fail(string error, AiConnectionStatus? status = null)
            => new()
            {
                Succeeded = false,
                UsedFallback = true,
                Error = error,
                Status = status ?? AiConnectionStatus.Offline(error)
            };

        public static AiChatResult Ok(string content, AiConnectionStatus status)
            => new()
            {
                Succeeded = true,
                Content = content ?? string.Empty,
                Status = status
            };
    }

    internal sealed class OpenAiChatCompletionRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("messages")]
        public List<OpenAiChatMessageDto> Messages { get; set; } = new();

        [JsonPropertyName("temperature")]
        public double Temperature { get; set; }

        [JsonPropertyName("max_tokens")]
        public int? MaxTokens { get; set; }
    }

    internal sealed class OpenAiChatMessageDto
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = "user";

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;
    }

    internal sealed class OpenAiChatCompletionResponse
    {
        [JsonPropertyName("choices")]
        public List<OpenAiChatChoiceDto>? Choices { get; set; }
    }

    internal sealed class OpenAiChatChoiceDto
    {
        [JsonPropertyName("message")]
        public OpenAiChatMessageDto? Message { get; set; }

        [JsonPropertyName("text")]
        public string? Text { get; set; }
    }
}
