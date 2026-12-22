using System.Text.Json;
using System.Text.RegularExpressions;

namespace HR.Services.Ai
{
    internal static class AiJson
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public static T? TryDeserialize<T>(string? content) where T : class
        {
            var json = ExtractJson(content);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                return JsonSerializer.Deserialize<T>(json, Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static string ExtractJson(string? content)
        {
            if (string.IsNullOrWhiteSpace(content))
                return string.Empty;

            var text = content.Trim();
            var fence = Regex.Match(text, "```(?:json)?\\s*([\\s\\S]*?)```", RegexOptions.IgnoreCase);
            if (fence.Success)
                text = fence.Groups[1].Value.Trim();

            var objectStart = text.IndexOf('{');
            var arrayStart = text.IndexOf('[');
            var start = -1;
            if (objectStart >= 0 && (arrayStart < 0 || objectStart < arrayStart))
                start = objectStart;
            else if (arrayStart >= 0)
                start = arrayStart;

            if (start < 0)
                return text;

            var endObject = text.LastIndexOf('}');
            var endArray = text.LastIndexOf(']');
            var end = Math.Max(endObject, endArray);
            if (end <= start)
                return text[start..];
            return text[start..(end + 1)];
        }
    }
}
