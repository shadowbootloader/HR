using System.Text.RegularExpressions;
using HR.Services.Assessments;

namespace HR.Services.Ai
{
    /// <summary>
    /// پارسر قطعی رزومه بر اساس بخش‌ها، واژه‌نامه مهارت و کاتالوگ شایستگی سازمان.
    /// </summary>
    public static class LocalResumeParser
    {
        public static ResumeExtractionResult Parse(
            string rawText,
            IReadOnlyList<CompetencyRecord> catalog)
        {
            var text = rawText ?? string.Empty;
            var result = new ResumeExtractionResult
            {
                RawText = text,
                UsedAi = false,
                SourceLabel = "منطق داخلی / بدون مدل",
                DraftSource = ResumeSkillSources.LocalParser
            };

            var haystack = Normalize(text);
            foreach (var entry in SkillDictionaries.All)
            {
                if (!ContainsAny(haystack, entry.Terms))
                    continue;

                var item = new ResumeSkillItem
                {
                    Name = entry.Name,
                    Category = entry.Category == "soft" ? ResumeSkillCategories.Soft : ResumeSkillCategories.Technical,
                    ProficiencyLevel = InferLevel(haystack, entry.Name),
                    CompetencyCode = entry.CompetencyCode,
                    Selected = true,
                    Source = ResumeSkillSources.LocalParser,
                    VerificationStatus = SkillVerificationStatuses.Claimed,
                    EvidenceQuote = ResumeGroundingCheck.FindQuoteSnippet(text, entry.Name)
                        ?? ResumeGroundingCheck.FindQuoteSnippet(text, entry.Terms.FirstOrDefault()),
                    SourceSection = ResumeGroundingCheck.DetectSection(text, entry.Name)
                };
                ResumeGroundingCheck.Apply(item, text);
                item.ConfidenceLevel = ResumeGroundingCheck.InferConfidence(item);
                AddSkill(result, item);
            }

            foreach (var competency in catalog ?? Array.Empty<CompetencyRecord>())
            {
                if (!competency.IsActive)
                    continue;
                if (!ContainsAny(haystack, competency.Title, competency.Code, competency.Description))
                    continue;

                var competencySkill = new ResumeSkillItem
                {
                    Name = competency.Title,
                    Category = ResumeSkillCategories.Competency,
                    ProficiencyLevel = InferLevel(haystack, competency.Title),
                    CompetencyCode = competency.Code,
                    CompetencyId = competency.Id,
                    Selected = true,
                    Source = ResumeSkillSources.LocalParser,
                    VerificationStatus = SkillVerificationStatuses.Claimed,
                    EvidenceQuote = ResumeGroundingCheck.FindQuoteSnippet(text, competency.Title)
                        ?? ResumeGroundingCheck.FindQuoteSnippet(text, competency.Code),
                    SourceSection = ResumeGroundingCheck.DetectSection(text, competency.Title)
                };
                ResumeGroundingCheck.Apply(competencySkill, text);
                competencySkill.ConfidenceLevel = ResumeGroundingCheck.InferConfidence(competencySkill);
                AddSkill(result, competencySkill);
            }

            result.Experience.AddRange(ExtractSectionLines(text, "سوابق", "تجربه", "experience", "work history", "سوابق شغلی"));
            result.Education.AddRange(ExtractSectionLines(text, "تحصیلات", "education", "مدرک"));
            result.Certifications.AddRange(ExtractSectionLines(text, "گواهی", "گواهینامه", "certification", "certificate"));
            result.Summary = BuildSummary(result);
            return result;
        }

        public static void MapCatalog(ResumeExtractionResult result, IReadOnlyList<CompetencyRecord> catalog)
        {
            foreach (var skill in result.Skills)
            {
                if (skill.CompetencyId.HasValue)
                    continue;

                var match = catalog.FirstOrDefault(item =>
                    (!string.IsNullOrWhiteSpace(skill.CompetencyCode)
                     && string.Equals(item.Code, skill.CompetencyCode, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(item.Title, skill.Name, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                    continue;
                skill.CompetencyId = match.Id;
                skill.CompetencyCode = match.Code;
            }

            ResumeGroundingCheck.FlagUnknownCompetencies(result.Skills, catalog);
            ResumeGroundingCheck.ApplyAll(result);
            foreach (var skill in result.Skills)
            {
                if (string.IsNullOrWhiteSpace(skill.ConfidenceLevel) || !SkillConfidenceLevels.IsDefined(skill.ConfidenceLevel))
                    skill.ConfidenceLevel = ResumeGroundingCheck.InferConfidence(skill);
            }
        }

        private static void AddSkill(ResumeExtractionResult result, ResumeSkillItem item)
        {
            if (result.Skills.Any(existing =>
                    string.Equals(existing.Name, item.Name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(existing.Category, item.Category, StringComparison.OrdinalIgnoreCase)))
                return;
            result.Skills.Add(item);
        }

        private static int InferLevel(string haystack, string term)
        {
            var window = haystack;
            if (ContainsAny(window, "خبره", "expert", "حرفه‌ای", "professional") && ContainsAny(window, term))
                return 5;
            if (ContainsAny(window, "پیشرفته", "advanced", "senior", "ارشد"))
                return 4;
            if (ContainsAny(window, "متوسط", "intermediate"))
                return 3;
            if (ContainsAny(window, "مقدماتی", "beginner", "آشنایی"))
                return 2;
            return 3;
        }

        private static List<string> ExtractSectionLines(string text, params string[] headers)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var capture = false;
            var collected = new List<string>();
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0)
                {
                    if (capture && collected.Count > 0)
                        break;
                    continue;
                }

                if (headers.Any(header => line.Contains(header, StringComparison.OrdinalIgnoreCase)))
                {
                    capture = true;
                    continue;
                }

                if (capture)
                {
                    if (LooksLikeHeader(line) && collected.Count > 0)
                        break;
                    collected.Add(line);
                    if (collected.Count >= 8)
                        break;
                }
            }

            return collected;
        }

        private static bool LooksLikeHeader(string line)
            => line.Length <= 40 && Regex.IsMatch(line, @"^[\p{L}\s:：]+$") && !line.Contains('،');

        private static string BuildSummary(ResumeExtractionResult result)
        {
            var skills = result.Skills.Take(6).Select(item => item.Name).ToList();
            if (skills.Count == 0)
                return "مهارت مشخصی از متن رزومه استخراج نشد.";
            return "مهارت‌های استخراج‌شده با منطق داخلی: " + string.Join("، ", skills);
        }

        private static bool ContainsAny(string haystack, params string?[] terms)
            => ContainsAny(haystack, (IEnumerable<string?>)terms);

        private static bool ContainsAny(string haystack, IEnumerable<string?> terms)
        {
            foreach (var term in terms)
            {
                if (string.IsNullOrWhiteSpace(term))
                    continue;
                var needle = Normalize(term);
                if (needle.Length == 0)
                    continue;
                if (haystack.Contains(needle, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            return value.Trim().ToLowerInvariant()
                .Replace('ي', 'ی')
                .Replace('ك', 'ک');
        }
    }
}
