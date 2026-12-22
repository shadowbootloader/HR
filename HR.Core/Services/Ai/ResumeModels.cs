namespace HR.Services.Ai
{
    public static class ResumeSkillCategories
    {
        public const string Technical = "مهارت فنی";
        public const string Soft = "مهارت نرم";
        public const string Competency = "شایستگی سازمانی";
    }

    public sealed class ResumeSkillItem
    {
        public bool Selected { get; set; } = true;
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = ResumeSkillCategories.Technical;
        public int ProficiencyLevel { get; set; } = 3;
        public string? CompetencyCode { get; set; }
        public Guid? CompetencyId { get; set; }
        public string ProficiencyLabel => ProficiencyLevel switch
        {
            <= 1 => "مقدماتی",
            2 => "مقدماتی",
            3 => "متوسط",
            4 => "پیشرفته",
            _ => "حرفه‌ای"
        };
    }

    public sealed class ResumeExtractionResult
    {
        public Guid EmployeeId { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string RawText { get; set; } = string.Empty;
        public bool UsedAi { get; set; }
        public string SourceLabel { get; set; } = "منطق داخلی / بدون مدل";
        public string Summary { get; set; } = string.Empty;
        public List<ResumeSkillItem> Skills { get; set; } = new();
        public List<string> Experience { get; set; } = new();
        public List<string> Education { get; set; } = new();
        public List<string> Certifications { get; set; } = new();
        public string? Warning { get; set; }
    }

    public sealed class ResumeApplyResult
    {
        public int SavedAbilities { get; init; }
        public int SavedCompetencyLinks { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    internal sealed class AiResumePayload
    {
        public List<AiResumeSkillPayload>? TechnicalSkills { get; set; }
        public List<AiResumeSkillPayload>? SoftSkills { get; set; }
        public List<AiResumeSkillPayload>? SuggestedCompetencies { get; set; }
        public List<string>? Experience { get; set; }
        public List<string>? Education { get; set; }
        public List<string>? Certifications { get; set; }
        public string? Summary { get; set; }
    }

    internal sealed class AiResumeSkillPayload
    {
        public string? Name { get; set; }
        public string? Title { get; set; }
        public string? Code { get; set; }
        public int? Level { get; set; }
        public int? Proficiency { get; set; }
    }
}
