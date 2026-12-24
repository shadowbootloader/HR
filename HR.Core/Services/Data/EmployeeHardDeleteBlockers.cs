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
                "پیوند معیار شواهد",
                ["AssessmentEvidenceCriterionLink.EmployeeId"],
                (db, employeeId, cancellationToken) => db.AssessmentEvidenceCriterionLinks.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "اعتراض ارزیابی",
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
                "تعدیل نمره",
                ["ScoreAdjustmentAudit.AttemptId"],
                (db, employeeId, cancellationToken) => db.ScoreAdjustmentAudits.AnyAsync(
                    row => db.AssessmentAttempts.Any(
                        attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId),
                    cancellationToken)),
            new(
                "پرچم کیفیت ارزیابی",
                ["AssessmentQualityFlag.EmployeeId", "AssessmentQualityFlag.AttemptId"],
                (db, employeeId, cancellationToken) => db.AssessmentQualityFlags.AnyAsync(
                    row => row.EmployeeId == employeeId
                        || (row.AttemptId != null && db.AssessmentAttempts.Any(
                            attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId)),
                    cancellationToken)),
            new(
                "مانع عملکرد",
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
                "انتصاب شغلی",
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
                "ارزیابی اهمیت نقش",
                ["EmployeeCriticalityAssessment.EmployeeId"],
                (db, employeeId, cancellationToken) => db.EmployeeCriticalityAssessments.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "مشاهده شاخص عملکرد",
                ["KpiObservation.EmployeeId"],
                (db, employeeId, cancellationToken) => db.KpiObservations.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "نتیجه منبع ارزیابی",
                ["EvaluationSourceResult.EmployeeId"],
                (db, employeeId, cancellationToken) => db.EvaluationSourceResults.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "تجمیع ارزیابی",
                ["EvaluationAggregate.EmployeeId"],
                (db, employeeId, cancellationToken) => db.EvaluationAggregates.AnyAsync(
                    row => row.EmployeeId == employeeId, cancellationToken)),
            new(
                "جزء تجمیع ارزیابی",
                ["EvaluationAggregateComponent.AttemptId"],
                (db, employeeId, cancellationToken) => db.EvaluationAggregateComponents.AnyAsync(
                    row => db.AssessmentAttempts.Any(
                        attempt => attempt.AttemptId == row.AttemptId && attempt.EmployeeId == employeeId),
                    cancellationToken)),
            new(
                "تصویر کارمند چرخه",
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
                "رأی کمیته تصمیم",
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
                "ارزیاب اختصاص ارزیابی",
                ["AssessmentAssignment.EvaluatorEmployeeId"],
                (db, employeeId, cancellationToken) => db.AssessmentAssignments.AnyAsync(
                    row => row.EvaluatorEmployeeId == employeeId, cancellationToken)),
            new(
                "ارزیاب تلاش ارزیابی",
                ["AssessmentAttempt.EvaluatorEmployeeId"],
                (db, employeeId, cancellationToken) => db.AssessmentAttempts.AnyAsync(
                    row => row.EvaluatorEmployeeId == employeeId, cancellationToken)),
            new(
                "اختصاص متصل به تلاش تکمیل‌شده",
                ["AssessmentAssignment.CompletedAttemptId"],
                (db, employeeId, cancellationToken) => db.AssessmentAssignments.AnyAsync(
                    row => row.CompletedAttemptId != null && db.AssessmentAttempts.Any(
                        attempt => attempt.AttemptId == row.CompletedAttemptId && attempt.EmployeeId == employeeId),
                    cancellationToken)),
            new(
                "مدیر ماتریسی",
                ["EmployeeSupplement.MatrixManagerEmployeeId"],
                (db, employeeId, cancellationToken) => db.EmployeeSupplements.AnyAsync(
                    row => row.MatrixManagerEmployeeId == employeeId, cancellationToken))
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
            return "حذف دائمی این کارمند ممکن نیست، چون این سوابق وابسته‌اند: " + listed + ".";
        }

        public static bool IsForeignKeyFailure(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sql && sql.Number == 547
                    && ContainsForeignKey(sql.Message))
                {
                    return true;
                }

                if (current.GetType().Name == "SqliteException" && ContainsForeignKey(current.Message))
                    return true;
            }

            return false;
        }

        private static bool ContainsForeignKey(string? message)
            => !string.IsNullOrWhiteSpace(message)
                && message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase);
    }
}
