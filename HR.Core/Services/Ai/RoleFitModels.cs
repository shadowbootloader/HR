namespace HR.Services.Ai
{
    public sealed class RoleFitLookupOption
    {
        public Guid Id { get; init; }
        public string Label { get; init; } = string.Empty;
        public string Kind { get; init; } = "job-profile";
    }

    public sealed class EmployeeLookupOption
    {
        public Guid Id { get; init; }
        public string Label { get; init; } = string.Empty;
    }

    public sealed class InferredCompetencyRequirement
    {
        public Guid CompetencyId { get; set; }
        public string CompetencyCode { get; set; } = string.Empty;
        public string CompetencyTitle { get; set; } = string.Empty;
        public int RequiredLevel { get; set; } = 3;
        public bool IsCritical { get; set; }
        public double Weight { get; set; } = 1;
        public bool AiSuggested { get; set; }
        public string SourceLabel { get; set; } = "منطق داخلی";
        public string Rationale { get; set; } = string.Empty;
        public string RequiredLevelLabel => "سطح " + RequiredLevel;
        public string BadgeLabel => AiSuggested ? "پیشنهاد هوش مصنوعی" : SourceLabel;
    }

    public sealed class RoleCompetencyInferenceResult
    {
        public Guid? JobProfileId { get; init; }
        public Guid? OrgPositionId { get; init; }
        public string TargetTitle { get; init; } = string.Empty;
        public string DepartmentName { get; init; } = string.Empty;
        public bool UsedAi { get; init; }
        public string SourceLabel { get; init; } = "منطق داخلی / بدون مدل";
        public IReadOnlyList<InferredCompetencyRequirement> Requirements { get; init; } = Array.Empty<InferredCompetencyRequirement>();
        public IReadOnlyList<InferredCompetencyRequirement> AiSuggestions { get; init; } = Array.Empty<InferredCompetencyRequirement>();
        public string? Warning { get; init; }
    }

    public sealed class RoleFitCandidateRow
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string DepartmentName { get; init; } = "—";
        public double MatchScore { get; init; }
        public string MatchScoreLabel { get; init; } = string.Empty;
        public IReadOnlyList<string> Strengths { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> Gaps { get; init; } = Array.Empty<string>();
        public string StrengthsPreview { get; init; } = "—";
        public string GapsPreview { get; init; } = "—";
        public string Explanation { get; init; } = string.Empty;
        public string? AiNarrative { get; init; }
    }

    public sealed class RoleFitRankingResult
    {
        public string TargetTitle { get; init; } = string.Empty;
        public bool UsedAiNarrative { get; init; }
        public IReadOnlyList<RoleFitCandidateRow> Candidates { get; init; } = Array.Empty<RoleFitCandidateRow>();
        public string Disclaimer { get; init; } =
            "رتبه‌بندی شایسته‌ترین افراد صرفاً مشورتی است و هیچ انتصاب خودکاری انجام نمی‌شود.";
    }

    internal sealed class AiRoleSuggestionPayload
    {
        public List<AiRoleSuggestionItem>? Suggestions { get; set; }
        public string? Narrative { get; set; }
    }

    internal sealed class AiRoleSuggestionItem
    {
        public string? Code { get; set; }
        public string? Title { get; set; }
        public int? Level { get; set; }
        public double? Weight { get; set; }
        public string? Rationale { get; set; }
        public bool? Critical { get; set; }
    }
}
