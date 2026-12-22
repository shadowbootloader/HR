using System.Security.Cryptography;
using System.Text.Json;

namespace HR.Services.Logging
{
    /// <summary>
    /// رمزنگاری ترکیبی استاندارد: AES-256-GCM برای محموله و RSA-OAEP-SHA256 برای پیچیدن کلید محتوا.
    /// فقط از <see cref="System.Security.Cryptography"/> استفاده می‌شود.
    /// </summary>
    public static class EncryptedLogCrypto
    {
        public const int AesKeySizeBytes = 32;
        public const int NonceSizeBytes = 12;
        public const int TagSizeBytes = 16;
        public const int MinimumRsaBits = 3072;

        private static readonly JsonSerializerOptions EnvelopeJson = new()
        {
            PropertyNamingPolicy = null,
            WriteIndented = false
        };

        public static readonly JsonSerializerOptions PayloadJson = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false
        };

        public static string ComputeKeyId(RSA rsa)
        {
            ArgumentNullException.ThrowIfNull(rsa);
            var spki = rsa.ExportSubjectPublicKeyInfo();
            return Convert.ToHexString(SHA256.HashData(spki)).ToLowerInvariant();
        }

        public static RSA ImportPublicKey(string pem)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pem);
            RejectPrivateKeyMaterial(pem);
            var rsa = RSA.Create();
            try
            {
                rsa.ImportFromPem(pem);
                EnsurePublicOnly(rsa);
                EnsureKeySize(rsa);
                return rsa;
            }
            catch
            {
                rsa.Dispose();
                throw;
            }
        }

        public static RSA ImportPrivateKey(string pem, string? passphrase = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pem);
            var rsa = RSA.Create();
            try
            {
                if (!string.IsNullOrEmpty(passphrase) || pem.Contains("ENCRYPTED", StringComparison.Ordinal))
                    rsa.ImportFromEncryptedPem(pem, passphrase ?? string.Empty);
                else
                    rsa.ImportFromPem(pem);

                EnsureKeySize(rsa);
                return rsa;
            }
            catch
            {
                rsa.Dispose();
                throw;
            }
        }

        public static void RejectPrivateKeyMaterial(string pem)
        {
            if (pem.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
            {
                throw new CryptographicException(
                    "ورود کلید خصوصی مجاز نیست. فقط کلید عمومی (public.pem) را وارد کنید.");
            }
        }

        public static EncryptedLogEnvelope Encrypt(
            EncryptedAuditPayload payload,
            RSA publicKey,
            string keyId,
            long sequence,
            string bucket)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(publicKey);
            ArgumentException.ThrowIfNullOrWhiteSpace(keyId);

            SecretRedactor.RedactPayload(payload);
            var utf8 = JsonSerializer.SerializeToUtf8Bytes(payload, PayloadJson);
            return EncryptBytes(utf8, publicKey, keyId, sequence, bucket);
        }

        public static EncryptedLogEnvelope EncryptBytes(
            ReadOnlySpan<byte> plaintext,
            RSA publicKey,
            string keyId,
            long sequence,
            string bucket)
        {
            ArgumentNullException.ThrowIfNull(publicKey);
            EnsureKeySize(publicKey);

            var cek = RandomNumberGenerator.GetBytes(AesKeySizeBytes);
            var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[TagSizeBytes];
            try
            {
                using (var aes = new AesGcm(cek, TagSizeBytes))
                    aes.Encrypt(nonce, plaintext, ciphertext, tag);

                var wrapped = publicKey.Encrypt(cek, RSAEncryptionPadding.OaepSHA256);
                return new EncryptedLogEnvelope
                {
                    SchemaVersion = EncryptedLogEnvelope.CurrentSchemaVersion,
                    KeyId = keyId,
                    Bucket = bucket,
                    Sequence = sequence,
                    WrappedCek = Convert.ToBase64String(wrapped),
                    Nonce = Convert.ToBase64String(nonce),
                    Tag = Convert.ToBase64String(tag),
                    Ciphertext = Convert.ToBase64String(ciphertext)
                };
            }
            finally
            {
                CryptographicOperations.ZeroMemory(cek);
            }
        }

        public static EncryptedAuditPayload Decrypt(EncryptedLogEnvelope envelope, RSA privateKey)
        {
            var utf8 = DecryptBytes(envelope, privateKey);
            var payload = JsonSerializer.Deserialize<EncryptedAuditPayload>(utf8, PayloadJson)
                ?? throw new CryptographicException("محموله لاگ پس از رمزگشایی خالی است.");
            return payload;
        }

        public static byte[] DecryptBytes(EncryptedLogEnvelope envelope, RSA privateKey)
        {
            ArgumentNullException.ThrowIfNull(envelope);
            ArgumentNullException.ThrowIfNull(privateKey);

            if (envelope.SchemaVersion != EncryptedLogEnvelope.CurrentSchemaVersion)
                throw new CryptographicException("نسخه پاکت لاگ پشتیبانی نمی‌شود.");

            var actualKeyId = ComputeKeyId(privateKey);
            if (!string.Equals(envelope.KeyId, actualKeyId, StringComparison.OrdinalIgnoreCase))
                throw new CryptographicException("اثر انگشت کلید با این رکورد هم‌خوان نیست.");

            var wrapped = Convert.FromBase64String(envelope.WrappedCek);
            var nonce = Convert.FromBase64String(envelope.Nonce);
            var tag = Convert.FromBase64String(envelope.Tag);
            var ciphertext = Convert.FromBase64String(envelope.Ciphertext);

            if (nonce.Length != NonceSizeBytes)
                throw new CryptographicException("طول nonce نامعتبر است.");
            if (tag.Length != TagSizeBytes)
                throw new CryptographicException("طول برچسب احراز هویت نامعتبر است.");

            var cek = privateKey.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256);
            try
            {
                if (cek.Length != AesKeySizeBytes)
                    throw new CryptographicException("طول کلید محتوا نامعتبر است.");

                var plaintext = new byte[ciphertext.Length];
                using (var aes = new AesGcm(cek, TagSizeBytes))
                    aes.Decrypt(nonce, ciphertext, tag, plaintext);
                return plaintext;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(cek);
            }
        }

        public static string SerializeEnvelope(EncryptedLogEnvelope envelope)
            => JsonSerializer.Serialize(envelope, EnvelopeJson);

        public static EncryptedLogEnvelope DeserializeEnvelope(string line)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(line);
            return JsonSerializer.Deserialize<EncryptedLogEnvelope>(line, EnvelopeJson)
                ?? throw new CryptographicException("خط پاکت لاگ نامعتبر است.");
        }

        public static string SerializePayload(EncryptedAuditPayload payload)
            => JsonSerializer.Serialize(payload, PayloadJson);

        public static void EnsureKeySize(RSA rsa)
        {
            if (rsa.KeySize < MinimumRsaBits)
            {
                throw new CryptographicException(
                    $"کلید RSA باید حداقل {MinimumRsaBits} بیت باشد. اندازه فعلی: {rsa.KeySize}.");
            }
        }

        private static void EnsurePublicOnly(RSA rsa)
        {
            try
            {
                _ = rsa.ExportParameters(includePrivateParameters: true);
                throw new CryptographicException(
                    "ورود کلید خصوصی مجاز نیست. فقط کلید عمومی (public.pem) را وارد کنید.");
            }
            catch (CryptographicException ex) when (ex.Message.Contains("خصوصی", StringComparison.Ordinal))
            {
                throw;
            }
            catch (CryptographicException)
            {
                // کلید فقط عمومی است.
            }
        }
    }
}
