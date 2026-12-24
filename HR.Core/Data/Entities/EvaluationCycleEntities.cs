using System;
using System.Collections.Generic;

namespace HR.Data.Entities
{
    public static class EvaluationCycleStatuses
    {
        public const string Planned = "Planned";
        public const string Active = "Active";
        public const string Closed = "Closed";

        public static readonly string[] All = { Planned, Active, Closed };

        public static bool IsDefined(string? status)
            => status is Planned or Active or Closed;

        public static bool IsClosed(string? status)
            => string.Equals(status, Closed, StringComparison.Ordinal);
    }

    public static class EvaluationTypes
    {
        public const string Self = "Self";
        public const string Manager = "Manager";
        public const string Peer = "Peer";
        public const string ThreeSixty = "ThreeSixty";
        public const string TechnicalExam = "TechnicalExam";

        public static readonly string[] All = { Self, Manager, Peer, ThreeSixty, TechnicalExam };

        public static bool IsDefined(string? value)
            => value is Self or Manager or Peer or ThreeSixty or TechnicalExam;

        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return Self;
            var trimmed = value.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return trimmed;
        }
    }

    public static class AssignmentStatuses
    {
        public const string Assigned = "Assigned";
        public const string InProgress = "InProgress";
        public const string Submitted = "Submitted";
        public const string Expired = "Expired";
        public const string Cancelled = "Cancelled";

        public static readonly string[] All = { Assigned, InProgress, Submitted, Expired, Cancelled };

        public static bool IsDefined(string? status)
            => status is Assigned or InProgress or Submitted or Expired or Cancelled;

        public static bool IsOpen(string? status)
        {
            var normalized = Normalize(status);
            return normalized is Assigned or InProgress;
        }

        public static bool IsTerminal(string? status)
        {
            var normalized = Normalize(status);
            return normalized is Submitted or Expired or Cancelled;
        }

        public static string Normalize(string? status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return Assigned;
            var trimmed = status.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return trimmed;
        }
    }

    public class EvaluationCycle
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string Status { get; set; } = EvaluationCycleStatuses.Planned;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public string? LifecycleStatus { get; set; }
        public Guid? AggregationPolicyVersionId { get; set; }
        public int? AppealDeadlineDays { get; set; }
        public Guid? SnapshotId { get; set; }

        public ICollection<AssessmentAssignment> Assignments { get; set; } = new List<AssessmentAssignment>();
        public ICollection<AssessmentAttempt> Attempts { get; set; } = new List<AssessmentAttempt>();
    }

    public class AttemptDimensionScore
    {
        public Guid Id { get; set; }
        public Guid AttemptId { get; set; }
        public string DimensionKey { get; set; } = string.Empty;
        public Guid? CompetencyId { get; set; }
        public double RawScore { get; set; }
        public double MaxScore { get; set; }
        public double NormalizedScore { get; set; }

        public AssessmentAttempt Attempt { get; set; } = null!;
        public Competency? Competency { get; set; }
    }
}
