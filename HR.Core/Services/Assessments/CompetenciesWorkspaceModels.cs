namespace HR.Services.Assessments
{
    public static class CompetencyUiLabels
    {
        public const string AllFilter = "همه";
        public const string ActiveFilter = "فعال";
        public const string InactiveFilter = "غیرفعال";
        public const string Unassigned = "—";
        public const string EmptyDescription = "شرحی ثبت نشده است.";

        public static string Status(bool isActive) => isActive ? ActiveFilter : InactiveFilter;

        public static string ToggleAction(bool isActive) => isActive ? "بایگانی" : "فعال‌سازی";

        public static string ToPersianDigits(int value)
        {
            var text = value.ToString();
            var chars = text.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '0' and <= '9')
                    chars[i] = (char)('۰' + (chars[i] - '0'));
            }

            return new string(chars);
        }

        public static string Preview(string? description, int maxLength = 96)
        {
            if (string.IsNullOrWhiteSpace(description))
                return EmptyDescription;

            var trimmed = description.Trim();
            if (trimmed.Length <= maxLength)
                return trimmed;
            return trimmed[..(maxLength - 1)].TrimEnd() + "…";
        }

        public static (string Foreground, string Background, string Border) CategoryTone(string? category)
        {
            return (category ?? string.Empty).Trim() switch
            {
                "مدیریتی" => ("#93C5FD", "#1E3A8A", "#3B82F6"),
                "میان‌فردی" => ("#67E8F9", "#0C2A33", "#22D3EE"),
                "تحلیلی" => ("#C4B5FD", "#2E1065", "#A78BFA"),
                "تخصصی" => ("#6EE7B7", "#064E3B", "#34D399"),
                "عمومی" => ("#FDE68A", "#422006", "#FBBF24"),
                _ => ("#CBD5E1", "#1E293B", "#475569")
            };
        }
    }

    public sealed class CompetencyFormDraft
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string? Description { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public sealed class CompetencyListFilter
    {
        public string? SearchText { get; set; }
        public string? Category { get; set; }
        public string? Status { get; set; }
    }

    public sealed class CompetencyListMetrics
    {
        public int Total { get; init; }
        public int Active { get; init; }
        public int Inactive { get; init; }
        public int CategoryCount { get; init; }
        public string TotalLabel => CompetencyUiLabels.ToPersianDigits(Total);
        public string ActiveLabel => CompetencyUiLabels.ToPersianDigits(Active);
        public string InactiveLabel => CompetencyUiLabels.ToPersianDigits(Inactive);
        public string CategoryCountLabel => CompetencyUiLabels.ToPersianDigits(CategoryCount);
    }

    public sealed class CompetencyListRow
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string? Description { get; init; }
        public string DescriptionPreview { get; init; } = CompetencyUiLabels.EmptyDescription;
        public bool IsActive { get; init; }
        public string StatusLabel { get; init; } = CompetencyUiLabels.ActiveFilter;
        public string StatusForeground { get; init; } = "#00E5D4";
        public string StatusBackground { get; init; } = "#0C2A33";
        public string StatusBorder { get; init; } = "#00E5D4";
        public string CategoryForeground { get; init; } = "#CBD5E1";
        public string CategoryBackground { get; init; } = "#1E293B";
        public string CategoryBorder { get; init; } = "#475569";
        public string ToggleActionLabel { get; init; } = "بایگانی";
        public bool CanManage { get; init; }
    }

    public sealed class CompetencyCategoryOption
    {
        public string Name { get; init; } = CompetencyUiLabels.AllFilter;
        public int Count { get; init; }
        public bool IsAll => string.Equals(Name, CompetencyUiLabels.AllFilter, StringComparison.Ordinal);
        public string DisplayLabel => IsAll
            ? Name
            : Name + " · " + CompetencyUiLabels.ToPersianDigits(Count);
    }

    public sealed class CompetenciesListSnapshot
    {
        public bool CanManage { get; init; }
        public bool CatalogIsEmpty { get; init; }
        public CompetencyListMetrics Metrics { get; init; } = new();
        public IReadOnlyList<CompetencyListRow> Competencies { get; init; } = Array.Empty<CompetencyListRow>();
        public IReadOnlyList<CompetencyCategoryOption> Categories { get; init; } = Array.Empty<CompetencyCategoryOption>();
        public IReadOnlyList<string> CategoryChoices { get; init; } = Array.Empty<string>();
    }
}
