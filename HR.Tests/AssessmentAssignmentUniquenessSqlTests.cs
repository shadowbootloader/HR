using System.Text.RegularExpressions;
using HR.Data;
using HR.Data.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// SQL Server uniqueness for UX_AssessmentAssignment_Context, including NULL keys.
/// Skipped when the SQL fixture is unavailable.
/// </summary>
[Collection("AuthSession")]
public class AssessmentAssignmentUniquenessSqlTests
{
    private readonly SqlServerFixture _sql;
    private static int _nationalSeq;

    public AssessmentAssignmentUniquenessSqlTests(SqlServerFixture sql) => _sql = sql;

    [SkippableFact]
    public async Task DuplicateNullContext_IsRejected_AndDistinctNullCombinationsSucceed()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        await using var db = Open(_sql.PersonnelConnection);
        Guid? employeeId = null;
        Guid? assessmentId = null;
        try
        {
            (employeeId, assessmentId) = await SeedEmployeeAndAssessmentAsync(db);

            db.AssessmentAssignments.Add(Row(employeeId.Value, assessmentId.Value, EvaluationTypes.Self, null, null, null));
            await db.SaveChangesAsync();

            db.AssessmentAssignments.Add(Row(employeeId.Value, assessmentId.Value, EvaluationTypes.Self, null, null, null));
            var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("UX_AssessmentAssignment_Context", duplicate.InnerException?.Message ?? duplicate.Message, StringComparison.OrdinalIgnoreCase);
            db.ChangeTracker.Clear();

            db.AssessmentAssignments.Add(Row(employeeId.Value, assessmentId.Value, EvaluationTypes.Manager, null, null, null));
            db.AssessmentAssignments.Add(Row(employeeId.Value, assessmentId.Value, EvaluationTypes.Peer, null, null, null));
            await db.SaveChangesAsync();

            Assert.Equal(3, await db.AssessmentAssignments.CountAsync(item => item.EmployeeId == employeeId));
        }
        finally
        {
            if (employeeId is Guid employee && assessmentId is Guid assessment)
                await CleanupAsync(db, employee, assessment);
        }
    }

    [SkippableFact]
    public async Task DbUpgrade_Twice_ReplacesLegacyUniqueConstraint_AndPreservesRows()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");

        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        Skip.IfNot(fixture.IsAvailable, fixture.SkipReason ?? "SQL fixture is not available.");
        SqlFixtureSafety.AssertTestConnectionString(fixture.TestConnection, SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.DoesNotContain("Personnel", fixture.TestConnection, StringComparison.OrdinalIgnoreCase);

        try
        {
            await using var db = Open(fixture.TestConnection);
            var (employeeId, assessmentId) = await SeedEmployeeAndAssessmentAsync(db);
            var assignmentId = Guid.NewGuid();
            db.AssessmentAssignments.Add(new AssessmentAssignment
            {
                AssignmentId = assignmentId,
                EmployeeId = employeeId,
                AssessmentId = assessmentId,
                DueDate = DateTime.Today.AddDays(2),
                AssignedAt = DateTime.UtcNow,
                EvaluationType = EvaluationTypes.Self,
                Status = AssignmentStatuses.Assigned
            });
            await db.SaveChangesAsync();

            await ExecuteSqlAsync(fixture.TestConnection, """
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_AssessmentAssignment_Context' AND object_id = OBJECT_ID(N'dbo.AssessmentAssignment'))
                    DROP INDEX [UX_AssessmentAssignment_Context] ON [dbo].[AssessmentAssignment];
                IF NOT EXISTS (SELECT 1 FROM sys.key_constraints WHERE name = N'UQ_AssessmentAssignment_Employee' AND parent_object_id = OBJECT_ID(N'dbo.AssessmentAssignment'))
                    ALTER TABLE [dbo].[AssessmentAssignment] ADD CONSTRAINT [UQ_AssessmentAssignment_Employee] UNIQUE NONCLUSTERED ([EmployeeId] ASC, [AssessmentId] ASC);
                """);

            await ExecuteUpgradeAsync(fixture.TestConnection);
            await ExecuteUpgradeAsync(fixture.TestConnection);

            await using var check = new SqlConnection(fixture.TestConnection);
            await check.OpenAsync();
            Assert.Equal(0, await ScalarIntAsync(check, """
                SELECT COUNT(*) FROM sys.key_constraints
                WHERE name = N'UQ_AssessmentAssignment_Employee'
                  AND parent_object_id = OBJECT_ID(N'dbo.AssessmentAssignment')
                """));
            Assert.Equal(1, await ScalarIntAsync(check, """
                SELECT COUNT(*) FROM sys.indexes
                WHERE name = N'UX_AssessmentAssignment_Context'
                  AND object_id = OBJECT_ID(N'dbo.AssessmentAssignment')
                  AND is_unique = 1
                  AND filter_definition IS NULL
                """));
            Assert.Equal(
                "EmployeeId,AssessmentId,EvaluationCycleId,EvaluationType,EvaluatorEmployeeId,ProjectId",
                await IndexColumnsAsync(check, "UX_AssessmentAssignment_Context"));
            Assert.Equal(1, await ScalarIntAsync(check, $"""
                SELECT COUNT(*) FROM dbo.AssessmentAssignment WHERE AssignmentId = '{assignmentId}'
                """));

            var script = SqlFixtureSafety.ReadDbScript(Path.Combine(FindRepoRoot(), "HR", "DB", "DbScript.sql"));
            Assert.Contains("UX_AssessmentAssignment_Context", script, StringComparison.Ordinal);
            Assert.DoesNotContain("UQ_AssessmentAssignment_Employee", script, StringComparison.Ordinal);
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    private static PersonnelDbContext Open(string connection)
        => new(new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(connection, sql => sql.UseHierarchyId())
            .Options);

    private static AssessmentAssignment Row(
        Guid employeeId,
        Guid assessmentId,
        string evaluationType,
        Guid? cycleId,
        Guid? evaluatorId,
        int? projectId)
        => new()
        {
            AssignmentId = Guid.NewGuid(),
            EmployeeId = employeeId,
            AssessmentId = assessmentId,
            DueDate = DateTime.Today.AddDays(3),
            AssignedAt = DateTime.UtcNow,
            EvaluationType = evaluationType,
            EvaluationCycleId = cycleId,
            EvaluatorEmployeeId = evaluatorId,
            ProjectId = projectId,
            Status = AssignmentStatuses.Assigned
        };

    private static async Task<(Guid EmployeeId, Guid AssessmentId)> SeedEmployeeAndAssessmentAsync(PersonnelDbContext db)
    {
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var employeeId = Guid.NewGuid();
        var nationalCode = (5500000000L + Interlocked.Increment(ref _nationalSeq)).ToString("D10");
        db.Employees.Add(new Employee
        {
            EmployeeId = employeeId,
            FirstName = "یکتا",
            LastName = "اسکیوال",
            FatherName = "رضا",
            NationalCode = nationalCode,
            BirthCertificateNumber = "1",
            BirthDate = new DateTime(1990, 1, 1),
            IssueDate = new DateTime(1990, 1, 2),
            Email = "uniq-sql-" + employeeId.ToString("N")[..8] + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1
        });
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "uniq-sql-" + assessmentId.ToString("N")[..8],
            Title = "یکتایی",
            Category = "مهارتی",
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        });
        await db.SaveChangesAsync();
        return (employeeId, assessmentId);
    }

    private static async Task CleanupAsync(PersonnelDbContext db, Guid employeeId, Guid assessmentId)
    {
        db.ChangeTracker.Clear();
        await db.AssessmentAssignments.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.AssessmentAttempts.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.Employees.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.Assessments.Where(item => item.AssessmentId == assessmentId).ExecuteDeleteAsync();
    }

    private static async Task ExecuteSqlAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteUpgradeAsync(string connectionString)
    {
        var script = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "DB", "DbUpgrade.sql"));
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(batch))
                continue;
            await using var command = connection.CreateCommand();
            command.CommandText = batch;
            command.CommandTimeout = 120;
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<int> ScalarIntAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<string> IndexColumnsAsync(SqlConnection connection, string indexName)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.name
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.name = @name AND i.object_id = OBJECT_ID(N'dbo.AssessmentAssignment') AND ic.is_included_column = 0
            ORDER BY ic.key_ordinal
            """;
        command.Parameters.AddWithValue("@name", indexName);
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            names.Add(reader.GetString(0));
        return string.Join(",", names);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Repository root was not found.");
    }
}
