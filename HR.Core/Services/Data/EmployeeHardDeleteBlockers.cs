using HR.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    public sealed class EmployeeHardDeleteBlockedException : InvalidOperationException
    {
        public EmployeeHardDeleteBlockedException(string message)
            : base(message)
        {
        }

        public EmployeeHardDeleteBlockedException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public sealed class EmployeeHardDeleteBlocker
    {
        public EmployeeHardDeleteBlocker(
            string kind,
            IReadOnlyList<string> foreignKeys,
            Func<PersonnelDbContext, Guid, CancellationToken, Task<bool>> exists)
        {
            Kind = kind;
            ForeignKeys = foreignKeys;
            Exists = exists;
        }

        public string Kind { get; }
        public IReadOnlyList<string> ForeignKeys { get; }
        public Func<PersonnelDbContext, Guid, CancellationToken, Task<bool>> Exists { get; }
    }

    /// <summary>
    /// One list of permanent-delete blockers. A new table is covered by adding
    /// one entry: the query, the Persian kind name, and the foreign keys it owns.
    /// History is never deleted to make the employee removable.
    /// </summary>
    public static class EmployeeHardDeleteBlockers
    {
        public const string RaceRefusalMessage =
            "حذف دائمی این کارمند ممکن نیست، چون یک سابقه وابسته مانع حذف شد.";

        /// <summary>
        /// Non-cascading keys the current delete already clears or removes.
        /// </summary>
        public static readonly IReadOnlyList<string> HandledForeignKeys =
        [
            "Address.EmployeeId",
            "BackgroundRecord.EmployeeId",
            "Citizenship.EmployeeId",
            "Department.CashCustodianEmployeeId",
            "Department.DeputyEmployeeId",
            "Department.ManagerEmployeeId",
            "Document.EmployeeId",
            "EmployeeSupplement.DirectManagerEmployeeId",
            "ForeignCooperation.EmployeeId",
            "ForeignRelative.EmployeeId",
            "ForeignTravel.EmployeeId",
            "HiringRecord.EmployeeId",
            "OrganizationCooperation.EmployeeId",
            "OtherActivity.EmployeeId",
            "SacrificeRecord.EmployeeId"
        ];

        public static readonly IReadOnlyList<EmployeeHardDeleteBlocker> Entries =
        [
            new(
                "شواهد ارزیابی",
                ["AssessmentEvidence.EmployeeId", "AssessmentEvidence.AttemptId"],
                (db, employeeId, cancellationToken) => db.AssessmentEvidences.AnyAsync(
                    row => row.EmployeeId == employeeId
                        || (row.AttemptId != null && db.AssessmentAttempts.Any(
                            attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId)),
                    cancellationToken)),
            new(
                "شواهد ثبت‌شده برای معیارهای ارزیابی",
                ["AssessmentEvidenceCriterionLink.EmployeeId"],
                (db, employeeId, cancellationToken) => db.AssessmentEvidenceCriterionLinks.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "اعتراضات ارزیابی",
                [
                    "AssessmentAppeal.EmployeeId",
                    "AssessmentAppeal.ReviewerEmployeeId",
                    "AssessmentAppeal.AttemptId"
                ],
                (db, employeeId, cancellationToken) => db.AssessmentAppeals.AnyAsync(
                    row => row.EmployeeId == employeeId
                        || row.ReviewerEmployeeId == employeeId
                        || db.AssessmentAttempts.Any(
                            attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId),
                    cancellationToken)),
            new(
                "کالیبراسیون نمره",
                ["ScoreAdjustmentAudit.AttemptId"],
                (db, employeeId, cancellationToken) => db.ScoreAdjustmentAudits.AnyAsync(
                    row => db.AssessmentAttempts.Any(
                        attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId),
                    cancellationToken)),
            new(
                "هشدارهای کیفیت ارزیابی",
                ["AssessmentQualityFlag.EmployeeId", "AssessmentQualityFlag.AttemptId"],
                (db, employeeId, cancellationToken) => db.AssessmentQualityFlags.AnyAsync(
                    row => row.EmployeeId == employeeId
                        || (row.AttemptId != null && db.AssessmentAttempts.Any(
                            attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId)),
                    cancellationToken)),
            new(
                "مانع عملکردی",
                ["PerformanceBarrierFactor.EmployeeId", "PerformanceBarrierFactor.AttemptId"],
                (db, employeeId, cancellationToken) => db.PerformanceBarrierFactors.AnyAsync(
                    row => row.EmployeeId == employeeId
                        || (row.AttemptId != null && db.AssessmentAttempts.Any(
                            attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId)),
                    cancellationToken)),
            new(
                "برنامه توسعه فردی",
                ["IndividualDevelopmentPlan.EmployeeId"],
                (db, employeeId, cancellationToken) => db.IndividualDevelopmentPlans.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "انتصاب شناسنامه شغل",
                ["EmployeeJobAssignment.EmployeeId"],
                (db, employeeId, cancellationToken) => db.EmployeeJobAssignments.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "جایگاه سازمانی",
                ["OrgPosition.OccupantEmployeeId"],
                (db, employeeId, cancellationToken) => db.OrgPositions.AnyAsync(
                    row => row.OccupantEmployeeId == employeeId, cancellationToken)),
            new(
                "عضویت پروژه",
                ["ProjectMember.EmployeeId"],
                (db, employeeId, cancellationToken) => db.ProjectMembers.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "بحرانیت",
                ["EmployeeCriticalityAssessment.EmployeeId"],
                (db, employeeId, cancellationToken) => db.EmployeeCriticalityAssessments.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "ثبت شاخص عملکرد",
                ["KpiObservation.EmployeeId"],
                (db, employeeId, cancellationToken) => db.KpiObservations.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "چشم‌پوشی الزام مدرک",
                ["EvidenceRequirementWaiver.EmployeeId"],
                (db, employeeId, cancellationToken) => db.EvidenceRequirementWaivers.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "تصمیم دروازه نهایی‌سازی",
                ["CycleGateWaiverEvent.EmployeeId"],
                (db, employeeId, cancellationToken) => db.CycleGateWaiverEvents.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "نتیجه منابع ارزیابی",
                ["EvaluationSourceResult.EmployeeId"],
                (db, employeeId, cancellationToken) => db.EvaluationSourceResults.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "نتیجهٔ نهایی ارزیابی",
                ["EvaluationAggregate.EmployeeId"],
                (db, employeeId, cancellationToken) => db.EvaluationAggregates.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "ارزیابی‌های به‌کاررفته در نتیجهٔ نهایی",
                ["EvaluationAggregateComponent.AttemptId"],
                (db, employeeId, cancellationToken) => db.EvaluationAggregateComponents.AnyAsync(
                    row => db.AssessmentAttempts.Any(
                        attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId),
                    cancellationToken)),
            new(
                "سابقهٔ فرد یا زیردستان او در چرخهٔ ارزیابی",
                [
                    "EvaluationCycleEmployeeSnapshot.EmployeeId",
                    "EvaluationCycleEmployeeSnapshot.DirectManagerEmployeeId"
                ],
                (db, employeeId, cancellationToken) => db.EvaluationCycleEmployeeSnapshots.AnyAsync(
                    row => row.EmployeeId == employeeId || row.DirectManagerEmployeeId == employeeId,
                    cancellationToken)),
            new(
                "پرونده تصمیم",
                ["DecisionCase.EmployeeId"],
                (db, employeeId, cancellationToken) => db.DecisionCases.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "آرای کمیته تصمیم",
                ["DecisionCaseVote.MemberEmployeeId"],
                (db, employeeId, cancellationToken) => db.DecisionCaseVotes.AnyAsync(
                    row => row.MemberEmployeeId == employeeId, cancellationToken)),
            new(
                "تعارض کمیته تصمیم",
                ["DecisionCaseConflict.MemberEmployeeId"],
                (db, employeeId, cancellationToken) => db.DecisionCaseConflicts.AnyAsync(
                    row => row.MemberEmployeeId == employeeId, cancellationToken)),
            new(
                "عضویت کمیته تصمیم",
                ["DecisionCommitteeMember.EmployeeId"],
                (db, employeeId, cancellationToken) => db.DecisionCommitteeMembers.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "سناریوی حقوق سایه",
                ["ShadowPayScenarioEmployee.EmployeeId"],
                (db, employeeId, cancellationToken) => db.ShadowPayScenarioEmployees.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "ارزیابی‌های دیگران که به این فرد سپرده شده",
                ["AssessmentAssignment.EvaluatorEmployeeId"],
                (db, employeeId, cancellationToken) => db.AssessmentAssignments.AnyAsync(
                    row => row.EvaluatorEmployeeId == employeeId && row.EmployeeId != employeeId,
                    cancellationToken)),
            new(
                "ارزیابی‌هایی که این فرد برای دیگران ثبت کرده",
                ["AssessmentAttempt.EvaluatorEmployeeId"],
                (db, employeeId, cancellationToken) => db.AssessmentAttempts.AnyAsync(
                    row => row.EvaluatorEmployeeId == employeeId && row.EmployeeId != employeeId,
                    cancellationToken)),
            new(
                "ارزیابی‌های تخصیص‌یافتهٔ تکمیل‌شده",
                ["AssessmentAssignment.CompletedAttemptId"],
                (db, employeeId, cancellationToken) => db.AssessmentAssignments.AnyAsync(
                    row => row.CompletedAttemptId != null && db.AssessmentAttempts.Any(
                        attempt => attempt.AttemptId == row.CompletedAttemptId && attempt.EmployeeId == employeeId),
                    cancellationToken)),
            new(
                "کارکنانی که این فرد مدیر ماتریسی آن‌هاست",
                ["EmployeeSupplement.MatrixManagerEmployeeId"],
                (db, employeeId, cancellationToken) => db.EmployeeSupplements.AnyAsync(
                    row => row.MatrixManagerEmployeeId == employeeId && row.EmployeeId != employeeId,
                    cancellationToken))
        ];

        public static IReadOnlyList<string> CoveredForeignKeys
            => Entries.SelectMany(entry => entry.ForeignKeys).Distinct(StringComparer.Ordinal).ToList();

        public static async Task ThrowIfBlockedAsync(
            PersonnelDbContext db,
            Guid employeeId,
            CancellationToken cancellationToken)
        {
            var kinds = new List<string>();
            foreach (var entry in Entries)
            {
                if (await entry.Exists(db, employeeId, cancellationToken))
                    kinds.Add(entry.Kind);
            }

            if (kinds.Count == 0)
                return;

            throw new EmployeeHardDeleteBlockedException(FormatRefusal(kinds));
        }

        public static string FormatRefusal(IReadOnlyList<string> kinds)
        {
            ArgumentNullException.ThrowIfNull(kinds);
            var listed = kinds.Count <= 6
                ? string.Join("، ", kinds)
                : string.Join("، ", kinds.Take(6)) + " و سوابق دیگر";
            return "حذف دائمی این کارمند ممکن نیست، چون این سوابق به او وابسته‌اند: " + listed + ".";
        }

        public static bool IsForeignKeyFailure(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sql && sql.Number == 547
                    && IsForeignKeyFailureMessage(sql.Message))
                {
                    return true;
                }

                if (current.GetType().Name == "SqliteException" && IsForeignKeyFailureMessage(current.Message))
                    return true;
            }

            return false;
        }

        internal static bool IsForeignKeyFailureMessage(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;

            return ContainsConstraintConflict(message, "FOREIGN KEY constraint")
                || ContainsConstraintConflict(message, "FOREIGN KEY SAME TABLE constraint")
                || ContainsConstraintConflict(message, "REFERENCE constraint")
                || ContainsConstraintConflict(message, "SAME TABLE REFERENCE constraint")
                || message.Contains("FOREIGN KEY constraint failed", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsConstraintConflict(string message, string constraintKind)
            => message.Contains("conflicted with the " + constraintKind, StringComparison.OrdinalIgnoreCase);
    }
}
