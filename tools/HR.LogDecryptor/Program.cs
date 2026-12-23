using System.Security.Cryptography;
using System.Text;
using HR.Services.Logging;

namespace HR.LogDecryptor
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length == 0 || IsHelp(args[0]))
                {
                    PrintHelp();
                    return args.Length == 0 ? 1 : 0;
                }

                return args[0] switch
                {
                    "keygen" => KeyGen(Parse(args)),
                    "verify" => Verify(Parse(args)),
                    "decrypt" => Decrypt(Parse(args)),
                    _ => Fail($"دستور ناشناخته: {args[0]}")
                };
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 2;
            }
        }

        private static int KeyGen(Dictionary<string, string> options)
        {
            if (!options.TryGetValue("out-dir", out var outDir) || string.IsNullOrWhiteSpace(outDir))
                return Fail("مسیر خروجی با --out-dir لازم است. کلیدها را خارج از مخزن ذخیره کنید.");

            var bits = 4096;
            if (options.TryGetValue("bits", out var bitsText) && !int.TryParse(bitsText, out bits))
                return Fail("مقدار --bits نامعتبر است.");
            if (bits is not (3072 or 4096))
                return Fail("اندازه کلید باید ۳۰۷۲ یا ۴۰۹۶ بیت باشد.");

            var fullOut = Path.GetFullPath(outDir);
            Directory.CreateDirectory(fullOut);

            using var rsa = RSA.Create(bits);
            var publicPem = rsa.ExportRSAPublicKeyPem();
            var publicPath = Path.Combine(fullOut, "public.pem");
            var privatePath = Path.Combine(fullOut, "private.pem");
            File.WriteAllText(publicPath, publicPem + Environment.NewLine);

            string? passphrase = null;
            if (options.ContainsKey("passphrase-stdin"))
            {
                passphrase = Console.In.ReadLine();
            }
            else if (options.ContainsKey("interactive-passphrase"))
            {
                Console.Write("Passphrase for private.pem (empty = unencrypted): ");
                passphrase = ReadPassphrase();
            }

            string privatePem;
            if (!string.IsNullOrEmpty(passphrase))
            {
                var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 210_000);
                privatePem = rsa.ExportEncryptedPkcs8PrivateKeyPem(passphrase, pbe);
            }
            else
            {
                privatePem = rsa.ExportPkcs8PrivateKeyPem();
            }

            File.WriteAllText(privatePath, privatePem + Environment.NewLine);
            TryRestrict(privatePath);

            var keyId = EncryptedLogCrypto.ComputeKeyId(rsa);
            Console.WriteLine("RSA key pair generated.");
            Console.WriteLine("keyId: " + keyId);
            Console.WriteLine("public: " + publicPath);
            Console.WriteLine("private: " + privatePath);
            Console.WriteLine("WARNING: store private.pem offline. Never copy it into the HR app, git, or shared folders.");
            Console.WriteLine("هشدار: private.pem را آفلاین و امن نگه دارید. هرگز آن را داخل برنامه، گیت یا پوشه مشترک نگذارید.");
            return 0;
        }

        private static int Verify(Dictionary<string, string> options)
        {
            if (!options.TryGetValue("public-key", out var path) || string.IsNullOrWhiteSpace(path))
                return Fail("مسیر کلید عمومی با --public-key لازم است.");

            var pem = File.ReadAllText(path);
            using var rsa = EncryptedLogCrypto.ImportPublicKey(pem);
            Console.WriteLine("public key OK");
            Console.WriteLine("bits: " + rsa.KeySize);
            Console.WriteLine("keyId: " + EncryptedLogCrypto.ComputeKeyId(rsa));
            return 0;
        }

        private static int Decrypt(Dictionary<string, string> options)
        {
            if (!options.TryGetValue("private-key", out var keyPath) || string.IsNullOrWhiteSpace(keyPath))
                return Fail("مسیر کلید خصوصی با --private-key لازم است.");
            if (!options.TryGetValue("input", out var input) || string.IsNullOrWhiteSpace(input))
                return Fail("مسیر ورودی با --input لازم است.");

            var pem = File.ReadAllText(keyPath);
            string? passphrase = null;
            if (pem.Contains("ENCRYPTED", StringComparison.Ordinal))
            {
                if (options.ContainsKey("passphrase-stdin"))
                    passphrase = Console.In.ReadLine();
                else
                {
                    Console.Write("Private key passphrase: ");
                    passphrase = ReadPassphrase();
                }
            }

            using var rsa = EncryptedLogCrypto.ImportPrivateKey(pem, passphrase);
            var keyId = EncryptedLogCrypto.ComputeKeyId(rsa);
            options.TryGetValue("filter-category", out var categoryFilter);
            options.TryGetValue("filter-level", out var levelFilter);
            options.TryGetValue("output", out var outputPath);

            var files = ResolveInputs(input);
            var lines = new List<string>();
            var decrypted = 0;
            var skipped = 0;
            var tampered = 0;

            foreach (var file in files)
            {
                foreach (var raw in File.ReadLines(file))
                {
                    if (string.IsNullOrWhiteSpace(raw))
                        continue;

                    EncryptedLogEnvelope envelope;
                    try
                    {
                        envelope = EncryptedLogCrypto.DeserializeEnvelope(raw);
                    }
                    catch (Exception)
                    {
                        tampered++;
                        continue;
                    }

                    if (!string.Equals(envelope.KeyId, keyId, StringComparison.OrdinalIgnoreCase))
                    {
                        skipped++;
                        continue;
                    }

                    EncryptedAuditPayload payload;
                    try
                    {
                        payload = EncryptedLogCrypto.Decrypt(envelope, rsa);
                    }
                    catch (CryptographicException)
                    {
                        tampered++;
                        Console.Error.WriteLine($"tamper/auth failure in {file} seq={envelope.Sequence}");
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(categoryFilter)
                        && payload.Category.IndexOf(categoryFilter, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    if (!string.IsNullOrWhiteSpace(levelFilter)
                        && !string.Equals(payload.Level, levelFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    lines.Add(EncryptedLogCrypto.SerializePayload(payload));
                    decrypted++;
                }
            }

            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                File.WriteAllLines(outputPath, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            else
            {
                foreach (var line in lines)
                    Console.WriteLine(line);
            }

            Console.Error.WriteLine($"decrypted={decrypted} skippedOtherKey={skipped} tamperedOrInvalid={tampered}");
            return tampered > 0 ? 3 : 0;
        }

        private static IReadOnlyList<string> ResolveInputs(string input)
        {
            var full = Path.GetFullPath(input);
            if (File.Exists(full))
                return new[] { full };
            if (Directory.Exists(full))
            {
                return Directory.GetFiles(full, "*.elog.jsonl", SearchOption.AllDirectories)
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
            }

            throw new FileNotFoundException("ورودی لاگ پیدا نشد.", full);
        }

        private static Dictionary<string, string> Parse(string[] args)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < args.Length; i++)
            {
                var token = args[i];
                if (!token.StartsWith("--", StringComparison.Ordinal))
                    continue;
                var key = token[2..];
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    map[key] = args[++i];
                }
                else
                {
                    map[key] = "true";
                }
            }

            return map;
        }

        private static bool IsHelp(string value)
            => value is "-h" or "--help" or "help";

        private static void PrintHelp()
        {
            Console.WriteLine("HR.LogDecryptor — offline owner tool for encrypted HR audit logs");
            Console.WriteLine("  keygen --out-dir <external-path> [--bits 4096] [--passphrase-stdin] [--interactive-passphrase]");
            Console.WriteLine("  verify --public-key <public.pem>");
            Console.WriteLine("  decrypt --private-key <private.pem> --input <file-or-folder> [--output <file.jsonl>] [--filter-category ...] [--filter-level ...] [--passphrase-stdin]");
        }

        private static int Fail(string message)
        {
            Console.Error.WriteLine(message);
            PrintHelp();
            return 1;
        }

        private static string? ReadPassphrase()
        {
            var buffer = new StringBuilder();
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                {
                    Console.WriteLine();
                    break;
                }

                if (key.Key == ConsoleKey.Backspace)
                {
                    if (buffer.Length > 0)
                        buffer.Length--;
                    continue;
                }

                if (!char.IsControl(key.KeyChar))
                    buffer.Append(key.KeyChar);
            }

            return buffer.ToString();
        }

        private static void TryRestrict(string path)
        {
            try
            {
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (Exception)
            {
            }
        }
    }
}
