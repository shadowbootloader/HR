using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public sealed class ContextualAssignmentRequest
    {
        public Guid EmployeeId { get; set; }
        public string AssessmentCode { get; set; } = string.Empty;
        public DateTime DueDate { get; set; }
        public int? ProjectId { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public string? EvaluationType { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public DateTime? ExpiresAt { get; set; }
    }

    public sealed class ProjectEvaluationAssignRequest
    {
        public int ProjectId { get; set; }
        public string AssessmentCode { get; set; } = string.Empty;
        public DateTime DueDate { get; set; }
        public string? EvaluationType { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public DateTime? ExpiresAt { get; set; }
    }

    public sealed class ContextualAttemptSave
    {
        public AttemptSave Attempt { get; set; } = new();
        public int? ProjectId { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public string? EvaluationType { get; set; }
        public Guid? EvaluationCycleId { get; set; }
    }

    public sealed class AttemptExecutionContext
    {
        public int? ProjectId { get; init; }
        public Guid? EvaluatorEmployeeId { get; init; }
        public string EvaluationType { get; init; } = EvaluationTypes.Self;
        public Guid? EvaluationCycleId { get; init; }

        public static AttemptExecutionContext Default { get; } = new();

        public static AttemptExecutionContext From(ContextualAttemptSave save)
            => new()
            {
                ProjectId = save.ProjectId,
                EvaluatorEmployeeId = save.EvaluatorEmployeeId,
                EvaluationType = EvaluationTypes.Normalize(save.EvaluationType),
                EvaluationCycleId = save.EvaluationCycleId
            };
    }

    public sealed class ProjectAssessmentSnapshot
    {
        public int ProjectId { get; init; }
        public IReadOnlyList<AssessmentAssignment> Assignments { get; init; } = Array.Empty<AssessmentAssignment>();
        public IReadOnlyList<AssessmentAttempt> Attempts { get; init; } = Array.Empty<AssessmentAttempt>();
    }
}
