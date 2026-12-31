using System;
using System.Collections.Generic;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public sealed class SubmitAppealRequest
    {
        public Guid EmployeeId { get; set; }
        public Guid AttemptId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? EvidenceSummary { get; set; }
    }

    public sealed class ResolveAppealRequest
    {
        public int AppealId { get; set; }
        public string Status { get; set; } = string.Empty;
        public string ReviewNotes { get; set; } = string.Empty;
        public string? ResolutionDecision { get; set; }
        public decimal? NewScore { get; set; }
        public string? AdjustmentReason { get; set; }
        public string? ApprovedBy { get; set; }
    }

    public sealed class CalibrationAdjustmentRequest
    {
        public Guid AttemptId { get; set; }
        public decimal NewScore { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string ApprovedBy { get; set; } = string.Empty;
    }

    public sealed class CreateIdpRequest
    {
        public Guid EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string TargetRoleTitle { get; set; } = string.Empty;
        public string TargetCareerTrack { get; set; } = CareerTracks.Specialist;
        public string ReadinessLevel { get; set; } = ReadinessLevels.NotYetAssessed;
        public string? Status { get; set; }
        public DateTime? NextReviewDate { get; set; }
    }

    public sealed class UpdateReadinessRequest
    {
        public int PlanId { get; set; }
        public string ReadinessLevel { get; set; } = string.Empty;
        public string? Status { get; set; }
        public DateTime? NextReviewDate { get; set; }
    }

    public sealed class UpdateIdpRequest
    {
        public int PlanId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string TargetRoleTitle { get; set; } = string.Empty;
        public string TargetCareerTrack { get; set; } = CareerTracks.Specialist;
        public string ReadinessLevel { get; set; } = ReadinessLevels.NotYetAssessed;
        public string? Status { get; set; }
        public DateTime? NextReviewDate { get; set; }
    }

    public sealed class IdpActionItemInput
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
        public string? Status { get; set; }
        public string? EffectivenessNote { get; set; }
        public Guid? EmployeeId { get; set; }
        public bool FromCompetencyGap { get; set; }
        public bool ConfirmDuplicate { get; set; }
    }

    public sealed class IdpActionFromGapResult
    {
        public bool DuplicateWarning { get; set; }
        public string? DuplicateWarningMessage { get; set; }
        public IdpActionItemDto? ExistingAction { get; set; }
        public IdpActionItemDto? Saved { get; set; }
    }

    public sealed class AssessmentAppealDto
    {
        public int Id { get; set; }
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public Guid AttemptId { get; set; }
        public double? AttemptTotalScore { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? EvidenceSummary { get; set; }
        public string Status { get; set; } = AppealStatuses.Submitted;
        public DateTime SubmittedAt { get; set; }
        public Guid? ReviewerEmployeeId { get; set; }
        public string? ReviewerEmployeeName { get; set; }
        public string? ReviewNotes { get; set; }
        public DateTime? ResolvedAt { get; set; }
        public string? ResolutionDecision { get; set; }
        public bool OriginalScorerRecorded { get; set; } = true;
        public string ScorerStatusLabel { get; set; } = string.Empty;
        public Guid? OriginalScorerEmployeeId { get; set; }
        public bool AssessorIdentityConfidential { get; set; }
        public string AssessorIdentityLabel { get; set; } = string.Empty;
        public string? AuditWarning { get; set; }
        public Guid? ResultAggregateId { get; set; }
        public Guid? PreviousAggregateId { get; set; }
        public bool IsVersionedAggregateCorrection { get; set; }
    }

    public sealed class ScoreAdjustmentAuditDto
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
        public Guid? ResultAggregateId { get; set; }
        public Guid? PreviousAggregateId { get; set; }
        public bool IsVersionedAggregateCorrection { get; set; }
    }

    public sealed class IdpActionItemDto
    {
        public int Id { get; set; }
        public int PlanId { get; set; }
        public Guid? CompetencyId { get; set; }
        public string? CompetencyCode { get; set; }
        public string? CompetencyTitle { get; set; }
        public int CurrentLevel { get; set; }
        public int TargetLevel { get; set; }
        public string ActionType { get; set; } = IdpActionTypes.Training;
        public string Description { get; set; } = string.Empty;
        public string? OwnerName { get; set; }
        public DateTime? DueDate { get; set; }
        public string? SuccessCriteria { get; set; }
        public string Status { get; set; } = IdpActionStatuses.Planned;
        public string? EffectivenessNote { get; set; }
    }

    public sealed class IndividualDevelopmentPlanDto
    {
        public int Id { get; set; }
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public Guid? EvaluationCycleId { get; set; }
        public string? EvaluationCycleTitle { get; set; }
        public string TargetRoleTitle { get; set; } = string.Empty;
        public string TargetCareerTrack { get; set; } = CareerTracks.Specialist;
        public string ReadinessLevel { get; set; } = ReadinessLevels.NotYetAssessed;
        public string Status { get; set; } = IdpStatuses.Draft;
        public DateTime CreatedAt { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public DateTime? NextReviewDate { get; set; }
        public IReadOnlyList<IdpActionItemDto> ActionItems { get; set; } = Array.Empty<IdpActionItemDto>();
    }
}
