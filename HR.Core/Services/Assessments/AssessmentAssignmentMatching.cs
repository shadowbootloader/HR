using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Context matching for <see cref="AssessmentAssignment"/> rows that share
    /// <c>(EmployeeId, AssessmentId)</c> but differ by source, cycle, assessor, or project.
    /// </summary>
    internal static class AssessmentAssignmentMatching
    {
        public static bool SameScope(
            int? assignmentProjectId,
            Guid? assignmentCycleId,
            string? assignmentType,
            int? attemptProjectId,
            Guid? attemptCycleId,
            string? attemptType)
            => assignmentProjectId == attemptProjectId
                && assignmentCycleId == attemptCycleId
                && EvaluationTypes.Normalize(assignmentType) == EvaluationTypes.Normalize(attemptType);

        public static bool SameScope(AssessmentAssignment assignment, AssessmentAttempt attempt)
            => SameScope(
                assignment.ProjectId,
                assignment.EvaluationCycleId,
                assignment.EvaluationType,
                attempt.ProjectId,
                attempt.EvaluationCycleId,
                attempt.EvaluationType);

        public static bool ExactAssessor(AssessmentAssignment assignment, AssessmentAttempt attempt)
            => assignment.EvaluatorEmployeeId == attempt.EvaluatorEmployeeId;

        public static bool SelfAssessorEquivalent(AssessmentAssignment assignment, AssessmentAttempt attempt)
            => EvaluationTypes.Normalize(assignment.EvaluationType) == EvaluationTypes.Self
                && EvaluationTypes.Normalize(attempt.EvaluationType) == EvaluationTypes.Self
                && AssessmentAttemptPersistence.SelfAssessorsMatch(
                    assignment.EvaluatorEmployeeId,
                    attempt.EvaluatorEmployeeId,
                    attempt.EmployeeId);

        public static bool EmptyAssessorSlot(AssessmentAssignment assignment)
            => assignment.EvaluatorEmployeeId == null;

        public static bool MatchesPending(AssessmentAssignment assignment, AssessmentAttempt attempt)
        {
            if (!SameScope(assignment, attempt))
                return false;
            if (assignment.EvaluatorEmployeeId == null)
                return true;
            if (assignment.EvaluatorEmployeeId == attempt.EvaluatorEmployeeId)
                return true;
            return EvaluationTypes.Normalize(assignment.EvaluationType) == EvaluationTypes.Self
                && EvaluationTypes.Normalize(attempt.EvaluationType) == EvaluationTypes.Self
                && AssessmentAttemptPersistence.SelfAssessorsMatch(
                    assignment.EvaluatorEmployeeId,
                    attempt.EvaluatorEmployeeId,
                    attempt.EmployeeId);
        }

        public static bool IsOutstanding(
            AssessmentAssignment assignment,
            IEnumerable<AssessmentAttempt> completedAttempts)
        {
            if (!AssignmentStatuses.IsOpen(assignment.Status) || assignment.CompletedAttemptId != null)
                return false;
            return !completedAttempts.Any(attempt =>
                attempt.EmployeeId == assignment.EmployeeId
                && attempt.AssessmentId == assignment.AssessmentId
                && attempt.SubmittedAt != null
                && attempt.ResponseDisposition == null
                && MatchesPending(assignment, attempt));
        }

        public static bool IsLegacySelf(AssessmentAssignment assignment)
            => EvaluationTypes.Normalize(assignment.EvaluationType) == EvaluationTypes.Self
                && assignment.EvaluationCycleId == null
                && assignment.ProjectId == null
                && AssessmentAttemptPersistence.IsSelfAssessorSlot(
                    assignment.EvaluatorEmployeeId,
                    assignment.EmployeeId);
    }
}
