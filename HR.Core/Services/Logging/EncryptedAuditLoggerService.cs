using System.Security.Cryptography;
using System.Threading.Channels;
using HR.Services.Auth;

namespace HR.Services.Logging
{
    /// <summary>
    /// نویسندهٔ صف پس‌زمینه برای لاگ رمزنگاری‌شده. شکست لاگ هرگز عملیات کسب‌وکار را نمی‌شکند.
    /// بدون کلید عمومی هیچ متن ساده‌ای روی دیسک نوشته نمی‌شود.
    /// </summary>
    public sealed class EncryptedAuditLoggerService : IEncryptedAuditLogger
    {
        private readonly EncryptedLogStore _store;
        private readonly Channel<EncryptedAuditPayload> _channel;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _worker;
        private readonly object _rsaGate = new();
        private RSA? _publicKey;
        private string? _keyId;
        private EncryptedLogSettings _settings;
        private long _sequence;
        private long _queued;
        private long _dropped;
        private long _written;
        private string? _lastError;
        private string? _currentPath;
        private DateTime _currentDayUtc;
        private bool _disposed;

        public EncryptedAuditLoggerService(EncryptedLogStore? store = null)
        {
            _store = store ?? new EncryptedLogStore();
            _settings = _store.LoadSettings();
            _channel = Channel.CreateBounded<EncryptedAuditPayload>(new BoundedChannelOptions(Math.Max(16, _settings.QueueCapacity))
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false
            });
            ReloadPublicKeyUnlocked();
            _worker = Task.Run(ProcessQueueAsync);
        }

        public EncryptedLogStore Store => _store;

        public EncryptedLoggingStatus GetStatus()
        {
            var (count, bytes) = _store.MeasureLogs();
            var hasKey = false;
            string? keyId;
            lock (_rsaGate)
            {
                hasKey = _publicKey != null && !string.IsNullOrWhiteSpace(_keyId);
                keyId = _keyId;
            }

            var enabled = _settings.Enabled;
            var operational = enabled && hasKey;
            var statusText = !hasKey
                ? EncryptedLoggingStatus.MissingPublicKeyText
                : enabled
                    ? EncryptedLoggingStatus.ActiveText
                    : EncryptedLoggingStatus.DisabledText;

            return new EncryptedLoggingStatus
            {
                Enabled = enabled,
                HasPublicKey = hasKey,
                IsOperational = operational,
                StatusText = statusText,
                KeyId = keyId,
                LogFolder = _store.LogDirectory,
                RotatedFileCount = count,
                TotalBytes = bytes,
                QueuedCount = Interlocked.Read(ref _queued),
                DroppedCount = Interlocked.Read(ref _dropped),
                WrittenCount = Interlocked.Read(ref _written),
                LastError = _lastError
            };
        }

