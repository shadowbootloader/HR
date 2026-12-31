namespace HR.Services.Assessments
{
    public enum PlacementStatus
    {
        Placed = 0,
        InsufficientData = 1
    }

    public enum TalentBand
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    public sealed class NineBoxOptions
    {
        public int MinValidCycles { get; init; } = 2;
        public double LowExclusiveUpperBound { get; init; } = 60;
        public double HighInclusiveLowerBound { get; init; } = 80;
    }

    public sealed class CriticalityAssessmentDraft
    {
        public Guid EmployeeId { get; init; }
        public int RoleCriticalityLevel { get; init; }
        public int KnowledgeScarcityLevel { get; init; }
        public int ReplacementRiskLevel { get; init; }
        public string? Notes { get; init; }
        public DateTime? ValidUntil { get; init; }
    }

    public sealed class CriticalityAssessmentRecord
    {
        public Guid Id { get; init; }
        public Guid EmployeeId { get; init; }
        public int RoleCriticalityLevel { get; init; }
        public int KnowledgeScarcityLevel { get; init; }
        public int ReplacementRiskLevel { get; init; }
        public decimal SummaryScore { get; init; }
        public string? Notes { get; init; }
        public DateTime AssessedAt { get; init; }
        public string? AssessedBy { get; init; }
        public DateTime? ValidUntil { get; init; }
    }

    public sealed class PerformanceView
    {
        public Guid EmployeeId { get; init; }
        public double? Score { get; init; }
        public int ValidCycleCount { get; init; }
        public int ValidAttemptCount { get; init; }
        public TalentBand? Band { get; init; }
        public DateTime? LastAssessedAt { get; init; }
        public IReadOnlyList<Guid> AttemptIds { get; init; } = Array.Empty<Guid>();
        public IReadOnlyList<TalentPublishedAggregateReference> PublishedAggregates { get; init; }
            = Array.Empty<TalentPublishedAggregateReference>();
    }

    public sealed class PotentialView
    {
        public Guid EmployeeId { get; init; }
        public double? Score { get; init; }
        public int EvidenceCount { get; init; }
        public int SubmittedAssessmentCount { get; init; }
        public int CompetencyLinkedScoreCount { get; init; }
        public TalentBand? Band { get; init; }
        public DateTime? LastAssessedAt { get; init; }
    }

    public sealed class CriticalityView
    {
        public Guid EmployeeId { get; init; }
        public decimal? SummaryScore { get; init; }
        public int? RoleCriticalityLevel { get; init; }
        public int? KnowledgeScarcityLevel { get; init; }
        public int? ReplacementRiskLevel { get; init; }
        public DateTime? AssessedAt { get; init; }
        public string? AssessedBy { get; init; }
        public DateTime? ValidUntil { get; init; }
        public string? Notes { get; init; }
        public Guid? AssessmentId { get; init; }
        public bool HasEvidence { get; init; }
    }

    /// <summary>
    /// Three strictly independent talent views. There is no composite or blended score.
    /// </summary>
    public sealed class EmployeeThreeViewsResult
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public PerformanceView PerformanceView { get; init; } = new();
        public PotentialView PotentialView { get; init; } = new();
        public CriticalityView CriticalityView { get; init; } = new();
        public TalentResultBasisSnapshot Basis { get; init; } = new();
    }

    public sealed class NineBoxPlacement
    {
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public short? DepartmentId { get; init; }
        public PlacementStatus PlacementStatus { get; init; }
        public string? InsufficientReason { get; init; }
        public double? PerformanceScore { get; init; }
        public double? PotentialScore { get; init; }
        public TalentBand? PerformanceBand { get; init; }
        public TalentBand? PotentialBand { get; init; }
        public int? BoxNumber { get; init; }
        public string? BoxLabelEn { get; init; }
        public string? BoxLabelFa { get; init; }
        public string? DevelopmentGuidanceEn { get; init; }
        public string? DevelopmentGuidanceFa { get; init; }
        public bool AutomaticPromotion { get; init; }
        public bool AutomaticTermination { get; init; }
        public string GovernanceDisclaimerEn { get; init; } = NineBoxCatalog.GovernanceDisclaimerEn;
        public string GovernanceDisclaimerFa { get; init; } = NineBoxCatalog.GovernanceDisclaimerFa;
        public PerformanceView PerformanceView { get; init; } = new();
        public PotentialView PotentialView { get; init; } = new();
        public CriticalityView CriticalityView { get; init; } = new();
        public TalentResultBasisSnapshot Basis { get; init; } = new();
    }

    public sealed class OrganizationNineBoxResult
    {
        public short? DepartmentId { get; init; }
        public int EmployeeCount { get; init; }
        public int PlacedCount { get; init; }
        public int InsufficientDataCount { get; init; }
        public IReadOnlyDictionary<int, int> BoxCounts { get; init; } = new Dictionary<int, int>();
        public IReadOnlyList<NineBoxPlacement> Placements { get; init; } = Array.Empty<NineBoxPlacement>();
        public string GovernanceDisclaimerEn { get; init; } = NineBoxCatalog.GovernanceDisclaimerEn;
        public string GovernanceDisclaimerFa { get; init; } = NineBoxCatalog.GovernanceDisclaimerFa;
    }

    public static class NineBoxCatalog
    {
        public const string GovernanceDisclaimerEn =
            "Nine-box placement is decision support only. Box 9 is not automatic promotion and Box 1 is not automatic termination. A human reviewer must confirm every talent action.";

        public const string GovernanceDisclaimerFa =
            "جایگاه نه‌خانه‌ای فقط پشتیبان تصمیم است. خانه ۹ به‌معنای ارتقای خودکار نیست و خانه ۱ به‌معنای خاتمه همکاری خودکار نیست. هر اقدام استعدادی باید توسط انسان تأیید شود.";

        public static (string En, string Fa, string GuidanceEn, string GuidanceFa) Describe(int boxNumber) => boxNumber switch
        {
            1 => ("Underperformer", "نیازمند بهبود فوری",
                "Review role fit, support, and expectations with the employee. Do not treat this box as automatic termination.",
                "تناسب نقش، حمایت و انتظارات را با کارمند بررسی کنید. این خانه به‌معنای خاتمه همکاری خودکار نیست."),
            2 => ("Effective Contributor", "عملکرد مؤثر",
                "Sustain current contribution and clarify the next skill goals. Placement is not a promotion or exit decision.",
                "مشارکت فعلی را حفظ کنید و اهداف مهارتی بعدی را روشن کنید. این جایگاه تصمیم ارتقا یا خروج نیست."),
            3 => ("Trusted Professional", "متخصص قابل اتکا",
                "Recognize specialist depth and offer mastery paths. High performance here is not automatic promotion.",
                "عمق تخصصی را به رسمیت بشناسید و مسیر خبرگی پیشنهاد دهید. عملکرد بالا در این خانه ارتقای خودکار نیست."),
            4 => ("Inconsistent Player", "عملکرد ناپایدار",
                "Diagnose blockers and agree a time-boxed performance plan. Do not treat this box as automatic termination.",
                "موانع را تشخیص دهید و برنامه عملکردی زمان‌دار توافق کنید. این خانه به‌معنای خاتمه همکاری خودکار نیست."),
            5 => ("Core Player", "بازیکن اصلی",
                "Keep the employee engaged with stretch assignments and regular feedback.",
                "کارمند را با مأموریت‌های چالشی و بازخورد منظم درگیر نگه دارید."),
            6 => ("High Performer", "عملکرد بالا",
                "Offer broader scope where useful. High performance is not automatic promotion.",
                "در صورت تناسب، دامنه مسئولیت گسترده‌تری پیشنهاد دهید. عملکرد بالا ارتقای خودکار نیست."),
            7 => ("Rough Diamond", "استعداد خام",
                "Investigate performance barriers and provide coaching. Potential does not override current results.",
                "موانع عملکرد را بررسی و مربی‌گری فراهم کنید. استعداد جایگزین نتایج فعلی نیست."),
            8 => ("High Potential", "استعداد بالا",
                "Offer development assignments and mentoring. This box is not automatic promotion.",
                "مأموریت‌های توسعه‌ای و منتورینگ پیشنهاد دهید. این خانه ارتقای خودکار نیست."),
            9 => ("Star", "ستاره",
                "Discuss retention and growth options with a human reviewer. Box 9 is not automatic promotion.",
                "گزینه‌های نگهداشت و رشد را با بازبین انسانی مطرح کنید. خانه ۹ ارتقای خودکار نیست."),
            _ => throw new ArgumentOutOfRangeException(nameof(boxNumber), "شماره خانه باید بین ۱ تا ۹ باشد.")
        };

        public static int MapBox(TalentBand performance, TalentBand potential)
        {
            var perf = (int)performance;
            var pot = (int)potential;
            return (pot * 3) + perf + 1;
        }
    }
}
