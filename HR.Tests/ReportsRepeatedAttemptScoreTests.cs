using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Selected-cycle stored AttemptDimensionScores use the same latest-attempt and
/// weighted-dimension rule as the no-cycle profile path. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ReportsRepeatedAttemptScoreTests : IAsyncLifetime
{
    private static readonly Guid LowerAttemptId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid HigherAttemptId = Guid.Parse("00000000-0000-0000-0000-000000000002");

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectedCycle_TwoCompletedAttempts_ShowsNewerScore_RegardlessOfInsertOrder(bool olderFirst)
    {
        var seeded = await SeedPersonCycleAsync();
        var olderAt = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var newerAt = new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc);

        if (olderFirst)
        {
            await SeedAttemptAsync(seeded, Guid.NewGuid(), olderAt, 40, leadScore: 40, commScore: 50, attemptNumber: 1);
            await SeedAttemptAsync(seeded, Guid.NewGuid(), newerAt, 90, leadScore: 90, commScore: 80, attemptNumber: 2);
        }
        else
        {
            await SeedAttemptAsync(seeded, Guid.NewGuid(), newerAt, 90, leadScore: 90, commScore: 80, attemptNumber: 2);
            await SeedAttemptAsync(seeded, Guid.NewGuid(), olderAt, 40, leadScore: 40, commScore: 50, attemptNumber: 1);
        }

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Equal(90, GapScore(snapshot, "leadership"));
        Assert.Equal(80, GapScore(snapshot, "communication"));
        Assert.NotEqual(40, GapScore(snapshot, "leadership"));
        Assert.NotEqual(50, GapScore(snapshot, "communication"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectedCycle_SameSubmittedAt_UsesHighestAttemptId_RegardlessOfInsertOrder(bool lowerIdFirst)
    {
        var seeded = await SeedPersonCycleAsync();
        var submittedAt = new DateTime(2026, 2, 5, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(LowerAttemptId.CompareTo(HigherAttemptId) < 0);

        if (lowerIdFirst)
        {
            await SeedAttemptAsync(seeded, LowerAttemptId, submittedAt, 40, leadScore: 40, commScore: 50, attemptNumber: 1);
            await SeedAttemptAsync(seeded, HigherAttemptId, submittedAt, 90, leadScore: 90, commScore: 80, attemptNumber: 2);
        }
        else
        {
            await SeedAttemptAsync(seeded, HigherAttemptId, submittedAt, 90, leadScore: 90, commScore: 80, attemptNumber: 2);
            await SeedAttemptAsync(seeded, LowerAttemptId, submittedAt, 40, leadScore: 40, commScore: 50, attemptNumber: 1);
        }

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Equal(90, GapScore(snapshot, "leadership"));
        Assert.Equal(80, GapScore(snapshot, "communication"));
        Assert.NotEqual(40, GapScore(snapshot, "leadership"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectedCycle_TwoDimensionsSameCompetency_ShowsWeightedAverage_RegardlessOfInsertOrder(bool lightFirst)
    {
        var seeded = await SeedWeightedPersonCycleAsync();
        var submittedAt = new DateTime(2026, 2, 4, 0, 0, 0, DateTimeKind.Utc);
        await SeedWeightedAttemptAsync(seeded, submittedAt, lightFirst);

        var snapshot = await LoadCycleAsync(seeded);

        // (40 * 1 + 80 * 3) / 4 = 70
        Assert.Equal(70, GapScore(snapshot, "leadership"));
        Assert.NotEqual(40, GapScore(snapshot, "leadership"));
        Assert.NotEqual(80, GapScore(snapshot, "leadership"));
    }

    [Fact]
    public async Task SelectedCycle_MatchesNoCycleFigure_WhenAllAttemptsAreInThatCycle()
    {
        var seeded = await SeedPersonCycleAsync();
        await SeedAttemptAsync(
            seeded,
            Guid.NewGuid(),
            new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
            40,
            leadScore: 40,
            commScore: 50,
            attemptNumber: 1);
        await SeedAttemptAsync(
            seeded,
            Guid.NewGuid(),
            new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc),
            90,
            leadScore: 90,
            commScore: 80,
            attemptNumber: 2);

        var cycle = await LoadCycleAsync(seeded);
        var allCycles = await _reports.LoadSnapshotAsync();

        Assert.Equal(GapScore(allCycles, "leadership"), GapScore(cycle, "leadership"));
        Assert.Equal(GapScore(allCycles, "communication"), GapScore(cycle, "communication"));
        Assert.Equal(90, GapScore(cycle, "leadership"));
        Assert.Equal(80, GapScore(cycle, "communication"));
    }

    [Fact]
    public async Task SelectedCycle_OlderAttemptStillSuppliesCompetencyMissingFromNewerAttempt()
    {
        var seeded = await SeedPersonCycleAsync();
        await SeedAttemptAsync(
            seeded,
            Guid.NewGuid(),
            new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc),
            90,
            leadScore: 90,
            commScore: null,
            attemptNumber: 2);
        await SeedAttemptAsync(
            seeded,
            Guid.NewGuid(),
            new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
            48,
            leadScore: 40,
            commScore: 55,
            attemptNumber: 1);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Equal(90, GapScore(snapshot, "leadership"));
        Assert.Equal(55, GapScore(snapshot, "communication"));
    }

    private static double GapScore(ReportsAnalyticsSnapshot snapshot, string competencyCode)
        => Assert.Single(snapshot.Gaps, item => item.CompetencyCode == competencyCode).AverageScore;

    private Task<ReportsAnalyticsSnapshot> LoadCycleAsync(PersonCycle seeded)
        => _reports.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });

    private async Task<PersonCycle> SeedPersonCycleAsync()
    {
        var departmentId = await SeedDepartmentAsync("فناوری");
        var employeeId = await SeedEmployeeAsync("علی", "رضایی", departmentId);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm, weightedLead: false);
        var cycleId = await SeedCycleAsync();
        return new PersonCycle(cycleId, employeeId, assessment.AssessmentId, lead, comm, assessment.QLead, assessment.QLeadHeavy, assessment.QComm);
    }

    private async Task<PersonCycle> SeedWeightedPersonCycleAsync()
    {
        var departmentId = await SeedDepartmentAsync("فناوری");
        var employeeId = await SeedEmployeeAsync("علی", "رضایی", departmentId);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm, weightedLead: true);
        var cycleId = await SeedCycleAsync();
        return new PersonCycle(cycleId, employeeId, assessment.AssessmentId, lead, comm, assessment.QLead, assessment.QLeadHeavy, assessment.QComm);
    }

    private async Task<Guid> SeedCycleAsync()
    {
        var cycles = new EvaluationCycleService(_store.Factory());
        var cycle = await cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-R-" + (++_seq),
            Title = "دوره تلاش تکراری",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        return cycle.Id;
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short departmentId)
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
        var emp = SqlitePersonnelStore.NewEmployee($"340000{seq:D4}", $"repeat-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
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
            PersonnelCode = $"R-{seq:D5}",
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var existing = await db.Competencies.FirstOrDefaultAsync(item => item.Code == code);
        if (existing != null)
            return existing.Id;

        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<(Guid AssessmentId, Guid QLead, Guid QLeadHeavy, Guid QComm)> SeedAssessmentAsync(
        Guid leadId,
        Guid commId,
        bool weightedLead)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var qLead = Guid.NewGuid();
        var qLeadHeavy = Guid.NewGuid();
        var qComm = Guid.NewGuid();
        var dimensions = new List<AssessmentDimension>
        {
            new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = leadId, Key = "lead", Title = "رهبری", Weight = 1 }
        };
        var questions = new List<AssessmentQuestion>
        {
            new() { QuestionId = qLead, AssessmentId = assessmentId, Code = "Q1", SortOrder = 1, QuestionType = "slider", Text = "رهبری", CountsTowardTotal = true, Weight = 1, DimensionKey = "lead" }
        };
        if (weightedLead)
        {
            dimensions.Add(new AssessmentDimension
            {
                DimensionId = Guid.NewGuid(),
                AssessmentId = assessmentId,
                CompetencyId = leadId,
                Key = "lead-heavy",
                Title = "رهبری سنگین",
                Weight = 3
            });
            questions.Add(new AssessmentQuestion
            {
                QuestionId = qLeadHeavy,
                AssessmentId = assessmentId,
                Code = "Q1B",
                SortOrder = 2,
                QuestionType = "slider",
                Text = "رهبری سنگین",
                CountsTowardTotal = true,
                Weight = 1,
                DimensionKey = "lead-heavy"
            });
        }
        else
        {
            dimensions.Add(new AssessmentDimension
            {
                DimensionId = Guid.NewGuid(),
                AssessmentId = assessmentId,
                CompetencyId = commId,
                Key = "comm",
                Title = "ارتباطات",
                Weight = 1
            });
            questions.Add(new AssessmentQuestion
            {
                QuestionId = qComm,
                AssessmentId = assessmentId,
                Code = "Q2",
                SortOrder = 2,
                QuestionType = "slider",
                Text = "ارتباطات",
                CountsTowardTotal = true,
                Weight = 1,
                DimensionKey = "comm"
            });
        }

        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "reports-repeat-eval-" + (++_seq),
            Title = "ارزیابی گزارش",
            Category = "تحلیلی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = dimensions,
            Questions = questions
        });
        await db.SaveChangesAsync();
        return (assessmentId, qLead, qLeadHeavy, qComm);
    }

    private async Task SeedAttemptAsync(
        PersonCycle seeded,
        Guid attemptId,
        DateTime submittedAt,
        double totalScore,
        double leadScore,
        double? commScore,
        int attemptNumber)
    {
        await using var db = _store.Open();
        var answers = new List<AssessmentAnswer>
        {
            new() { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = seeded.QLead, Score = leadScore }
        };
        if (commScore is double comm)
        {
            answers.Add(new AssessmentAnswer
            {
                AnswerId = Guid.NewGuid(),
                AttemptId = attemptId,
                QuestionId = seeded.QComm,
                Score = comm
            });
        }

        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = seeded.AssessmentId,
            EmployeeId = seeded.EmployeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = totalScore,
            EvaluationCycleId = seeded.CycleId,
            AttemptNumber = attemptNumber,
            Answers = answers
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "lead",
            CompetencyId = seeded.LeadId,
            RawScore = leadScore,
            MaxScore = 100,
            NormalizedScore = leadScore
        });
        if (commScore is double storedComm)
        {
            db.AttemptDimensionScores.Add(new AttemptDimensionScore
            {
                Id = Guid.NewGuid(),
                AttemptId = attemptId,
                DimensionKey = "comm",
                CompetencyId = seeded.CommId,
                RawScore = storedComm,
                MaxScore = 100,
                NormalizedScore = storedComm
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task SeedWeightedAttemptAsync(PersonCycle seeded, DateTime submittedAt, bool lightFirst)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = seeded.AssessmentId,
            EmployeeId = seeded.EmployeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = 70,
            EvaluationCycleId = seeded.CycleId,
            AttemptNumber = 1,
            Answers =
            {
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = seeded.QLead, Score = 40 },
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = seeded.QLeadHeavy, Score = 80 }
            }
        });

        var light = new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "lead",
            CompetencyId = seeded.LeadId,
            RawScore = 40,
            MaxScore = 100,
            NormalizedScore = 40
        };
        var heavy = new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "lead-heavy",
            CompetencyId = seeded.LeadId,
            RawScore = 80,
            MaxScore = 100,
            NormalizedScore = 80
        };
        if (lightFirst)
        {
            db.AttemptDimensionScores.Add(light);
            db.AttemptDimensionScores.Add(heavy);
        }
        else
        {
            db.AttemptDimensionScores.Add(heavy);
            db.AttemptDimensionScores.Add(light);
        }

        await db.SaveChangesAsync();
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

    private sealed record PersonCycle(
        Guid CycleId,
        Guid EmployeeId,
        Guid AssessmentId,
        Guid LeadId,
        Guid CommId,
        Guid QLead,
        Guid QLeadHeavy,
        Guid QComm);
}
