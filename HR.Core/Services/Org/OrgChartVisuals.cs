using System.Globalization;

namespace HR.Services.Org
{
    /// <summary>
    /// رنگ ثابت دپارتمان، حروف اول نام و انتخاب تصویر گره. بدون وابستگی به WPF.
    /// </summary>
    public static class OrgChartVisuals
    {
        public const string VacantInitials = "خالی";
        public const string DepartmentFallback = "سازمان";
        public const string PersonFallback = "؟";

        /// <summary>پالت نئون خوانا روی زمینه تیره. ترتیب ثابت است تا رنگ هر دپارتمان عوض نشود.</summary>
        public static readonly OrgChartAccent[] Palette =
        {
            new(0x22, 0xD3, 0xEE),
            new(0xA7, 0x8B, 0xFA),
            new(0x34, 0xD3, 0x99),
            new(0xFB, 0xBF, 0x24),
            new(0xF4, 0x72, 0xB6),
            new(0x60, 0xA5, 0xFA),
            new(0xFB, 0x71, 0x85),
            new(0x2D, 0xD4, 0xBF),
            new(0xC0, 0x84, 0xFC),
            new(0x4A, 0xDE, 0x80),
            new(0xF9, 0x73, 0x16),
            new(0x38, 0xBD, 0xF8)
        };

        public static OrgChartAccent AccentFor(short? departmentId)
        {
            var key = departmentId ?? 0;
            var index = StableIndex(key, Palette.Length);
            return Palette[index];
        }

        public static int StableIndex(short departmentId, int paletteSize)
        {
            if (paletteSize <= 0)
                throw new ArgumentOutOfRangeException(nameof(paletteSize));

            unchecked
            {
                uint hash = 2166136261;
                hash ^= (ushort)departmentId;
                hash *= 16777619;
                hash ^= (uint)(departmentId >> 8) & 0xFF;
                hash *= 16777619;
                return (int)(hash % (uint)paletteSize);
            }
        }

        public static string Initials(string? name, string? kind = null)
        {
            if (string.Equals(kind, "vacant", StringComparison.Ordinal))
                return VacantInitials;

            var trimmed = (name ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                return kind is "department" or "root" ? DepartmentFallback : PersonFallback;
            }

            var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
                return FirstGlyph(parts[0]);

            return FirstGlyph(parts[0]) + FirstGlyph(parts[^1]);
        }

        public static string? ImagePathFor(OrgBox node)
        {
            if (node == null)
                return null;
            if (node.Kind == "vacant")
                return null;
            return string.IsNullOrWhiteSpace(node.LogoPath) ? null : node.LogoPath.Trim();
        }

        public static bool IsDepartmentHeader(string? kind)
            => kind is "department" or "root";

        private static string FirstGlyph(string value)
        {
            if (string.IsNullOrEmpty(value))
                return PersonFallback;

            var enumerator = StringInfo.GetTextElementEnumerator(value);
            return enumerator.MoveNext()
                ? enumerator.GetTextElement()
                : PersonFallback;
        }
    }

    public readonly record struct OrgChartAccent(byte R, byte G, byte B)
    {
        public string Hex => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");
    }
}
