using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Department manager-score warnings use the same unanswered-dimension rule as
/// selected-cycle stored scores. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ReportsDepartmentScoreDifferenceUnansweredTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private ReportsAnalyticsWorkspaceService _reports = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        _reports = new ReportsAnalyticsWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task UnansweredDimensionBesideAnsweredOne_DoesNotPullManagerAverageDown_OrHideWarning()
    {
        var seeded = await SeedWarningGraphAsync();
        await SeedDepartmentPeopleAsync(seeded, seeded.DepartmentA, 7, answered: 80, optional: null, storeOptionalZero: false);
        await SeedPersonAsync(seeded, seeded.DepartmentA, answered: 80, optional: null, storeOptionalZero: true);
        await SeedDepartmentPeopleAsync(seeded, seeded.DepartmentB, 8, answered: 60, optional: null, storeOptionalZero: false);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Contains(snapshot.ManagerScoreWarnings, item =>
            item.DepartmentId == seeded.DepartmentA
            && item.DepartmentAverage == 80
            && item.OthersAverage == 60
            && item.Difference == 20
            && item.DepartmentCount == 8);
        Assert.DoesNotContain(snapshot.ManagerScoreWarnings, item => item.DepartmentAverage == 75);
    }

    [Fact]
    public async Task RealZeroBesideAnsweredOne_StillPullsManagerAverageDown_AndHidesWarning()
    {
        var seeded = await SeedWarningGraphAsync();
        await SeedDepartmentPeopleAsync(seeded, seeded.DepartmentA, 7, answered: 80, optional: null, storeOptionalZero: false);
        await SeedPersonAsync(seeded, seeded.DepartmentA, answered: 80, optional: 0, storeOptionalZero: true);
        await SeedDepartmentPeopleAsync(seeded, seeded.DepartmentB, 8, answered: 60, optional: null, storeOptionalZero: false);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Empty(snapshot.ManagerScoreWarnings);
        Assert.Equal(ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral, snapshot.ManagerScoreNeutralNotice);
    }

    [Fact]
    public async Task PersonWhoseOnlyDimensionsAreUnanswered_DoesNotCountTowardTheEight()
    {
        var seeded = await SeedWarningGraphAsync();
        await SeedDepartmentPeopleAsync(seeded, seeded.DepartmentA, 8, answered: 90, optional: null, storeOptionalZero: false);
        await SeedDepartmentPeopleAsync(seeded, seeded.DepartmentB, 7, answered: 50, optional: null, storeOptionalZero: false);
        await SeedUnansweredOnlyPersonAsync(seeded, seeded.DepartmentB);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Empty(snapshot.ManagerScoreWarnings);
        Assert.StartsWith(ReportsAnalyticsUiLabels.ManagerScoreCompareInsufficientPrefix, snapshot.ManagerScoreInsufficientNotice);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ToPersianDigits(8) + " نفر", snapshot.ManagerScoreInsufficientNotice);
    }

    private Task<ReportsAnalyticsSnapshot> LoadCycleAsync(Seeded seeded)
        => _reports.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });

    private async Task SeedDepartmentPeopleAsync(
        Seeded seeded,
        short departmentId,
        int count,
        double answered,
        double? optional,
        bool storeOptionalZero)
    {
        for (var i = 0; i < count; i++)
            await SeedPersonAsync(seeded, departmentId, answered, optional, storeOptionalZero);
    }

    private async Task SeedPersonAsync(
        Seeded seeded,
        short departmentId,
        double answered,
        double? optional,
        bool storeOptionalZero)
    {
        var employeeId = await SeedEmployeeAsync(departmentId);
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        var submittedAt = new DateTime(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc);
        var answers = new List<AssessmentAnswer>
        {
            new() { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = seeded.QAnswered, Score = answered }
        };
        if (optional is double optionalScore)
        {
            answers.Add(new AssessmentAnswer
            {
                AnswerId = Guid.NewGuid(),
                AttemptId = attemptId,
                QuestionId = seeded.QOptional,
                Score = optionalScore
            });
        }

        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = seeded.AssessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = answered,
            EvaluationCycleId = seeded.CycleId,
            EvaluationType = EvaluationTypes.Manager,
            AttemptNumber = 1,
            Answers = answers
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "answered",
            CompetencyId = seeded.CompetencyId,
            RawScore = answered,
            MaxScore = 100,
            NormalizedScore = answered
        });
        if (storeOptionalZero || optional is not null)
        {
            var storedOptional = optional ?? 0;
            db.AttemptDimensionScores.Add(new AttemptDimensionScore
            {
                Id = Guid.NewGuid(),
                AttemptId = attemptId,
                DimensionKey = "optional",
                CompetencyId = seeded.CompetencyId,
                RawScore = storedOptional,
                MaxScore = 100,
                NormalizedScore = storedOptional
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task SeedUnansweredOnlyPersonAsync(Seeded seeded, short departmentId)
    {
        var employeeId = await SeedEmployeeAsync(departmentId);
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        var submittedAt = new DateTime(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc);
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = seeded.AssessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = 0,
            EvaluationCycleId = seeded.CycleId,
            EvaluationType = EvaluationTypes.Manager,
            AttemptNumber = 1,
            Answers =
            {
                new AssessmentAnswer
                {
                    AnswerId = Guid.NewGuid(),
                    AttemptId = attemptId,
                    QuestionId = seeded.QNote,
                    TextValue = "بدون نمره",
                    Score = 0
                }
            }
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "answered",
            CompetencyId = seeded.CompetencyId,
            RawScore = 0,
            MaxScore = 0,
            NormalizedScore = 0
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "optional",
            CompetencyId = seeded.CompetencyId,
            RawScore = 0,
            MaxScore = 0,
            NormalizedScore = 0
        });
        await db.SaveChangesAsync();
    }

    private async Task<Seeded> SeedWarningGraphAsync()
    {
        var departmentA = await SeedDepartmentAsync("فناوری");
        var departmentB = await SeedDepartmentAsync("مالی");
        var competencyId = await SeedCompetencyAsync();
        Guid assessmentId;
        Guid qAnswered;
        Guid qOptional;
        Guid qNote;
        await using (var db = _store.Open())
        {
            assessmentId = Guid.NewGuid();
            qAnswered = Guid.NewGuid();
            qOptional = Guid.NewGuid();
            qNote = Guid.NewGuid();
            db.Assessments.Add(new Assessment
            {
                AssessmentId = assessmentId,
                Code = "reports-diff-unanswered-" + (++_seq),
                Title = "ارزیابی هشدار",
                Category = "تحلیلی",
                ScoringMode = "weightedSum",
                NormalizeTo100 = true,
                IsActive = true,
                Status = AssessmentStatuses.Published,
                Version = 1,
                CreatedAt = DateTime.UtcNow,
                Dimensions =
                {
                    new AssessmentDimension { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = competencyId, Key = "answered", Title = "پاسخ", Weight = 1 },
                    new AssessmentDimension { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = competencyId, Key = "optional", Title = "اختیاری", Weight = 1 }
                },
                Questions =
                {
                    new AssessmentQuestion { QuestionId = qAnswered, AssessmentId = assessmentId, Code = "Q1", SortOrder = 1, QuestionType = "Scale", Text = "پاسخ", CountsTowardTotal = true, Weight = 1, DimensionKey = "answered" },
                    new AssessmentQuestion { QuestionId = qOptional, AssessmentId = assessmentId, Code = "Q2", SortOrder = 2, QuestionType = "Scale", Text = "اختیاری", CountsTowardTotal = true, Weight = 1, DimensionKey = "optional" },
                    new AssessmentQuestion { QuestionId = qNote, AssessmentId = assessmentId, Code = "Q3", SortOrder = 3, QuestionType = "TextLong", Text = "یادداشت", CountsTowardTotal = false, Weight = 1, DimensionKey = "answered" }
                }
            });
            await db.SaveChangesAsync();
        }

        var cycle = await new EvaluationCycleService(_store.Factory()).CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-DU-" + _seq,
            Title = "مقایسه بعد بی‌پاسخ",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        return new Seeded(cycle.Id, departmentA, departmentB, assessmentId, competencyId, qAnswered, qOptional, qNote);
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(short departmentId)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var emp = SqlitePersonnelStore.NewEmployee($"360000{seq:D4}", $"diff-u-{seq}@example.com");
        db.Employees.Add(emp);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = emp.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 10000000m,
            PersonnelCode = $"DU-{seq:D5}",
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync()
    {
        await using var db = _store.Open();
        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = "lead-share-" + (++_seq),
            Title = "رهبری مشترک",
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private static void SignInHr()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private sealed record Seeded(
        Guid CycleId,
        short DepartmentA,
        short DepartmentB,
        Guid AssessmentId,
        Guid CompetencyId,
        Guid QAnswered,
        Guid QOptional,
        Guid QNote);
}
