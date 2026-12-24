using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// A completed attempt can store a dimension score of 0 when that dimension
/// has no scored answers. Selected-cycle reports leave that dimension out,
/// matching the no-cycle path. A real score of 0 still counts. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ReportsUnansweredDimensionScoreTests : IAsyncLifetime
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
    public async Task Submit_OptionalDimensionLeftBlank_StoresZero_AndRequiredBlankIsRefused()
    {
        var seeded = await SeedPublishedAssessmentAsync(optionalSecondDimension: true);

        await using (var db = _store.Open())
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new AssessmentService(db).SaveAttemptAsync(Attempt(seeded, answered: null, optional: null)));
            Assert.Contains("الزامی", refused.Message);
        }

        Guid selfId;
        await using (var db = _store.Open())
        {
            selfId = await new AssessmentService(db).SaveAttemptAsync(
                Attempt(seeded, answered: 8, optional: null));
        }

        var managerId = await SeedEmployeeAsync(await SeedDepartmentAsync());
        await SetDirectManagerAsync(seeded.EmployeeId, managerId);
        var managerAttemptId = await new AssessmentExecutionService(_store.Factory()).SubmitAttemptWithContextAsync(
            new ContextualAttemptSave
            {
                EvaluationType = EvaluationTypes.Manager,
                EvaluatorEmployeeId = managerId,
                EvaluationCycleId = seeded.CycleId,
                Attempt = Attempt(seeded, answered: 8, optional: null, cycleId: seeded.CycleId, evaluationType: EvaluationTypes.Manager, evaluatorId: managerId)
            });

        await AssertStoredUnansweredZeroAsync(selfId);
        await AssertStoredUnansweredZeroAsync(managerAttemptId);
    }

    [Fact]
    public async Task Submit_EmptyDimensionAndTextOnlyDimension_StoreZero()
    {
        var seeded = await SeedPublishedAssessmentAsync(optionalSecondDimension: false, emptyAndTextDimensions: true);
        Guid attemptId;
        await using (var db = _store.Open())
        {
            var save = Attempt(seeded, answered: 8, optional: null, cycleId: seeded.CycleId);
            save.Answers.Add(new AnswerSave { QuestionCode = "q-text", TextValue = "شاهد متنی" });
            attemptId = await new AssessmentService(db).SaveAttemptAsync(save);
        }

        await using var fresh = _store.Open();
        var scores = await fresh.AttemptDimensionScores.AsNoTracking()
            .Where(item => item.AttemptId == attemptId)
            .ToListAsync();
        Assert.Equal(80, scores.Single(item => item.DimensionKey == "answered").NormalizedScore);
        Assert.Equal(0, scores.Single(item => item.DimensionKey == "empty").NormalizedScore);
        Assert.Equal(0, scores.Single(item => item.DimensionKey == "text-only").NormalizedScore);

        await AssertBothPathsAsync(seeded, 80);
    }

    [Fact]
    public async Task UnansweredDimensionBesideAnsweredOne_CycleAndNoCycle_ShowTheAnsweredScore()
    {
        var seeded = await SeedPublishedAssessmentAsync(optionalSecondDimension: true);
        await SubmitSelfAsync(seeded, answered: 8, optional: null);

        await AssertBothPathsAsync(seeded, 80);
    }

    [Fact]
    public async Task RealZeroBesideAnsweredOne_CycleAndNoCycle_CountTheZero()
    {
        var seeded = await SeedPublishedAssessmentAsync(optionalSecondDimension: true);
        await SubmitSelfAsync(seeded, answered: 8, optional: 0);

        await AssertBothPathsAsync(seeded, 40);
    }

    [Fact]
    public async Task AllDimensionsUnanswered_CycleAndNoCycle_OmitTheCompetency()
    {
        var seeded = await SeedPublishedAssessmentAsync(optionalSecondDimension: true, allScoredOptional: true);
        await using (var db = _store.Open())
        {
            await new AssessmentService(db).SaveAttemptAsync(
                Attempt(seeded, answered: null, optional: null, cycleId: seeded.CycleId, includeNote: true));
        }

        var cycle = await _reports.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });
        var all = await _reports.LoadSnapshotAsync();
        Assert.DoesNotContain(cycle.Gaps, item => item.CompetencyCode == "lead-share");
        Assert.DoesNotContain(all.Gaps, item => item.CompetencyCode == "lead-share");
    }

    [Fact]
    public async Task LegacyStoredScoreWithoutAnswers_KeepsTheCycleFigure()
    {
        var seeded = await SeedPublishedAssessmentAsync(optionalSecondDimension: false);
        await using (var db = _store.Open())
        {
            var attemptId = Guid.NewGuid();
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = attemptId,
                AssessmentId = seeded.AssessmentId,
                EmployeeId = seeded.EmployeeId,
                Status = "Completed",
                StartedAt = new DateTime(2026, 3, 1, 11, 0, 0, DateTimeKind.Utc),
                SubmittedAt = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc),
                TotalScore = 80,
                EvaluationCycleId = seeded.CycleId,
                AttemptNumber = 1
            });
            db.AttemptDimensionScores.Add(new AttemptDimensionScore
            {
                Id = Guid.NewGuid(),
                AttemptId = attemptId,
                DimensionKey = "answered",
                CompetencyId = seeded.CompetencyId,
                RawScore = 8,
                MaxScore = 10,
                NormalizedScore = 80
            });
            await db.SaveChangesAsync();
        }

        var cycle = await _reports.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });
        var all = await _reports.LoadSnapshotAsync();
        Assert.Equal(80, GapScore(cycle, "lead-share"));
        Assert.DoesNotContain(all.Gaps, item => item.CompetencyCode == "lead-share");
    }

    private async Task AssertStoredUnansweredZeroAsync(Guid attemptId)
    {
        await using var fresh = _store.Open();
        var scores = await fresh.AttemptDimensionScores.AsNoTracking()
            .Where(item => item.AttemptId == attemptId)
            .ToListAsync();
        Assert.Equal(2, scores.Count);
        Assert.Equal(80, scores.Single(item => item.DimensionKey == "answered").NormalizedScore);
        Assert.Equal(0, scores.Single(item => item.DimensionKey == "optional").NormalizedScore);
        Assert.Equal("Completed", (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).Status);
    }

    private async Task SubmitSelfAsync(Seeded seeded, double? answered, double? optional)
    {
        await using var db = _store.Open();
        await new AssessmentService(db).SaveAttemptAsync(
            Attempt(seeded, answered, optional, cycleId: seeded.CycleId));
    }

    private async Task AssertBothPathsAsync(Seeded seeded, double expected)
    {
        var cycle = await _reports.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });
        var all = await _reports.LoadSnapshotAsync();
        Assert.Equal(expected, GapScore(cycle, "lead-share"));
        Assert.Equal(expected, GapScore(all, "lead-share"));
        Assert.Equal(GapScore(all, "lead-share"), GapScore(cycle, "lead-share"));
    }

    private static double GapScore(ReportsAnalyticsSnapshot snapshot, string competencyCode)
        => Assert.Single(snapshot.Gaps, item => item.CompetencyCode == competencyCode).AverageScore;

    private async Task<Seeded> SeedPublishedAssessmentAsync(
        bool optionalSecondDimension,
        bool allScoredOptional = false,
        bool emptyAndTextDimensions = false)
    {
        var departmentId = await SeedDepartmentAsync();
        var employeeId = await SeedEmployeeAsync(departmentId);
        Guid competencyId;
        await using (var db = _store.Open())
        {
            var competency = new Competency
            {
                Id = Guid.NewGuid(),
                Code = "lead-share",
                Title = "رهبری مشترک",
                Category = "عمومی",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.Competencies.Add(competency);
            await db.SaveChangesAsync();
            competencyId = competency.Id;
        }

        await using (var db = _store.Open())
        {
            var assessments = new AssessmentService(db);
            var dimensions = new List<DimensionRecord>
            {
                new() { Key = "answered", Title = "پاسخ‌داده‌شده", Weight = 1, CompetencyId = competencyId }
            };
            var questions = new List<QuestionRecord>
            {
                new()
                {
                    Code = "q-answered",
                    SortOrder = 1,
                    QuestionType = "Scale",
                    Text = "نمره الزامی",
                    IsRequired = !allScoredOptional,
                    CountsTowardTotal = true,
                    Weight = 1,
                    DimensionKey = "answered",
                    MinValue = 0,
                    MaxValue = 10
                }
            };
            if (optionalSecondDimension)
            {
                dimensions.Add(new DimensionRecord { Key = "optional", Title = "اختیاری", Weight = 1, CompetencyId = competencyId });
                questions.Add(new QuestionRecord
                {
                    Code = "q-optional",
                    SortOrder = 2,
                    QuestionType = "Scale",
                    Text = "نمره اختیاری",
                    IsRequired = false,
                    CountsTowardTotal = true,
                    Weight = 1,
                    DimensionKey = "optional",
                    MinValue = 0,
                    MaxValue = 10
                });
            }

            if (allScoredOptional)
            {
                questions.Add(new QuestionRecord
                {
                    Code = "q-note",
                    SortOrder = 3,
                    QuestionType = "TextLong",
                    Text = "یادداشت",
                    IsRequired = true,
                    CountsTowardTotal = false,
                    Weight = 1,
                    DimensionKey = "answered"
                });
            }

            if (emptyAndTextDimensions)
            {
                dimensions.Add(new DimensionRecord { Key = "empty", Title = "بدون سؤال", Weight = 1, CompetencyId = competencyId });
                dimensions.Add(new DimensionRecord { Key = "text-only", Title = "فقط متن", Weight = 1, CompetencyId = competencyId });
                questions.Add(new QuestionRecord
                {
                    Code = "q-text",
                    SortOrder = 4,
                    QuestionType = "TextLong",
                    Text = "شاهد",
                    IsRequired = true,
                    CountsTowardTotal = false,
                    Weight = 1,
                    DimensionKey = "text-only"
                });
            }

            var draft = await assessments.CreateDraftAsync(new AssessmentRecord
            {
                Code = "unanswered-dim-" + (++_seq),
                Title = "بعد بی‌پاسخ",
                Category = "عمومی",
                ScoringMode = "dimensionWeighted",
                NormalizeTo100 = true,
                Dimensions = dimensions,
                Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "کل" } },
                Questions = questions
            });
            var published = await assessments.PublishAsync(draft.AssessmentId);
            var cycle = await new EvaluationCycleService(_store.Factory()).CreateCycleAsync(new EvaluationCycleRecord
            {
                Code = "CYC-U-" + _seq,
                Title = "دوره بعد بی‌پاسخ",
                StartDate = new DateTime(2026, 1, 1),
                EndDate = new DateTime(2026, 12, 31),
                Status = EvaluationCycleStatuses.Planned,
                IsActive = true
            });
            return new Seeded(employeeId, published.AssessmentId, published.Code, cycle.Id, competencyId);
        }
    }

    private static AttemptSave Attempt(
        Seeded seeded,
        double? answered,
        double? optional,
        Guid? cycleId = null,
        string? evaluationType = null,
        Guid? evaluatorId = null,
        bool includeNote = false)
    {
        var save = new AttemptSave
        {
            EmployeeId = seeded.EmployeeId,
            AssessmentCode = seeded.AssessmentCode,
            EvaluationType = evaluationType ?? EvaluationTypes.Self,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationCycleId = cycleId,
            SubmittedAt = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc)
        };
        if (answered is double answeredValue)
            save.Answers.Add(new AnswerSave { QuestionCode = "q-answered", NumericValue = answeredValue });
        if (optional is double optionalValue)
            save.Answers.Add(new AnswerSave { QuestionCode = "q-optional", NumericValue = optionalValue });
        if (includeNote)
            save.Answers.Add(new AnswerSave { QuestionCode = "q-note", TextValue = "بدون نمره" });
        return save;
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await using var db = _store.Open();
        var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
        supplement.DirectManagerEmployeeId = managerId;
        await db.SaveChangesAsync();
    }

    private async Task<short> SeedDepartmentAsync()
    {
        await using var db = _store.Open();
        var dept = new Department { Title = "فناوری-" + (++_seq), IsActive = true };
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
        var emp = SqlitePersonnelStore.NewEmployee($"350000{seq:D4}", $"unanswered-{seq}@example.com");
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
            PersonnelCode = $"U-{seq:D5}",
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return emp.EmployeeId;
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
        Guid EmployeeId,
        Guid AssessmentId,
        string AssessmentCode,
        Guid CycleId,
        Guid CompetencyId);
}
