using System;
using System.Collections.Generic;

namespace HR.Data.Entities
{
    public static class AppealStatuses
    {
        public const string Submitted = "Submitted";
        public const string UnderReview = "UnderReview";
        public const string Upheld = "Upheld";
        public const string Adjusted = "Adjusted";
        public const string Rejected = "Rejected";

        public static readonly string[] All = { Submitted, UnderReview, Upheld, Adjusted, Rejected };

        public static bool IsDefined(string? status)
            => status is Submitted or UnderReview or Upheld or Adjusted or Rejected;

        public static bool IsResolutionStatus(string? status)
            => status is Upheld or Adjusted or Rejected;

        public static bool IsResolved(string? status)
            => IsResolutionStatus(Normalize(status));

        public static string Normalize(string? status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return string.Empty;
            var trimmed = status.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return trimmed;
        }
    }

    public static class ReadinessLevels
    {
        public const string ReadyNow = "ReadyNow";
        public const string ReadySoon = "ReadySoon";
        public const string Developing = "Developing";
        public const string NotYetAssessed = "NotYetAssessed";

        public static readonly string[] All = { ReadyNow, ReadySoon, Developing, NotYetAssessed };

        public static bool IsDefined(string? value)
            => value is ReadyNow or ReadySoon or Developing or NotYetAssessed;

        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var trimmed = value.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return trimmed;
        }
    }

    public static class IdpStatuses
    {
        public const string Draft = "Draft";
        public const string Active = "Active";
        public const string Completed = "Completed";
        public const string Reviewed = "Reviewed";

        public static readonly string[] All = { Draft, Active, Completed, Reviewed };

        public static bool IsDefined(string? value)
            => value is Draft or Active or Completed or Reviewed;

        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var trimmed = value.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return trimmed;
        }
    }

    public static class IdpActionTypes
    {
        public const string Training = "Training";
        public const string Project = "Project";
        public const string Coaching = "Coaching";
        public const string Mentoring = "Mentoring";
        public const string JobRotation = "JobRotation";

        public static readonly string[] All = { Training, Project, Coaching, Mentoring, JobRotation };

        public static bool IsDefined(string? value)
            => value is Training or Project or Coaching or Mentoring or JobRotation;

        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var trimmed = value.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return trimmed;
        }
    }

    public static class IdpActionStatuses
    {
        public const string Planned = "Planned";
        public const string InProgress = "InProgress";
        public const string Completed = "Completed";
        public const string Cancelled = "Cancelled";

        public static readonly string[] All = { Planned, InProgress, Completed, Cancelled };

        public static bool IsDefined(string? value)
            => value is Planned or InProgress or Completed or Cancelled;

        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var trimmed = value.Trim();
            foreach (var item in All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return trimmed;
        }
    }

    public class AssessmentAppeal
    {
        public int Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid AttemptId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? EvidenceSummary { get; set; }
        public string Status { get; set; } = AppealStatuses.Submitted;
        public DateTime SubmittedAt { get; set; }
        public Guid? ReviewerEmployeeId { get; set; }
        public string? ReviewNotes { get; set; }
        public DateTime? ResolvedAt { get; set; }
        public string? ResolutionDecision { get; set; }
        public DateTime? DeadlineAt { get; set; }

        public Employee Employee { get; set; } = null!;
        public AssessmentAttempt Attempt { get; set; } = null!;
        public Employee? ReviewerEmployee { get; set; }
        public ICollection<ScoreAdjustmentAudit> ScoreAdjustments { get; set; } = new List<ScoreAdjustmentAudit>();
    }

    public class ScoreAdjustmentAudit
    {
        public int Id { get; set; }
        public Guid AttemptId { get; set; }
        public int? AppealId { get; set; }
        public decimal OldScore { get; set; }
        public decimal NewScore { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string ChangedBy { get; set; } = string.Empty;
        public DateTime ChangedAt { get; set; }
        public string? ApprovedBy { get; set; }
        public bool IsCalibrationAdjustment { get; set; }

        public AssessmentAttempt Attempt { get; set; } = null!;
        public AssessmentAppeal? Appeal { get; set; }
    }

    public class IndividualDevelopmentPlan
    {
        public int Id { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string TargetRoleTitle { get; set; } = string.Empty;
        public string TargetCareerTrack { get; set; } = CareerTracks.Specialist;
        public string ReadinessLevel { get; set; } = ReadinessLevels.NotYetAssessed;
        public string Status { get; set; } = IdpStatuses.Draft;
        public DateTime CreatedAt { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public DateTime? NextReviewDate { get; set; }

        public Employee Employee { get; set; } = null!;
        public EvaluationCycle? EvaluationCycle { get; set; }
        public ICollection<IdpActionItem> ActionItems { get; set; } = new List<IdpActionItem>();
    }

    public class IdpActionItem
    {
        public int Id { get; set; }
        public int PlanId { get; set; }
        public Guid? CompetencyId { get; set; }
        public int CurrentLevel { get; set; }
        public int TargetLevel { get; set; }
        public string ActionType { get; set; } = IdpActionTypes.Training;
        public string Description { get; set; } = string.Empty;
        public string? OwnerName { get; set; }
        public DateTime? DueDate { get; set; }
        public string? SuccessCriteria { get; set; }
        public string Status { get; set; } = IdpActionStatuses.Planned;
        public string? EffectivenessNote { get; set; }

        public IndividualDevelopmentPlan Plan { get; set; } = null!;
        public Competency? Competency { get; set; }
    }
}
