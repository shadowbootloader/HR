using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HR.Services.Ai
{
    /// <summary>
    /// استخراج متن خام از رزومه txt، docx و pdf بدون وابستگی بومی.
    /// </summary>
    public static class ResumeTextExtractor
    {
        public const string UnsupportedFormatMessage = "فقط فایل‌های pdf، docx و txt پشتیبانی می‌شوند.";
        public const string EmptyFileMessage = "فایل رزومه خالی است یا متن قابل استخراج ندارد.";
        public const string MissingFileMessage = "فایل رزومه یافت نشد.";
        public const long MaxFileBytes = 20 * 1024 * 1024;

        public static async Task<string> ExtractAsync(string filePath, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                throw new InvalidOperationException(MissingFileMessage);

            var info = new FileInfo(filePath);
            if (info.Length <= 0)
                throw new InvalidOperationException(EmptyFileMessage);
            if (info.Length > MaxFileBytes)
                throw new InvalidOperationException("حجم فایل رزومه بیش از حد مجاز است.");

            var extension = Path.GetExtension(filePath);
            await using var stream = File.OpenRead(filePath);
            return await ExtractAsync(stream, extension, cancellationToken).ConfigureAwait(false);
        }

        public static async Task<string> ExtractAsync(
            Stream stream,
            string? extension,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(stream);
            var kind = NormalizeExtension(extension);
            var text = kind switch
            {
                ".txt" => await ReadTextAsync(stream, cancellationToken).ConfigureAwait(false),
                ".docx" => ExtractDocx(stream),
                ".pdf" => ExtractPdf(stream),
                _ => throw new InvalidOperationException(UnsupportedFormatMessage)
            };

            text = NormalizeWhitespace(text);
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException(EmptyFileMessage);
            return text;
        }

        public static string NormalizeExtension(string? extension)
        {
            var value = (extension ?? string.Empty).Trim().ToLowerInvariant();
            if (!value.StartsWith('.'))
                value = "." + value;
            return value;
        }

        private static async Task<string> ReadTextAsync(Stream stream, CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        private static string ExtractDocx(Stream stream)
        {
            using var copy = CopyToMemory(stream);
            using var zip = new ZipArchive(copy, ZipArchiveMode.Read, leaveOpen: true);
            var entry = zip.GetEntry("word/document.xml")
                ?? zip.Entries.FirstOrDefault(item => item.FullName.EndsWith("word/document.xml", StringComparison.OrdinalIgnoreCase));
            if (entry == null)
                throw new InvalidOperationException("ساختار فایل docx معتبر نیست.");

            using var xml = entry.Open();
            var document = XDocument.Load(xml);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var builder = new StringBuilder();
            foreach (var paragraph in document.Descendants(w + "p"))
            {
                var line = string.Concat(paragraph.Descendants(w + "t").Select(item => item.Value));
                if (!string.IsNullOrWhiteSpace(line))
                    builder.AppendLine(line);
            }

            if (builder.Length == 0)
            {
                foreach (var node in document.Descendants(w + "t"))
                    builder.Append(node.Value).Append(' ');
            }

            return builder.ToString();
        }

        private static string ExtractPdf(Stream stream)
        {
            using var copy = CopyToMemory(stream);
            var bytes = copy.ToArray();
            var latin = Encoding.Latin1.GetString(bytes);
            var builder = new StringBuilder();

            foreach (var content in EnumeratePdfContents(bytes, latin))
                ExtractPdfTextOperators(content, builder);

            if (builder.Length == 0)
            {
                // بعضی فایل‌های ساده متن را خارج از جریان فشرده نگه می‌دارند.
                ExtractPdfTextOperators(latin, builder);
            }

            return builder.ToString();
        }

        private static IEnumerable<string> EnumeratePdfContents(byte[] bytes, string latin)
        {
            var index = 0;
            while (index < latin.Length)
            {
                var streamToken = latin.IndexOf("stream", index, StringComparison.Ordinal);
                if (streamToken < 0)
                    yield break;

                var dataStart = streamToken + 6;
                if (dataStart < latin.Length && latin[dataStart] == '\r')
                    dataStart++;
                if (dataStart < latin.Length && latin[dataStart] == '\n')
                    dataStart++;

                var endToken = latin.IndexOf("endstream", dataStart, StringComparison.Ordinal);
                if (endToken < 0)
                    yield break;

                var dictStart = latin.LastIndexOf("<<", streamToken, StringComparison.Ordinal);
                var dictionary = dictStart >= 0 ? latin[dictStart..streamToken] : string.Empty;
                var rawLength = Math.Max(0, endToken - dataStart);
                while (rawLength > 0 && (bytes[dataStart + rawLength - 1] == (byte)'\n' || bytes[dataStart + rawLength - 1] == (byte)'\r'))
                    rawLength--;

                var raw = new byte[rawLength];
                Buffer.BlockCopy(bytes, dataStart, raw, 0, rawLength);
                string decoded;
                if (dictionary.Contains("/FlateDecode", StringComparison.Ordinal))
                    decoded = TryInflate(raw) ?? Encoding.Latin1.GetString(raw);
                else
                    decoded = Encoding.Latin1.GetString(raw);

                yield return decoded;
                index = endToken + 9;
            }
        }

        private static string? TryInflate(byte[] raw)
        {
            try
            {
                using var input = new MemoryStream(raw);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                return Encoding.Latin1.GetString(output.ToArray());
            }
            catch (Exception)
            {
                try
                {
                    using var input = new MemoryStream(raw);
                    using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream();
                    deflate.CopyTo(output);
                    return Encoding.Latin1.GetString(output.ToArray());
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        private static void ExtractPdfTextOperators(string content, StringBuilder builder)
        {
            foreach (Match match in Regex.Matches(content, @"\((?:\\.|[^\\)])*\)\s*Tj"))
                builder.Append(UnescapePdfLiteral(match.Value[..match.Value.LastIndexOf(')')][1..])).Append(' ');

            foreach (Match match in Regex.Matches(content, @"\[(.*?)\]\s*TJ", RegexOptions.Singleline))
            {
                foreach (Match part in Regex.Matches(match.Groups[1].Value, @"\((?:\\.|[^\\)])*\)"))
                    builder.Append(UnescapePdfLiteral(part.Value[1..^1]));
                builder.Append(' ');
            }

            foreach (Match match in Regex.Matches(content, @"<([0-9A-Fa-f]+)>\s*Tj"))
                builder.Append(DecodePdfHex(match.Groups[1].Value)).Append(' ');
        }

        private static string UnescapePdfLiteral(string value)
        {
            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] != '\\' || i + 1 >= value.Length)
                {
                    builder.Append(value[i]);
                    continue;
                }

                var next = value[++i];
                builder.Append(next switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    'b' => '\b',
                    'f' => '\f',
                    '(' => '(',
                    ')' => ')',
                    '\\' => '\\',
                    _ => next
                });
            }

            return builder.ToString();
        }

        private static string DecodePdfHex(string hex)
        {
            if (hex.Length % 2 == 1)
                hex += "0";
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            return Encoding.Latin1.GetString(bytes);
        }

        private static MemoryStream CopyToMemory(Stream stream)
        {
            var copy = new MemoryStream();
            if (stream.CanSeek)
                stream.Position = 0;
            stream.CopyTo(copy);
            copy.Position = 0;
            return copy;
        }

        private static string NormalizeWhitespace(string text)
        {
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            normalized = Regex.Replace(normalized, "[ \t]+", " ");
            normalized = Regex.Replace(normalized, "\n{3,}", "\n\n");
            return normalized.Trim();
        }
    }
}
