using System.Diagnostics;
using HR.Services.Logging;

namespace HR.Services.Ai
{
    /// <summary>
    /// هماهنگ‌کننده هوش مصنوعی. اگر مدل خاموش، پیکربندی‌نشده، قطع یا خطادار باشد
    /// برنامه بدون استثنا به منطق داخلی برمی‌گردد.
    /// </summary>
    public sealed class AiOrchestratorService
    {
        private readonly AiLocalStore _store;
        private readonly IAiProvider _provider;
        private AiConnectionStatus _lastStatus = AiConnectionStatus.Offline();

        public AiOrchestratorService(AiLocalStore? store = null, IAiProvider? provider = null)
        {
            _store = store ?? new AiLocalStore();
            _provider = provider ?? new OpenAiCompatibleProvider();
        }

        public AiLocalStore Store => _store;

        public AiConnectionSettings LoadSettings() => _store.LoadSettings();

        public void SaveSettings(AiConnectionSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            _store.SaveSettings(settings);
            _lastStatus = settings.IsConfigured
                ? AiConnectionStatus.Offline("تنظیمات ذخیره شد. برای اطمینان، اتصال را آزمایش کنید.")
                : AiConnectionStatus.Offline();
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Category = "Ai.Orchestrator",
                Operation = "SaveSettings",
                Outcome = "success",
                Context = new Dictionary<string, string>
                {
                    ["enabled"] = settings.Enabled ? "true" : "false",
                    ["configured"] = settings.IsConfigured ? "true" : "false",
                    ["model"] = settings.ModelName ?? string.Empty
                }
            });
        }

        public AiConnectionStatus LastStatus => _lastStatus;

        public async Task<AiConnectionStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var settings = _store.LoadSettings();
                if (!settings.IsConfigured)
                {
                    _lastStatus = AiConnectionStatus.Offline();
                    return _lastStatus;
                }

                _lastStatus = await _provider.ProbeAsync(settings, cancellationToken).ConfigureAwait(false)
                    ?? AiConnectionStatus.Offline();
                return _lastStatus;
            }
            catch (Exception)
            {
                _lastStatus = AiConnectionStatus.Offline();
                return _lastStatus;
            }
        }

        public async Task<AiConnectionStatus> TestConnectionAsync(
            AiConnectionSettings? overrideSettings = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var settings = overrideSettings ?? _store.LoadSettings();
                if (!settings.Enabled)
                {
                    _lastStatus = AiConnectionStatus.Offline("هوش مصنوعی خاموش است. منطق داخلی فعال است.");
                    return _lastStatus;
                }

                if (string.IsNullOrWhiteSpace(settings.BaseUrl) || string.IsNullOrWhiteSpace(settings.ModelName))
                {
                    _lastStatus = AiConnectionStatus.Offline("نشانی پایه یا نام مدل خالی است. منطق داخلی فعال است.");
                    return _lastStatus;
                }

                _lastStatus = await _provider.ProbeAsync(settings, cancellationToken).ConfigureAwait(false)
                    ?? AiConnectionStatus.Offline();
                return _lastStatus;
            }
            catch (Exception)
            {
                _lastStatus = AiConnectionStatus.Offline("آزمایش اتصال ناموفق بود. منطق داخلی فعال است.");
                return _lastStatus;
            }
        }

        /// <summary>
        /// تکمیل گفتگو. در هر خطایی نتیجه ناموفق با پرچم بازگشت داخلی برمی‌گردد و استثنا پرتاب نمی‌شود.
        /// </summary>
        public async Task<AiChatResult> TryCompleteAsync(
            AiChatRequest request,
            CancellationToken cancellationToken = default)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                var settings = _store.LoadSettings();
                if (!settings.IsConfigured)
                {
                    LogAi("TryComplete", "skipped", started, "unconfigured");
                    return AiChatResult.Fail("مدل پیکربندی نشده است.", AiConnectionStatus.Offline());
                }

                var result = await _provider.CompleteAsync(settings, request, cancellationToken).ConfigureAwait(false);
                if (result.Succeeded)
                    _lastStatus = result.Status;
                else
                    _lastStatus = AiConnectionStatus.Offline(result.Error);
                LogAi("TryComplete", result.Succeeded ? "success" : "fallback", started, result.Succeeded ? "model" : "offline");
                return result;
            }
            catch (Exception)
            {
                _lastStatus = AiConnectionStatus.Offline();
                LogAi("TryComplete", "fallback", started, "error");
                return AiChatResult.Fail("ارتباط با مدل برقرار نشد. منطق داخلی فعال است.", _lastStatus);
            }
        }

        private static void LogAi(string operation, string outcome, long started, string mode)
        {
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Category = "Ai.Orchestrator",
                Operation = operation,
                Outcome = outcome,
                DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                Context = new Dictionary<string, string> { ["mode"] = mode }
            });
        }

        public bool CanUseModel
        {
            get
            {
                try
                {
                    return _store.LoadSettings().IsConfigured;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }
    }
}
