using HR.Data;
using HR.Data.Entities;
using HR.Services.Ai;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Data;
using HR.Services.Logging;
using HR.Services.Org;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-M04: missing, no response, not observable, and declined are distinct from a completed result.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentResponseDispositionTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private EvaluationCycleService _cycles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _cycles = new EvaluationCycleService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData(AssessmentResponseDispositions.Missing, AssessmentResponseDispositions.MissingLabel)]
    [InlineData(AssessmentResponseDispositions.NoResponse, AssessmentResponseDispositions.NoResponseLabel)]
    [InlineData(AssessmentResponseDispositions.NotObservable, AssessmentResponseDispositions.NotObservableLabel)]
    [InlineData(AssessmentResponseDispositions.Declined, AssessmentResponseDispositions.DeclinedLabel)]
    public async Task RecordNonResponse_StoresAndReadsEachDisposition(string disposition, string label)
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-" + disposition);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var saved = await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-" + disposition, disposition));

        Assert.Equal(disposition, saved.Disposition);
        Assert.Equal(label, saved.DispositionLabel);

        await using var fresh = _store.Open();
        var row = await fresh.AssessmentAttempts.Include(item => item.Answers).Include(item => item.DimensionScores)
            .SingleAsync(item => item.AttemptId == saved.AttemptId);
        Assert.Equal(disposition, row.ResponseDisposition);
        Assert.Equal(AssessmentResponseDispositions.NonResponseAttemptStatus, row.Status);
        Assert.Null(row.TotalScore);
        Assert.Null(row.LevelLabel);
        Assert.Null(row.SubmittedAt);
        Assert.Null(row.ValidUntil);
        Assert.Null(row.Summary);
        Assert.Empty(row.Answers);
        Assert.Empty(row.DimensionScores);
        Assert.True(row.AttemptNumber >= 1);
        Assert.NotNull(row.AssessmentTitleSnapshot);
        Assert.NotNull(row.AssessmentCategorySnapshot);
        Assert.True(row.AssessmentVersion >= 1);

        var listed = await service.ListNonResponsesAsync(employeeId);
        var item = Assert.Single(listed);
        Assert.Equal(saved.AttemptId, item.AttemptId);
        Assert.Equal(label, item.DispositionLabel);
        Assert.DoesNotContain("0", item.DispositionLabel);
    }

    [Fact]
    public async Task NullDispositionRows_KeepCompletedSaveAndHistory()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-null");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-null", 7));

        await using var fresh = _store.Open();
        var row = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Null(row.ResponseDisposition);
        Assert.Equal("Completed", row.Status);
        Assert.NotNull(row.TotalScore);

        var history = await service.HistoryAsync(employeeId);
        Assert.Contains(history, item => item.AttemptId == attemptId && item.TotalScore != null);
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Unknown")]
    [InlineData("missing")]
    public async Task RecordNonResponse_RefusesInvalidDisposition(string disposition)
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-bad");
        await using var db = _store.Open();
        var service = new AssessmentService(db);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(NonResponse(employeeId, "disp-bad", disposition)));
        Assert.Equal(AssessmentResponseDispositions.InvalidDispositionMessage, error.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
        Assert.Equal(AssessmentResponseDispositions.UnknownLabel, AssessmentResponseDispositions.Label(disposition));
        Assert.False(AssessmentResponseDispositions.Parse(disposition).IsCompleted);
    }

    [Fact]
    public void Parser_NullIsCompleted_BlankAndOtherAreUnknown()
    {
        Assert.True(AssessmentResponseDispositions.Parse(null).IsCompleted);
        Assert.True(AssessmentResponseDispositions.IsCompletedResult(null));
        Assert.False(AssessmentResponseDispositions.Parse("").IsCompleted);
        Assert.Equal(AssessmentResponseDispositions.UnknownLabel, AssessmentResponseDispositions.Label(""));
        Assert.Equal(AssessmentResponseDispositions.UnknownLabel, AssessmentResponseDispositions.Label("Nope"));
    }

    [Fact]
    public async Task NonResponse_DoesNotConsumeLimitsCooldownOrAttemptNumber_AndLaterSaveWorks()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-limit", maxAttempts: 1, cooldownDays: 30);
        await using var db = _store.Open();
        var service = new AssessmentService(db);

        await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-limit", AssessmentResponseDispositions.Declined));
        var firstId = await service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-limit", 6));

        await using var fresh = _store.Open();
        var saved = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == firstId);
        Assert.Equal(1, saved.AttemptNumber);
        Assert.Null(saved.ResponseDisposition);

        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-limit", 8)));
        Assert.Equal(AssessmentAttemptPersistence.MaxAttemptsReachedMessage, blocked.Message);
    }

    [Fact]
    public async Task NonResponse_LeavesAssignmentOpen_ThenRealResultCompletesIt()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-assign");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.AssignAsync(employeeId, "disp-assign", DateTime.Today.AddDays(3));

        await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-assign", AssessmentResponseDispositions.NoResponse));

        await using (var mid = _store.Open())
        {
            var assignment = await mid.AssessmentAssignments.SingleAsync();
            Assert.Equal(AssignmentStatuses.Assigned, assignment.Status);
            Assert.Null(assignment.CompletedAttemptId);
        }

        var pending = await service.PendingAsync(employeeId);
        Assert.Contains(pending, item => item.AssessmentCode == "disp-assign");

        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-assign", 5));
        await using var fresh = _store.Open();
        var done = await fresh.AssessmentAssignments.SingleAsync();
        Assert.Equal(AssignmentStatuses.Submitted, done.Status);
        Assert.Equal(attemptId, done.CompletedAttemptId);
        Assert.DoesNotContain(await service.PendingAsync(employeeId), item => item.AssessmentCode == "disp-assign");
    }

    [Fact]
    public async Task AssignAsync_ReopenStillRequiresCompletedResult_NotANonResponse()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-reopen");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.AssignAsync(employeeId, "disp-reopen", DateTime.Today.AddDays(2));
        await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-reopen", AssessmentResponseDispositions.Missing));

        var pending = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.AssignAsync(employeeId, "disp-reopen", DateTime.Today.AddDays(4)));
        Assert.Contains("در انتظار", pending.Message);

        await service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-reopen", 4));
        await service.AssignAsync(employeeId, "disp-reopen", DateTime.Today.AddDays(5));
        await using var fresh = _store.Open();
        var assignment = await fresh.AssessmentAssignments.SingleAsync();
        Assert.Equal(AssignmentStatuses.Assigned, assignment.Status);
        Assert.Null(assignment.CompletedAttemptId);
    }

    [Fact]
    public async Task Readers_IgnoreNewerNonResponse_AndOnlyNonResponseIsNotZero()
    {
        var withResult = await SeedEmployeeAsync();
        var onlyMissing = await SeedEmployeeAsync();
        var assessmentId = await SeedScaleAssessmentAsync("disp-read", axis: EvaluationAxes.Performance);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(withResult, "disp-read", 8));
        var realScore = (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).TotalScore;
        Assert.NotNull(realScore);

        await SeedNonResponseRowAsync(withResult, assessmentId, AssessmentResponseDispositions.Declined, DateTime.UtcNow.AddMinutes(2));
        await service.RecordNonResponseAsync(NonResponse(onlyMissing, "disp-read", AssessmentResponseDispositions.Missing));
        await SeedMalformedAsync(onlyMissing, assessmentId, "disp-read", 99);

        var history = await service.HistoryAsync(withResult);
        Assert.Equal(attemptId, Assert.Single(history).AttemptId);
        Assert.Empty(await service.HistoryAsync(onlyMissing));
        Assert.DoesNotContain(await service.RecentAsync(20), item => item.EmployeeId == onlyMissing);
        var averages = await service.ScoreAveragesAsync();
        Assert.Equal(realScore, averages[withResult]);
        Assert.False(averages.ContainsKey(onlyMissing));

        var talent = new NineBoxTalentService(_store.Factory());
        var views = await talent.GetEmployeeThreeViewsAsync(withResult);
        Assert.Equal(realScore, views.PerformanceView.Score);
        var missingViews = await talent.GetEmployeeThreeViewsAsync(onlyMissing);
        Assert.Null(missingViews.PerformanceView.Score);

        var analytics = new AssessmentAnalyticsService(_store.Factory());
        var trend = await analytics.GetEmployeeScoreTrendAsync(withResult);
        Assert.Equal(attemptId, Assert.Single(trend).AttemptId);
        Assert.Empty(await analytics.GetEmployeeScoreTrendAsync(onlyMissing));
        var profile = await analytics.GetEmployeeCompetencyProfileAsync(onlyMissing);
        Assert.Equal(0, profile.TotalCompletedAttempts);

        var reports = await new ReportsAnalyticsWorkspaceService(_store.Factory()).LoadSnapshotAsync();
        Assert.NotNull(reports);
        Assert.True(reports.Headcount >= 2);
        Assert.True(reports.EvaluatedCount < reports.Headcount);

        await using var dashDb = _store.Open();
        var dashboard = await new DashboardService(dashDb).GetAsync();
        Assert.Contains(dashboard.RecentAttempts, item => item.Subtitle.Contains(realScore!.Value.ToString("0.#")));
        Assert.DoesNotContain(dashboard.RecentAttempts, item => item.Title.Contains("مقیاس ثبت") && item.Subtitle.Contains("99"));

        var career = new CareerDevelopmentWorkspaceService(_store.Factory());
        var appeals = await career.LoadAppealsAsync();
        Assert.DoesNotContain(appeals.Attempts, item => item.AttemptId != attemptId && item.EmployeeId == onlyMissing);
        Assert.Contains(appeals.Attempts, item => item.AttemptId == attemptId);

        var pay = await new CompensationPolicyService(_store.Factory()).SimulateAsync(withResult);
        var payMissing = await new CompensationPolicyService(_store.Factory()).SimulateAsync(onlyMissing);
        Assert.True(pay.TotalPackage >= 0);
        Assert.True(payMissing.TotalPackage >= 0);

        var evidence = await new AssessmentEvidenceExecutionWorkspaceService(_store.Factory()).LoadSnapshotAsync();
        Assert.Contains(evidence.Attempts, item => item.Id == attemptId);
        Assert.DoesNotContain(evidence.Attempts, item => item.EmployeeId == onlyMissing);

        var execution = new AssessmentExecutionService(_store.Factory());
        var project = await new ProjectService(_store.Factory()).CreateProjectAsync(new Project
        {
            Code = "P-DISP",
            Title = "پروژه ثبت",
            Status = ProjectStatuses.Active
        });
        await new ProjectService(_store.Factory()).AssignMemberAsync(project.Id, withResult, "عضو", 100, null);
        await execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            ProjectId = project.Id,
            EvaluationType = EvaluationTypes.Self,
            Attempt = ScaleAttempt(withResult, "disp-read", 8)
        });
        await SeedNonResponseRowAsync(
            withResult,
            assessmentId,
            AssessmentResponseDispositions.NotObservable,
            DateTime.UtcNow.AddMinutes(3),
            project.Id);
        var snapshot = await execution.GetProjectAssessmentsAsync(project.Id);
        await using (var projectDb = _store.Open())
        {
            Assert.All(snapshot.Attempts, item => Assert.Null(
                projectDb.AssessmentAttempts.AsNoTracking().Single(row => row.AttemptId == item.AttemptId).ResponseDisposition));
        }
        var detail = await new ProjectsWorkspaceService(_store.Factory()).LoadDetailAsync(project.Id);
        Assert.All(detail.Attempts, item => Assert.False(string.IsNullOrWhiteSpace(item.ScoreLabel) && item.ScoreLabel != "—"));

        var recs = await new RecommendationsWorkspaceService(_store.Factory()).LoadWorkspaceAsync();
        Assert.NotNull(recs);
    }

    [Fact]
    public async Task PayResult_UnchangedWhenNewerNonResponseOrMalformedScoreExists()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessmentId = await SeedScaleAssessmentAsync("disp-pay");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-pay", 8));
        var before = await new CompensationPolicyService(_store.Factory()).SimulateAsync(employeeId);

        await SeedNonResponseRowAsync(employeeId, assessmentId, AssessmentResponseDispositions.Declined, DateTime.UtcNow.AddMinutes(2));
        await SeedMalformedAsync(employeeId, assessmentId, "disp-pay", 1);
        var after = await new CompensationPolicyService(_store.Factory()).SimulateAsync(employeeId);
        Assert.Equal(before.TotalPackage, after.TotalPackage);
        Assert.Equal(before.BaseSalary, after.BaseSalary);
    }

    [Fact]
    public async Task AppealAndCalibration_RefuseNonResponse()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-appeal");
        var cycle = await _cycles.CreateCycleAsync(Cycle("APL-1"));
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var saved = await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-appeal",
            EvaluationType = EvaluationTypes.Self,
            EvaluationCycleId = cycle.Id,
            Disposition = AssessmentResponseDispositions.Declined
        });

        var governance = new GovernanceAndIdpService(_store.Factory());
        var appeal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            governance.SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = employeeId,
                AttemptId = saved.AttemptId,
                Reason = "اعتراض آزمایشی"
            }));
        Assert.Equal("نتیجه آزمون مورد نظر یافت نشد.", appeal.Message);

        var calibration = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            governance.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
            {
                AttemptId = saved.AttemptId,
                NewScore = 10,
                Reason = "تعدیل",
                ApprovedBy = "ناظر"
            }));
        Assert.Equal("نتیجه آزمون مورد نظر یافت نشد.", calibration.Message);
    }

    [Fact]
    public async Task ClosedOrFinalizedCycle_AndPermission_RefuseNonResponse()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-cycle");
        var cycleDraft = Cycle("CLS-1");
        cycleDraft.Status = EvaluationCycleStatuses.Planned;
        var cycle = await _cycles.CreateCycleAsync(cycleDraft);
        await _cycles.CloseCycleAsync(cycle.Id);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var closed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "disp-cycle",
                EvaluationType = EvaluationTypes.Self,
                EvaluationCycleId = cycle.Id,
                Disposition = AssessmentResponseDispositions.Missing
            }));
        Assert.Equal(AssessmentAttemptPersistence.ClosedCycleMessage, closed.Message);

        SignIn(AppRoles.Employee, employeeId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.RecordNonResponseAsync(NonResponse(employeeId, "disp-cycle", AssessmentResponseDispositions.Missing)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.ListNonResponsesAsync(employeeId));
    }

    [Fact]
    public async Task AssessorRules_ApplyToNonResponseRecording()
    {
        var employeeId = await SeedEmployeeAsync();
        var stranger = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-assessor");
        await using var db = _store.Open();
        var service = new AssessmentService(db);

        SignIn(AppRoles.Hr);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "disp-assessor",
                EvaluationType = EvaluationTypes.Manager,
                EvaluatorEmployeeId = stranger,
                Disposition = AssessmentResponseDispositions.NoResponse
            }));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, error.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task ReplayIds_DoNotCrossCompletedAndNonResponse()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-replay");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var nonResponseId = Guid.NewGuid();
        var first = await service.RecordNonResponseAsync(new NonResponseSave
        {
            AttemptId = nonResponseId,
            EmployeeId = employeeId,
            AssessmentCode = "disp-replay",
            EvaluationType = EvaluationTypes.Self,
            Disposition = AssessmentResponseDispositions.Missing
        });
        var replay = await service.RecordNonResponseAsync(new NonResponseSave
        {
            AttemptId = nonResponseId,
            EmployeeId = employeeId,
            AssessmentCode = "disp-replay",
            EvaluationType = EvaluationTypes.Self,
            Disposition = AssessmentResponseDispositions.Missing
        });
        Assert.Equal(first.AttemptId, replay.AttemptId);

        var other = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                AttemptId = nonResponseId,
                EmployeeId = employeeId,
                AssessmentCode = "disp-replay",
                EvaluationType = EvaluationTypes.Self,
                Disposition = AssessmentResponseDispositions.Declined
            }));
        Assert.Equal(AssessmentAttemptPersistence.NonResponseAlreadyRecordedDifferentDispositionMessage, other.Message);

        var save = ScaleAttempt(employeeId, "disp-replay", 6);
        save.AttemptId = nonResponseId;
        var completedOnNonResponse = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(save));
        Assert.Equal(AssessmentAttemptPersistence.CompletedIdUsedByNonResponseMessage, completedOnNonResponse.Message);

        var completedId = Guid.NewGuid();
        var completed = ScaleAttempt(employeeId, "disp-replay", 6);
        completed.AttemptId = completedId;
        await service.SaveAttemptAsync(completed);
        var reverse = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                AttemptId = completedId,
                EmployeeId = employeeId,
                AssessmentCode = "disp-replay",
                EvaluationType = EvaluationTypes.Self,
                Disposition = AssessmentResponseDispositions.Missing
            }));
        Assert.Equal(AssessmentAttemptPersistence.NonResponseIdUsedByCompletedMessage, reverse.Message);
        Assert.Equal(2, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task DuplicateSameDisposition_DoesNotAddASecondRow()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-dup");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var first = await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-dup", AssessmentResponseDispositions.NoResponse));
        var second = await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-dup", AssessmentResponseDispositions.NoResponse));
        Assert.Equal(first.AttemptId, second.AttemptId);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());

        var other = await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-dup", AssessmentResponseDispositions.Declined));
        Assert.NotEqual(first.AttemptId, other.AttemptId);
        Assert.Equal(2, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task CompletedResult_BlocksLaterNonResponseInTheSameContext()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-block");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-block", 5));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(NonResponse(employeeId, "disp-block", AssessmentResponseDispositions.Missing)));
        Assert.Equal(AssessmentAttemptPersistence.CompletedResultExistsMessage, error.Message);
    }

    [Fact]
    public async Task AssessedEmployee_CannotReadNonResponses_AsEmployeeHrOrAdmin()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-self");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-self", AssessmentResponseDispositions.Declined));

        SignIn(AppRoles.Employee, employeeId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ListNonResponsesAsync(employeeId));

        SignIn(AppRoles.Hr, employeeId);
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));

        SignIn(AppRoles.Admin, employeeId);
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));
    }

    [Fact]
    public async Task HrAndAdmin_SeePeerNonResponses()
    {
        var seeded = await SeedPeerNonResponseAsync();
        await using var db = _store.Open();
        var service = new AssessmentService(db);

        SignIn(AppRoles.Hr);
        var hr = await service.ListNonResponsesAsync(seeded.EmployeeId);
        Assert.Contains(hr, item => item.AttemptId == seeded.AttemptId && item.EvaluationType == EvaluationTypes.Peer);

        SignIn(AppRoles.Admin);
        var admin = await service.ListNonResponsesAsync(seeded.EmployeeId);
        Assert.Contains(admin, item => item.AttemptId == seeded.AttemptId);
    }

    [Fact]
    public async Task DepartmentManager_SeesManagerRow_AndNothingAboutPeer()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        await PlaceInSameDepartmentAsync(employeeId, peerId, managerId);
        await SeedScaleAssessmentAsync("disp-dm");
        await using var db = _store.Open();
        var service = new AssessmentService(db);

        SignIn(AppRoles.Hr);
        var managerRow = await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-dm",
            EvaluationType = EvaluationTypes.Manager,
            EvaluatorEmployeeId = managerId,
            Disposition = AssessmentResponseDispositions.NoResponse
        });
        var peerRow = await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-dm",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        });

        SignIn(AppRoles.DepartmentManager, managerId);
        var listed = await service.ListNonResponsesAsync(employeeId);
        var only = Assert.Single(listed);
        Assert.Equal(managerRow.AttemptId, only.AttemptId);
        Assert.DoesNotContain(listed, item => item.AttemptId == peerRow.AttemptId);
        Assert.DoesNotContain(listed, item => item.EvaluationType == EvaluationTypes.Peer);
        Assert.All(listed, item => Assert.False(item.AssessorIdentityConfidential));
        var joined = string.Join("|", listed.Select(item => item.DispositionLabel + item.Title + item.EvaluationType));
        Assert.DoesNotContain("Peer", joined);
        Assert.DoesNotContain(AssessmentAssessorRules.ConfidentialAssessorLabel, joined);
        Assert.DoesNotContain("پنهان", joined);
    }

    [Fact]
    public async Task DepartmentManager_OnlyPeerRow_LooksLikeNoRows()
    {
        var employeeId = await SeedEmployeeAsync();
        var emptyId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        await SetDirectManagerAsync(emptyId, managerId);
        await PlaceInSameDepartmentAsync(employeeId, peerId);
        await SeedScaleAssessmentAsync("disp-peer-only");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr);
        await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-peer-only",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        });

        SignIn(AppRoles.DepartmentManager, managerId);
        var hidden = await service.ListNonResponsesAsync(employeeId);
        var none = await service.ListNonResponsesAsync(emptyId);
        Assert.Empty(hidden);
        Assert.Empty(none);
        Assert.Equal(none.Count, hidden.Count);
    }

    [Fact]
    public async Task NonHrRecorder_DoesNotSeeTypesTheyCouldNotRecord()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("disp-types");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr);
        await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-types",
            EvaluationType = EvaluationTypes.Manager,
            EvaluatorEmployeeId = managerId,
            Disposition = AssessmentResponseDispositions.Missing
        });
        await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-types", AssessmentResponseDispositions.NoResponse));

        var otherManagerId = await SeedEmployeeAsync();
        SignIn(AppRoles.DepartmentManager, otherManagerId);
        var listed = await service.ListNonResponsesAsync(employeeId);
        Assert.DoesNotContain(listed, item => item.EvaluationType == EvaluationTypes.Manager);
        Assert.Contains(listed, item => item.EvaluationType == EvaluationTypes.Self);
    }

    [Fact]
    public async Task UnknownEvaluationType_HiddenFromNonHr()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        var assessmentId = await SeedScaleAssessmentAsync("disp-unknown");
        await SeedUnknownTypeAsync(employeeId, assessmentId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr);
        var hr = await service.ListNonResponsesAsync(employeeId);
        Assert.Contains(hr, item => item.Disposition == AssessmentResponseDispositions.Missing);

        SignIn(AppRoles.DepartmentManager, managerId);
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankEvaluationType_HiddenFromDepartmentManagerAndAssessedEmployee_VisibleToHr(string storedType)
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        var assessmentId = await SeedScaleAssessmentAsync("disp-blank-" + storedType.Length);
        await SeedStoredTypeAsync(employeeId, assessmentId, storedType);

        await using var db = _store.Open();
        var stored = await db.AssessmentAttempts.SingleAsync(item => item.EmployeeId == employeeId);
        Assert.Equal(storedType, stored.EvaluationType);

        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr);
        var hr = Assert.Single(await service.ListNonResponsesAsync(employeeId));
        Assert.Equal(storedType, hr.EvaluationType);
        Assert.Equal(
            "مقیاس ثبت · نوع ارزیابی نامشخص · پاسخی دریافت نشده · " + hr.RecordedAt.ToString("yyyy/MM/dd"),
            AssessmentNonResponseUi.FormatListRow(hr.Title, hr.DispositionLabel, hr.RecordedAt, hr.EvaluationType));

        SignIn(AppRoles.DepartmentManager, managerId);
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));

        SignIn(AppRoles.Hr, employeeId);
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));

        SignIn(AppRoles.Admin, employeeId);
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));
    }

    [Fact]
    public async Task HiddenPeerNonResponse_DoesNotLeakThroughReplayOrDuplicateMessages()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        await PlaceInSameDepartmentAsync(employeeId, peerId, managerId);
        await SeedScaleAssessmentAsync("disp-leak");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr);
        var peerIdValue = Guid.NewGuid();
        await service.RecordNonResponseAsync(new NonResponseSave
        {
            AttemptId = peerIdValue,
            EmployeeId = employeeId,
            AssessmentCode = "disp-leak",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        });

        SignIn(AppRoles.DepartmentManager, managerId);
        var replay = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                AttemptId = peerIdValue,
                EmployeeId = employeeId,
                AssessmentCode = "disp-leak",
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = managerId,
                Disposition = AssessmentResponseDispositions.Declined
            }));
        Assert.Equal(AssessmentNonResponseAccess.HiddenIdMessage, replay.Message);
        Assert.DoesNotContain("قبلاً", replay.Message);
        Assert.DoesNotContain("Declined", replay.Message);
        Assert.DoesNotContain("همتا", replay.Message);

        var save = ScaleAttempt(employeeId, "disp-leak", 6);
        save.AttemptId = peerIdValue;
        save.EvaluationType = EvaluationTypes.Peer;
        save.EvaluatorEmployeeId = managerId;
        var completed = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(save));
        Assert.Equal(AssessmentNonResponseAccess.HiddenIdMessage, completed.Message);

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "disp-leak",
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = peerId,
                Disposition = AssessmentResponseDispositions.Declined
            }));
        Assert.Equal(AssessmentAssessorRules.MustNameSelfAssessorMessage, duplicate.Message);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task NamedPeerManager_RepeatWithoutIdAndWithSameId_SucceedsWithoutStoredFields()
    {
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, peerId);
        await SeedScaleAssessmentAsync("disp-peer-repeat");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.DepartmentManager, peerId);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        var firstSave = new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-peer-repeat",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        };
        var first = await service.RecordNonResponseAsync(firstSave);
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
        Assert.Contains(audit.Entries, item => item.Operation == "RecordNonResponse" && item.Outcome == "success");
        var successAfterFirst = audit.Entries.Count(item => item.Operation == "RecordNonResponse" && item.Outcome == "success");

        var repeat = await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-peer-repeat",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        });
        AssertCallerOnly(first, employeeId, "disp-peer-repeat", EvaluationTypes.Peer, peerId, AssessmentResponseDispositions.Declined, Guid.Empty);
        AssertCallerOnly(repeat, employeeId, "disp-peer-repeat", EvaluationTypes.Peer, peerId, AssessmentResponseDispositions.Declined, Guid.Empty);
        AssertSameSummary(first, repeat);
        Assert.Equal(successAfterFirst, audit.Entries.Count(item => item.Operation == "RecordNonResponse" && item.Outcome == "success"));

        var sameId = Guid.NewGuid();
        SignIn(AppRoles.DepartmentManager, peerId);
        var idFirstSave = new NonResponseSave
        {
            AttemptId = sameId,
            EmployeeId = employeeId,
            AssessmentCode = "disp-peer-repeat",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.NoResponse
        };
        var idFirst = await service.RecordNonResponseAsync(idFirstSave);
        var idRepeat = await service.RecordNonResponseAsync(new NonResponseSave
        {
            AttemptId = sameId,
            EmployeeId = employeeId,
            AssessmentCode = "disp-peer-repeat",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.NoResponse
        });
        AssertCallerOnly(idFirst, employeeId, "disp-peer-repeat", EvaluationTypes.Peer, peerId, AssessmentResponseDispositions.NoResponse, sameId);
        AssertCallerOnly(idRepeat, employeeId, "disp-peer-repeat", EvaluationTypes.Peer, peerId, AssessmentResponseDispositions.NoResponse, sameId);
        AssertSameSummary(idFirst, idRepeat);
        Assert.Equal(2, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task HrPeerRow_ThenManagerSameDisposition_ReturnsCallerOnlySuccess()
    {
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, peerId);
        await SeedScaleAssessmentAsync("disp-hr-peer");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr);
        var stored = await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-hr-peer",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        });

        SignIn(AppRoles.DepartmentManager, peerId);
        var repeat = await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-hr-peer",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        });
        AssertCallerOnly(repeat, employeeId, "disp-hr-peer", EvaluationTypes.Peer, peerId, AssessmentResponseDispositions.Declined, Guid.Empty);
        Assert.NotEqual(stored.AttemptId, repeat.AttemptId);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task HiddenSameId_DifferentDisposition_UsesNeutralMessage()
    {
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, peerId);
        await SeedScaleAssessmentAsync("disp-id-diff");
        var attemptId = Guid.NewGuid();
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr);
        await service.RecordNonResponseAsync(new NonResponseSave
        {
            AttemptId = attemptId,
            EmployeeId = employeeId,
            AssessmentCode = "disp-id-diff",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        });

        SignIn(AppRoles.DepartmentManager, peerId);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                AttemptId = attemptId,
                EmployeeId = employeeId,
                AssessmentCode = "disp-id-diff",
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = peerId,
                Disposition = AssessmentResponseDispositions.Missing
            }));
        Assert.Equal(AssessmentNonResponseAccess.HiddenIdMessage, error.Message);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task HiddenRow_DoesNotTurnRefusalsIntoSuccess()
    {
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        var stranger = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, peerId);
        await SeedScaleAssessmentAsync("disp-refuse-hidden");
        var cycle = await _cycles.CreateCycleAsync(Cycle("HID-1"));
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr);
        await service.RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-refuse-hidden",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            EvaluationCycleId = cycle.Id,
            Disposition = AssessmentResponseDispositions.Declined
        });

        SignIn(AppRoles.DepartmentManager, peerId);
        var wrongAssessor = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "disp-refuse-hidden",
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = stranger,
                EvaluationCycleId = cycle.Id,
                Disposition = AssessmentResponseDispositions.Declined
            }));
        Assert.Equal(AssessmentAssessorRules.MustNameSelfAssessorMessage, wrongAssessor.Message);

        SignIn(AppRoles.Hr);
        await SeedInsufficientAggregatesAsync(cycle.Id);
        await _cycles.CloseCycleAsync(cycle.Id);
        SignIn(AppRoles.DepartmentManager, peerId);
        var closed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(new NonResponseSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "disp-refuse-hidden",
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = peerId,
                EvaluationCycleId = cycle.Id,
                Disposition = AssessmentResponseDispositions.Declined
            }));
        Assert.Equal(AssessmentAttemptPersistence.ClosedCycleMessage, closed.Message);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task AssessedHr_OwnSelfRepeat_SucceedsWithoutStoredFields()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-own-self");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        SignIn(AppRoles.Hr, employeeId);
        var first = await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-own-self", AssessmentResponseDispositions.Missing));
        Assert.Empty(await service.ListNonResponsesAsync(employeeId));
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());

        var repeat = await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-own-self", AssessmentResponseDispositions.Missing));
        AssertCallerOnly(first, employeeId, "disp-own-self", EvaluationTypes.Self, null, AssessmentResponseDispositions.Missing, Guid.Empty);
        AssertCallerOnly(repeat, employeeId, "disp-own-self", EvaluationTypes.Self, null, AssessmentResponseDispositions.Missing, Guid.Empty);
        AssertSameSummary(first, repeat);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task NonResponseAudit_UsesNonResponseTexts_AndNormalSaveKeepsResultTexts()
    {
        var employeeId = await SeedEmployeeAsync();
        var otherId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-audit-text");
        var logger = new CapturingAuditLogger();
        EncryptedAudit.Current = logger;

        SignIn(AppRoles.Hr, otherId);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-audit-text", AssessmentResponseDispositions.Missing));
        var nonResponseAudit = Assert.Single(logger.Entries, item => item.Operation == "SelfEnteredForAnother");
        Assert.Equal(AssessmentAssessorRules.NonResponseSelfEnteredForAnotherAuditMessage, nonResponseAudit.Message);
        Assert.DoesNotContain("نتیجه", nonResponseAudit.Message);

        logger.Entries.Clear();
        await service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-audit-text", 6));
        var saveAudit = Assert.Single(logger.Entries, item => item.Operation == "SelfEnteredForAnother");
        Assert.Equal(AssessmentAssessorRules.SelfEnteredForAnotherAuditMessage, saveAudit.Message);
    }

    [Fact]
    public void NonResponseUi_CoversAssessorConfirmSaveListAndTypeLabels()
    {
        Assert.Equal(AssessmentAssessorPicker.ChoiceRequiredMessage, AssessmentAssessorPicker.StartRefusal(true, false));
        Assert.Null(AssessmentAssessorPicker.StartRefusal(true, true));
        Assert.Equal(AssessmentAssessorPicker.NoAssessorNotice, AssessmentAssessorPicker.NoticeForChoice(true, true, null));
        Assert.Equal(
            AssessmentAssessorPicker.ChosenAssessorNoLongerEligibleMessage,
            AssessmentAssessorPicker.MessageForChosenAssessorRefusal(true, AssessmentAssessorRules.PeerAssessorInvalidMessage));
        Assert.Null(AssessmentNonResponseUi.ChosenEvaluator(true, false, null, Guid.NewGuid()));
        Assert.Equal("ثبت شد.", AssessmentNonResponseUi.SuccessMessage);
        Assert.Contains("ارزیابی بدون ارزیاب ثبت می‌شود.", AssessmentNonResponseUi.ConfirmMessage("بدون پاسخ", "مقیاس", AssessmentAssessorPicker.NoAssessorNotice));
        Assert.Equal("ارزیابی همتا", AssessmentNonResponseUi.EvaluationTypeLabel(EvaluationTypes.Peer));
        Assert.Equal("خودارزیابی", AssessmentNonResponseUi.EvaluationTypeLabel(EvaluationTypes.Self));
        Assert.Equal("نوع ارزیابی نامشخص", AssessmentNonResponseUi.EvaluationTypeLabel("Mystery"));
        var line = AssessmentNonResponseUi.FormatListRow("مقیاس", "از پاسخ خودداری شد", new DateTime(2026, 3, 4), EvaluationTypes.Peer);
        Assert.Equal("مقیاس · ارزیابی همتا · از پاسخ خودداری شد · 2026/03/04", line);
        Assert.True(AssessmentCenterPersonLoad.ShouldApply(2, 2, Guid.Empty, Guid.Empty));
        Assert.False(AssessmentNonResponseUi.ShouldRefreshAfterSave(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task PeerMasking_HidesAssessorWhenHrListsPeerNonResponseForTheAssessedPerson()
    {
        var seeded = await SeedPeerNonResponseAsync();
        SignIn(AppRoles.Hr, seeded.EmployeeId);
        await using var db = _store.Open();
        Assert.Empty(await new AssessmentService(db).ListNonResponsesAsync(seeded.EmployeeId));

        SignIn(AppRoles.Hr);
        var listed = await new AssessmentService(db).ListNonResponsesAsync(seeded.EmployeeId);
        var row = Assert.Single(listed);
        Assert.Equal(seeded.PeerId, row.EvaluatorEmployeeId);
        Assert.False(row.AssessorIdentityConfidential);
    }

    [Fact]
    public async Task RecordNonResponse_WritesSuccessAndFailureAudit()
    {
        var logger = new CapturingAuditLogger();
        EncryptedAudit.Current = logger;
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-audit");
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.RecordNonResponseAsync(NonResponse(employeeId, "disp-audit", AssessmentResponseDispositions.Missing));
        Assert.Contains(logger.Entries, item => item.Operation == "RecordNonResponse" && item.Outcome == "success");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordNonResponseAsync(NonResponse(employeeId, "disp-audit", "Nope")));
        Assert.Contains(logger.Entries, item => item.Operation == "RecordNonResponse" && item.Outcome != "success");
    }

    [Fact]
    public async Task Evidence_CannotAttachToNonResponse()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("disp-ev");
        await using var db = _store.Open();
        var saved = await new AssessmentService(db).RecordNonResponseAsync(
            NonResponse(employeeId, "disp-ev", AssessmentResponseDispositions.Missing));
        var evidence = new AssessmentEvidenceService(_store.Factory());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            evidence.RecordEvidenceAsync(employeeId, EvidenceTypes.Document, "مدرک", saved.AttemptId));
        Assert.Equal(AssessmentEvidenceService.MissingAttemptMessage, error.Message);
    }

    [Fact]
    public void AssessmentCenterPage_OffersNonResponseRecordingWithoutScores()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));
        Assert.Contains("x:Name=\"NonResponsePanel\"", xaml);
        Assert.Contains("ثبت بدون پاسخ", xaml);
        Assert.Contains("Tag=\"Missing\"", xaml);
        Assert.Contains("Tag=\"NoResponse\"", xaml);
        Assert.Contains("Tag=\"NotObservable\"", xaml);
        Assert.Contains("Tag=\"Declined\"", xaml);
        Assert.Contains("RecordNonResponseAsync", code);
        Assert.Contains("ListNonResponsesAsync", code);
        Assert.Contains("AssessmentAssessorPicker.StartRefusal", code);
        Assert.Contains("NoticeForChoice", code);
        Assert.Contains("MessageForChosenAssessorRefusal", code);
        Assert.Contains("LastRecordingAuditWarning", code);
        Assert.Contains("NonResponseRecordButton.IsEnabled = false", code);
        Assert.Contains("AttemptId = attemptId", code);
        Assert.Contains("AssessmentCenterPersonLoad.ShouldApply", code);
        Assert.Contains("AssessmentNonResponseUi.SuccessMessage", code);
        Assert.Contains("AssessmentNonResponseUi.FormatListRow", code);
        Assert.Contains("yyyy/MM/dd", File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "AssessmentNonResponseUi.cs")));
        var bindStart = code.IndexOf("Task BindNonResponsesAsync", StringComparison.Ordinal);
        var bindEnd = code.IndexOf("void NonResponseRecord_Click", StringComparison.Ordinal);
        Assert.True(bindStart >= 0 && bindEnd > bindStart);
        Assert.DoesNotContain("TotalScore", code.Substring(bindStart, bindEnd - bindStart));
        var reloadStart = code.IndexOf("Task ReloadAssessmentsAsync", StringComparison.Ordinal);
        var reloadEnd = code.IndexOf("void BindRows", StringComparison.Ordinal);
        var reload = code.Substring(reloadStart, reloadEnd - reloadStart);
        Assert.True(reload.LastIndexOf("BindNonResponsesAsync", StringComparison.Ordinal) > reload.IndexOf("BindSelectedPerson", StringComparison.Ordinal));
        var firstApply = reload.IndexOf("ShouldApply", StringComparison.Ordinal);
        var clearAt = reload.IndexOf("NonResponseList?.Children.Clear()", StringComparison.Ordinal);
        var headerAt = reload.IndexOf("BindSelectedPerson", StringComparison.Ordinal);
        Assert.True(firstApply >= 0 && clearAt > firstApply && headerAt > clearAt);
        var bind = code.Substring(bindStart, bindEnd - bindStart);
        var generalCatch = bind.IndexOf("catch (Exception ex)", StringComparison.Ordinal);
        Assert.True(generalCatch >= 0);
        var generalBranch = bind.Substring(generalCatch);
        Assert.True(generalBranch.IndexOf("ShouldApply", StringComparison.Ordinal) < generalBranch.IndexOf("Children.Clear()", StringComparison.Ordinal));
        Assert.True(generalBranch.IndexOf("Children.Clear()", StringComparison.Ordinal) < generalBranch.IndexOf("MessageBox.Show", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RoleFit_IgnoresMalformedNonResponseScore()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessmentId = await SeedScaleAssessmentAsync("disp-role", axis: EvaluationAxes.Performance);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.SaveAttemptAsync(ScaleAttempt(employeeId, "disp-role", 9));
        await SeedMalformedAsync(employeeId, assessmentId, "disp-role", 0);

        var aiRoot = Path.Combine(Path.GetTempPath(), "hr-disp-rolefit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(aiRoot);
        try
        {
            var local = new AiLocalStore(aiRoot);
            local.SaveSettings(new AiConnectionSettings { Enabled = false });
            var roleFit = new RoleFitWorkspaceService(_store.Factory(), new AiOrchestratorService(local), local);
            var profiles = new JobProfileService(_store.Factory());
            if (!await db.Competencies.AnyAsync())
            {
                db.Competencies.Add(new Competency
                {
                    Id = Guid.NewGuid(),
                    Code = "leadership",
                    Title = "رهبری",
                    Category = "عمومی",
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }

            var competencyId = await db.Competencies.Select(item => item.Id).FirstAsync();
            var profile = await profiles.CreateJobProfileAsync(new JobProfileRecord
            {
                Code = "JP-DISP",
                Title = "نقش ثبت",
                JobFamily = JobFamilies.Operational,
                CareerTrack = CareerTracks.Specialist,
                Level = 3,
                IsActive = true
            });
            await profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
            {
                new JobProfileCompetencyRecord { CompetencyId = competencyId, RequiredLevel = 3, IsCritical = true }
            });
            var ranking = await roleFit.RankCandidatesAsync(profile.Id, topN: 20, includeAiNarrative: false);
            Assert.Contains(ranking.Candidates, item => item.EmployeeId == employeeId);
        }
        finally
        {
            try { Directory.Delete(aiRoot, recursive: true); } catch (IOException) { }
        }
    }

    private static void AssertCallerOnly(
        NonResponseSummary row,
        Guid employeeId,
        string code,
        string evaluationType,
        Guid? evaluatorId,
        string disposition,
        Guid attemptId)
    {
        Assert.Equal(attemptId, row.AttemptId);
        Assert.Equal(employeeId, row.EmployeeId);
        Assert.Equal(code, row.AssessmentCode);
        Assert.Equal(evaluationType, row.EvaluationType);
        Assert.Equal(evaluatorId, row.EvaluatorEmployeeId);
        Assert.Equal(disposition, row.Disposition);
        Assert.Equal(string.Empty, row.Title);
        Assert.Equal(default, row.RecordedAt);
        Assert.False(row.AssessorIdentityConfidential);
        Assert.Equal(string.Empty, row.AssessorIdentityLabel);
    }

    private static void AssertSameSummary(NonResponseSummary left, NonResponseSummary right)
    {
        Assert.Equal(left.AttemptId, right.AttemptId);
        Assert.Equal(left.EmployeeId, right.EmployeeId);
        Assert.Equal(left.AssessmentCode, right.AssessmentCode);
        Assert.Equal(left.Title, right.Title);
        Assert.Equal(left.Disposition, right.Disposition);
        Assert.Equal(left.DispositionLabel, right.DispositionLabel);
        Assert.Equal(left.RecordedAt, right.RecordedAt);
        Assert.Equal(left.EvaluationType, right.EvaluationType);
        Assert.Equal(left.EvaluatorEmployeeId, right.EvaluatorEmployeeId);
        Assert.Equal(left.AssessorIdentityConfidential, right.AssessorIdentityConfidential);
        Assert.Equal(left.AssessorIdentityLabel, right.AssessorIdentityLabel);
        Assert.Equal(left.EvaluationCycleId, right.EvaluationCycleId);
        Assert.Equal(left.ProjectId, right.ProjectId);
    }

    private static string ProjectUiLabelsSafe() => string.Empty;

    private async Task<PeerSeed> SeedPeerNonResponseAsync()
    {
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, peerId);
        await SeedScaleAssessmentAsync("disp-peer");
        await using var db = _store.Open();
        var saved = await new AssessmentService(db).RecordNonResponseAsync(new NonResponseSave
        {
            EmployeeId = employeeId,
            AssessmentCode = "disp-peer",
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = peerId,
            Disposition = AssessmentResponseDispositions.Declined
        });
        return new PeerSeed(employeeId, peerId, saved.AttemptId);
    }

    private async Task SeedNonResponseRowAsync(
        Guid employeeId,
        Guid assessmentId,
        string disposition,
        DateTime recordedAt,
        int? projectId = null)
    {
        await using var db = _store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = AssessmentResponseDispositions.NonResponseAttemptStatus,
            StartedAt = recordedAt,
            AssessmentVersion = 1,
            AssessmentTitleSnapshot = "مقیاس ثبت",
            AssessmentCategorySnapshot = "مهارتی",
            EvaluationType = EvaluationTypes.Self,
            AttemptNumber = 1,
            ProjectId = projectId,
            ResponseDisposition = disposition
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedMalformedAsync(Guid employeeId, Guid assessmentId, string code, double score)
    {
        await using var db = _store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(1),
            SubmittedAt = DateTime.UtcNow.AddMinutes(1),
            TotalScore = score,
            LevelLabel = "ساختگی",
            AssessmentVersion = 1,
            AssessmentTitleSnapshot = "مقیاس ثبت",
            AssessmentCategorySnapshot = "مهارتی",
            EvaluationType = EvaluationTypes.Self,
            AttemptNumber = 9,
            ResponseDisposition = AssessmentResponseDispositions.Missing
        });
        await db.SaveChangesAsync();
        _ = code;
    }

    private async Task SeedUnknownTypeAsync(Guid employeeId, Guid assessmentId)
        => await SeedStoredTypeAsync(employeeId, assessmentId, "Mystery");

    private async Task SeedStoredTypeAsync(Guid employeeId, Guid assessmentId, string evaluationType)
    {
        await using var db = _store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = AssessmentResponseDispositions.NonResponseAttemptStatus,
            StartedAt = DateTime.UtcNow,
            AssessmentVersion = 1,
            AssessmentTitleSnapshot = "مقیاس ثبت",
            AssessmentCategorySnapshot = "مهارتی",
            EvaluationType = EvaluationTypes.Self,
            AttemptNumber = 1,
            ResponseDisposition = AssessmentResponseDispositions.Missing
        });
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON;");
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE AssessmentAttempt SET EvaluationType = {0} WHERE EmployeeId = {1}",
            evaluationType,
            employeeId);
        await db.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF;");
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
            (2100000000 + n).ToString("0000000000"),
            "disp-" + n + "@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await EnsureOrgLookupsAsync();
        await using var db = _store.Open();
        var existing = await db.EmployeeSupplements.FirstOrDefaultAsync(item => item.EmployeeId == employeeId);
        if (existing == null)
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
                PersonnelCode = "M-" + (++_seq).ToString("D5"),
                DirectManagerEmployeeId = managerId
            });
        }
        else
        {
            existing.DirectManagerEmployeeId = managerId;
        }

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
            var existing = await db.EmployeeSupplements.FirstOrDefaultAsync(item => item.EmployeeId == employeeId);
            if (existing == null)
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
            else
            {
                existing.DepartmentId = department.DepartmentId;
            }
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

    private async Task<Guid> SeedScaleAssessmentAsync(
        string code,
        int? maxAttempts = null,
        int? cooldownDays = null,
        string axis = EvaluationAxes.General)
    {
        await using var db = _store.Open();
        var assessment = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس ثبت",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            EvaluationAxis = axis,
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
        assessment.EvaluationAxis = axis;
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.AssessmentId;
    }

    private static NonResponseSave NonResponse(Guid employeeId, string code, string disposition) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        EvaluationType = EvaluationTypes.Self,
        Disposition = disposition
    };

    private static AttemptSave ScaleAttempt(Guid employeeId, string code, double value) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        SubmittedAt = DateTime.UtcNow,
        EvaluationType = EvaluationTypes.Self,
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = value } }
    };

    private async Task SeedInsufficientAggregatesAsync(Guid cycleId)
    {
        await using var db = _store.Open();
        var snapshotId = await db.EvaluationCycleSnapshots.AsNoTracking()
            .Where(item => item.EvaluationCycleId == cycleId)
            .Select(item => item.Id)
            .SingleAsync();
        var employeeIds = await db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
            .Where(item => item.CycleSnapshotId == snapshotId)
            .Select(item => item.EmployeeId)
            .ToListAsync();
        var policyId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        db.AggregationPolicies.Add(new AggregationPolicy
        {
            Id = policyId,
            Code = "POL-HID-" + cycleId.ToString("N")[..8],
            Title = "سیاست بستن",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.AggregationPolicyVersions.Add(new AggregationPolicyVersion
        {
            Id = versionId,
            PolicyId = policyId,
            VersionNumber = 1,
            MissingSourcePolicy = AggregationMissingSourcePolicies.Skip,
            LateResponsePolicy = AggregationLateResponsePolicies.Reject,
            IsImmutable = true,
            PublishedAt = DateTime.UtcNow
        });
        foreach (var employeeId in employeeIds)
        {
            db.EvaluationAggregates.Add(new EvaluationAggregate
            {
                Id = Guid.NewGuid(),
                EmployeeId = employeeId,
                EvaluationCycleId = cycleId,
                PolicyVersionId = versionId,
                Score = null,
                ResultDecision = EvaluationAggregateResultDecisions.InsufficientData,
                Status = EvaluationAggregateStatuses.Draft,
                ComputedAt = DateTime.UtcNow,
                ComputedBy = "test"
            });
        }

        await db.SaveChangesAsync();
    }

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
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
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

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed record PeerSeed(Guid EmployeeId, Guid PeerId, Guid AttemptId);

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
        {
            Entries.Add(entry);
            return Task.FromResult(true);
        }

        public void Dispose() { }
    }
}
