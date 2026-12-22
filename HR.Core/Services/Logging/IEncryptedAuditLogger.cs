namespace HR.Services.Logging
{
    public interface IEncryptedAuditLogger : IDisposable
    {
        EncryptedLoggingStatus GetStatus();

        void Write(EncryptedAuditWrite entry);

        Task FlushAsync(CancellationToken cancellationToken = default);

        void ReloadSettings();
    }
}
