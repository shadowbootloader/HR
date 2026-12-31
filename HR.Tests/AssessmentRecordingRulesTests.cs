using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Recording cycle, assessor type, and service-side recording rules.
/// SQLite is not SQL Server and does not prove unique-index or lock behavior.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentRecordingRulesTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private EvaluationCycleService _cycles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _cycles = new EvaluationCycleService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task AssignAsync_ThenSaveWithOpenCycle_CompletesTheLegacySelfAssignment()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-assign");
        var cycle = await _cycles.CreateCycleAsync(Cycle("ASN-1"));

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.AssignAsync(employeeId, "record-assign", DateTime.Today.AddDays(3));
        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-assign", 6, EvaluationTypes.Self, cycle.Id, evaluatorId: null));

        await using var fresh = _store.Open();
        var assignment = await fresh.AssessmentAssignments.SingleAsync();
        Assert.Equal(AssignmentStatuses.Submitted, assignment.Status);
        Assert.Equal(attemptId, assignment.CompletedAttemptId);
        Assert.Equal(EvaluationTypes.Self, assignment.EvaluationType);
        Assert.Null(assignment.EvaluationCycleId);
        Assert.Null(assignment.EvaluatorEmployeeId);
        Assert.Null(assignment.ProjectId);
    }

    [Fact]
    public async Task SaveAttemptAsync_ManagerAttempt_DoesNotCompleteALegacySelfAssignment()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-mgr-assign");
        var cycle = await _cycles.CreateCycleAsync(Cycle("ASN-MGR"));

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.AssignAsync(employeeId, "record-mgr-assign", DateTime.Today.AddDays(3));
        await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-mgr-assign", 6, EvaluationTypes.Manager, cycle.Id, evaluatorId: null));

        await using var fresh = _store.Open();
        var assignment = await fresh.AssessmentAssignments.SingleAsync();
        Assert.Equal(AssignmentStatuses.Assigned, assignment.Status);
        Assert.Null(assignment.CompletedAttemptId);
    }

    [Fact]
    public async Task SubmitAttemptWithContextAsync_ManagerAttempt_DoesNotCompleteALegacySelfAssignment()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-ctx-assign");
        var cycle = await _cycles.CreateCycleAsync(Cycle("ASN-CTX"));

        await using (var db = _store.Open())
            await new AssessmentService(db).AssignAsync(employeeId, "record-ctx-assign", DateTime.Today.AddDays(3));

        await new AssessmentExecutionService(_store.Factory()).SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            EvaluationCycleId = cycle.Id,
            EvaluationType = EvaluationTypes.Manager,
            Attempt = ScaleAttempt(employeeId, "record-ctx-assign", 6, EvaluationTypes.Manager, cycle.Id, null)
        });

        await using var fresh = _store.Open();
        var assignment = await fresh.AssessmentAssignments.SingleAsync();
        Assert.Equal(AssignmentStatuses.Assigned, assignment.Status);
        Assert.Null(assignment.CompletedAttemptId);
    }

    [Fact]
    public async Task SelfAttempt_MaxAttemptsAndNumbering_IgnoreEvaluator()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-self-max", maxAttempts: 1, cooldownDays: 7);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var firstId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-self-max", 5, EvaluationTypes.Self, cycleId: null, evaluatorId: null));

        var maxed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-self-max", 6, EvaluationTypes.Self, cycleId: null, evaluatorId: employeeId)));
        Assert.Equal(AssessmentAttemptPersistence.MaxAttemptsReachedMessage, maxed.Message);

        var assessment = await db.Assessments.SingleAsync(item => item.Code == "record-self-max");
        assessment.MaxAttempts = 3;
        assessment.RetakeCooldownDays = 7;
        await db.SaveChangesAsync();

        var cooldown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-self-max", 6, EvaluationTypes.Self, cycleId: null, evaluatorId: employeeId)));
        Assert.Equal(AssessmentAttemptPersistence.RetakeCooldownMessage, cooldown.Message);

        await using var fresh = _store.Open();
        var first = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == firstId);
        Assert.Equal(1, first.AttemptNumber);
        Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SelfAttempt_NumberingCountsPriorNullAndLinkedEvaluatorsTogether()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-self-num");

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var firstId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-self-num", 5, EvaluationTypes.Self, cycleId: null, evaluatorId: null));
        var secondId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-self-num", 6, EvaluationTypes.Self, cycleId: null, evaluatorId: employeeId));

        await using var fresh = _store.Open();
        Assert.Equal(1, (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == firstId)).AttemptNumber);
        Assert.Equal(2, (await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == secondId)).AttemptNumber);
    }

    [Fact]
    public async Task SelfAttempt_TwoHrUsersInOneCycle_AreRetakesWhenMaxAttemptsIsNull()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-self-dup");
        var cycle = await _cycles.CreateCycleAsync(Cycle("SELF-DUP"));

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-self-dup", 5, EvaluationTypes.Self, cycle.Id, evaluatorId: null));
        await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-self-dup", 7, EvaluationTypes.Self, cycle.Id, employeeId));
        Assert.Equal(2, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SaveAttemptAsync_ResolvedAppealWithoutACycle_DoesNotBlockALaterRecording()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-appeal-open");

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-appeal-open", 5, EvaluationTypes.Self, cycleId: null, evaluatorId: null));
        db.AssessmentAppeals.Add(new AssessmentAppeal
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "نتیجه بررسی شد",
            Status = AppealStatuses.Upheld,
            SubmittedAt = DateTime.UtcNow,
            ResolvedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var second = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-appeal-open", 6, EvaluationTypes.Self, cycleId: null, evaluatorId: null));
        Assert.NotEqual(attemptId, second);
        Assert.Equal(2, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task EnsureRecordingAllowedAsync_RefusesUsedUpMaxAttempts_AndWritesNoRows()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-precheck", maxAttempts: 1);
        var cycle = await _cycles.CreateCycleAsync(Cycle("PRE-1"));

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-precheck", 5, EvaluationTypes.Manager, cycle.Id, evaluatorId: null));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.EnsureRecordingAllowedAsync(
                employeeId, "record-precheck", cycle.Id, EvaluationTypes.Manager, evaluatorEmployeeId: null));
        Assert.Equal(AssessmentAttemptPersistence.MaxAttemptsReachedMessage, error.Message);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
        Assert.Equal(1, await db.AssessmentAnswers.CountAsync());
    }

    [Theory]
    [InlineData("Ranking")]
    [InlineData("Matrix")]
    public async Task SaveAttemptAsync_RankingAndMatrix_EnforceOnlyBoundsThatAreSet(string questionType)
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedNumericAssessmentAsync("record-open-" + questionType, questionType, min: null, max: null);
        await SeedNumericAssessmentAsync("record-bound-" + questionType, questionType, min: 1, max: 5);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var accepted = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-open-" + questionType, 4, EvaluationTypes.Self, cycleId: null, evaluatorId: null));
        Assert.NotEqual(Guid.Empty, accepted);

        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-bound-" + questionType, 6, EvaluationTypes.Self, cycleId: null, evaluatorId: null)));
        Assert.Equal(AssessmentAttemptPersistence.OutOfRangeAnswerMessage("q1"), rejected.Message);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SaveAttemptAsync_AllowsEndDate_AndRejectsTheDayAfter()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-end");
        var openToday = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "END-TODAY",
            Title = "پایان امروز",
            StartDate = DateTime.Today.AddDays(-7),
            EndDate = DateTime.Today,
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });
        var ended = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "END-YDAY",
            Title = "پایان دیروز",
            StartDate = DateTime.Today.AddDays(-7),
            EndDate = DateTime.Today.AddDays(-1),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var allowed = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-end", 5, EvaluationTypes.Self, openToday.Id, evaluatorId: null));
        Assert.NotEqual(Guid.Empty, allowed);

        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-end", 6, EvaluationTypes.Self, ended.Id, evaluatorId: null)));
        Assert.Equal(AssessmentAttemptPersistence.CycleEndedMessage, rejected.Message);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SubmitAttemptWithContextAsync_RejectsCycleAfterEndDate()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-end-exec");
        var ended = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "END-EXEC",
            Title = "پایان اجرا",
            StartDate = DateTime.Today.AddDays(-7),
            EndDate = DateTime.Today.AddDays(-1),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });
        var execution = new AssessmentExecutionService(_store.Factory());

        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                EvaluationCycleId = ended.Id,
                EvaluationType = EvaluationTypes.Self,
                Attempt = ScaleAttempt(employeeId, "record-end-exec", 5, EvaluationTypes.Self, ended.Id, null)
            }));
        Assert.Equal(AssessmentAttemptPersistence.CycleEndedMessage, rejected.Message);

        await using var fresh = _store.Open();
        Assert.Equal(0, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task PlannedCycle_CanStillBeRecordedThroughTheService()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-planned");
        var planned = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "PLN-SAVE",
            Title = "چرخه پیش‌رو",
            StartDate = DateTime.Today.AddDays(-1),
            EndDate = DateTime.Today.AddDays(7),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });

        await using var db = _store.Open();
        var attemptId = await new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-planned", 5, EvaluationTypes.Self, planned.Id, evaluatorId: null));
        Assert.NotEqual(Guid.Empty, attemptId);
    }

    [Fact]
    public async Task SaveAttemptAsync_PersistsCycleAndAssessorType_AndReadsThemBack()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, evaluatorId);
        await SeedScaleAssessmentAsync("record-cycle");
        var cycle = await _cycles.CreateCycleAsync(Cycle("REC-1"));

        Guid attemptId;
        await using (var db = _store.Open())
        {
            attemptId = await new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-cycle", 6, EvaluationTypes.Peer, cycle.Id, evaluatorId));
        }

        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(cycle.Id, stored.EvaluationCycleId);
        Assert.Equal(EvaluationTypes.Peer, stored.EvaluationType);
        Assert.Equal(evaluatorId, stored.EvaluatorEmployeeId);

        var history = await new AssessmentService(_store.Factory()).HistoryAsync(employeeId);
        Assert.Contains(history, item => item.AttemptId == attemptId);
    }

    [Fact]
    public async Task SaveAttemptAsync_AllowsCycleRetakes_WhenMaxAttemptsIsNull()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, evaluatorId);
        await SeedScaleAssessmentAsync("record-dup");
        var cycle = await _cycles.CreateCycleAsync(Cycle("DUP-1"));

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var first = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-dup", 5, EvaluationTypes.Manager, cycle.Id, evaluatorId));
        var second = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-dup", 7, EvaluationTypes.Manager, cycle.Id, evaluatorId));
        var third = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-dup", 8, EvaluationTypes.Manager, cycle.Id, evaluatorId));

        Assert.NotEqual(first, second);
        Assert.NotEqual(second, third);
        Assert.Equal(3, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SaveAttemptAsync_RejectsAResendOfTheSameStartedAt()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, evaluatorId);
        await SeedScaleAssessmentAsync("record-resend");
        var cycle = await _cycles.CreateCycleAsync(Cycle("RSN-1"));
        var startedAt = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var first = ScaleAttempt(employeeId, "record-resend", 5, EvaluationTypes.Manager, cycle.Id, evaluatorId);
        first.StartedAt = startedAt;
        await service.SaveAttemptAsync(first);

        var again = ScaleAttempt(employeeId, "record-resend", 7, EvaluationTypes.Manager, cycle.Id, evaluatorId);
        again.StartedAt = startedAt;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(again));
        Assert.Equal(AssessmentAttemptPersistence.DuplicateAttemptMessage, error.Message);
        Assert.Equal("نتیجه این آزمون قبلاً ثبت شده است.", error.Message);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SaveAttemptAsync_AllowsDifferentAssessors_AndRetakesWithoutACycle()
    {
        var employeeId = await SeedEmployeeAsync();
        var firstPeer = await SeedEmployeeAsync();
        var secondPeer = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, firstPeer, secondPeer);
        await SeedScaleAssessmentAsync("record-peers");
        var cycle = await _cycles.CreateCycleAsync(Cycle("PEER-1"));

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var firstId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-peers", 4, EvaluationTypes.Peer, cycle.Id, firstPeer));
        var secondId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-peers", 8, EvaluationTypes.Peer, cycle.Id, secondPeer));
        var noCycleFirst = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-peers", 5, EvaluationTypes.Self, cycleId: null, evaluatorId: null));
        var noCycleSecond = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-peers", 6, EvaluationTypes.Self, cycleId: null, evaluatorId: null));

        Assert.NotEqual(firstId, secondId);
        Assert.NotEqual(noCycleFirst, noCycleSecond);
        Assert.Equal(4, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SaveAttemptAsync_RejectsOutOfRangeAnswers()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-range");

        await using var db = _store.Open();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-range", 11, EvaluationTypes.Self, cycleId: null, evaluatorId: null)));
        Assert.Equal(AssessmentAttemptPersistence.OutOfRangeAnswerMessage("q1"), error.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task SaveAttemptAsync_RejectsClosedCycle_AndFinalizedResult()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-closed");
        var cycleDraft = Cycle("CLS-REC");
        cycleDraft.Status = EvaluationCycleStatuses.Planned;
        var cycle = await _cycles.CreateCycleAsync(cycleDraft);
        await _cycles.CloseCycleAsync(cycle.Id);

        await using var db = _store.Open();
        var closed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-closed", 5, EvaluationTypes.Self, cycle.Id, evaluatorId: null)));
        Assert.Equal(AssessmentAttemptPersistence.ClosedCycleMessage, closed.Message);

        var open = await _cycles.CreateCycleAsync(Cycle("FIN-REC"));
        var attemptId = await new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
            employeeId, "record-closed", 5, EvaluationTypes.Self, open.Id, evaluatorId: null));
        db.AssessmentAppeals.Add(new AssessmentAppeal
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "نتیجه بررسی شد",
            Status = AppealStatuses.Upheld,
            SubmittedAt = DateTime.UtcNow,
            ResolvedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var finalized = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-closed", 6, EvaluationTypes.Self, open.Id, evaluatorId: null)));
        Assert.Equal(AssessmentAttemptPersistence.FinalizedResultMessage, finalized.Message);
    }

    [Fact]
    public async Task SaveAttemptAsync_PermissionAllowedAndDenied()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-auth");

        var managerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        SignIn(AppRoles.DepartmentManager, managerId);
        await using (var db = _store.Open())
        {
            var allowed = await new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-auth", 5, EvaluationTypes.Manager, cycleId: null, evaluatorId: managerId));
            Assert.NotEqual(Guid.Empty, allowed);
        }

        SignIn(AppRoles.Viewer);
        await using (var db = _store.Open())
        {
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                    employeeId, "record-auth", 5, EvaluationTypes.Self, cycleId: null, evaluatorId: null)));
            Assert.Equal(PermissionService.DeniedMessage, denied.Message);
        }

        SignIn(AppRoles.Employee, employeeId);
        await using (var db = _store.Open())
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                    employeeId, "record-auth", 5, EvaluationTypes.Self, cycleId: null, evaluatorId: null)));
        }

        SignIn(AppRoles.Hr);
        await using var fresh = _store.Open();
        Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task TwoRetakesWithoutACycle_BothCountInTheNineBoxPerformanceAverage()
    {
        var employeeId = await SeedEmployeeAsync();
        await using (var db = _store.Open())
        {
            var assessment = AssessmentService.ToEntity(new AssessmentRecord
            {
                Code = "record-ninebox",
                Title = "عملکرد",
                Category = "عملکرد",
                ScoringMode = "weightedSum",
                NormalizeTo100 = true,
                EvaluationAxis = EvaluationAxes.Performance,
                Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "ثبت" } },
                Questions =
                {
                    new QuestionRecord
                    {
                        Code = "q1",
                        SortOrder = 1,
                        QuestionType = "Scale",
                        Text = "نمره",
                        IsRequired = true,
                        CountsTowardTotal = true,
                        Weight = 1,
                        MinValue = 0,
                        MaxValue = 10
                    }
                }
            }, "seed");
            db.Assessments.Add(assessment);
            await db.SaveChangesAsync();
        }

        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            await service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-ninebox", 0, EvaluationTypes.Self, cycleId: null, evaluatorId: null));
            await service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-ninebox", 10, EvaluationTypes.Self, cycleId: null, evaluatorId: null));
        }

        var views = await new NineBoxTalentService(_store.Factory()).GetEmployeeThreeViewsAsync(employeeId);
        Assert.Equal(2, views.PerformanceView.ValidCycleCount);
        Assert.Equal(2, views.PerformanceView.ValidAttemptCount);
        Assert.Equal(50, views.PerformanceView.Score);
    }

    [Fact]
    public async Task HistoryAsync_KeepsLegacyAttemptsWithoutACycleUnchanged()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessmentId = await SeedScaleAssessmentAsync("record-legacy");
        var attemptId = Guid.NewGuid();
        var submittedAt = new DateTime(2026, 2, 1, 8, 0, 0, DateTimeKind.Utc);

        await using (var db = _store.Open())
        {
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = attemptId,
                AssessmentId = assessmentId,
                EmployeeId = employeeId,
                Status = "Completed",
                StartedAt = submittedAt,
                SubmittedAt = submittedAt,
                TotalScore = 40,
                LevelLabel = "نیاز به توسعه",
                Summary = "قدیمی",
                EvaluationType = EvaluationTypes.Self,
                EvaluationCycleId = null,
                AttemptNumber = 1
            });
            await db.SaveChangesAsync();
        }

        var history = await new AssessmentService(_store.Factory()).HistoryAsync(employeeId);
        Assert.Contains(history, item => item.AttemptId == attemptId && item.TotalScore == 40);

        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Null(stored.EvaluationCycleId);
        Assert.Equal(EvaluationTypes.Self, stored.EvaluationType);
        Assert.Equal(40, stored.TotalScore);
        Assert.Equal("قدیمی", stored.Summary);
        Assert.Equal(submittedAt, stored.SubmittedAt);
    }

    [Fact]
    public async Task SaveAttemptAsync_AllowsRecordingWhenNoCycleIsOpen()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-nocycle");
        var planned = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "PLN-REC",
            Title = "چرخه پیش‌رو",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        Assert.Equal(EvaluationCycleStatuses.Planned, planned.Status);

        Guid attemptId;
        await using (var db = _store.Open())
        {
            attemptId = await new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "record-nocycle", 7, EvaluationTypes.Self, cycleId: null, evaluatorId: null));
        }

        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Null(stored.EvaluationCycleId);
        Assert.Equal(EvaluationTypes.Self, stored.EvaluationType);
    }

    [Fact]
    public async Task SubmitAttemptWithContextAsync_EnforcesTheSameRecordingRules()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("record-exec");
        var cycle = await _cycles.CreateCycleAsync(Cycle("EXE-1"));
        var execution = new AssessmentExecutionService(_store.Factory());

        await execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            EvaluationCycleId = cycle.Id,
            EvaluationType = EvaluationTypes.TechnicalExam,
            Attempt = ScaleAttempt(employeeId, "record-exec", 5, EvaluationTypes.TechnicalExam, cycle.Id, null)
        });

        var retake = await execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            EvaluationCycleId = cycle.Id,
            EvaluationType = EvaluationTypes.TechnicalExam,
            Attempt = ScaleAttempt(employeeId, "record-exec", 6, EvaluationTypes.TechnicalExam, cycle.Id, null)
        });
        Assert.NotEqual(Guid.Empty, retake);

        var range = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                Attempt = ScaleAttempt(employeeId, "record-exec", -1, EvaluationTypes.Self, null, null)
            }));
        Assert.Equal(AssessmentAttemptPersistence.OutOfRangeAnswerMessage("q1"), range.Message);
    }

    [Fact]
    public void AssessmentCenterPage_OffersOpenCycleAndAssessorType_AndSavesThem()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));

        Assert.Contains("x:Name=\"RecordingCycle\"", xaml);
        Assert.Contains("x:Name=\"RecordingEvalType\"", xaml);
        Assert.Contains("بدون چرخه", code);
        Assert.Contains("Tag=\"Self\"", xaml);
        Assert.Contains("Tag=\"Manager\"", xaml);
        Assert.Contains("Tag=\"Peer\"", xaml);
        Assert.Contains("Tag=\"ThreeSixty\"", xaml);
        Assert.Contains("Tag=\"TechnicalExam\"", xaml);
        Assert.Contains("EvaluationCycleId = cycleId", code);
        Assert.Contains("EvaluationType = evaluationType", code);
        Assert.Contains("ListCyclesAsync(EvaluationCycleStatuses.Active)", code);
        Assert.Contains("cycle.EndDate.Date < DateTime.Today", code);
        Assert.Contains("PrepareRecordingAssessorAsync", code);
        Assert.Contains("EnsureRecordingAllowedAsync", code);
        Assert.Contains("decision.Notice", code);
        Assert.Contains("AssessmentRecordingChoices.ShouldApplyLoad", code);
        Assert.Contains("AssessmentRecordingChoices.CycleToRestore", code);
        Assert.Contains("AssessmentRecordingChoices.DefaultEvaluationType", code);
        Assert.Contains("چرخه فعالی هست و می‌توانید آن را انتخاب کنید.", xaml);

        var shell = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentTestShellPage.xaml.cs"));
        Assert.Contains("await Submitted(_session)", shell);
        Assert.Contains("ثبت ارزیابی", shell);
        Assert.Contains("if (!AssessmentAccess.CanStartAttempt || _saving) return;", shell);
        Assert.Contains("_saving = true;", shell);
        Assert.Contains("BtnPrev.IsEnabled = false;", shell);
        Assert.Contains("BtnNext.IsEnabled = false;", shell);
        Assert.Contains("_saving = false;", shell);
        Assert.Contains("BtnNext.IsEnabled = true;", shell);
    }

    private async Task<Guid> SeedEmployeeAsync()
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (2000000000 + n).ToString("0000000000"),
            "record-" + n + "@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await EnsureOrgLookupsAsync();
        await using var db = _store.Open();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "M-" + (++_seq).ToString("D5"),
            DirectManagerEmployeeId = managerId
        });
        await db.SaveChangesAsync();
    }

    private async Task PlaceInSameDepartmentAsync(params Guid[] employeeIds)
    {
        await EnsureOrgLookupsAsync();
        await using var db = _store.Open();
        var department = new Department { Title = "دپارتمان " + (++_seq), IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        foreach (var employeeId in employeeIds)
        {
            db.EmployeeSupplements.Add(new EmployeeSupplement
            {
                EmployeeSupplementId = Guid.NewGuid(),
                EmployeeId = employeeId,
                PositionTitle = "کارشناس",
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2024, 1, 1),
                Salary = 1,
                PersonnelCode = "D-" + (++_seq).ToString("D5"),
                DepartmentId = department.DepartmentId
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task EnsureOrgLookupsAsync()
    {
        await using var db = _store.Open();
        if (!await db.InsuranceTypes.AnyAsync())
        {
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }
    }

    private async Task<Guid> SeedScaleAssessmentAsync(string code, int? maxAttempts = null, int? cooldownDays = null)
    {
        await using var db = _store.Open();
        var assessment = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس ثبت",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Levels =
            {
                new LevelRecord { MinScore = 0, MaxScore = 49.99, Label = "نیاز به توسعه" },
                new LevelRecord { MinScore = 50, MaxScore = 100, Label = "قوی" }
            },
            Questions =
            {
                new QuestionRecord
                {
                    Code = "q1",
                    SortOrder = 1,
                    QuestionType = "Scale",
                    Text = "نمره مقیاس",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = 0,
                    MaxValue = 10
                }
            }
        }, "seed");
        assessment.MaxAttempts = maxAttempts;
        assessment.RetakeCooldownDays = cooldownDays;
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.AssessmentId;
    }

    private async Task SeedNumericAssessmentAsync(string code, string questionType, int? min, int? max)
    {
        await using var db = _store.Open();
        var assessment = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "سؤال عددی",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Levels =
            {
                new LevelRecord { MinScore = 0, MaxScore = 100, Label = "ثبت" }
            },
            Questions =
            {
                new QuestionRecord
                {
                    Code = "q1",
                    SortOrder = 1,
                    QuestionType = questionType,
                    Text = "مقدار",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = min,
                    MaxValue = max
                }
            }
        }, "seed");
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
    }

    private static AttemptSave ScaleAttempt(
        Guid employeeId,
        string code,
        double value,
        string evaluationType,
        Guid? cycleId,
        Guid? evaluatorId) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        SubmittedAt = DateTime.UtcNow,
        EvaluationType = evaluationType,
        EvaluationCycleId = cycleId,
        EvaluatorEmployeeId = evaluatorId,
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = value } }
    };

    private static EvaluationCycleRecord Cycle(string code) => new()
    {
        Code = code,
        Title = "چرخه " + code,
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2026, 12, 31),
        Status = EvaluationCycleStatuses.Active,
        IsActive = true
    };

    private static void SignIn(string role, Guid? employeeId = null)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }
}
