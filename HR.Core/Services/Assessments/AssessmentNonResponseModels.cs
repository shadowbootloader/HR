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

    public sealed class NonResponseReplayLookup
    {
        public static NonResponseReplayLookup None { get; } = new() { Kind = NonResponseReplayKind.None };
        public static NonResponseReplayLookup HiddenExact { get; } = new() { Kind = NonResponseReplayKind.HiddenExact };

        public static NonResponseReplayLookup Visible(NonResponseSummary row)
            => new() { Kind = NonResponseReplayKind.Visible, Row = row };

        public NonResponseReplayKind Kind { get; init; }
        public NonResponseSummary? Row { get; init; }
    }

    public enum NonResponseReplayKind
    {
        None = 0,
        Visible = 1,
        HiddenExact = 2
    }
}
