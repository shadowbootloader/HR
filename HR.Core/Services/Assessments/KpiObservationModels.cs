namespace HR.Services.Assessments
{
    public sealed class KpiObservationDraft
    {
        public Guid EmployeeId { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public Guid JobProfileVersionId { get; set; }
        public Guid JobProfileVersionKpiId { get; set; }
        public string KpiCode { get; set; } = string.Empty;
        public DateTime PeriodStart { get; set; }
        public DateTime PeriodEnd { get; set; }
        public decimal? RawValue { get; set; }
        public string? Unit { get; set; }
        public string SourceKind { get; set; } = string.Empty;
        public string? SourceRef { get; set; }
        public DateTime? ObservedAt { get; set; }
        public string? Status { get; set; }
    }

    public sealed class KpiObservationRecord
    {
        public Guid Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid EvaluationCycleId { get; set; }
        public Guid JobProfileVersionId { get; set; }
        public Guid JobProfileVersionKpiId { get; set; }
        public string KpiCode { get; set; } = string.Empty;
        public DateTime PeriodStart { get; set; }
        public DateTime PeriodEnd { get; set; }
        public decimal? RawValue { get; set; }
        public string? Unit { get; set; }
        public decimal? NormalizedValue { get; set; }
        public string SourceKind { get; set; } = string.Empty;
        public string? SourceRef { get; set; }
        public DateTime? ObservedAt { get; set; }
        public DateTime RecordedAt { get; set; }
        public string? RecordedBy { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? VerifiedBy { get; set; }
        public DateTime? VerifiedAt { get; set; }
        public IReadOnlyList<KpiObservationCorrectionRecord> Corrections { get; set; } =
            Array.Empty<KpiObservationCorrectionRecord>();
    }

    public sealed class KpiObservationCorrectionRecord
    {
        public Guid Id { get; set; }
        public Guid ObservationId { get; set; }
        public decimal? PreviousRawValue { get; set; }
        public decimal? NewRawValue { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? ApprovedBy { get; set; }
        public DateTime CorrectedAt { get; set; }
        public string? CorrectedBy { get; set; }
    }

    public sealed class KpiObservationProvenance
    {
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public Guid EvaluationCycleId { get; set; }
        public string CycleTitle { get; set; } = string.Empty;
        public Guid JobProfileVersionId { get; set; }
        public int VersionNumber { get; set; }
        public string ProfileCode { get; set; } = string.Empty;
        public string ProfileTitle { get; set; } = string.Empty;
        public IReadOnlyList<Guid> ObservationIds { get; set; } = Array.Empty<Guid>();
        public IReadOnlyList<KpiObservationRecord> Observations { get; set; } =
            Array.Empty<KpiObservationRecord>();
        public JobProfileKpiEvaluationResult? Evaluation { get; set; }
        public bool CanRecord { get; set; }
        public bool CanVerify { get; set; }
    }

    public sealed class KpiObservationCycleOption
    {
        public Guid CycleId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string DisplayLabel => Title + " · " + Status;
    }

    public sealed class KpiObservationEmployeeOption
    {
        public Guid EmployeeId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
    }
}