        public void Write(EncryptedAuditWrite entry)
        {
            if (_disposed || entry == null)
                return;

            try
            {
                if (!_settings.Enabled)
                {
                    Interlocked.Increment(ref _dropped);
                    return;
                }

                lock (_rsaGate)
                {
                    if (_publicKey == null)
                    {
                        Interlocked.Increment(ref _dropped);
                        return;
                    }
                }

                var payload = ToPayload(entry);
                SecretRedactor.RedactPayload(payload);
                Interlocked.Increment(ref _queued);
                if (!_channel.Writer.TryWrite(payload))
                {
                    Interlocked.Decrement(ref _queued);
                    Interlocked.Increment(ref _dropped);
                }
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _dropped);
                _lastError = ex.GetType().Name;
            }
        }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (Interlocked.Read(ref _queued) > 0 && DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(15, cancellationToken).ConfigureAwait(false);
            }
        }

        public void ReloadSettings()
        {
            _settings = _store.LoadSettings();
            lock (_rsaGate)
                ReloadPublicKeyUnlocked();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            try
            {
                _channel.Writer.TryComplete();
                _cts.Cancel();
                _worker.Wait(TimeSpan.FromSeconds(8));
            }
            catch (Exception)
            {
            }
            finally
            {
                lock (_rsaGate)
                {
                    _publicKey?.Dispose();
                    _publicKey = null;
                }

                _cts.Dispose();
            }
        }

        private async Task ProcessQueueAsync()
        {
            try
            {
                await foreach (var payload in _channel.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
                {
                    try
                    {
                        WriteEnvelope(payload);
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref _dropped);
                        _lastError = ex.GetType().Name;
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _queued);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                while (_channel.Reader.TryRead(out var payload))
                {
                    try { WriteEnvelope(payload); }
                    catch (Exception) { Interlocked.Increment(ref _dropped); }
                    finally { Interlocked.Decrement(ref _queued); }
                }
            }
            catch (Exception ex)
            {
                _lastError = ex.GetType().Name;
            }
        }

        private void WriteEnvelope(EncryptedAuditPayload payload)
        {
            RSA? rsa;
            string? keyId;
            lock (_rsaGate)
            {
                rsa = _publicKey;
                keyId = _keyId;
            }

            if (rsa == null || string.IsNullOrWhiteSpace(keyId) || !_settings.Enabled)
            {
                Interlocked.Increment(ref _dropped);
                return;
            }

            var now = payload.TimestampUtc == default ? DateTime.UtcNow : payload.TimestampUtc;
            var bucket = now.ToString("yyyy-MM-dd");
            var seq = Interlocked.Increment(ref _sequence);
            var envelope = EncryptedLogCrypto.Encrypt(payload, rsa, keyId, seq, bucket);
            var line = EncryptedLogCrypto.SerializeEnvelope(envelope) + Environment.NewLine;
            var path = ResolveCurrentFile(now, line.Length);
            File.AppendAllText(path, line);
            Interlocked.Increment(ref _written);
            ApplyRetention();
        }

        private string ResolveCurrentFile(DateTime utc, int incomingBytes)
        {
            Directory.CreateDirectory(_store.LogDirectory);
            var day = utc.Date;
            if (_currentPath == null || _currentDayUtc != day)
            {
                _currentDayUtc = day;
                _currentPath = Path.Combine(_store.LogDirectory, $"audit-{day:yyyyMMdd}.elog.jsonl");
            }

            if (File.Exists(_currentPath))
            {
                var length = new FileInfo(_currentPath).Length;
                if (length + incomingBytes > _settings.MaxFileBytes)
                {
                    var stamp = utc.ToString("yyyyMMdd-HHmmssfff");
                    _currentPath = Path.Combine(_store.LogDirectory, $"audit-{stamp}.elog.jsonl");
                }
            }

            return _currentPath;
        }

        private void ApplyRetention()
        {
            try
            {
                if (!Directory.Exists(_store.LogDirectory))
                    return;

                var cutoff = DateTime.UtcNow.Date.AddDays(-Math.Max(1, _settings.RetentionDays));
                foreach (var file in Directory.GetFiles(_store.LogDirectory, "*.elog.jsonl"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < cutoff)
                            File.Delete(file);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private void ReloadPublicKeyUnlocked()
        {
            _publicKey?.Dispose();
            _publicKey = null;
            _keyId = null;
            if (string.IsNullOrWhiteSpace(_settings.PublicKeyPem))
                return;

            try
            {
                EncryptedLogCrypto.RejectPrivateKeyMaterial(_settings.PublicKeyPem);
                _publicKey = EncryptedLogCrypto.ImportPublicKey(_settings.PublicKeyPem);
                _keyId = EncryptedLogCrypto.ComputeKeyId(_publicKey);
            }
            catch (Exception ex)
            {
                _publicKey = null;
                _keyId = null;
                _lastError = ex.Message;
            }
        }

        private static EncryptedAuditPayload ToPayload(EncryptedAuditWrite entry)
        {
            var current = AuthSession.Current;
            Dictionary<string, string>? context = null;
            if (entry.Context != null && entry.Context.Count > 0)
                context = new Dictionary<string, string>(entry.Context, StringComparer.Ordinal);

            return new EncryptedAuditPayload
            {
                EventId = Guid.NewGuid().ToString("N"),
                TimestampUtc = DateTime.UtcNow,
                Level = string.IsNullOrWhiteSpace(entry.Level) ? "Information" : entry.Level,
                Category = string.IsNullOrWhiteSpace(entry.Category) ? "HR" : entry.Category,
                ActorUser = entry.ActorUser ?? current?.Username,
                ActorRole = entry.ActorRole ?? current?.RoleLabel,
                Operation = entry.Operation,
                EntityType = entry.EntityType,
                EntityId = entry.EntityId,
                CorrelationId = entry.CorrelationId ?? Guid.NewGuid().ToString("N"),
                DurationMs = entry.DurationMs,
                Outcome = entry.Outcome,
                Message = entry.Message,
                Context = context,
                ExceptionType = entry.Exception?.GetType().FullName,
                ExceptionMessage = entry.Exception?.Message,
                StackTrace = entry.Exception?.ToString()
            };
        }
    }
}
