namespace HR.Services.Assessments
{
    public sealed class NonResponseSave
    {
        public Guid? AttemptId { get; set; }
        public Guid EmployeeId { get; set; }
        public string AssessmentCode { get; set; } = string.Empty;
        public string? EvaluationType { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public int? ProjectId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string? Disposition { get; set; }
        public DateTime RecordedAt { get; set; }
    }

    public sealed class NonResponseSummary
    {
        public Guid AttemptId { get; init; }
        public Guid EmployeeId { get; init; }
        public string AssessmentCode { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Disposition { get; init; } = string.Empty;
        public string DispositionLabel { get; init; } = string.Empty;
        public DateTime RecordedAt { get; init; }
        public string EvaluationType { get; init; } = string.Empty;
        public Guid? EvaluatorEmployeeId { get; init; }
        public bool AssessorIdentityConfidential { get; init; }
        public string AssessorIdentityLabel { get; init; } = string.Empty;
        public Guid? EvaluationCycleId { get; init; }
        public int? ProjectId { get; init; }
    }
}
