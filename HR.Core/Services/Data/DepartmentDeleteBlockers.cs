using HR.Data;
using HR.Data.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    public sealed class DepartmentDeleteBlocker
    {
        public DepartmentDeleteBlocker(
            string kind,
            IReadOnlyList<string> foreignKeys,
            Func<PersonnelDbContext, short, CancellationToken, Task<bool>> exists)
        {
            Kind = kind;
            ForeignKeys = foreignKeys;
            Exists = exists;
        }

        public string Kind { get; }
        public IReadOnlyList<string> ForeignKeys { get; }
        public Func<PersonnelDbContext, short, CancellationToken, Task<bool>> Exists { get; }
    }

    /// <summary>
    /// کلیدهای مسدودکننده حذف دپارتمان که بررسی‌های فعلی پوشش نمی‌دهند.
    /// تاریخچه حذف نمی‌شود تا دپارتمان قابل حذف شود.
    /// </summary>
    public static class DepartmentDeleteBlockers
    {
        public const string RaceRefusalMessage =
            "حذف این دپارتمان ممکن نیست، چون یک سابقه وابسته مانع حذف شد.";

        /// <summary>
        /// کلیدهایی که حذف فعلی از قبل بررسی یا پاک می‌کند.
        /// </summary>
        public static readonly IReadOnlyList<string> HandledForeignKeys =
        [
            "Department.ParentDepartmentId",
            "Document.DepartmentId",
            "EmployeeSupplement.DepartmentId",
            "OrgPosition.DepartmentId"
        ];

        public static readonly IReadOnlyList<DepartmentDeleteBlocker> Entries =
        [
            new(
                "شناسنامه شغل",
                ["JobProfile.DepartmentId"],
                (db, departmentId, cancellationToken) => db.JobProfiles.AnyAsync(
                    row => row.DepartmentId == departmentId, cancellationToken)),
            new(
                "نسخه شناسنامه شغل",
                ["JobProfileVersion.DepartmentId"],
                (db, departmentId, cancellationToken) => db.JobProfileVersions.AnyAsync(
                    row => row.DepartmentId == departmentId, cancellationToken)),
            new(
                "سابقه کارکنان در تصویر چرخه ارزیابی",
                ["EvaluationCycleEmployeeSnapshot.DepartmentId"],
                (db, departmentId, cancellationToken) => db.EvaluationCycleEmployeeSnapshots.AnyAsync(
                    row => row.DepartmentId == departmentId, cancellationToken)),
            new(
                "نسخه چارت سازمانی",
                ["OrgChartVersion.DepartmentId"],
                (db, departmentId, cancellationToken) => db.OrgChartVersions.AnyAsync(
                    row => row.DepartmentId == departmentId, cancellationToken)),
            new(
                "قاعده حقوق و مزایا",
                ["CompensationPolicyRule.FilterDepartmentId"],
                (db, departmentId, cancellationToken) => db.CompensationPolicyRules.AnyAsync(
                    row => row.FilterDepartmentId == departmentId, cancellationToken)),
            new(
                "سناریوی حقوق سایه",
                ["ShadowPayScenario.TargetDepartmentId"],
                (db, departmentId, cancellationToken) => db.ShadowPayScenarios.AnyAsync(
                    row => row.TargetDepartmentId == departmentId, cancellationToken))
        ];

        public static IReadOnlyList<string> CoveredForeignKeys
            => Entries.SelectMany(entry => entry.ForeignKeys).Distinct(StringComparer.Ordinal).ToList();

        public static async Task ThrowIfBlockedAsync(
            PersonnelDbContext db,
            short departmentId,
            CancellationToken cancellationToken = default)
        {
            var kinds = new List<string>();
            foreach (var entry in Entries)
            {
                if (await entry.Exists(db, departmentId, cancellationToken))
                    kinds.Add(entry.Kind);
            }

            if (kinds.Count == 0)
                return;

            throw new InvalidOperationException(FormatRefusal(kinds));
        }

        public static string FormatRefusal(IReadOnlyList<string> kinds)
        {
            ArgumentNullException.ThrowIfNull(kinds);
            var listed = kinds.Count <= 6
                ? string.Join("، ", kinds)
                : string.Join("، ", kinds.Take(6)) + " و سوابق دیگر";
            return "این دپارتمان قابل حذف نیست، چون این سوابق به آن وابسته‌اند: " + listed + ".";
        }

        public static bool IsForeignKeyFailure(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sql && sql.Number == 547
                    && IsSqlServerReferenceConflict(sql.Message))
                    return true;

                if (current.GetType().Name == "SqliteException" && ContainsForeignKey(current.Message))
                    return true;
            }

            return false;
        }

        private static bool ContainsForeignKey(string? message)
            => !string.IsNullOrWhiteSpace(message)
                && message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase);

        private static bool IsSqlServerReferenceConflict(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;
            if (message.Contains("CHECK constraint", StringComparison.OrdinalIgnoreCase))
                return false;
            return message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase)
                || message.Contains("REFERENCE", StringComparison.OrdinalIgnoreCase);
        }
    }
}
