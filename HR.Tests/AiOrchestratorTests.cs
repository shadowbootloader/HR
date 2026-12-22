using System.Net;
using System.Net.Http.Headers;
using System.Text;
using HR.Services.Ai;

namespace HR.Tests;

public class AiOrchestratorTests
{
    [Fact]
    public async Task NoModelConfigured_StaysOfflineWithoutThrowing()
    {
        using var folder = new TempAiFolder();
        var store = new AiLocalStore(folder.Path);
        store.SaveSettings(new AiConnectionSettings { Enabled = false });
        var orchestrator = new AiOrchestratorService(store, new OpenAiCompatibleProvider(new UnreachableHandler()));

        var status = await orchestrator.GetStatusAsync();
        var complete = await orchestrator.TryCompleteAsync(new AiChatRequest
        {
            Messages = new[] { new AiChatMessage { Content = "سلام" } }
        });

        Assert.False(status.IsConnected);
        Assert.Equal(AiConnectionStatus.OfflinePillText, status.PillText);
        Assert.False(complete.Succeeded);
        Assert.True(complete.UsedFallback);
        Assert.False(orchestrator.CanUseModel);
    }

    [Fact]
    public async Task UnreachableEndpoint_FallsBackWithoutException()
    {
        using var folder = new TempAiFolder();
        var store = new AiLocalStore(folder.Path);
        store.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://127.0.0.1:1/v1",
            ModelName = "offline-model",
            TimeoutSeconds = 3
        });
        var orchestrator = new AiOrchestratorService(store);

        var status = await orchestrator.TestConnectionAsync();
        var complete = await orchestrator.TryCompleteAsync(new AiChatRequest
        {
            Messages = new[] { new AiChatMessage { Content = "ping" } }
        });

        Assert.False(status.IsConnected);
        Assert.Contains("منطق داخلی", status.PillText);
        Assert.False(complete.Succeeded);
        Assert.True(complete.UsedFallback);
    }

    [Fact]
    public async Task TimeoutAndHttpError_ReturnFallbackResults()
    {
        using var folder = new TempAiFolder();
        var store = new AiLocalStore(folder.Path);
        store.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://ai.test/v1",
            ModelName = "demo",
            TimeoutSeconds = 3
        });

        var timeoutOrchestrator = new AiOrchestratorService(store, new OpenAiCompatibleProvider(new DelayHandler(TimeSpan.FromSeconds(8))));
        var timeout = await timeoutOrchestrator.TryCompleteAsync(new AiChatRequest
        {
            Messages = new[] { new AiChatMessage { Content = "ping" } }
        });
        Assert.False(timeout.Succeeded);
        Assert.True(timeout.UsedFallback);

        var errorOrchestrator = new AiOrchestratorService(store, new OpenAiCompatibleProvider(new StatusHandler(HttpStatusCode.InternalServerError)));
        var error = await errorOrchestrator.TryCompleteAsync(new AiChatRequest
        {
            Messages = new[] { new AiChatMessage { Content = "ping" } }
        });
        Assert.False(error.Succeeded);
        Assert.True(error.UsedFallback);
    }

    [Fact]
    public async Task MockedOpenAiExchange_ParsesChatCompletionAndSendsModel()
    {
        using var folder = new TempAiFolder();
        var store = new AiLocalStore(folder.Path);
        store.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://ai.test/v1",
            ModelName = "hr-mini",
            ApiKey = "secret-key-never-log",
            TimeoutSeconds = 10
        });

        var handler = new RecordingHandler
        {
            ModelsJson = """{"data":[{"id":"hr-mini"}]}""",
            ChatJson = """{"choices":[{"message":{"role":"assistant","content":"{\"summary\":\"ok\"}"}}]}"""
        };
        var orchestrator = new AiOrchestratorService(store, new OpenAiCompatibleProvider(handler));

        var status = await orchestrator.TestConnectionAsync();
        var complete = await orchestrator.TryCompleteAsync(new AiChatRequest
        {
            Messages = new[] { new AiChatMessage { Role = "user", Content = "extract" } }
        });

        Assert.True(status.IsConnected);
        Assert.Equal("هوش مصنوعی: متصل به hr-mini", status.PillText);
        Assert.True(complete.Succeeded);
        Assert.Contains("summary", complete.Content);
        Assert.Contains(handler.Requests, item => item.RequestUri!.AbsolutePath.EndsWith("/chat/completions"));
        Assert.Contains(handler.Bodies, body => body.Contains("hr-mini", StringComparison.Ordinal));
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("secret-key-never-log", request.Headers.Authorization?.Parameter);
        });
        Assert.DoesNotContain("secret-key-never-log", store.LoadSettings().CloneWithoutSecret().ApiKey);
        Assert.DoesNotContain("secret-key-never-log", File.ReadAllText(Path.Combine(folder.Path, "ai-settings.json")));
    }

    [Fact]
    public void SettingsStore_RoundtripsAndRedactsSecretFromPublicFile()
    {
        using var folder = new TempAiFolder();
        var store = new AiLocalStore(folder.Path);
        store.SaveSettings(new AiConnectionSettings
        {
            Enabled = true,
            BaseUrl = "http://localhost:11434/v1/",
            ModelName = "llama",
            ApiKey = "abc-123",
            TimeoutSeconds = 15
        });

        var loaded = store.LoadSettings();
        Assert.True(loaded.IsConfigured);
        Assert.Equal("http://localhost:11434/v1", loaded.NormalizedBaseUrl);
        Assert.Equal("abc-123", loaded.ApiKey);
        Assert.DoesNotContain("abc-123", loaded.ToString());
        Assert.DoesNotContain("abc-123", File.ReadAllText(Path.Combine(folder.Path, "ai-settings.json")));
    }

    private sealed class TempAiFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hr-ai-" + Guid.NewGuid().ToString("N"));

        public TempAiFolder() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
        }
    }

    private sealed class UnreachableHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("unreachable");
    }

    private sealed class DelayHandler : HttpMessageHandler
    {
        private readonly TimeSpan _delay;
        public DelayHandler(TimeSpan delay) => _delay = delay;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(_delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class StatusHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        public StatusHandler(HttpStatusCode status) => _status = status;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(_status) { Content = new StringContent("fail") });
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public List<string> Bodies { get; } = new();
        public string ModelsJson { get; set; } = "{}";
        public string ChatJson { get; set; } = "{}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (request.Content != null)
                Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));

            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            var json = path.EndsWith("/models", StringComparison.OrdinalIgnoreCase) ? ModelsJson : ChatJson;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }
}
