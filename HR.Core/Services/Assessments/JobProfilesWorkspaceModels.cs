using System.Globalization;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class JobProfileUiLabels
    {
        public const string AllFilter = "همه";
        public const string ActiveFilter = "فعال";
        public const string InactiveFilter = "غیرفعال";
        public const string Unassigned = "—";
        public const string EmptyPurpose = "هدفی ثبت نشده است.";
        public const string CriticalLabel = "الزامی / غیرقابل جبران";
        public const string OptionalCompetencyLabel = "توصیه‌شده";
        public const string ReverseScoreLabel = "معکوس — کمتر بهتر است";
        public const string DirectScoreLabel = "مستقیم — بیشتر بهتر است";

        public static string Status(bool isActive) => isActive ? ActiveFilter : InactiveFilter;

        public static string ToggleAction(bool isActive) => isActive ? "غیرفعال‌سازی" : "فعال‌سازی";

        public static string JobFamily(string? value) => value switch
        {
            JobFamilies.Administrative => "اداری",
            JobFamilies.Technical => "فنی",
            JobFamilies.Operational => "عملیاتی",
            JobFamilies.Service => "خدماتی",
            JobFamilies.Management => "مدیریتی",
            _ => string.IsNullOrWhiteSpace(value) ? Unassigned : value
        };

        public static string? JobFamilyValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter) ||
                string.Equals(filter.Trim(), AllFilter, StringComparison.Ordinal))
                return null;

            var value = filter.Trim();
            if (value is JobFamilies.Administrative or "اداری")
                return JobFamilies.Administrative;
            if (value is JobFamilies.Technical or "فنی")
                return JobFamilies.Technical;
            if (value is JobFamilies.Operational or "عملیاتی")
                return JobFamilies.Operational;
            if (value is JobFamilies.Service or "خدماتی")
                return JobFamilies.Service;
            if (value is JobFamilies.Management or "مدیریتی")
                return JobFamilies.Management;
            return value;
        }

        public static string CareerTrack(string? value) => value switch
        {
            CareerTracks.Specialist => "تخصصی",
            CareerTracks.Management => "مدیریتی",
            CareerTracks.Project => "پروژه‌ای",
            _ => string.IsNullOrWhiteSpace(value) ? Unassigned : value
        };

        public static string? CareerTrackValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return null;
            var value = filter.Trim();
            if (value is CareerTracks.Specialist or "تخصصی")
                return CareerTracks.Specialist;
            if (value is CareerTracks.Management or "مدیریتی")
                return CareerTracks.Management;
            if (value is CareerTracks.Project or "پروژه‌ای")
                return CareerTracks.Project;
            return value;
        }

        public static string Dimension(string? value) => value switch
        {
            JobProfileKpiDimensions.Quantity => "کمیت",
            JobProfileKpiDimensions.Quality => "کیفیت",
            JobProfileKpiDimensions.Timeliness => "زمان‌بندی",
            JobProfileKpiDimensions.OrganizationalImpact => "اثر سازمانی",
            _ => string.IsNullOrWhiteSpace(value) ? Unassigned : value
        };

        public static string? DimensionValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return null;
            var value = filter.Trim();
            if (value is JobProfileKpiDimensions.Quantity or "کمیت")
                return JobProfileKpiDimensions.Quantity;
            if (value is JobProfileKpiDimensions.Quality or "کیفیت")
                return JobProfileKpiDimensions.Quality;
            if (value is JobProfileKpiDimensions.Timeliness or "زمان‌بندی")
                return JobProfileKpiDimensions.Timeliness;
            if (value is JobProfileKpiDimensions.OrganizationalImpact or "اثر سازمانی")
                return JobProfileKpiDimensions.OrganizationalImpact;
            return value;
        }

        public static string MissingDataPolicy(string? value) => JobProfileMissingDataPolicies.Normalize(value) switch
        {
            JobProfileMissingDataPolicies.Zero => "صفر",
            JobProfileMissingDataPolicies.Skip => "صرف‌نظر",
            JobProfileMissingDataPolicies.Fail => "رد ارزیابی",
            _ => string.IsNullOrWhiteSpace(value) ? Unassigned : value
        };

        public static string? MissingDataPolicyValue(string? filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return JobProfileMissingDataPolicies.Zero;
            var value = filter.Trim();
            if (value is JobProfileMissingDataPolicies.Zero or "صفر")
                return JobProfileMissingDataPolicies.Zero;
            if (value is JobProfileMissingDataPolicies.Skip or "صرف‌نظر")
                return JobProfileMissingDataPolicies.Skip;
            if (value is JobProfileMissingDataPolicies.Fail or "رد ارزیابی")
                return JobProfileMissingDataPolicies.Fail;
            return JobProfileMissingDataPolicies.Normalize(value);
        }

        public static string ToPersianDigits(int value)
            => ToPersianDigits(value.ToString(CultureInfo.InvariantCulture));

        public static string ToPersianDigits(decimal value)
            => ToPersianDigits(value.ToString("0.##", CultureInfo.InvariantCulture));

        public static string ToPersianDigits(string value)
        {
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '0' and <= '9')
                    chars[i] = (char)('۰' + (chars[i] - '0'));
            }

            return new string(chars);
        }

        public static string PercentLabel(decimal value)
            => ToPersianDigits(value) + "٪";

        public static string Preview(string? text, int maxLength = 96)
        {
            if (string.IsNullOrWhiteSpace(text))
                return EmptyPurpose;

            var trimmed = text.Trim();
            if (trimmed.Length <= maxLength)
                return trimmed;
            return trimmed[..(maxLength - 1)].TrimEnd() + "…";
        }

        public static (string Foreground, string Background, string Border) StatusTone(bool isActive)
            => isActive
                ? ("#00E5D4", "#0C2A33", "#00E5D4")
                : ("#FBBF24", "#422006", "#FBBF24");

        public static (string Foreground, string Background, string Border) FamilyTone(string? family)
            => family switch
            {
                JobFamilies.Administrative => ("#93C5FD", "#1E3A8A", "#3B82F6"),
                JobFamilies.Technical => ("#67E8F9", "#0C2A33", "#22D3EE"),
                JobFamilies.Operational => ("#FDE68A", "#422006", "#FBBF24"),
                JobFamilies.Service => ("#6EE7B7", "#064E3B", "#34D399"),
                JobFamilies.Management => ("#C4B5FD", "#2E1065", "#A78BFA"),
                _ => ("#CBD5E1", "#1E293B", "#475569")
            };

        public static (string Foreground, string Background, string Border) DimensionTone(string? dimension)
            => dimension switch
            {
                JobProfileKpiDimensions.Quantity => ("#93C5FD", "#1E3A8A", "#3B82F6"),
                JobProfileKpiDimensions.Quality => ("#67E8F9", "#0C2A33", "#22D3EE"),
                JobProfileKpiDimensions.Timeliness => ("#FDE68A", "#422006", "#FBBF24"),
                JobProfileKpiDimensions.OrganizationalImpact => ("#C4B5FD", "#2E1065", "#A78BFA"),
                _ => ("#CBD5E1", "#1E293B", "#475569")
            };

        public static IReadOnlyList<JobProfileChoiceOption> JobFamilyChoices()
            => JobFamilies.All.Select(item => new JobProfileChoiceOption
            {
                Value = item,
                Label = JobFamily(item)
            }).ToList();

        public static IReadOnlyList<JobProfileChoiceOption> CareerTrackChoices()
            => CareerTracks.All.Select(item => new JobProfileChoiceOption
            {
                Value = item,
                Label = CareerTrack(item)
            }).ToList();

        public static IReadOnlyList<JobProfileChoiceOption> DimensionChoices()
            => JobProfileKpiDimensions.All.Select(item => new JobProfileChoiceOption
            {
                Value = item,
                Label = Dimension(item)
            }).ToList();

        public static IReadOnlyList<JobProfileChoiceOption> MissingDataPolicyChoices()
            =>
            [
                new() { Value = JobProfileMissingDataPolicies.Zero, Label = MissingDataPolicy(JobProfileMissingDataPolicies.Zero) },
                new() { Value = JobProfileMissingDataPolicies.Skip, Label = MissingDataPolicy(JobProfileMissingDataPolicies.Skip) },
                new() { Value = JobProfileMissingDataPolicies.Fail, Label = MissingDataPolicy(JobProfileMissingDataPolicies.Fail) }
            ];

        public static IReadOnlyList<JobProfileChoiceOption> LevelChoices()
            => Enumerable.Range(1, 10).Select(level => new JobProfileChoiceOption
            {
                Value = level.ToString(CultureInfo.InvariantCulture),
                Label = ToPersianDigits(level)
            }).ToList();

        public static IReadOnlyList<JobProfileChoiceOption> RequiredLevelChoices()
            => Enumerable.Range(1, 5).Select(level => new JobProfileChoiceOption
            {
                Value = level.ToString(CultureInfo.InvariantCulture),
                Label = ToPersianDigits(level)
            }).ToList();
    }

    public sealed class JobProfileFormDraft
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string JobFamily { get; set; } = JobFamilies.Technical;
        public string CareerTrack { get; set; } = CareerTracks.Specialist;
        public int Level { get; set; } = 1;
        public string? Purpose { get; set; }
        public string? Responsibilities { get; set; }
        public string? AuthorityLimits { get; set; }
        public short? DepartmentId { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public sealed class JobProfileKpiDraft
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Dimension { get; set; } = JobProfileKpiDimensions.Quantity;
        public decimal WeightPercent { get; set; }
        public bool IsReverseScored { get; set; }
        public decimal TargetValue { get; set; }
        public decimal MinAcceptableValue { get; set; }
        public decimal MaxScoreValue { get; set; }
        public string? DataSource { get; set; }
        public string? Unit { get; set; }
        public string MissingDataPolicy { get; set; } = JobProfileMissingDataPolicies.Zero;
    }

    public sealed class JobProfileCompetencyDraft
    {
        public Guid Id { get; set; }
        public Guid CompetencyId { get; set; }
        public int RequiredLevel { get; set; } = 3;
        public bool IsCritical { get; set; }
    }

    public sealed class JobProfileListFilter
    {
        public string? SearchText { get; set; }
        public short? DepartmentId { get; set; }
        public string? JobFamily { get; set; }
        public string? Status { get; set; }
    }

    public sealed class JobProfileListMetrics
    {
        public int Total { get; init; }
        public int Active { get; init; }
        public decimal CoveragePercent { get; init; }
        public int ConfiguredKpiCount { get; init; }
        public int CriticalCompetencyCount { get; init; }
        public string TotalLabel => JobProfileUiLabels.ToPersianDigits(Total);
        public string ActiveLabel => JobProfileUiLabels.ToPersianDigits(Active);
        public string CoverageLabel => JobProfileUiLabels.PercentLabel(CoveragePercent);
        public string KpiAndCriticalLabel =>
            JobProfileUiLabels.ToPersianDigits(ConfiguredKpiCount) + " شاخص · " +
            JobProfileUiLabels.ToPersianDigits(CriticalCompetencyCount) + " دروازه";
    }

    public sealed class JobProfileListRow
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string JobFamily { get; init; } = string.Empty;
        public string JobFamilyLabel { get; init; } = JobProfileUiLabels.Unassigned;
        public string CareerTrack { get; init; } = string.Empty;
        public string CareerTrackLabel { get; init; } = JobProfileUiLabels.Unassigned;
        public int Level { get; init; }
        public string LevelLabel { get; init; } = JobProfileUiLabels.Unassigned;
        public short? DepartmentId { get; init; }
        public string DepartmentLabel { get; init; } = JobProfileUiLabels.Unassigned;
        public string? Purpose { get; init; }
        public string PurposePreview { get; init; } = JobProfileUiLabels.EmptyPurpose;
        public int KpiCount { get; init; }
        public string KpiCountLabel { get; init; } = "۰ شاخص";
        public int CriticalCompetencyCount { get; init; }
        public string CriticalCompetencyCountLabel { get; init; } = "۰ شایستگی الزامی";
        public bool IsActive { get; init; }
        public string StatusLabel { get; init; } = JobProfileUiLabels.ActiveFilter;
        public string StatusForeground { get; init; } = "#00E5D4";
        public string StatusBackground { get; init; } = "#0C2A33";
        public string StatusBorder { get; init; } = "#00E5D4";
        public string FamilyForeground { get; init; } = "#CBD5E1";
        public string FamilyBackground { get; init; } = "#1E293B";
        public string FamilyBorder { get; init; } = "#475569";
        public string ToggleActionLabel { get; init; } = "غیرفعال‌سازی";
        public bool CanManage { get; init; }
    }

    public sealed class JobProfileKpiRow
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Dimension { get; init; } = JobProfileKpiDimensions.Quantity;
        public string DimensionLabel { get; init; } = "کمیت";
        public string DimensionForeground { get; init; } = "#93C5FD";
        public string DimensionBackground { get; init; } = "#1E3A8A";
        public string DimensionBorder { get; init; } = "#3B82F6";
        public decimal WeightPercent { get; init; }
        public string WeightLabel { get; init; } = "۰٪";
        public bool IsReverseScored { get; init; }
        public string ScoringLabel { get; init; } = JobProfileUiLabels.DirectScoreLabel;
        public decimal TargetValue { get; init; }
        public decimal MinAcceptableValue { get; init; }
        public decimal MaxScoreValue { get; init; }
        public string TargetLabel { get; init; } = JobProfileUiLabels.Unassigned;
        public string? DataSource { get; init; }
        public string? Unit { get; init; }
        public string MissingDataPolicy { get; init; } = JobProfileMissingDataPolicies.Zero;
        public string MissingDataPolicyLabel { get; init; } = "صفر";
    }

    public sealed class JobProfileCompetencyRow
    {
        public Guid Id { get; init; }
        public Guid CompetencyId { get; init; }
        public string CompetencyCode { get; init; } = string.Empty;
        public string CompetencyTitle { get; init; } = string.Empty;
        public int RequiredLevel { get; init; }
        public string RequiredLevelLabel { get; init; } = "۳";
        public bool IsCritical { get; init; }
        public string CriticalLabel { get; init; } = JobProfileUiLabels.OptionalCompetencyLabel;
        public string CriticalForeground { get; init; } = "#93C5FD";
        public string CriticalBackground { get; init; } = "#1E3A8A";
        public string CriticalBorder { get; init; } = "#3B82F6";
    }

    public sealed class JobProfileDepartmentOption
    {
        public short? Id { get; init; }
        public string Title { get; init; } = JobProfileUiLabels.AllFilter;
        public bool IsAll => Id == null;
        public string DisplayLabel => Title;
    }

    public sealed class JobProfileCompetencyOption
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string DisplayLabel => string.IsNullOrWhiteSpace(Code) ? Title : Code + " · " + Title;
    }

    public sealed class JobProfileChoiceOption
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }

    public sealed class JobProfileFamilyOption
    {
        public string? Value { get; init; }
        public string Label { get; init; } = JobProfileUiLabels.AllFilter;
        public int Count { get; init; }
        public bool IsAll => Value == null;
        public string DisplayLabel => IsAll
            ? Label
            : Label + " · " + JobProfileUiLabels.ToPersianDigits(Count);
    }

    public sealed class JobProfilesListSnapshot
    {
        public bool CanManage { get; init; }
        public bool CatalogIsEmpty { get; init; }
        public JobProfileListMetrics Metrics { get; init; } = new();
        public IReadOnlyList<JobProfileListRow> Profiles { get; init; } = Array.Empty<JobProfileListRow>();
        public IReadOnlyList<JobProfileDepartmentOption> Departments { get; init; } = Array.Empty<JobProfileDepartmentOption>();
        public IReadOnlyList<JobProfileFamilyOption> JobFamilies { get; init; } = Array.Empty<JobProfileFamilyOption>();
        public IReadOnlyList<JobProfileCompetencyOption> Competencies { get; init; } = Array.Empty<JobProfileCompetencyOption>();
        public IReadOnlyList<JobProfileChoiceOption> JobFamilyChoices { get; init; } = Array.Empty<JobProfileChoiceOption>();
        public IReadOnlyList<JobProfileChoiceOption> CareerTrackChoices { get; init; } = Array.Empty<JobProfileChoiceOption>();
        public IReadOnlyList<JobProfileChoiceOption> DimensionChoices { get; init; } = Array.Empty<JobProfileChoiceOption>();
        public IReadOnlyList<JobProfileChoiceOption> MissingDataPolicyChoices { get; init; } = Array.Empty<JobProfileChoiceOption>();
        public IReadOnlyList<JobProfileChoiceOption> LevelChoices { get; init; } = Array.Empty<JobProfileChoiceOption>();
        public IReadOnlyList<JobProfileChoiceOption> RequiredLevelChoices { get; init; } = Array.Empty<JobProfileChoiceOption>();
    }

    public sealed class JobProfileDetailSnapshot
    {
        public bool CanManage { get; init; }
        public JobProfileFormDraft Profile { get; init; } = new();
        public string DepartmentLabel { get; init; } = JobProfileUiLabels.Unassigned;
        public int ActiveAssignmentCount { get; init; }
        public string ActiveAssignmentLabel { get; init; } = "۰ انتصاب فعال";
        public decimal KpiWeightTotal { get; init; }
        public string KpiWeightTotalLabel { get; init; } = "مجموع وزن: ۰٪";
        public IReadOnlyList<JobProfileKpiRow> Kpis { get; init; } = Array.Empty<JobProfileKpiRow>();
        public IReadOnlyList<JobProfileCompetencyRow> Competencies { get; init; } = Array.Empty<JobProfileCompetencyRow>();
    }
}
