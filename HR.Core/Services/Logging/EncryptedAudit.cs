using System.Diagnostics;
using HR.Services.Auth;
using System.Threading.Tasks;

namespace HR.Services.Logging
{
    /// <summary>
    /// نقطهٔ دسترسی سراسری برای ثبت رویداد. اگر لاگر آماده نباشد هیچ کاری نمی‌کند و استثنا پرتاب نمی‌کند.
    /// </summary>
    public static class EncryptedAudit
    {
        private static IEncryptedAuditLogger? _current;

        public static IEncryptedAuditLogger? Current
        {
            get => _current;
            set => _current = value;
        }

        public static void ResetForTests() => _current = null;

        public static void Write(EncryptedAuditWrite entry)
        {
            try { _current?.Write(entry); }
            catch (Exception) { }
        }

        public static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(5);

        /// <summary>
        /// یک رویداد را می‌نویسد و تأیید دیسک را برمی‌گرداند. هرگز استثنا پرتاب نمی‌کند.
        /// اگر لاگر نباشد، پرتاب کند، یا تا مهلت تأیید نکند، نتیجه نادرست است.
        /// توکن لغو فراخوان به این انتظار وصل نمی‌شود.
        /// </summary>
        public static async Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry)
        {
            try
            {
                var current = _current;
                if (current == null)
                    return false;

                var confirmTask = current.WriteAndConfirmAsync(entry);
                var finished = await Task.WhenAny(confirmTask, Task.Delay(ConfirmTimeout)).ConfigureAwait(false);
                if (finished != confirmTask)
                    return false;
                return await confirmTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void Info(string category, string operation, string? message = null, string? outcome = "success")
            => Write(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = category,
                Operation = operation,
                Message = message,
                Outcome = outcome
            });

        public static void AccessDenied(string operation, Exception exception)
            => Write(new EncryptedAuditWrite
            {
                Level = "Warning",
                Category = "Auth.Access",
                Operation = operation,
                Outcome = "denied",
                Message = exception.Message,
                Exception = exception
            });

        public static void Failure(string category, string operation, Exception exception, string? entityType = null, string? entityId = null)
            => Write(new EncryptedAuditWrite
            {
                Level = "Error",
                Category = category,
                Operation = operation,
                EntityType = entityType,
                EntityId = entityId,
                Outcome = "failure",
                Message = exception.Message,
                Exception = exception
            });

        public static async Task<T> WatchAsync<T>(
            string category,
            string operation,
            string entityType,
            Func<Task<T>> work,
            string? entityId = null,
            IReadOnlyDictionary<string, string>? context = null)
        {
            ArgumentNullException.ThrowIfNull(work);
            var started = Stopwatch.GetTimestamp();
            try
            {
                var result = await work().ConfigureAwait(false);
                Write(new EncryptedAuditWrite
                {
                    Level = "Information",
                    Category = category,
                    Operation = operation,
                    EntityType = entityType,
                    EntityId = entityId,
                    DurationMs = ElapsedMs(started),
                    Outcome = "success",
                    Context = context
                });
                return result;
            }
            catch (Exception ex)
            {
                Write(new EncryptedAuditWrite
                {
                    Level = ex is UnauthorizedAccessException ? "Warning" : "Error",
                    Category = category,
                    Operation = operation,
                    EntityType = entityType,
                    EntityId = entityId,
                    DurationMs = ElapsedMs(started),
                    Outcome = ex is UnauthorizedAccessException ? "denied" : "failure",
                    Message = ex.Message,
                    Exception = ex,
                    Context = context,
                    ActorUser = AuthSession.Current?.Username,
                    ActorRole = AuthSession.Current?.RoleLabel
                });
                throw;
            }
        }

        /// <summary>
        /// مثل <see cref="WatchAsync{T}"/> است، با این تفاوت که موفقیت فقط وقتی نوشته می‌شود که کار <c>RecordSuccess</c> را درست برگرداند.
        /// شکست و رد دسترسی مثل قبل ثبت می‌شوند.
        /// </summary>
        public static async Task<T> WatchOutcomeAsync<T>(
            string category,
            string operation,
            string entityType,
            Func<Task<(T Result, bool RecordSuccess)>> work,
            string? entityId = null,
            IReadOnlyDictionary<string, string>? context = null)
        {
            ArgumentNullException.ThrowIfNull(work);
            var started = Stopwatch.GetTimestamp();
            try
            {
                var outcome = await work().ConfigureAwait(false);
                if (outcome.RecordSuccess)
                {
                    Write(new EncryptedAuditWrite
                    {
                        Level = "Information",
                        Category = category,
                        Operation = operation,
                        EntityType = entityType,
                        EntityId = entityId,
                        DurationMs = ElapsedMs(started),
                        Outcome = "success",
                        Context = context
                    });
                }

                return outcome.Result;
            }
            catch (Exception ex)
            {
                Write(new EncryptedAuditWrite
                {
                    Level = ex is UnauthorizedAccessException ? "Warning" : "Error",
                    Category = category,
                    Operation = operation,
                    EntityType = entityType,
                    EntityId = entityId,
                    DurationMs = ElapsedMs(started),
                    Outcome = ex is UnauthorizedAccessException ? "denied" : "failure",
                    Message = ex.Message,
                    Exception = ex,
                    Context = context,
                    ActorUser = AuthSession.Current?.Username,
                    ActorRole = AuthSession.Current?.RoleLabel
                });
                throw;
            }
        }

        public static async Task WatchAsync(
            string category,
            string operation,
            string entityType,
            Func<Task> work,
            string? entityId = null)
        {
            await WatchAsync(category, operation, entityType, async () =>
            {
                await work().ConfigureAwait(false);
                return true;
            }, entityId).ConfigureAwait(false);
        }

        private static long ElapsedMs(long started)
            => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }
}
