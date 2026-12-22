using System.Text;
using System.Text.RegularExpressions;
using HR.Data.Entities;
using HR.Services.Assessments;

namespace HR.Services.Ai
{
    /// <summary>
    /// بررسی قطعی تطابق نقل‌قول با متن خام رزومه. به مدل زبانی وابسته نیست.
    /// </summary>
    public static class ResumeGroundingCheck
    {
        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var builder = new StringBuilder(value.Length);
            var pendingSpace = false;
            foreach (var raw in value.Trim())
            {
                var ch = raw switch
                {
                    'ي' => 'ی',
                    'ك' => 'ک',
                    '\u200c' => ' ',
                    _ => char.ToLowerInvariant(raw)
                };

                if (char.IsWhiteSpace(ch) || ch is '\r' or '\n' or '\t')
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }

                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }

                builder.Append(ch);
            }

            return builder.ToString();
        }

        public static bool QuoteAppearsInRawText(string? quote, string? rawText)
        {
            var needle = Normalize(quote);
            if (needle.Length < 3)
                return false;
            var haystack = Normalize(rawText);
            return haystack.Contains(needle, StringComparison.Ordinal);
        }

        public static void Apply(ResumeSkillItem skill, string? rawText)
        {
            ArgumentNullException.ThrowIfNull(skill);
            skill.QuoteVerified = QuoteAppearsInRawText(skill.EvidenceQuote, rawText);
        }

        public static void ApplyAll(ResumeExtractionResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            foreach (var skill in result.Skills)
                Apply(skill, result.RawText);
        }

        public static string? FindQuoteSnippet(string? rawText, string? term)
        {
            if (string.IsNullOrWhiteSpace(rawText) || string.IsNullOrWhiteSpace(term))
                return null;

            var normalizedTerm = Normalize(term);
            if (normalizedTerm.Length == 0)
                return null;

            var lines = rawText.Replace("\r\n", "\n").Split('\n');
            foreach (var line in lines)
            {
                if (Normalize(line).Contains(normalizedTerm, StringComparison.Ordinal))
                    return TrimQuote(line);
            }

            var sentences = Regex.Split(rawText, @"[\.!\?؟\n]+");
            foreach (var sentence in sentences)
            {
                if (Normalize(sentence).Contains(normalizedTerm, StringComparison.Ordinal))
                    return TrimQuote(sentence);
            }

            return QuoteAppearsInRawText(term, rawText) ? TrimQuote(term) : null;
        }

        public static string? DetectSection(string? rawText, string? quote)
        {
            if (string.IsNullOrWhiteSpace(rawText) || string.IsNullOrWhiteSpace(quote))
                return null;

            var lines = rawText.Replace("\r\n", "\n").Split('\n');
            string? current = null;
            var needle = Normalize(quote);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0)
                    continue;
                if (LooksLikeHeader(line))
                    current = line.Trim(':', '：', ' ');
                if (Normalize(line).Contains(needle, StringComparison.Ordinal)
                    || needle.Contains(Normalize(line), StringComparison.Ordinal))
                    return current;
            }

            return current;
        }

        public static void FlagUnknownCompetencies(
            IEnumerable<ResumeSkillItem> skills,
            IReadOnlyList<CompetencyRecord> catalog)
        {
            var codes = new HashSet<string>(
                (catalog ?? Array.Empty<CompetencyRecord>()).Select(item => item.Code),
                StringComparer.OrdinalIgnoreCase);

            foreach (var skill in skills)
            {
                skill.UnknownCompetency = !string.IsNullOrWhiteSpace(skill.CompetencyCode)
                    && !codes.Contains(skill.CompetencyCode.Trim());
            }
        }

        public static string InferConfidence(ResumeSkillItem skill)
        {
            if (skill.QuoteVerified && skill.CompetencyId.HasValue)
                return SkillConfidenceLevels.High;
            if (skill.QuoteVerified)
                return SkillConfidenceLevels.Medium;
            return SkillConfidenceLevels.Low;
        }

        public static bool IsSelfTaughtUpgradeType(string? evidenceType)
            => evidenceType is EvidenceTypes.WorkSample
                or EvidenceTypes.ProjectDeliverable
                or EvidenceTypes.Approval
                or EvidenceTypes.BehavioralExample
                or EvidenceTypes.MeetingMinutes
                or EvidenceTypes.Document;

        private static string TrimQuote(string value)
        {
            var trimmed = value.Trim();
            return trimmed.Length <= 400 ? trimmed : trimmed[..400];
        }

        private static bool LooksLikeHeader(string line)
            => line.Length <= 40 && Regex.IsMatch(line, @"^[\p{L}\s:：]+$") && !line.Contains('،');
    }
}
