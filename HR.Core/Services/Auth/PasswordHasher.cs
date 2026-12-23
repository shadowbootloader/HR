using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace HR.Services.Auth
{
    /// <summary>نتیجهٔ بررسی رمز عبور.</summary>
    public enum PasswordVerifyResult
    {
        /// <summary>رمز خالی است یا هیچ هشی ذخیره نشده.</summary>
        Invalid,

        /// <summary>رمز نادرست است.</summary>
        Failed,

        /// <summary>رمز درست است و هش با پارامترهای فعلی ساخته شده.</summary>
        Success,

        /// <summary>رمز درست است ولی هش قدیمی است؛ باید دوباره هش شود.</summary>
        SuccessNeedsRehash
    }

    /// <summary>
    /// هش رمز با Argon2id در قالب استاندارد PHC:
    /// <c>$argon2id$v=19$m=19456,t=2,p=1$&lt;salt&gt;$&lt;hash&gt;</c>
    /// هش‌های قدیمی PBKDF2-SHA256 هم خوانده می‌شوند تا کاربران فعلی بیرون نمانند.
    /// </summary>
    public static class PasswordHasher
    {
        // پایهٔ توصیه‌شدهٔ OWASP برای Argon2id: ۱۹ مگابایت حافظه، ۲ دور، ۱ رشته.
        private const int CurrentMemoryKib = 19_456;
        private const int CurrentIterations = 2;
        private const int CurrentParallelism = 1;

        private const int SaltBytes = 16;
        private const int HashBytes = 32;

        private const string Algorithm = "argon2id";
        private const int AlgorithmVersion = 19;

        // سقف و کف پارامترها: یک ردیف دست‌کاری‌شده در دیتابیس نباید بتواند ورود را
        // دقیقه‌ها معلق کند (مثلاً m=999999999) و نباید هم بی‌اثر شود (m=1).
        private const int MinMemoryKib = 8_192;
        private const int MaxMemoryKib = 1_048_576;
        private const int MinIterations = 1;
        private const int MaxIterations = 16;
        private const int MinParallelism = 1;
        private const int MaxParallelism = 8;

        private const int MaxPasswordLength = 1_024;

        // برای یکسان‌سازی زمان پاسخ وقتی نام کاربری وجود ندارد؛ فقط یک بار ساخته می‌شود.
        private static readonly Lazy<string> DummyHash = new(() => Hash("timing-equalizer-not-a-real-password"));

        /// <summary>رمز را هش می‌کند و رشتهٔ خودتوصیف PHC برمی‌گرداند.</summary>
        public static string Hash(string password)
        {
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("رمز عبور خالی است.", nameof(password));
            if (password.Length > MaxPasswordLength)
                throw new ArgumentException($"رمز عبور بیش از {MaxPasswordLength} نویسه است.", nameof(password));

            var salt = RandomNumberGenerator.GetBytes(SaltBytes);
            var hash = Derive(password, salt, CurrentMemoryKib, CurrentIterations, CurrentParallelism, HashBytes);

            return $"${Algorithm}$v={AlgorithmVersion}$m={CurrentMemoryKib},t={CurrentIterations},p={CurrentParallelism}${Encode(salt)}${Encode(hash)}";
        }

        /// <summary>
        /// رمز را با هش ذخیره‌شده مقایسه می‌کند. مسیر Argon2id اولویت دارد؛
        /// اگر خالی بود مسیر قدیمی PBKDF2 امتحان می‌شود.
        /// </summary>
        public static PasswordVerifyResult Verify(
            string? password,
            string? encodedHash,
            byte[]? legacyHash,
            byte[]? legacySalt,
            int legacyIterations)
        {
            if (string.IsNullOrEmpty(password))
                return PasswordVerifyResult.Invalid;

            if (!string.IsNullOrWhiteSpace(encodedHash))
                return VerifyEncoded(password, encodedHash);

            if (legacyHash is { Length: > 0 } && legacySalt is { Length: > 0 } && legacyIterations > 0)
            {
                var rounds = Math.Clamp(legacyIterations, 1, 5_000_000);
                var actual = Rfc2898DeriveBytes.Pbkdf2(
                    password, legacySalt, rounds, HashAlgorithmName.SHA256, legacyHash.Length);

                return CryptographicOperations.FixedTimeEquals(actual, legacyHash)
                    ? PasswordVerifyResult.SuccessNeedsRehash
                    : PasswordVerifyResult.Failed;
            }

            return PasswordVerifyResult.Invalid;
        }

        /// <summary>
        /// همان هزینهٔ محاسباتی یک ورود واقعی را می‌پردازد تا زمان پاسخ لو ندهد
        /// که نام کاربری وجود دارد یا نه. نتیجه‌اش استفاده نمی‌شود.
        /// </summary>
        public static void BurnComparableTime(string? password)
        {
            // Konscious.Argon2id rejects an empty password; a missing password must still
            // pay the same hash cost so unknown-user timing does not leak.
            var value = string.IsNullOrEmpty(password) ? "timing-equalizer-empty-password" : password;
            VerifyEncoded(value, DummyHash.Value);
        }

        private static PasswordVerifyResult VerifyEncoded(string password, string encodedHash)
        {
            // قالب: $argon2id$v=19$m=19456,t=2,p=1$<salt>$<hash>
            var parts = encodedHash.Split('$');
            if (parts.Length != 6 || parts[0].Length != 0)
                return PasswordVerifyResult.Failed;

            if (!string.Equals(parts[1], Algorithm, StringComparison.Ordinal))
                return PasswordVerifyResult.Failed;

            if (!TryParseVersion(parts[2], out var version) || version != AlgorithmVersion)
                return PasswordVerifyResult.Failed;

            if (!TryParseParameters(parts[3], out var memoryKib, out var iterations, out var parallelism))
                return PasswordVerifyResult.Failed;

            if (!TryDecode(parts[4], out var salt) || salt.Length < 8)
                return PasswordVerifyResult.Failed;

            if (!TryDecode(parts[5], out var expected) || expected.Length is < 16 or > 64)
                return PasswordVerifyResult.Failed;

            var actual = Derive(password, salt, memoryKib, iterations, parallelism, expected.Length);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                return PasswordVerifyResult.Failed;

            return IsCurrent(memoryKib, iterations, parallelism, expected.Length)
                ? PasswordVerifyResult.Success
                : PasswordVerifyResult.SuccessNeedsRehash;
        }

        private static byte[] Derive(
            string password, byte[] salt, int memoryKib, int iterations, int parallelism, int hashBytes)
        {
            using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
            {
                Salt = salt,
                MemorySize = memoryKib,
                Iterations = iterations,
                DegreeOfParallelism = parallelism
            };

            return argon2.GetBytes(hashBytes);
        }

        private static bool IsCurrent(int memoryKib, int iterations, int parallelism, int hashBytes)
            => memoryKib >= CurrentMemoryKib
               && iterations >= CurrentIterations
               && parallelism >= CurrentParallelism
               && hashBytes >= HashBytes;

        private static bool TryParseVersion(string text, out int version)
        {
            version = 0;
            return text.Length > 2
                   && text[0] == 'v'
                   && text[1] == '='
                   && int.TryParse(text.AsSpan(2), out version);
        }

        private static bool TryParseParameters(string text, out int memoryKib, out int iterations, out int parallelism)
        {
            memoryKib = iterations = parallelism = 0;

            foreach (var pair in text.Split(','))
            {
                var separator = pair.IndexOf('=');
                if (separator <= 0) return false;

                var key = pair.AsSpan(0, separator);
                if (!int.TryParse(pair.AsSpan(separator + 1), out var value)) return false;

                if (key.SequenceEqual("m")) memoryKib = value;
                else if (key.SequenceEqual("t")) iterations = value;
                else if (key.SequenceEqual("p")) parallelism = value;
                else return false;
            }

            memoryKib = Math.Clamp(memoryKib, MinMemoryKib, MaxMemoryKib);
            iterations = Math.Clamp(iterations, MinIterations, MaxIterations);
            parallelism = Math.Clamp(parallelism, MinParallelism, MaxParallelism);

            return memoryKib > 0 && iterations > 0 && parallelism > 0;
        }

        private static string Encode(ReadOnlySpan<byte> data) => Convert.ToBase64String(data).TrimEnd('=');

        private static bool TryDecode(string text, out byte[] bytes)
        {
            // PHC بدون padding است؛ Convert نیاز به padding دارد.
            var padding = (4 - text.Length % 4) % 4;
            try
            {
                bytes = Convert.FromBase64String(padding == 0 ? text : text + new string('=', padding));
                return true;
            }
            catch (FormatException)
            {
                bytes = Array.Empty<byte>();
                return false;
            }
        }
    }
}