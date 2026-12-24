namespace HR.Services.Assessments
{
    /// <summary>
    /// ردیف تلاش برای ماشین‌حساب تجمیع. شناسه ارزیاب فقط ورودی است و در خروجی نمی‌آید.
    /// </summary>
    public sealed class AggregationAttemptInput
    {
        public Guid AttemptId { get; set; }
        public Guid AssessmentId { get; set; }
        public Guid EmployeeId { get; set; }
        public string? EvaluationType { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public Guid? RecordedByUserId { get; set; }
        public int? ProjectId { get; set; }
        public DateTime? SubmittedAt { get; set; }
        public double? TotalScore { get; set; }
        public string? ResponseDisposition { get; set; }
        public string? EvaluationAxis { get; set; }
        public bool NormalizeTo100 { get; set; } = true;

        /// <summary>
        /// در تجمیع چرخه نادیده گرفته می‌شود. نتیجه چرخه نباید به روز محاسبه وابسته باشد.
        /// </summary>
        public DateTime? ValidUntil { get; set; }
    }

    public sealed class AggregationAssignmentInput
    {
        public Guid AssignmentId { get; set; }
        public Guid AssessmentId { get; set; }
        public Guid EmployeeId { get; set; }
        public string? EvaluationType { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public int? ProjectId { get; set; }
        public string? Status { get; set; }
        public string? EvaluationAxis { get; set; }
    }

    public sealed class EvaluationAggregationResult
    {
        public decimal? TotalScore { get; set; }
        public bool IsPublishable { get; set; }
        public bool HasDisagreement { get; set; }
        public int DistinctValidPeerAssessorCount { get; set; }
        public IReadOnlyDictionary<string, decimal> EffectiveWeights { get; set; }
            = new Dictionary<string, decimal>(StringComparer.Ordinal);
        public IReadOnlyList<string> WarningCodes { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> WarningLabels { get; set; } = Array.Empty<string>();
        public IReadOnlyList<EvaluationAggregationSourceResult> Sources { get; set; }
            = Array.Empty<EvaluationAggregationSourceResult>();
        public IReadOnlyList<EvaluationAggregationComponent> Components { get; set; }
            = Array.Empty<EvaluationAggregationComponent>();
    }

    public sealed class EvaluationAggregationSourceResult
    {
        public string EvaluationType { get; set; } = string.Empty;
        public decimal? Score { get; set; }
        public int ValidResponseCount { get; set; }
        public int ExpectedResponseCount { get; set; }
        public decimal CoveragePercent { get; set; }
        public bool Missing { get; set; }
        public IReadOnlyList<string> MissingReasonCodes { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> MissingReasonLabels { get; set; } = Array.Empty<string>();
    }

    public sealed class EvaluationAggregationComponent
    {
        public Guid AttemptId { get; set; }
        public string EvaluationType { get; set; } = string.Empty;
        public decimal? RawScore { get; set; }
        public decimal? WeightApplied { get; set; }
        public bool Included { get; set; }
        public string? ExcludeReasonCode { get; set; }
        public string? ExcludeReasonLabel { get; set; }
    }
}
