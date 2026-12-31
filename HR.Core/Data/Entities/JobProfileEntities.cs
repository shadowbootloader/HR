using System;
using System.Collections.Generic;

namespace HR.Data.Entities
{
    public static class JobFamilies
    {
        public const string Administrative = "Administrative";
        public const string Technical = "Technical";
        public const string Operational = "Operational";
        public const string Service = "Service";
        public const string Management = "Management";

        public static readonly string[] All =
        {
            Administrative,
            Technical,
            Operational,
            Service,
            Management
        };

        public static bool IsDefined(string? value)
            => value is Administrative or Technical or Operational or Service or Management;
    }

    public static class CareerTracks
    {
        public const string Specialist = "Specialist";
        public const string Management = "Management";
        public const string Project = "Project";

        public static readonly string[] All =
        {
            Specialist,
            Management,
            Project
        };

        public static bool IsDefined(string? value)
            => value is Specialist or Management or Project;
    }

    public static class JobProfileKpiDimensions
    {
        public const string Quantity = "Quantity";
        public const string Quality = "Quality";
        public const string Timeliness = "Timeliness";
        public const string OrganizationalImpact = "OrganizationalImpact";

        public static readonly string[] All =
        {
            Quantity,
            Quality,
            Timeliness,
            OrganizationalImpact
        };

        public static bool IsDefined(string? value)
            => value is Quantity or Quality or Timeliness or OrganizationalImpact;
    }

    public static class JobProfileMissingDataPolicies
    {
        public const string Zero = "Zero";
        public const string Skip = "Skip";
        public const string Fail = "Fail";

        public static bool IsDefined(string? value)
            => value is Zero or Skip or Fail;

        public static string Normalize(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return Zero;

            var value = stored.Trim();
            if (value.Equals(Skip, StringComparison.OrdinalIgnoreCase)
                || value.Equals("Exclude", StringComparison.OrdinalIgnoreCase)
                || value.Equals("Ignore", StringComparison.OrdinalIgnoreCase))
                return Skip;
            if (value.Equals(Fail, StringComparison.OrdinalIgnoreCase)
                || value.Equals("Reject", StringComparison.OrdinalIgnoreCase)
                || value.Equals("Error", StringComparison.OrdinalIgnoreCase))
                return Fail;
            if (value.Equals(Zero, StringComparison.OrdinalIgnoreCase)
                || value.Equals("TreatAsZero", StringComparison.OrdinalIgnoreCase)
                || value.Equals("UseZero", StringComparison.OrdinalIgnoreCase))
                return Zero;

            return value;
        }
    }

    /// <summary>
    /// شناسنامه شغل. خانواده شغلی، مسیر پیشرفت، سطح و شرح اختیار را نگه می‌دارد.
    /// </summary>
    public class JobProfile
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string JobFamily { get; set; } = JobFamilies.Administrative;
        public string CareerTrack { get; set; } = CareerTracks.Specialist;
        public int Level { get; set; } = 1;
        public string? Purpose { get; set; }
        public string? Responsibilities { get; set; }
        public string? AuthorityLimits { get; set; }
        public short? DepartmentId { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        public Department? Department { get; set; }
        public ICollection<JobProfileKpi> Kpis { get; set; } = new List<JobProfileKpi>();
        public ICollection<JobProfileCompetency> CompetencyRequirements { get; set; } = new List<JobProfileCompetency>();
        public ICollection<EmployeeJobAssignment> Assignments { get; set; } = new List<EmployeeJobAssignment>();
    }

    /// <summary>
    /// شاخص بهره‌وری چهاربعدی شغل: کمیت، کیفیت، زمان و اثر سازمانی.
    /// </summary>
    public class JobProfileKpi
    {
        public Guid Id { get; set; }
        public Guid JobProfileId { get; set; }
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

        public JobProfile JobProfile { get; set; } = null!;
    }

    public class JobProfileCompetency
    {
        public Guid Id { get; set; }
        public Guid JobProfileId { get; set; }
        public Guid CompetencyId { get; set; }
        public int RequiredLevel { get; set; }
        public bool IsCritical { get; set; }

        public JobProfile JobProfile { get; set; } = null!;
        public Competency Competency { get; set; } = null!;
    }

    public class EmployeeJobAssignment
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid JobProfileId { get; set; }
        public DateTime EffectiveFrom { get; set; }
        public DateTime? EffectiveTo { get; set; }
        public bool IsPrimary { get; set; }

        public Employee Employee { get; set; } = null!;
        public JobProfile JobProfile { get; set; } = null!;
    }
}
