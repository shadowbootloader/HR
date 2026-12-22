namespace HR.Services.Ai
{
    /// <summary>
    /// قرارداد قابل تعویض برای مدل زبانی. پیاده‌سازی نباید استثنا را به لایه بالاتر پرتاب کند
    /// مگر برای لغو صریح عملیات.
    /// </summary>
    public interface IAiProvider
    {
        Task<AiConnectionStatus> ProbeAsync(AiConnectionSettings settings, CancellationToken cancellationToken = default);

        Task<AiChatResult> CompleteAsync(
            AiConnectionSettings settings,
            AiChatRequest request,
            CancellationToken cancellationToken = default);
    }
}
