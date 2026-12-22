using System.Security.Cryptography;
using HR.Services.Auth;

namespace HR.Services.Logging
{
    /// <summary>
    /// منطق صفحه تنظیمات لاگ رمزنگاری‌شده. تغییر کلید و آزمون نوشتن فقط برای مدیر است.
    /// </summary>
    public sealed class EncryptedLoggingWorkspaceService
    {
        public const string PrivateKeyRejectedMessage =
            "ورود کلید خصوصی مجاز نیست. فقط کلید عمومی (public.pem) را وارد کنید.";
        public const string EmptyPublicKeyMessage = "کلید عمومی خالی است.";
        public const string InvalidPublicKeyMessage = "کلید عمومی معتبر نیست یا اندازه آن کمتر از ۳۰۷۲ بیت است.";
        public const string HealthWrittenMessage = "رکورد سلامت رمزنگاری‌شده نوشته شد.";
        public const string HealthSkippedMessage = "لاگ رمزنگاری‌شده فعال نیست. ابتدا کلید عمومی را وارد کنید.";

        private readonly EncryptedLogStore _store;
        private readonly IEncryptedAuditLogger _logger;

        public EncryptedLoggingWorkspaceService(EncryptedLogStore store, IEncryptedAuditLogger logger)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public static bool CanManage => AuthSession.Current?.IsAdmin == true;

        public EncryptedLoggingStatus LoadStatus()
        {
            AccessGuard.RequireAuthenticated();
            return _logger.GetStatus();
        }

        public EncryptedLogSettings LoadSettings()
        {
            AccessGuard.RequireAdmin();
            return _store.LoadSettings();
        }

        public void ImportPublicKey(string pem)
        {
            AccessGuard.RequireAdmin();
            if (string.IsNullOrWhiteSpace(pem))
                throw new InvalidOperationException(EmptyPublicKeyMessage);

            try
            {
                EncryptedLogCrypto.RejectPrivateKeyMaterial(pem);
                using var rsa = EncryptedLogCrypto.ImportPublicKey(pem);
            }
            catch (CryptographicException ex) when (ex.Message.Contains("خصوصی", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(PrivateKeyRejectedMessage);
            }
            catch (Exception)
            {
                throw new InvalidOperationException(InvalidPublicKeyMessage);
            }

            var settings = _store.LoadSettings();
            settings.PublicKeyPem = pem.Trim();
            _store.SaveSettings(settings);
            _logger.ReloadSettings();
            EncryptedAudit.Info("Logging.Settings", "ImportPublicKey", "public key imported");
        }

        public void SetEnabled(bool enabled)
        {
            AccessGuard.RequireAdmin();
            var settings = _store.LoadSettings();
            settings.Enabled = enabled;
            _store.SaveSettings(settings);
            _logger.ReloadSettings();
            EncryptedAudit.Info("Logging.Settings", enabled ? "Enable" : "Disable");
        }

        public async Task<string> WriteHealthRecordAsync(CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAdmin();
            var status = _logger.GetStatus();
            if (!status.IsOperational)
                return HealthSkippedMessage;

            _logger.Write(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = "Logging.Health",
                Operation = "HealthCheck",
                Outcome = "success",
                Message = "synthetic-health",
                Context = new Dictionary<string, string> { ["probe"] = "ok" }
            });
            await _logger.FlushAsync(cancellationToken).ConfigureAwait(false);
            return HealthWrittenMessage;
        }
    }
}
