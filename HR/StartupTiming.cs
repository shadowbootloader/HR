using System.Diagnostics;
using HR.Services.Logging;

namespace HR
{
    /// <summary>
    /// نشانه‌های سبک راه‌اندازی. فقط نام مرحله و میلی‌ثانیه از شروع فرآیند ثبت می‌شود.
    /// </summary>
    internal static class StartupTiming
    {
        private static readonly DateTime ProcessStartedUtc = ReadProcessStartUtc();

        public static void Mark(string stage)
        {
            var elapsedMs = (long)Math.Max(0, (DateTime.UtcNow - ProcessStartedUtc).TotalMilliseconds);
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = "HR.Startup",
                Operation = stage,
                Outcome = "success",
                Context = new Dictionary<string, string>
                {
                    ["elapsedMs"] = elapsedMs.ToString()
                }
            });
        }

        private static DateTime ReadProcessStartUtc()
        {
            try
            {
                return Process.GetCurrentProcess().StartTime.ToUniversalTime();
            }
            catch (Exception)
            {
                return DateTime.UtcNow;
            }
        }
    }
}
