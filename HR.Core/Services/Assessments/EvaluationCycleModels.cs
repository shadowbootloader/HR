namespace HR.Services.Assessments
{
    public sealed class EvaluationCycleRecord
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string Status { get; set; } = "Planned";
        public string? LifecycleStatus { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public IReadOnlyList<Guid> OverlappingAssignmentEmployeeIds { get; set; } = Array.Empty<Guid>();
        public IReadOnlyList<string> OverlappingAssignmentNames { get; set; } = Array.Empty<string>();
        public int OverlappingAssignmentHiddenCount { get; set; }
    }

    public sealed class EvaluationCycleMissingJobProfilePreview
    {
        public bool WouldSnapshot { get; init; }
        public int Count { get; init; }
        public IReadOnlyList<string> Names { get; init; } = Array.Empty<string>();
        public int HiddenCount { get; init; }
    }
}
