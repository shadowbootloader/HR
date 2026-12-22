namespace HR.Services.Ai
{
    internal static class SkillDictionaries
    {
        public static readonly IReadOnlyList<SkillDictionaryEntry> Technical =
        [
            new("C#", "technical", "technical-execution", "سی‌شارپ", "csharp", "c sharp"),
            new(".NET", "technical", "technical-execution", "dotnet", "دات نت", "asp.net"),
            new("SQL", "technical", "technical-execution", "sql server", "پایگاه داده", "t-sql"),
            new("Python", "technical", "technical-execution", "پایتون"),
            new("Java", "technical", "technical-execution"),
            new("JavaScript", "technical", "technical-execution", "جاوااسکریپت", "js"),
            new("TypeScript", "technical", "technical-execution"),
            new("React", "technical", "technical-execution"),
            new("Angular", "technical", "technical-execution"),
            new("Docker", "technical", "technical-execution", "داکر"),
            new("Kubernetes", "technical", "technical-execution", "کوبرنتیز"),
            new("Azure", "technical", "technical-execution"),
            new("AWS", "technical", "technical-execution"),
            new("Excel", "technical", "attention-detail", "اکسل"),
            new("Power BI", "technical", "documentation", "پاور بی آی", "powerbi"),
            new("Git", "technical", "technical-execution", "گیت"),
            new("Linux", "technical", "technical-execution", "لینوکس"),
            new("شبکه", "technical", "technical-execution", "network", "tcp/ip"),
            new("امنیت اطلاعات", "technical", "ethics-fairness", "cybersecurity", "امنیت سایبری"),
            new("حسابداری", "technical", "attention-detail", "accounting"),
            new("منابع انسانی", "technical", "stakeholder-management", "human resources", "hr"),
            new("مدیریت پروژه", "technical", "planning", "project management", "pmp"),
            new("تحلیل داده", "technical", "problem-solving", "data analysis")
        ];

        public static readonly IReadOnlyList<SkillDictionaryEntry> Soft =
        [
            new("رهبری", "soft", "leadership", "leadership", "مدیریت تیم"),
            new("ارتباطات", "soft", "communication", "communication", "فن بیان"),
            new("کار تیمی", "soft", "teamwork", "teamwork", "همکاری"),
            new("حل مسئله", "soft", "problem-solving", "problem solving", "حل مساله"),
            new("برنامه‌ریزی", "soft", "planning", "planning"),
            new("پاسخ‌گویی", "soft", "accountability", "accountability"),
            new("یادگیری", "soft", "learning-agility", "learning agility"),
            new("اخلاق حرفه‌ای", "soft", "ethics-fairness", "ethics"),
            new("دقت", "soft", "attention-detail", "attention to detail"),
            new("مستندسازی", "soft", "documentation", "documentation"),
            new("همدلی", "soft", "empathy", "empathy"),
            new("مدیریت تعارض", "soft", "conflict-management", "conflict"),
            new("مدیریت ذی‌نفعان", "soft", "stakeholder-management", "stakeholder"),
            new("تفویض اختیار", "soft", "delegation", "delegation"),
            new("تصمیم‌گیری", "soft", "decision-making", "decision making"),
            new("سازگاری", "soft", "adaptability", "adaptability"),
            new("انتقال دانش", "soft", "knowledge-sharing", "knowledge sharing")
        ];

        public static IEnumerable<SkillDictionaryEntry> All => Technical.Concat(Soft);
    }

    internal sealed class SkillDictionaryEntry
    {
        public SkillDictionaryEntry(string name, string category, string competencyCode, params string[] aliases)
        {
            Name = name;
            Category = category;
            CompetencyCode = competencyCode;
            Aliases = aliases ?? Array.Empty<string>();
        }

        public string Name { get; }
        public string Category { get; }
        public string CompetencyCode { get; }
        public IReadOnlyList<string> Aliases { get; }

        public IEnumerable<string> Terms
        {
            get
            {
                yield return Name;
                foreach (var alias in Aliases)
                    yield return alias;
            }
        }
    }
}
