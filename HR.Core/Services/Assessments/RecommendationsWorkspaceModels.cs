namespace HR.Services.Assessments
{
    public static class RecommendationUiLabels
    {
        public const string AllFilter = "همه";
        public const string JobProfileTarget = "شناسنامه شغل";
        public const string ProjectRoleTarget = "نقش پروژه";
        public const string RetentionKind = "نگهداری";
        public const string DevelopmentKind = "توسعه";
        public const string SuccessionKind = "جانشین‌پروری";
        public const string Unassigned = "—";
        public const string AdvisoryDisclaimer =
            "این پیشنهادها صرفاً تحلیلی و مشورتی هستند. هیچ ارتقا، جابه‌جایی، خاتمه همکاری یا تصمیم خودکار منابع انسانی صادر نمی‌شود و هر اقدام باید توسط بازبین انسانی تأیید شود.";
        public const string MissingCycleJobProfile = "شناسنامه شغلی در این دوره ندارد";
        public const string OutsideCycleSnapshot = "خارج از اسنپ‌شات دوره، بر اساس شغل فعلی";
        public const string TalentBreakdownEmpty = "شکست شایستگی برای این مورد ثبت نشده است.";
        public const string RetentionAssessmentCode = "meyer-allen-retention";
        public const double RetentionRiskScoreExclusiveUpperBound = 60;
        public const decimal HighCriticalitySummaryInclusiveLowerBound = 60m;
        public const int HighReplacementRiskInclusiveLowerBound = 4;
        public const double StrongMatchScoreInclusiveLowerBound = 70;

        public static double RequiredScoreFromLevel(int requiredLevel)
        {
            if (requiredLevel < 1)
                return 0;
            if (requiredLevel > 5)
                return 100;
            return requiredLevel * 20.0;
        }

        public static string ToPersianDigits(int value)
            => ToPersianDigits(value.ToString());

        public static string ToPersianDigits(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            var chars = text.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '0' and <= '9')
                    chars[i] = (char)('۰' + (chars[i] - '0'));
            }

            return new string(chars);
        }

        public static string FormatScore(double score)
            => ToPersianDigits(Math.Round(score, 2).ToString("0.##")) + "٪";

        public static string FormatOptionalScore(double? score)
            => score.HasValue ? FormatScore(score.Value) : Unassigned;

        public static string Preview(IReadOnlyList<string> items, int take = 3)
        {
            if (items == null || items.Count == 0)
                return Unassigned;

            var visible = items.Where(item => !string.IsNullOrWhiteSpace(item)).Take(take).ToList();
            if (visible.Count == 0)
                return Unassigned;

            var text = string.Join("، ", visible);
            return items.Count > take ? text + "…" : text;
        }

        public static (string Foreground, string Background, string Border) MatchTone(bool meetsMandatory, double score)
        {
            if (meetsMandatory && score >= StrongMatchScoreInclusiveLowerBound)
                return ("#00E5D4", "#0C2A33", "#00E5D4");
            if (meetsMandatory)
                return ("#93C5FD", "#1E3A8A", "#3B82F6");
            if (score >= StrongMatchScoreInclusiveLowerBound)
                return ("#FDE68A", "#422006", "#FBBF24");
            return ("#FCA5A5", "#7F1D1D", "#F87171");
        }

        public static (string Foreground, string Background, string Border) KindTone(string? kind)
        {
            return (kind ?? string.Empty).Trim() switch
            {
                RetentionKind => ("#FCA5A5", "#7F1D1D", "#F87171"),
                SuccessionKind => ("#C4B5FD", "#2E1065", "#A78BFA"),
                DevelopmentKind => ("#67E8F9", "#0C2A33", "#22D3EE"),
                _ => ("#CBD5E1", "#1E293B", "#475569")
            };
        }

        public static string MatchRationale(bool meetsMandatory, double score, int gapCount)
        {
            if (meetsMandatory && gapCount == 0)
                return "تطبیق کامل با الزامات";
            if (meetsMandatory)
                return "الزامات کلیدی پوشش داده شده";
            if (score >= StrongMatchScoreInclusiveLowerBound)
                return "نمره مناسب با شکاف الزامی";
            return "شکاف شایستگی اولویت‌دار";
        }
    }

    public sealed class RecommendationsWorkspaceFilter
    {
        public string? SearchText { get; set; }
        public short? DepartmentId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string? TargetKind { get; set; }
        public Guid? JobProfileId { get; set; }
        public int? ProjectId { get; set; }
        public string? ProjectRoleTitle { get; set; }
        public string? TalentKind { get; set; }
        public int MatchTopN { get; set; } = 50;
    }

    public sealed class RecommendationsMetrics
    {
        public int MatchSuggestions { get; init; }
        public int KeyTalentRetentionRisk { get; init; }
        public int PriorityCompetencyGaps { get; init; }
        public int SuccessionOpportunities { get; init; }
        public string MatchSuggestionsLabel => RecommendationUiLabels.ToPersianDigits(MatchSuggestions);
        public string KeyTalentRetentionRiskLabel => RecommendationUiLabels.ToPersianDigits(KeyTalentRetentionRisk);
        public string PriorityCompetencyGapsLabel => RecommendationUiLabels.ToPersianDigits(PriorityCompetencyGaps);
        public string SuccessionOpportunitiesLabel => RecommendationUiLabels.ToPersianDigits(SuccessionOpportunities);
    }

    public sealed class RecommendationLookupOption
    {
        public string Id { get; init; } = string.Empty;
        public string Label { get; init; } = RecommendationUiLabels.AllFilter;
        public bool IsAll => string.Equals(Label, RecommendationUiLabels.AllFilter, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(Id);
    }

    public sealed class JobProfileMatchOption
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string DisplayLabel => string.IsNullOrWhiteSpace(Code) ? Title : Code + " · " + Title;
    }

    public sealed class ProjectMatchOption
    {
        public int Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string DisplayLabel => string.IsNullOrWhiteSpace(Code) ? Title : Code + " · " + Title;
    }

    public sealed class EmployeeCompetencyGapRow
    {
        public Guid CompetencyId { get; init; }
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public double ActualScore { get; init; }
        public double RequiredScore { get; init; }
        public double Gap { get; init; }
        public bool IsMandatory { get; init; }
        public string DisplayLabel => CompetencyTitle
            + " · نمره " + RecommendationUiLabels.FormatScore(ActualScore)
            + " از " + RecommendationUiLabels.FormatScore(RequiredScore)
            + " · شکاف " + RecommendationUiLabels.FormatScore(Gap);
    }

    public sealed class CompetencyBreakdownRow
    {
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public double RequiredScore { get; init; }
        public double? ActualScore { get; init; }
        public double Gap { get; init; }
        public bool IsMandatory { get; init; }
        public bool IsMet { get; init; }
        public string RequiredScoreLabel => RecommendationUiLabels.FormatScore(RequiredScore);
        public string ActualScoreLabel => RecommendationUiLabels.FormatOptionalScore(ActualScore);
        public string GapLabel => RecommendationUiLabels.FormatScore(Gap);
        public string StatusLabel => IsMet ? "پوشش داده‌شده" : (IsMandatory ? "شکاف الزامی" : "شکاف");
        public string StatusForeground => IsMet ? "#00E5D4" : (IsMandatory ? "#F87171" : "#FBBF24");
        public string StatusBackground => IsMet ? "#0C2A33" : (IsMandatory ? "#7F1D1D" : "#422006");
        public string StatusBorder => IsMet ? "#00E5D4" : (IsMandatory ? "#F87171" : "#FBBF24");
    }

    public sealed class CandidateMatchRow
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public short? DepartmentId { get; init; }
        public string DepartmentName { get; init; } = RecommendationUiLabels.Unassigned;
        public double MatchScore { get; init; }
        public string MatchScoreLabel => RecommendationUiLabels.FormatScore(MatchScore);
        public bool MeetsAllMandatory { get; init; }
        public bool IsAlreadyAssigned { get; init; }
        public string AssignmentLabel => IsAlreadyAssigned ? "هم‌اکنون در این نقش" : "نامزد پیشنهادی";
        public string RationaleLabel { get; init; } = string.Empty;
        public string RationaleForeground { get; init; } = "#CBD5E1";
        public string RationaleBackground { get; init; } = "#1E293B";
        public string RationaleBorder { get; init; } = "#475569";
        public IReadOnlyList<string> MatchedCompetencies { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> GapCompetencies { get; init; } = Array.Empty<string>();
        public string MatchedPreview { get; init; } = RecommendationUiLabels.Unassigned;
        public string GapPreview { get; init; } = RecommendationUiLabels.Unassigned;
        public IReadOnlyList<CompetencyBreakdownRow> Breakdowns { get; init; } = Array.Empty<CompetencyBreakdownRow>();
        public IReadOnlyList<string> NextSteps { get; init; } = Array.Empty<string>();
        public string TargetLabel { get; init; } = string.Empty;
    }

    public sealed class TalentRecommendationRow
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public short? DepartmentId { get; init; }
        public string DepartmentName { get; init; } = RecommendationUiLabels.Unassigned;
        public string Kind { get; init; } = RecommendationUiLabels.DevelopmentKind;
        public string KindLabel { get; init; } = RecommendationUiLabels.DevelopmentKind;
        public string KindForeground { get; init; } = "#67E8F9";
        public string KindBackground { get; init; } = "#0C2A33";
        public string KindBorder { get; init; } = "#22D3EE";
        public string Summary { get; init; } = string.Empty;
        public string NineBoxLabel { get; init; } = RecommendationUiLabels.Unassigned;
        public string CriticalityLabel { get; init; } = RecommendationUiLabels.Unassigned;
        public string RetentionLabel { get; init; } = RecommendationUiLabels.Unassigned;
        public bool IsKeyTalent { get; init; }
        public bool HasRetentionRisk { get; init; }
        public bool HasSuccessionOpportunity { get; init; }
        public IReadOnlyList<string> IdpFocusAreas { get; init; } = Array.Empty<string>();
        public string IdpFocusPreview { get; init; } = RecommendationUiLabels.Unassigned;
        public IReadOnlyList<CompetencyBreakdownRow> Breakdowns { get; init; } = Array.Empty<CompetencyBreakdownRow>();
        public string BreakdownEmptyLabel { get; init; } = RecommendationUiLabels.TalentBreakdownEmpty;
        public bool MissingCycleJobProfileOnly { get; init; }
        public IReadOnlyList<string> NextSteps { get; init; } = Array.Empty<string>();
        public string GovernanceDisclaimer { get; init; } = RecommendationUiLabels.AdvisoryDisclaimer;
    }

    public sealed class RecommendationsWorkspaceSnapshot
    {
        public bool CanManage { get; init; }
        public bool CanViewTalent { get; init; }
        public bool TargetsAreEmpty { get; init; }
        public bool MatchesAreEmpty { get; init; }
        public bool TalentIsEmpty { get; init; }
        public string? TalentAccessMessage { get; init; }
        public string? MatchEmptyTitle { get; init; }
        public string? MatchEmptyHint { get; init; }
        public string? TalentEmptyTitle { get; init; }
        public string? TalentEmptyHint { get; init; }
        public string GovernanceDisclaimer { get; init; } = RecommendationUiLabels.AdvisoryDisclaimer;
        public RecommendationsMetrics Metrics { get; init; } = new();
        public IReadOnlyList<JobProfileMatchOption> JobProfiles { get; init; } = Array.Empty<JobProfileMatchOption>();
        public IReadOnlyList<ProjectMatchOption> Projects { get; init; } = Array.Empty<ProjectMatchOption>();
        public IReadOnlyList<string> ProjectRoles { get; init; } = Array.Empty<string>();
        public IReadOnlyList<RecommendationLookupOption> Departments { get; init; } = Array.Empty<RecommendationLookupOption>();
        public IReadOnlyList<RecommendationLookupOption> Cycles { get; init; } = Array.Empty<RecommendationLookupOption>();
        public IReadOnlyList<CandidateMatchRow> Matches { get; init; } = Array.Empty<CandidateMatchRow>();
        public IReadOnlyList<TalentRecommendationRow> TalentRecommendations { get; init; } = Array.Empty<TalentRecommendationRow>();
        public string TargetKind { get; init; } = RecommendationUiLabels.JobProfileTarget;
        public Guid? SelectedJobProfileId { get; init; }
        public int? SelectedProjectId { get; init; }
        public string? SelectedRoleTitle { get; init; }
        public string SelectedTargetLabel { get; init; } = string.Empty;
    }
}
