using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace HR.Data.Entities
{
    public class AssessmentAssignment
    {
        public Guid AssignmentId { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid AssessmentId { get; set; }
        public DateTime DueDate { get; set; }
        public DateTime AssignedAt { get; set; }
        public string? AssignedBy { get; set; }
        public int? ProjectId { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public string EvaluationType { get; set; } = EvaluationTypes.Self;
        public Guid? EvaluationCycleId { get; set; }
        public string Status { get; set; } = AssignmentStatuses.Assigned;
        public DateTime? ExpiresAt { get; set; }
        public Guid? CompletedAttemptId { get; set; }

        public Employee Employee { get; set; } = null!;
        public Assessment Assessment { get; set; } = null!;
        public Project? Project { get; set; }
        public Employee? EvaluatorEmployee { get; set; }
        public EvaluationCycle? EvaluationCycle { get; set; }
        public AssessmentAttempt? CompletedAttempt { get; set; }

        /// <summary>فقط برای پاسخ سرویس. در پایگاه ذخیره نمی‌شود.</summary>
        [NotMapped]
        public bool AssessorIdentityConfidential { get; set; }

        /// <summary>فقط برای پاسخ سرویس. در پایگاه ذخیره نمی‌شود.</summary>
        [NotMapped]
        public string AssessorIdentityLabel { get; set; } = string.Empty;
    }
}
