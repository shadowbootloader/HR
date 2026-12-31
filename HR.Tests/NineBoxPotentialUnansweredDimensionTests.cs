using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Potential view leaves out a stored dimension that has no scored answer,
/// matching the reports rule. A real 0 still counts. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class NineBoxPotentialUnansweredDimensionTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private NineBoxTalentService _talent = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        _talent = new NineBoxTalentService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task PotentialAxis_BlankDimensionBesideAnsweredOne_UsesOnlyTheAnsweredScore_AndChangesBandAndBox()
    {
        var employeeId = await SeedReadyPerformanceAsync(70);
        var seeded = await SeedTwoDimensionAssessmentAsync(EvaluationAxes.Potential, optionalRequired: false);
        var attemptId = await SubmitAsync(employeeId, seeded, answered: 8, optional: null);

        await AssertStoredScoresAsync(attemptId, answered: 80, optional: 0, total: 80);

        var views = await _talent.GetEmployeeThreeViewsAsync(employeeId);
        var placement = await _talent.EvaluateNineBoxAsync(employeeId);

        Assert.Equal(80, views.PotentialView.Score);
        Assert.Equal(TalentBand.High, views.PotentialView.Band);
        Assert.Equal(2, views.PotentialView.EvidenceCount);
        Assert.Equal(1, views.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(1, views.PotentialView.SubmittedAssessmentCount);
        Assert.Equal(70, views.PerformanceView.Score);
        Assert.Equal(TalentBand.Medium, views.PerformanceView.Band);
        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(8, placement.BoxNumber);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == attemptId);
        Assert.NotEqual(53.33, views.PotentialView.Score);
        Assert.NotEqual(TalentBand.Low, views.PotentialView.Band);
        Assert.NotEqual(2, placement.BoxNumber);
    }

    [Fact]
    public async Task GeneralAxis_BlankDimensionBesideAnsweredOne_UsesOnlyTheAnsweredScore_AndChangesBandAndBox()
    {
        var employeeId = await SeedReadyPerformanceAsync(70);
        var seeded = await SeedTwoDimensionAssessmentAsync(EvaluationAxes.General, optionalRequired: false);
        var attemptId = await SubmitAsync(employeeId, seeded, answered: 8, optional: null);

        await AssertStoredScoresAsync(attemptId, answered: 80, optional: 0, total: 80);

        var views = await _talent.GetEmployeeThreeViewsAsync(employeeId);
        var placement = await _talent.EvaluateNineBoxAsync(employeeId);

        Assert.Equal(80, views.PotentialView.Score);
        Assert.Equal(TalentBand.High, views.PotentialView.Band);
        Assert.Equal(1, views.PotentialView.EvidenceCount);
        Assert.Equal(1, views.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(0, views.PotentialView.SubmittedAssessmentCount);
        Assert.Equal(70, views.PerformanceView.Score);
        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(8, placement.BoxNumber);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == attemptId);
        Assert.NotEqual(40, views.PotentialView.Score);
        Assert.NotEqual(2, placement.BoxNumber);
    }

    [Fact]
    public async Task RealZeroBesideAnsweredOne_StillCounts_OnPotentialAndGeneralAxes()
    {
        var potentialEmployee = await SeedReadyPerformanceAsync(70);
        var potential = await SeedTwoDimensionAssessmentAsync(EvaluationAxes.Potential, optionalRequired: false);
        var potentialAttempt = await SubmitAsync(potentialEmployee, potential, answered: 8, optional: 0);
        await AssertStoredScoresAsync(potentialAttempt, answered: 80, optional: 0, total: 40);

        var potentialViews = await _talent.GetEmployeeThreeViewsAsync(potentialEmployee);
        Assert.Equal(40, potentialViews.PotentialView.Score);
        Assert.Equal(TalentBand.Low, potentialViews.PotentialView.Band);
        Assert.Equal(3, potentialViews.PotentialView.EvidenceCount);
        Assert.Equal(2, potentialViews.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(70, potentialViews.PerformanceView.Score);

        var generalEmployee = await SeedReadyPerformanceAsync(70);
        var general = await SeedTwoDimensionAssessmentAsync(EvaluationAxes.General, optionalRequired: false);
        var generalAttempt = await SubmitAsync(generalEmployee, general, answered: 8, optional: 0);
        await AssertStoredScoresAsync(generalAttempt, answered: 80, optional: 0, total: 40);

        var generalViews = await _talent.GetEmployeeThreeViewsAsync(generalEmployee);
        var generalPlacement = await _talent.EvaluateNineBoxAsync(generalEmployee);
        Assert.Equal(40, generalViews.PotentialView.Score);
        Assert.Equal(TalentBand.Low, generalViews.PotentialView.Band);
        Assert.Equal(2, generalViews.PotentialView.EvidenceCount);
        Assert.Equal(2, generalViews.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(2, generalPlacement.BoxNumber);
        Assert.Contains(generalPlacement.Basis.CountedAttempts, item => item.AttemptId == generalAttempt);
    }

    [Fact]
    public async Task AllDimensionsUnanswered_WithPotentialTotal_KeepsTheTotalAndDropsTheZeroDimensions()
    {
        var employeeId = await SeedReadyPerformanceAsync(70);
        var seeded = await SeedTwoDimensionAssessmentAsync(
            EvaluationAxes.Potential,
            optionalRequired: false,
            allScoredOptional: true);
        Guid attemptId;
        await using (var db = _store.Open())
        {
            attemptId = await new AssessmentService(db).SaveAttemptAsync(new AttemptSave
            {
                EmployeeId = employeeId,
                AssessmentCode = seeded.Code,
                EvaluationType = EvaluationTypes.Self,
                EvaluationCycleId = seeded.CycleId,
                SubmittedAt = new DateTime(2026, 3, 3, 12, 0, 0, DateTimeKind.Utc),
                Answers = { new AnswerSave { QuestionCode = "q-note", TextValue = "بدون نمره" } }
            });
        }

        await using (var db = _store.Open())
        {
            var attempt = await db.AssessmentAttempts.AsNoTracking().SingleAsync(item => item.AttemptId == attemptId);
            var scores = await db.AttemptDimensionScores.AsNoTracking()
                .Where(item => item.AttemptId == attemptId)
                .ToListAsync();
            Assert.Equal(0, attempt.TotalScore);
            Assert.Equal(0, scores.Single(item => item.DimensionKey == "answered").NormalizedScore);
            Assert.Equal(0, scores.Single(item => item.DimensionKey == "optional").NormalizedScore);
        }

        var views = await _talent.GetEmployeeThreeViewsAsync(employeeId);
        var placement = await _talent.EvaluateNineBoxAsync(employeeId);

        Assert.Equal(0, views.PotentialView.Score);
        Assert.Equal(TalentBand.Low, views.PotentialView.Band);
        Assert.Equal(1, views.PotentialView.EvidenceCount);
        Assert.Equal(0, views.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(1, views.PotentialView.SubmittedAssessmentCount);
        Assert.Equal(70, views.PerformanceView.Score);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == attemptId);
        Assert.NotEqual(3, views.PotentialView.EvidenceCount);
    }

    [Fact]
    public async Task AllDimensionsUnanswered_WithoutPotentialTotal_HasNoScoreAndNoBand()
    {
        var employeeId = await SeedReadyPerformanceAsync(70);
        var seeded = await SeedTwoDimensionAssessmentAsync(
            EvaluationAxes.General,
            optionalRequired: false,
            allScoredOptional: true);
        var submittedAt = new DateTime(2026, 4, 1, 12, 0, 0, DateTimeKind.Utc);
        Guid attemptId;
        await using (var db = _store.Open())
        {
            attemptId = await new AssessmentService(db).SaveAttemptAsync(new AttemptSave
            {
                EmployeeId = employeeId,
                AssessmentCode = seeded.Code,
                EvaluationType = EvaluationTypes.Self,
                EvaluationCycleId = seeded.CycleId,
                SubmittedAt = submittedAt,
                Answers = { new AnswerSave { QuestionCode = "q-note", TextValue = "بدون نمره" } }
            });
        }

        var views = await _talent.GetEmployeeThreeViewsAsync(employeeId);
        var placement = await _talent.EvaluateNineBoxAsync(employeeId);

        Assert.Null(views.PotentialView.Score);
        Assert.Null(views.PotentialView.Band);
        Assert.Equal(0, views.PotentialView.EvidenceCount);
        Assert.Equal(0, views.PotentialView.CompetencyLinkedScoreCount);
        Assert.Null(views.PotentialView.LastAssessedAt);
        Assert.Equal(70, views.PerformanceView.Score);
        Assert.Equal(PlacementStatus.InsufficientData, placement.PlacementStatus);
        Assert.Contains(NineBoxTalentService.InsufficientPotentialReason, placement.InsufficientReason);
        Assert.DoesNotContain(placement.Basis.CountedAttempts, item => item.AttemptId == attemptId);
        Assert.NotEqual(0, views.PotentialView.Score);
    }

    [Fact]
    public async Task StoredScoresWithoutAnswers_KeepTheCurrentPotentialFigure()
    {
        var employeeId = await SeedReadyPerformanceAsync(70);
        var competencyId = await SeedCompetencyAsync("legacy-learn", "چابکی قدیمی");
        var assessmentId = await SeedBareAssessmentAsync("legacy-gen", EvaluationAxes.General, competencyId, "learn");
        var attemptId = Guid.NewGuid();
        var submittedAt = new DateTime(2026, 3, 4, 12, 0, 0, DateTimeKind.Utc);
        await using (var db = _store.Open())
        {
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = attemptId,
                AssessmentId = assessmentId,
                EmployeeId = employeeId,
                Status = "Completed",
                StartedAt = submittedAt.AddMinutes(-20),
                SubmittedAt = submittedAt,
                TotalScore = 50,
                AttemptNumber = 1
            });
            db.AttemptDimensionScores.Add(new AttemptDimensionScore
            {
                Id = Guid.NewGuid(),
                AttemptId = attemptId,
                DimensionKey = "learn",
                CompetencyId = competencyId,
                RawScore = 88,
                MaxScore = 100,
                NormalizedScore = 88
            });
            await db.SaveChangesAsync();
        }

        var views = await _talent.GetEmployeeThreeViewsAsync(employeeId);
        var placement = await _talent.EvaluateNineBoxAsync(employeeId);

        Assert.Equal(88, views.PotentialView.Score);
        Assert.Equal(TalentBand.High, views.PotentialView.Band);
        Assert.Equal(1, views.PotentialView.EvidenceCount);
        Assert.Equal(1, views.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(submittedAt, views.PotentialView.LastAssessedAt);
        Assert.Equal(8, placement.BoxNumber);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == attemptId);
        Assert.Equal(70, views.PerformanceView.Score);
    }

    [Fact]
    public async Task LaterUnansweredGeneralAttempt_DoesNotStayOnTheSourceListOrLastAssessedAt()
    {
        var employeeId = await SeedReadyPerformanceAsync(70);
        var answered = await SeedTwoDimensionAssessmentAsync(EvaluationAxes.General, optionalRequired: false);
        var answeredAt = new DateTime(2026, 3, 3, 12, 0, 0, DateTimeKind.Utc);
        var answeredAttempt = await SubmitAsync(employeeId, answered, answered: 8, optional: 8, submittedAt: answeredAt);

        var unanswered = await SeedTwoDimensionAssessmentAsync(
            EvaluationAxes.General,
            optionalRequired: false,
            allScoredOptional: true);
        var unansweredAt = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        Guid unansweredAttempt;
        await using (var db = _store.Open())
        {
            unansweredAttempt = await new AssessmentService(db).SaveAttemptAsync(new AttemptSave
            {
                EmployeeId = employeeId,
                AssessmentCode = unanswered.Code,
                EvaluationType = EvaluationTypes.Self,
                EvaluationCycleId = unanswered.CycleId,
                SubmittedAt = unansweredAt,
                Answers = { new AnswerSave { QuestionCode = "q-note", TextValue = "بدون نمره" } }
            });
        }

        var views = await _talent.GetEmployeeThreeViewsAsync(employeeId);
        var placement = await _talent.EvaluateNineBoxAsync(employeeId);

        Assert.Equal(80, views.PotentialView.Score);
        Assert.Equal(2, views.PotentialView.EvidenceCount);
        Assert.Equal(2, views.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(answeredAt, views.PotentialView.LastAssessedAt);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == answeredAttempt);
        Assert.DoesNotContain(placement.Basis.CountedAttempts, item => item.AttemptId == unansweredAttempt);
        Assert.Equal(70, views.PerformanceView.Score);
        Assert.Equal(2, views.PerformanceView.ValidCycleCount);
    }

    [Fact]
    public async Task PerformanceView_StaysOnPerformanceTotals_WhenPotentialHasABlankDimension()
    {
        var employeeId = await SeedEmployeeAsync();
        var first = await SeedPerformanceAssessmentAsync("perf-keep-a");
        var second = await SeedPerformanceAssessmentAsync("perf-keep-b");
        await SubmitPerformanceAsync(employeeId, first, 9, new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        await SubmitPerformanceAsync(employeeId, second, 8, new DateTime(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc));

        var potential = await SeedTwoDimensionAssessmentAsync(EvaluationAxes.Potential, optionalRequired: false);
        await SubmitAsync(employeeId, potential, answered: 8, optional: null);

        var views = await _talent.GetEmployeeThreeViewsAsync(employeeId);

        Assert.Equal(85, views.PerformanceView.Score);
        Assert.Equal(TalentBand.High, views.PerformanceView.Band);
        Assert.Equal(2, views.PerformanceView.ValidCycleCount);
        Assert.Equal(2, views.PerformanceView.ValidAttemptCount);
        Assert.Equal(new DateTime(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc), views.PerformanceView.LastAssessedAt);
        Assert.Equal(80, views.PotentialView.Score);
        Assert.NotEqual(53.33, views.PotentialView.Score);
    }

    [Fact]
    public void StoredDimensionAnswerRule_IgnoresCaseAndTrim_AndKeepsLegacyAttempts()
    {
        var attemptWithAnswers = Guid.NewGuid();
        var legacyAttempt = Guid.NewGuid();
        var indexed = StoredDimensionAnswerRule.Index(new[]
        {
            new StoredDimensionAnswerRule.StoredAnswer(
                attemptWithAnswers,
                "  Answered ",
                CountsTowardTotal: true,
                Weight: 1,
                QuestionType: "Scale"),
            new StoredDimensionAnswerRule.StoredAnswer(
                attemptWithAnswers,
                "optional",
                CountsTowardTotal: true,
                Weight: 1,
                QuestionType: "TextLong")
        });

        Assert.False(StoredDimensionAnswerRule.LeaveOutDimension(
            attemptWithAnswers, "answered", indexed.AttemptsWithAnswers, indexed.AnsweredDimensions));
        Assert.True(StoredDimensionAnswerRule.LeaveOutDimension(
            attemptWithAnswers, "optional", indexed.AttemptsWithAnswers, indexed.AnsweredDimensions));
        Assert.False(StoredDimensionAnswerRule.LeaveOutDimension(
            legacyAttempt, "answered", indexed.AttemptsWithAnswers, indexed.AnsweredDimensions));
        Assert.False(StoredDimensionAnswerRule.IsScoredAnswer(new StoredDimensionAnswerRule.StoredAnswer(
            attemptWithAnswers, "optional", true, 1, "TextShort")));
        Assert.True(StoredDimensionAnswerRule.IsScoredAnswer(new StoredDimensionAnswerRule.StoredAnswer(
            attemptWithAnswers, "answered", true, 1, "Scale")));
        Assert.False(StoredDimensionAnswerRule.IsScoredAnswer(new StoredDimensionAnswerRule.StoredAnswer(
            attemptWithAnswers, "answered", false, 1, "Scale")));
        Assert.False(StoredDimensionAnswerRule.IsScoredAnswer(new StoredDimensionAnswerRule.StoredAnswer(
            attemptWithAnswers, "answered", true, 0, "Scale")));
    }

    private async Task AssertStoredScoresAsync(Guid attemptId, double answered, double optional, double total)
    {
        await using var db = _store.Open();
        var attempt = await db.AssessmentAttempts.AsNoTracking().SingleAsync(item => item.AttemptId == attemptId);
        var scores = await db.AttemptDimensionScores.AsNoTracking()
            .Where(item => item.AttemptId == attemptId)
            .ToListAsync();
        Assert.Equal(total, attempt.TotalScore);
        Assert.Equal(answered, scores.Single(item => item.DimensionKey == "answered").NormalizedScore);
        Assert.Equal(optional, scores.Single(item => item.DimensionKey == "optional").NormalizedScore);
        Assert.Equal("Completed", attempt.Status);
    }

    private async Task<Guid> SeedReadyPerformanceAsync(double score)
    {
        var employeeId = await SeedEmployeeAsync();
        var first = await SeedPerformanceAssessmentAsync("perf-" + (++_seq));
        var second = await SeedPerformanceAssessmentAsync("perf-" + (++_seq));
        var numeric = score / 10.0;
        await SubmitPerformanceAsync(employeeId, first, numeric, new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        await SubmitPerformanceAsync(employeeId, second, numeric, new DateTime(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc));
        return employeeId;
    }

    private async Task<Guid> SubmitAsync(
        Guid employeeId,
        Seeded seeded,
        double? answered,
        double? optional,
        DateTime? submittedAt = null)
    {
        await using var db = _store.Open();
        var save = new AttemptSave
        {
            EmployeeId = employeeId,
            AssessmentCode = seeded.Code,
            EvaluationType = EvaluationTypes.Self,
            EvaluationCycleId = seeded.CycleId,
            SubmittedAt = submittedAt ?? new DateTime(2026, 3, 3, 12, 0, 0, DateTimeKind.Utc)
        };
        if (answered is double answeredValue)
            save.Answers.Add(new AnswerSave { QuestionCode = "q-answered", NumericValue = answeredValue });
        if (optional is double optionalValue)
            save.Answers.Add(new AnswerSave { QuestionCode = "q-optional", NumericValue = optionalValue });
        return await new AssessmentService(db).SaveAttemptAsync(save);
    }

    private async Task SubmitPerformanceAsync(Guid employeeId, Seeded seeded, double numeric, DateTime submittedAt)
    {
        await using var db = _store.Open();
        await new AssessmentService(db).SaveAttemptAsync(new AttemptSave
        {
            EmployeeId = employeeId,
            AssessmentCode = seeded.Code,
            EvaluationType = EvaluationTypes.Self,
            EvaluationCycleId = seeded.CycleId,
            SubmittedAt = submittedAt,
            Answers = { new AnswerSave { QuestionCode = "q-perf", NumericValue = numeric } }
        });
    }

    private async Task<Seeded> SeedPerformanceAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        var assessments = new AssessmentService(db);
        var draft = await assessments.CreateDraftAsync(new AssessmentRecord
        {
            Code = code,
            Title = code,
            Category = "عملکرد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            EvaluationAxis = EvaluationAxes.Performance,
            Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "کل" } },
            Questions =
            {
                new QuestionRecord
                {
                    Code = "q-perf",
                    SortOrder = 1,
                    QuestionType = "Scale",
                    Text = "نمره عملکرد",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = 0,
                    MaxValue = 10
                }
            }
        });
        var published = await assessments.PublishAsync(draft.AssessmentId);
        var cycle = await CreateCycleAsync("CYC-" + code);
        return new Seeded(published.AssessmentId, published.Code, cycle);
    }

    private async Task<Seeded> SeedTwoDimensionAssessmentAsync(
        string axis,
        bool optionalRequired,
        bool allScoredOptional = false)
    {
        var competencyAnswered = await SeedCompetencyAsync("ans-" + (++_seq), "پاسخ");
        var competencyOptional = await SeedCompetencyAsync("opt-" + _seq, "اختیاری");
        await using var db = _store.Open();
        var assessments = new AssessmentService(db);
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
            },
            new()
            {
                Code = "q-optional",
                SortOrder = 2,
                QuestionType = "Scale",
                Text = "نمره اختیاری",
                IsRequired = optionalRequired,
                CountsTowardTotal = true,
                Weight = 1,
                DimensionKey = "optional",
                MinValue = 0,
                MaxValue = 10
            }
        };
        if (allScoredOptional)
        {
            questions[0].IsRequired = false;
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

        var draft = await assessments.CreateDraftAsync(new AssessmentRecord
        {
            Code = "unanswered-pot-" + _seq,
            Title = "بعد بی‌پاسخ استعداد",
            Category = "استعداد",
            ScoringMode = "dimensionWeighted",
            NormalizeTo100 = true,
            EvaluationAxis = axis,
            Dimensions =
            {
                new DimensionRecord { Key = "answered", Title = "پاسخ‌داده‌شده", Weight = 1, CompetencyId = competencyAnswered },
                new DimensionRecord { Key = "optional", Title = "اختیاری", Weight = 1, CompetencyId = competencyOptional }
            },
            Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "کل" } },
            Questions = questions
        });
        var published = await assessments.PublishAsync(draft.AssessmentId);
        var cycle = await CreateCycleAsync("CYC-U-" + _seq);
        return new Seeded(published.AssessmentId, published.Code, cycle);
    }

    private async Task<Guid> SeedBareAssessmentAsync(string code, string axis, Guid competencyId, string dimensionKey)
    {
        await using var db = _store.Open();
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
            CreatedAt = DateTime.UtcNow,
            Dimensions =
            {
                new AssessmentDimension
                {
                    DimensionId = Guid.NewGuid(),
                    AssessmentId = assessmentId,
                    CompetencyId = competencyId,
                    Key = dimensionKey,
                    Title = dimensionKey,
                    Weight = 1
                }
            }
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<Guid> CreateCycleAsync(string code)
    {
        var cycle = await new EvaluationCycleService(_store.Factory()).CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = code,
            Title = "دوره " + code,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });
        return cycle.Id;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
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

    private async Task<Guid> SeedEmployeeAsync()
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
        var emp = SqlitePersonnelStore.NewEmployee($"380000{seq:D4}", $"potential-u-{seq}@example.com");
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
            PersonnelCode = $"PU-{seq:D5}"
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

    private sealed record Seeded(Guid AssessmentId, string Code, Guid CycleId);
}
