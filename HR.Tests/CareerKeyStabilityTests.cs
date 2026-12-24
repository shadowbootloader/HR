using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class CareerKeyStabilityTests
{
    [Fact]
    public void NineBoxCardBasis_DoesNotDependOnAttemptQueryOrder()
    {
        var employeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var cycleA = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var cycleB = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var performance = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var potential = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var attempts = new[]
        {
            Attempt(employeeId, performance, cycleA, EvaluationAxes.Performance, new DateTime(2026, 4, 1), 80),
            Attempt(employeeId, performance, cycleB, EvaluationAxes.Performance, new DateTime(2026, 5, 1), 82),
            Attempt(employeeId, potential, cycleB, EvaluationAxes.Potential, new DateTime(2026, 5, 2), 70),
            Attempt(employeeId, potential, cycleA, EvaluationAxes.Potential, new DateTime(2026, 4, 2), 74)
        };
        var titles = new Dictionary<Guid, string> { [cycleA] = "دوره الف", [cycleB] = "دوره ب" };
        var options = new NineBoxOptions();
        var forward = TalentResultBasis.BuildNineBoxBasis(employeeId, attempts, titles, options, 2, 81, 72, 2);
        var reverse = TalentResultBasis.BuildNineBoxBasis(employeeId, attempts.Reverse().ToArray(), titles, options, 2, 81, 72, 2);
        Assert.Equal(forward.CardSummaryLabel, reverse.CardSummaryLabel);
        Assert.Equal(forward.UncountedAttemptsNotice, reverse.UncountedAttemptsNotice);
    }

    [Fact]
    public async Task TwoLoadsOfUnchangedCareerData_ProduceTheSameKey()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.ResetForTests();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = [AppRoles.Hr]
        });
        try
        {
            var departmentId = await SeedDepartmentAsync(store);
            var cycleA = await SeedCycleAsync(store, "CYC-A", "دوره الف");
            var cycleB = await SeedCycleAsync(store, "CYC-B", "دوره ب");
            var performanceId = await SeedAssessmentAsync(store, "perf-stable", EvaluationAxes.Performance);
            var potentialId = await SeedAssessmentAsync(store, "pot-stable", EvaluationAxes.Potential);
            for (var i = 0; i < 24; i++)
            {
                var employeeId = await SeedEmployeeAsync(store, departmentId, i);
                await SeedAttemptAsync(store, performanceId, employeeId, 70 + i % 20, cycleA, new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc));
                await SeedAttemptAsync(store, performanceId, employeeId, 72 + i % 20, cycleB, new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
                await SeedAttemptAsync(store, potentialId, employeeId, 60 + i % 30, i % 2 == 0 ? cycleA : cycleB, new DateTime(2026, 4, 2, 0, 0, 0, DateTimeKind.Utc));
            }

            var workspace = new CareerDevelopmentWorkspaceService(store.Factory());
            var first = await LoadKeyAsync(workspace);
            var second = await LoadKeyAsync(workspace);
            var third = await LoadKeyAsync(workspace);
            Assert.Equal(first, second);
            Assert.Equal(first, third);

            await using (var db = store.Open())
            {
                var employee = await db.Employees.OrderBy(item => item.LastName).FirstAsync(item => item.LastName.StartsWith("پایدار"));
                employee.LastName = "تغییرکرده";
                await db.SaveChangesAsync();
            }

            var changed = await LoadKeyAsync(workspace);
            Assert.NotEqual(first, changed);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    private static TalentBasisAttempt Attempt(
        Guid employeeId,
        Guid assessmentId,
        Guid cycleId,
        string axis,
        DateTime submittedAt,
        double score)
        => new()
        {
            AttemptId = Guid.NewGuid(),
            EmployeeId = employeeId,
            AssessmentId = assessmentId,
            EvaluationCycleId = cycleId,
            SubmittedAt = submittedAt,
            TotalScore = score,
            Axis = axis,
            NormalizeTo100 = true
        };

    private static async Task<string> LoadKeyAsync(CareerDevelopmentWorkspaceService workspace)
    {
        var nineBox = await workspace.LoadNineBoxAsync();
        var idps = await workspace.LoadIdpsAsync();
        var appeals = await workspace.LoadAppealsAsync();
        return DisplayedPageComparison.CareerKey("ninebox", "همه", "همه", nineBox, idps, appeals);
    }

    private static async Task<short> SeedDepartmentAsync(SqlitePersonnelStore store)
    {
        await using var db = store.Open();
        var department = new Department { Title = "فناوری", IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.DepartmentId;
    }

    private static async Task<Guid> SeedEmployeeAsync(SqlitePersonnelStore store, short departmentId, int index = 0)
    {
        await using var db = store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var employee = SqlitePersonnelStore.NewEmployee($"3200009{index:D3}", $"career-key-{index}@example.com");
        employee.FirstName = "آوا";
        employee.LastName = "پایدار" + index;
        db.Employees.Add(employee);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 10000000m,
            PersonnelCode = "C-KEY-" + index,
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static async Task<Guid> SeedCycleAsync(SqlitePersonnelStore store, string code, string title)
    {
        await using var db = store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 3, 21),
            EndDate = new DateTime(2027, 3, 20),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "career-key"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private static async Task<Guid> SeedAssessmentAsync(SqlitePersonnelStore store, string code, string axis)
    {
        await using var db = store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = code,
            Category = "استعداد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            EvaluationAxis = axis,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private static async Task SeedAttemptAsync(
        SqlitePersonnelStore store,
        Guid assessmentId,
        Guid employeeId,
        double score,
        Guid cycleId,
        DateTime submittedAt)
    {
        await using var db = store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = score,
            EvaluationCycleId = cycleId,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
    }
}
