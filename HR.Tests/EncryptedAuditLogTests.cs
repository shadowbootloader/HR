using System.Security.Cryptography;
using HR.Services.Logging;

namespace HR.Tests;

public class EncryptedAuditLogTests
{
    [Fact]
    public void EncryptedLog_RoundtripsWithOwnerPrivateKeyAndDropsSecrets()
    {
        var root = Path.Combine(Path.GetTempPath(), "hr-logs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var rsa = RSA.Create(2048);
        var publicPem = rsa.ExportSubjectPublicKeyInfoPem();
        var privatePem = rsa.ExportPkcs8PrivateKeyPem();

        try
        {
            using var logger = new EncryptedAuditLogger(publicPem, root);
            Assert.True(logger.HasPublicKey);
            logger.Write(new AuditLogEvent
            {
                Category = "skills.verify",
                Message = "مهارت تأیید شد",
                Actor = "HR",
                Data = new Dictionary<string, string?>
                {
                    ["skill"] = "C#",
                    ["password"] = "should-not-appear",
                    ["apiKey"] = "secret-value"
                }
            });

            var cipher = File.ReadAllText(logger.LogPath);
            Assert.DoesNotContain("مهارت تأیید شد", cipher);
            Assert.DoesNotContain("should-not-appear", cipher);
            Assert.Contains("ciphertext", cipher, StringComparison.OrdinalIgnoreCase);

            var plain = EncryptedLogDecryptor.DecryptFile(logger.LogPath, privatePem);
            var line = Assert.Single(plain);
            Assert.Contains("مهارت تأیید شد", line);
            Assert.Contains("C#", line);
            Assert.DoesNotContain("should-not-appear", line);
            Assert.DoesNotContain("secret-value", line);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
