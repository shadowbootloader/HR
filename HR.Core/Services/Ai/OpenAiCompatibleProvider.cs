using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HR.Services.Ai
{
    /// <summary>
    /// کلاینت HTTP برای نقطه پایانی سازگار با OpenAI Chat Completions.
    /// خطا، مهلت و پاسخ نامعتبر به نتیجه ناموفق تبدیل می‌شوند و استثنا به UI نمی‌رسد.
    /// </summary>
    public sealed class OpenAiCompatibleProvider : IAiProvider, IDisposable
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly HttpClient _http;
        private readonly bool _ownsClient;

        public OpenAiCompatibleProvider(HttpMessageHandler? handler = null)
        {
            if (handler == null)
            {
                _http = new HttpClient();
                _ownsClient = true;
            }
            else
            {
                _http = new HttpClient(handler, disposeHandler: false);
                _ownsClient = true;
            }
        }

        public OpenAiCompatibleProvider(HttpClient httpClient)
        {
            _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _ownsClient = false;
        }

        public async Task<AiConnectionStatus> ProbeAsync(
            AiConnectionSettings settings,
            CancellationToken cancellationToken = default)
        {
            if (settings == null || !settings.IsConfigured)
                return AiConnectionStatus.Offline();

            try
            {
                using var timeout = CreateTimeout(settings, cancellationToken);
                using var request = new HttpRequestMessage(HttpMethod.Get, Combine(settings.NormalizedBaseUrl, "models"));
                ApplyAuth(request, settings);
                using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    return AiConnectionStatus.Connected(settings.ModelName.Trim());

                // بعضی سرورها /models را ندارند؛ یک تکمیل خیلی کوتاه هم کافی است.
                var ping = await CompleteAsync(
                    settings,
                    new AiChatRequest
                    {
                        Model = settings.ModelName,
                        MaxTokens = 8,
                        Messages = new[] { new AiChatMessage { Role = "user", Content = "ping" } }
                    },
                    cancellationToken).ConfigureAwait(false);
                return ping.Succeeded
                    ? AiConnectionStatus.Connected(settings.ModelName.Trim())
                    : AiConnectionStatus.Offline("مدل در دسترس نیست. منطق داخلی فعال است.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return AiConnectionStatus.Offline("مهلت اتصال به مدل تمام شد. منطق داخلی فعال است.");
            }
            catch (Exception)
            {
                return AiConnectionStatus.Offline("ارتباط با مدل برقرار نشد. منطق داخلی فعال است.");
            }
        }

        public async Task<AiChatResult> CompleteAsync(
            AiConnectionSettings settings,
            AiChatRequest request,
            CancellationToken cancellationToken = default)
        {
            if (settings == null || !settings.IsConfigured)
                return AiChatResult.Fail("مدل پیکربندی نشده است.");
            if (request == null || request.Messages.Count == 0)
                return AiChatResult.Fail("درخواست مدل خالی است.");

            try
            {
                using var timeout = CreateTimeout(settings, cancellationToken);
                var payload = new OpenAiChatCompletionRequest
                {
                    Model = string.IsNullOrWhiteSpace(request.Model) ? settings.ModelName.Trim() : request.Model.Trim(),
                    Temperature = request.Temperature,
                    MaxTokens = request.MaxTokens,
                    Messages = request.Messages.Select(item => new OpenAiChatMessageDto
                    {
                        Role = string.IsNullOrWhiteSpace(item.Role) ? "user" : item.Role,
                        Content = item.Content ?? string.Empty
                    }).ToList()
                };

                using var httpRequest = new HttpRequestMessage(HttpMethod.Post, Combine(settings.NormalizedBaseUrl, "chat/completions"))
                {
                    Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
                };
                ApplyAuth(httpRequest, settings);

                using var response = await _http.SendAsync(httpRequest, timeout.Token).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return AiChatResult.Fail("مدل پاسخ خطا داد. منطق داخلی فعال است.");

                var parsed = JsonSerializer.Deserialize<OpenAiChatCompletionResponse>(body, JsonOptions);
                var content = parsed?.Choices?.FirstOrDefault()?.Message?.Content
                    ?? parsed?.Choices?.FirstOrDefault()?.Text
                    ?? string.Empty;
                if (string.IsNullOrWhiteSpace(content))
                    return AiChatResult.Fail("پاسخ مدل خالی بود. منطق داخلی فعال است.");

                return AiChatResult.Ok(content.Trim(), AiConnectionStatus.Connected(settings.ModelName.Trim()));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return AiChatResult.Fail("مهلت پاسخ مدل تمام شد. منطق داخلی فعال است.");
            }
            catch (Exception)
            {
                return AiChatResult.Fail("ارتباط با مدل برقرار نشد. منطق داخلی فعال است.");
            }
        }

        public void Dispose()
        {
            if (_ownsClient)
                _http.Dispose();
        }

        internal static string Combine(string baseUrl, string relative)
        {
            var root = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
            var path = (relative ?? string.Empty).Trim().TrimStart('/');
            return root + "/" + path;
        }

        private static void ApplyAuth(HttpRequestMessage request, AiConnectionSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.ApiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey.Trim());
        }

        private static CancellationTokenSource CreateTimeout(AiConnectionSettings settings, CancellationToken cancellationToken)
        {
            var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(settings.NormalizedTimeoutSeconds));
            return timeout;
        }
    }
}
