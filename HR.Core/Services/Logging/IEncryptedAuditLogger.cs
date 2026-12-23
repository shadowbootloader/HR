using System;
using System.Threading;
using System.Threading.Tasks;

namespace HR.Services.Logging
{
    public interface IEncryptedAuditLogger : IDisposable
    {
        EncryptedLoggingStatus GetStatus();

        void Write(EncryptedAuditWrite entry);

        /// <summary>
        /// یک رویداد را می‌نویسد و مشخص می‌کند آیا نوشتن روی دیسک تأیید شد.
        /// پیاده‌سازی پیش‌فرض <see cref="Write"/> را صدا می‌زند تا بدل‌های تست فعلی کامپایل شوند.
        /// </summary>
        Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
        {
            try
            {
                Write(entry);
                return Task.FromResult(true);
            }
            catch (Exception)
            {
                return Task.FromResult(false);
            }
        }

        Task FlushAsync(CancellationToken cancellationToken = default);

        void ReloadSettings();
    }
}
