namespace HR.Services.Assessments
{
    public static class FinalizationGateCheckCodes
    {
        public const string PublishedAggregate = "PublishedAggregate";
        public const string RequiredSources = "RequiredSources";
        public const string EvidenceRequirements = "EvidenceRequirements";
        public const string KpiObservations = "KpiObservations";
        public const string OpenAppeals = "OpenAppeals";
        public const string CommitteeCases = "CommitteeCases";
    }

    public sealed class FinalizationGateCheck
    {
        public string Code { get; init; } = string.Empty;
        public bool Passed { get; init; }
        public string Label { get; init; } = string.Empty;
        public string Detail { get; init; } = string.Empty;
        public Guid? EmployeeId { get; init; }
    }

    public sealed class FinalizationGateResult
    {
        public Guid CycleId { get; init; }
        public bool Passed { get; init; }
        public IReadOnlyList<FinalizationGateCheck> Checks { get; init; } = Array.Empty<FinalizationGateCheck>();
        public IReadOnlyList<FinalizationGateCheck> Failures
            => Checks.Where(item => !item.Passed).ToList();

        public string FormatFailures()
        {
            var failures = Failures;
            if (failures.Count == 0)
                return string.Empty;

            return EvaluationCycleLifecycleService.GateFailedMessage
                + Environment.NewLine
                + string.Join(Environment.NewLine, failures.Select(item => "• " + item.Label + ": " + item.Detail));
        }
    }
}
