namespace HR.Services.Assessments
{
    public sealed class EvidenceCoverageResult
    {
        public Guid AttemptId { get; init; }
        public int TotalCount { get; init; }
        public int PendingCount { get; init; }
        public int VerifiedCount { get; init; }
        public int RejectedCount { get; init; }
        public int ActiveVerifiedCount { get; init; }
        public int MinimumRequired { get; init; }
        public bool IsRequirementMet { get; init; }
    }

    public sealed class BarrierGroupSummary
    {
        public int TotalCount { get; init; }
        public int ActiveCount { get; init; }
        public int ResolvedCount { get; init; }
        public int MaxSeverity { get; init; }
        public double AverageSeverity { get; init; }
    }

    public sealed class ExternalBarrierSummary
    {
        public Guid EmployeeId { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public BarrierGroupSummary ExternalSystemic { get; init; } = new();
        public BarrierGroupSummary Individual { get; init; } = new();
        public int ManagerialCount { get; init; }
        public int ProcessCount { get; init; }
        public int ResourceCount { get; init; }
        public int ExternalCount { get; init; }
        public bool HasActiveExternalBarriers { get; init; }
    }
}
