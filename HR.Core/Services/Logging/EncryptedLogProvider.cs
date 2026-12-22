using Microsoft.Extensions.Logging;

namespace HR.Services.Logging
{
    /// <summary>
    /// همهٔ فراخوانی‌های <see cref="ILogger"/> را به فروشگاه لاگ رمزنگاری‌شده می‌فرستد.
    /// </summary>
    public sealed class EncryptedLogProvider : ILoggerProvider
    {
        private readonly IEncryptedAuditLogger _audit;

        public EncryptedLogProvider(IEncryptedAuditLogger audit)
        {
            _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        }

        public ILogger CreateLogger(string categoryName)
            => new EncryptedMsLogger(categoryName, _audit);

        public void Dispose()
        {
        }

        private sealed class EncryptedMsLogger : ILogger
        {
            private readonly string _category;
            private readonly IEncryptedAuditLogger _audit;

            public EncryptedMsLogger(string category, IEncryptedAuditLogger audit)
            {
                _category = category;
                _audit = audit;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel) || formatter == null)
                    return;

                try
                {
                    var message = formatter(state, exception);
                    _audit.Write(new EncryptedAuditWrite
                    {
                        Level = logLevel.ToString(),
                        Category = _category,
                        Operation = eventId.Id == 0 ? "ILogger" : eventId.Name ?? eventId.Id.ToString(),
                        Message = message,
                        Outcome = exception == null ? "logged" : "exception",
                        Exception = exception,
                        Context = eventId.Id == 0
                            ? null
                            : new Dictionary<string, string> { ["eventId"] = eventId.Id.ToString() }
                    });
                }
                catch (Exception)
                {
                }
            }

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();
                public void Dispose()
                {
                }
            }
        }
    }
}
