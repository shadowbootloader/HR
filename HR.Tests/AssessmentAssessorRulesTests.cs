using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Logging;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// S05 eligibility on save and S06 peer-assessor confidentiality on read.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentAssessorRulesTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentExecutionService _execution = null!;
    private GovernanceAndIdpService _governance = null!;
    private CareerDevelopmentWorkspaceService _career = null!;
    private ProjectService _projects = null!;
    private EvaluationCycleService _cycles = null!;
    private AssessmentEvidenceService _evidence = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _execution = new AssessmentExecutionService(_store.Factory());
        _governance = new GovernanceAndIdpService(_store.Factory());
        _career = new CareerDevelopmentWorkspaceService(_store.Factory());
        _projects = new ProjectService(_store.Factory());
        _cycles = new EvaluationCycleService(_store.Factory());
        _evidence = new AssessmentEvidenceService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task Employee_OwnPeerResult_HidesAssessorIdAndName()
    {
        var seeded = await SeedPeerResultAsync();
        SignIn(AppRoles.Employee, seeded.EmployeeId);

        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        var attempt = Assert.Single(snapshot.Attempts);
        Assert.Null(attempt.EvaluatorEmployeeId);
        Assert.Null(attempt.EvaluatorEmployee);
        Assert.True(attempt.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, attempt.AssessorIdentityLabel);
        Assert.DoesNotContain("ثبت نشده", attempt.AssessorIdentityLabel);

        var assignment = Assert.Single(snapshot.Assignments);
        Assert.Null(assignment.EvaluatorEmployeeId);
        Assert.True(assignment.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, assignment.AssessorIdentityLabel);

        var appeals = await _governance.ListAppealsAsync();
        var appeal = Assert.Single(appeals);
        Assert.Null(appeal.OriginalScorerEmployeeId);
        Assert.True(appeal.AssessorIdentityConfidential);
        Assert.True(appeal.OriginalScorerRecorded);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, appeal.AssessorIdentityLabel);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, appeal.ScorerStatusLabel);
        Assert.NotEqual(GovernanceAndIdpService.UnknownOriginalScorerLabel, appeal.ScorerStatusLabel);
    }

    [Fact]
    public async Task Employee_WithCareerDevelopmentWrite_StillHidesOwnPeerAssessor()
    {
        var seeded = await SeedPeerResultAsync();
        SignIn(AppRoles.DepartmentManager, seeded.EmployeeId);
        Assert.True(PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite));
        Assert.True(AuthSession.Current!.CanManagePeople);
        Assert.False(AppRoles.CanManagePeople(AuthSession.Current.Roles));

        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        Assert.Null(Assert.Single(snapshot.Attempts).EvaluatorEmployeeId);
        Assert.True(Assert.Single(snapshot.Attempts).AssessorIdentityConfidential);

        var appeal = Assert.Single(await _governance.ListAppealsAsync(seeded.EmployeeId));
        Assert.Null(appeal.OriginalScorerEmployeeId);
        Assert.True(appeal.AssessorIdentityConfidential);
    }

    [Fact]
    public async Task Hr_ViewingSomeoneElse_SeesPeerAssessor()
    {
        var seeded = await SeedPeerResultAsync();
        SignIn(AppRoles.Hr);

        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        var attempt = Assert.Single(snapshot.Attempts);
        Assert.Equal(seeded.PeerId, attempt.EvaluatorEmployeeId);
        Assert.False(attempt.AssessorIdentityConfidential);

        var appeal = Assert.Single(await _governance.ListAppealsAsync(seeded.EmployeeId));
        Assert.Equal(seeded.PeerId, appeal.OriginalScorerEmployeeId);
        Assert.False(appeal.AssessorIdentityConfidential);
    }

    [Fact]
    public async Task Viewer_WithoutHrRole_HidesPeerAssessor()
    {
        var seeded = await SeedPeerResultAsync();
        SignIn(AppRoles.Viewer);

        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        Assert.Null(Assert.Single(snapshot.Attempts).EvaluatorEmployeeId);
        Assert.True(Assert.Single(snapshot.Attempts).AssessorIdentityConfidential);
        Assert.Equal(
            AssessmentAssessorRules.ConfidentialAssessorLabel,
            Assert.Single(snapshot.Attempts).AssessorIdentityLabel);
    }

    [Fact]
    public async Task DepartmentManager_ViewingSomeoneElse_HidesPeerAssessor()
    {
        var seeded = await SeedPeerResultAsync();
        var managerId = await SeedEmployeeAsync();
        SignIn(AppRoles.DepartmentManager, managerId);
        Assert.True(PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite));
        Assert.False(AppRoles.CanManagePeople(AuthSession.Current!.Roles));

        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        var attempt = Assert.Single(snapshot.Attempts);
        Assert.Null(attempt.EvaluatorEmployeeId);
        Assert.True(attempt.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, attempt.AssessorIdentityLabel);
    }

    [Fact]
    public async Task Peer_SeesOwnAssignmentAndResult()
    {
        var seeded = await SeedPeerResultAsync();
        SignIn(AppRoles.Employee, seeded.PeerId);

        var snapshot = await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        Assert.Equal(seeded.PeerId, Assert.Single(snapshot.Attempts).EvaluatorEmployeeId);
        Assert.Equal(seeded.PeerId, Assert.Single(snapshot.Assignments).EvaluatorEmployeeId);
        Assert.False(Assert.Single(snapshot.Attempts).AssessorIdentityConfidential);
    }

    [Fact]
    public async Task ManagerResult_KeepsAssessorVisibleToTheEmployee()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("mgr-visible");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);
        var attemptId = await SeedStoredAttemptAsync(
            employeeId, "mgr-visible", EvaluationTypes.Manager, managerId, project.Id);
        await SeedStoredAssignmentAsync(employeeId, "mgr-visible", EvaluationTypes.Manager, managerId, project.Id);

        SignIn(AppRoles.Employee, employeeId);
        var snapshot = await _execution.GetProjectAssessmentsAsync(project.Id);
        var attempt = Assert.Single(snapshot.Attempts, item => item.AttemptId == attemptId);
        Assert.Equal(managerId, attempt.EvaluatorEmployeeId);
        Assert.False(attempt.AssessorIdentityConfidential);
        Assert.Equal(managerId, Assert.Single(snapshot.Assignments).EvaluatorEmployeeId);
    }

    [Fact]
    public async Task MaskedPeerRead_DoesNotChangeStoredEvaluator()
    {
        var seeded = await SeedPeerResultAsync();
        SignIn(AppRoles.Employee, seeded.EmployeeId);
        await _execution.GetProjectAssessmentsAsync(seeded.ProjectId);
        await _governance.ListAppealsAsync();

        await using var fresh = _store.Open();
        var storedAttempt = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == seeded.AttemptId);
        var storedAssignment = await fresh.AssessmentAssignments.SingleAsync(item => item.AssignmentId == seeded.AssignmentId);
        Assert.Equal(seeded.PeerId, storedAttempt.EvaluatorEmployeeId);
        Assert.Equal(seeded.PeerId, storedAssignment.EvaluatorEmployeeId);
        Assert.False(storedAttempt.AssessorIdentityConfidential);
    }

    [Fact]
    public async Task AppealReviewerDecisions_StayUnchanged_WhenPeerScorerIsHiddenFromAppellant()
    {
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        var reviewerId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("peer-reviewer", reviewerId);
        var attemptId = await SeedStoredAttemptAsync(employeeId, await SeedBareAssessmentAsync(), EvaluationTypes.Peer, peerId, null);
        SignIn(AppRoles.Hr);
        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض همتا"
        });
        Assert.Equal(peerId, appeal.OriginalScorerEmployeeId);

        SignIn(AppRoles.Employee, employeeId);
        var own = Assert.Single(await _governance.ListAppealsAsync());
        Assert.Null(own.OriginalScorerEmployeeId);
        Assert.True(own.AssessorIdentityConfidential);

        SignIn(AppRoles.DepartmentManager, employeeId);
        var listed = await _career.LoadAppealsAsync();
        var row = Assert.Single(listed.Appeals);
        Assert.True(row.AssessorIdentityConfidential);
        Assert.False(row.CanAssignReviewer);
        Assert.Equal(GovernanceAndIdpService.AppellantCannotReviewAppealMessage, row.ReviewBlockedReason);
        Assert.DoesNotContain(peerId.ToString(), row.ReviewBlockedReason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(peerId.ToString("N"), row.ScorerStatusLabel, StringComparison.OrdinalIgnoreCase);

        SignIn(AppRoles.Hr, peerId);
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.AssignReviewerAsync(appeal.Id, reviewerId));
        Assert.Equal(GovernanceAndIdpService.OriginalScorerCannotReviewAppealMessage, blocked.Message);

        SignIn(AppRoles.Hr, reviewerId);
        var assigned = await _governance.AssignReviewerAsync(appeal.Id, reviewerId);
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "بازبین مستقل"
        });
        Assert.Equal(AppealStatuses.Upheld, resolved.Status);
    }

    [Fact]
    public async Task Case1_LinkedHr_Manager_NotTheManager_SavesWithoutAssessor_AndNotice()
    {
        var employeeId = await SeedEmployeeAsync();
        var hrId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("s05-c1");
        SignIn(AppRoles.Hr, hrId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var decision = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Manager);
        Assert.Null(decision.EvaluatorEmployeeId);
        Assert.Equal(AssessmentAssessorRules.IneligibleHrNotice, decision.Notice);

        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "s05-c1", 6, EvaluationTypes.Manager, decision.EvaluatorEmployeeId));
        var stored = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Null(stored.EvaluatorEmployeeId);

        var named = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "s05-c1", 7, EvaluationTypes.Manager, hrId)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, named.Message);
    }

    [Fact]
    public async Task Case2_LinkedHr_Peer_NoSharedDepartmentOrProject_SavesWithoutAssessor_AndNotice()
    {
        var employeeId = await SeedEmployeeAsync();
        var hrId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-c2");
        SignIn(AppRoles.Hr, hrId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var decision = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Peer);
        Assert.Null(decision.EvaluatorEmployeeId);
        Assert.Equal(AssessmentAssessorRules.IneligibleHrNotice, decision.Notice);

        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "s05-c2", 6, EvaluationTypes.Peer, decision.EvaluatorEmployeeId));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).EvaluatorEmployeeId);

        var named = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "s05-c2", 7, EvaluationTypes.Peer, hrId)));
        Assert.Equal(AssessmentAssessorRules.PeerAssessorInvalidMessage, named.Message);
    }

    [Fact]
    public async Task Case3_ManagerResolution_DepartmentParentHeadAndDirectManager()
    {
        var hrId = await SeedEmployeeAsync();
        SignIn(AppRoles.Hr, hrId);
        await SeedScaleAssessmentAsync("s05-c3");

        var deptManager = await SeedEmployeeAsync();
        var parentManager = await SeedEmployeeAsync();
        var employee = await SeedEmployeeAsync();
        var parentId = await SeedDepartmentAsync("والد", parentManager, null);
        var childId = await SeedDepartmentAsync("فرزند", deptManager, parentId);
        await PlaceInDepartmentAsync(employee, childId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var acceptedDept = await service.SaveAttemptAsync(ScaleAttempt(
            employee, "s05-c3", 5, EvaluationTypes.Manager, deptManager));
        Assert.Equal(deptManager, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == acceptedDept)).EvaluatorEmployeeId);

        var noDeptManagerEmployee = await SeedEmployeeAsync();
        var parentOnly = await SeedDepartmentAsync("بدون‌مدیر", null, parentId);
        await PlaceInDepartmentAsync(noDeptManagerEmployee, parentOnly);
        var acceptedParent = await service.SaveAttemptAsync(ScaleAttempt(
            noDeptManagerEmployee, "s05-c3", 5, EvaluationTypes.Manager, parentManager));
        Assert.Equal(parentManager, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == acceptedParent)).EvaluatorEmployeeId);

        await PlaceInDepartmentAsync(deptManager, childId);
        var headAttempt = await service.SaveAttemptAsync(ScaleAttempt(
            deptManager, "s05-c3", 6, EvaluationTypes.Manager, parentManager));
        Assert.Equal(parentManager, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == headAttempt)).EvaluatorEmployeeId);

        var withDirect = await SeedEmployeeAsync();
        var direct = await SeedEmployeeAsync();
        await PlaceInDepartmentAsync(withDirect, childId);
        await SetDirectManagerAsync(withDirect, direct);
        var refusedDept = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(withDirect, "s05-c3", 6, EvaluationTypes.Manager, deptManager)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, refusedDept.Message);
        var acceptedDirect = await service.SaveAttemptAsync(ScaleAttempt(
            withDirect, "s05-c3", 6, EvaluationTypes.Manager, direct));
        Assert.Equal(direct, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == acceptedDirect)).EvaluatorEmployeeId);

        var orphan = await SeedEmployeeAsync();
        var hrEmpty = await service.SaveAttemptAsync(ScaleAttempt(
            orphan, "s05-c3", 4, EvaluationTypes.Manager, evaluatorId: null));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == hrEmpty)).EvaluatorEmployeeId);
    }

    [Fact]
    public async Task Case4_HrOwnTechnicalExam_SavesWithoutAssessor()
    {
        var hrId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-c4");
        SignIn(AppRoles.Hr, hrId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var decision = await service.PrepareRecordingAssessorAsync(hrId, EvaluationTypes.TechnicalExam);
        Assert.Null(decision.EvaluatorEmployeeId);
        Assert.Null(decision.Notice);

        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(
            hrId, "s05-c4", 8, EvaluationTypes.TechnicalExam, hrId));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).EvaluatorEmployeeId);
    }

    [Fact]
    public async Task OwnSelfResult_SavesTheEmployeesId_AndHrSelfForSomeoneElseSavesNone()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-own");
        SignIn(AppRoles.Hr, employeeId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var own = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Self);
        Assert.Equal(employeeId, own.EvaluatorEmployeeId);
        var ownId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "self-own", 6, EvaluationTypes.Self, evaluatorId: null));
        Assert.Equal(employeeId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == ownId)).EvaluatorEmployeeId);

        var otherId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-other");
        SignIn(AppRoles.Hr, employeeId);
        var other = await service.PrepareRecordingAssessorAsync(otherId, EvaluationTypes.Self);
        Assert.Null(other.EvaluatorEmployeeId);
        var otherAttempt = await service.SaveAttemptAsync(ScaleAttempt(
            otherId, "self-other", 6, EvaluationTypes.Self, otherId));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == otherAttempt)).EvaluatorEmployeeId);
    }

    [Fact]
    public async Task OwnSelfSliders_SaveTheEmployeesId_AndHrEntrySavesNone()
    {
        var employeeId = await SeedEmployeeAsync();
        await _store.BootstrapCatalogAsync();
        SignIn(AppRoles.Hr, employeeId);
        await using (var db = _store.Open())
            await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SelfScores(80));

        await using (var fresh = _store.Open())
        {
            var stored = await fresh.AssessmentAttempts.SingleAsync();
            Assert.Equal(employeeId, stored.EvaluatorEmployeeId);
            Assert.Equal(EvaluationTypes.Self, stored.EvaluationType);
        }

        var otherId = await SeedEmployeeAsync();
        SignIn(AppRoles.Hr);
        await using (var db = _store.Open())
            await new AssessmentService(db).RecordSelfAssessmentAsync(otherId, SelfScores(70));

        await using var check = _store.Open();
        var hrEntered = await check.AssessmentAttempts.SingleAsync(item => item.EmployeeId == otherId);
        Assert.Null(hrEntered.EvaluatorEmployeeId);
    }

    [Fact]
    public async Task SelfRows_NullAssessorAndOwnId_ShareLimitCooldownDuplicateFinalizedAndNumbering()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-share", maxAttempts: 1, cooldownDays: 7);
        var cycle = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "SELF-SHARE",
            Title = "چرخه خود",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });

        var oldNull = await SeedStoredSelfAttemptAsync(employeeId, "self-share", evaluatorId: null, cycleId: null, startedAt: DateTime.UtcNow.AddHours(-1));
        SignIn(AppRoles.Hr, employeeId);
        await using var db = _store.Open();
        var service = new AssessmentService(db);

        var maxed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "self-share", 6, EvaluationTypes.Self, null)));
        Assert.Equal(AssessmentAttemptPersistence.MaxAttemptsReachedMessage, maxed.Message);

        var assessment = await db.Assessments.SingleAsync(item => item.Code == "self-share");
        assessment.MaxAttempts = 3;
        await db.SaveChangesAsync();
        var cooled = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "self-share", 6, EvaluationTypes.Self, null)));
        Assert.Equal(AssessmentAttemptPersistence.RetakeCooldownMessage, cooled.Message);

        assessment.RetakeCooldownDays = 0;
        await db.SaveChangesAsync();
        var startedAt = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc);
        await SeedStoredSelfAttemptAsync(employeeId, "self-share", evaluatorId: null, cycleId: null, startedAt: startedAt);
        var duplicateSave = ScaleAttempt(employeeId, "self-share", 7, EvaluationTypes.Self, null);
        duplicateSave.StartedAt = startedAt;
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(duplicateSave));
        Assert.Equal(AssessmentAttemptPersistence.DuplicateAttemptMessage, duplicate.Message);

        var numbered = await service.SaveAttemptAsync(ScaleAttempt(employeeId, "self-share", 8, EvaluationTypes.Self, null));
        var numberedRow = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == numbered);
        Assert.Equal(employeeId, numberedRow.EvaluatorEmployeeId);
        Assert.Equal(3, numberedRow.AttemptNumber);

        var cycleAttempt = await SeedStoredSelfAttemptAsync(
            employeeId, "self-share", evaluatorId: employeeId, cycleId: cycle.Id, startedAt: DateTime.UtcNow.AddDays(-1));
        db.AssessmentAppeals.Add(new AssessmentAppeal
        {
            EmployeeId = employeeId,
            AttemptId = cycleAttempt,
            Reason = "نهایی",
            Status = AppealStatuses.Upheld,
            SubmittedAt = DateTime.UtcNow,
            ResolvedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        SignIn(AppRoles.Hr);
        var finalized = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(new AttemptSave
            {
                EmployeeId = employeeId,
                AssessmentCode = "self-share",
                SubmittedAt = DateTime.UtcNow,
                EvaluationType = EvaluationTypes.Self,
                EvaluationCycleId = cycle.Id,
                EvaluatorEmployeeId = null,
                Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = 5 } }
            }));
        Assert.Equal(AssessmentAttemptPersistence.FinalizedResultMessage, finalized.Message);

        await using var fresh = _store.Open();
        var unchanged = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == oldNull);
        Assert.Null(unchanged.EvaluatorEmployeeId);
        Assert.Equal(1, unchanged.AttemptNumber);
    }

    [Fact]
    public async Task SelfRows_OwnIdThenNullAssessor_StillShareTheSameLimits()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-reverse", maxAttempts: 1, cooldownDays: 7);
        await SeedStoredSelfAttemptAsync(employeeId, "self-reverse", evaluatorId: employeeId, cycleId: null, startedAt: DateTime.UtcNow.AddHours(-1));

        SignIn(AppRoles.Hr);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var maxed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "self-reverse", 6, EvaluationTypes.Self, null)));
        Assert.Equal(AssessmentAttemptPersistence.MaxAttemptsReachedMessage, maxed.Message);

        var assessment = await db.Assessments.SingleAsync(item => item.Code == "self-reverse");
        assessment.MaxAttempts = 3;
        await db.SaveChangesAsync();
        var cooled = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "self-reverse", 6, EvaluationTypes.Self, null)));
        Assert.Equal(AssessmentAttemptPersistence.RetakeCooldownMessage, cooled.Message);

        assessment.RetakeCooldownDays = 0;
        await db.SaveChangesAsync();
        var startedAt = new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc);
        await SeedStoredSelfAttemptAsync(employeeId, "self-reverse", evaluatorId: employeeId, cycleId: null, startedAt: startedAt);
        var again = ScaleAttempt(employeeId, "self-reverse", 7, EvaluationTypes.Self, null);
        again.StartedAt = startedAt;
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(again));
        Assert.Equal(AssessmentAttemptPersistence.DuplicateAttemptMessage, duplicate.Message);

        var next = await service.SaveAttemptAsync(ScaleAttempt(employeeId, "self-reverse", 8, EvaluationTypes.Self, null));
        var row = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == next);
        Assert.Null(row.EvaluatorEmployeeId);
        Assert.Equal(3, row.AttemptNumber);
    }

    [Fact]
    public async Task OpenSelfAssignment_WithNullOrOwnId_ClosesForEitherSelfAttempt()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-assign-null");
        await SeedScaleAssessmentAsync("self-assign-id");
        SignIn(AppRoles.Hr);
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            await service.AssignAsync(employeeId, "self-assign-null", DateTime.Today.AddDays(2));
            await service.AssignAsync(employeeId, "self-assign-id", DateTime.Today.AddDays(2));
            var withId = await db.AssessmentAssignments.SingleAsync(item => item.Assessment.Code == "self-assign-id");
            withId.EvaluatorEmployeeId = employeeId;
            await db.SaveChangesAsync();
        }

        SignIn(AppRoles.Hr, employeeId);
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            var first = await service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "self-assign-null", 6, EvaluationTypes.Self, null));
            var second = await service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "self-assign-id", 6, EvaluationTypes.Self, null));
            Assert.Equal(employeeId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == first)).EvaluatorEmployeeId);
            Assert.Equal(employeeId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == second)).EvaluatorEmployeeId);
        }

        await using var fresh = _store.Open();
        var closed = await fresh.AssessmentAssignments.OrderBy(item => item.Assessment.Code).ToListAsync();
        Assert.All(closed, item => Assert.Equal(AssignmentStatuses.Submitted, item.Status));
        Assert.All(closed, item => Assert.NotNull(item.CompletedAttemptId));
    }

    [Fact]
    public async Task EvidenceAndAppealIndependence_AreTheSameForBothSelfRowKinds()
    {
        var employeeId = await SeedEmployeeAsync();
        var reviewerId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("self-ind-reviewer", reviewerId);
        await SeedAppealAccountAsync("self-ind-employee", employeeId);
        var nullAttempt = await SeedStoredSelfAttemptAsync(
            employeeId, await SeedBareAssessmentAsync(), evaluatorId: null, cycleId: null, startedAt: DateTime.UtcNow);
        var idAttempt = await SeedStoredSelfAttemptAsync(
            employeeId, await SeedBareAssessmentAsync(), evaluatorId: employeeId, cycleId: null, startedAt: DateTime.UtcNow);

        SignIn(AppRoles.Hr, employeeId);
        var evidenceNull = await _evidence.RecordEvidenceAsync(
            employeeId, EvidenceTypes.Document, "مدرک خود بدون ارزیاب", attemptId: nullAttempt);
        var evidenceId = await _evidence.RecordEvidenceAsync(
            employeeId, EvidenceTypes.Document, "مدرک خود با شناسه", attemptId: idAttempt);
        var blockedNull = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _evidence.VerifyEvidenceAsync(evidenceNull.Id, EvidenceVerificationStatuses.Verified));
        var blockedId = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _evidence.VerifyEvidenceAsync(evidenceId.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, blockedNull.Message);
        Assert.Equal(blockedNull.Message, blockedId.Message);

        SignIn(AppRoles.Hr, reviewerId);
        var verifiedNull = await _evidence.VerifyEvidenceAsync(evidenceNull.Id, EvidenceVerificationStatuses.Verified);
        var verifiedId = await _evidence.VerifyEvidenceAsync(evidenceId.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(EvidenceVerificationStatuses.Verified, verifiedNull.VerificationStatus);
        Assert.Equal(EvidenceVerificationStatuses.Verified, verifiedId.VerificationStatus);

        SignIn(AppRoles.Hr);
        var appealNull = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = nullAttempt,
            Reason = "خود بدون ارزیاب"
        });
        var appealId = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = idAttempt,
            Reason = "خود با شناسه"
        });
        Assert.Equal(employeeId, appealNull.OriginalScorerEmployeeId);
        Assert.Equal(employeeId, appealId.OriginalScorerEmployeeId);
        Assert.True(appealNull.OriginalScorerRecorded);
        Assert.True(appealId.OriginalScorerRecorded);

        SignIn(AppRoles.Hr, employeeId);
        var assignNull = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _governance.AssignReviewerAsync(appealNull.Id, reviewerId));
        var assignId = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _governance.AssignReviewerAsync(appealId.Id, reviewerId));
        Assert.Equal(GovernanceAndIdpService.ScorerAndAppellantCannotReviewAppealMessage, assignNull.Message);
        Assert.Equal(assignNull.Message, assignId.Message);

        SignIn(AppRoles.Hr, reviewerId);
        Assert.Equal(AppealStatuses.UnderReview, (await _governance.AssignReviewerAsync(appealNull.Id, reviewerId)).Status);
        Assert.Equal(AppealStatuses.UnderReview, (await _governance.AssignReviewerAsync(appealId.Id, reviewerId)).Status);
        Assert.Equal(AppealStatuses.Upheld, (await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appealNull.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "بازبین خود بدون ارزیاب"
        })).Status);
        Assert.Equal(AppealStatuses.Upheld, (await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appealId.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "بازبین خود با شناسه"
        })).Status);
    }

    [Fact]
    public async Task NonHr_CannotBypassStrictRule_ByNamingTheRealManager()
    {
        var employeeId = await SeedEmployeeAsync();
        var realManagerId = await SeedEmployeeAsync();
        var otherManagerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, realManagerId);
        await SeedScaleAssessmentAsync("s05-name-self");
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        await using var db = _store.Open();
        var service = new AssessmentService(db);

        SignIn(AppRoles.DepartmentManager);
        await AssertRefusedNamingRealManagerAsync(service, employeeId, realManagerId, AssessmentAssessorRules.UnlinkedAccountMessage);

        SignIn(AppRoles.DepartmentManager, otherManagerId);
        await AssertRefusedNamingRealManagerAsync(service, employeeId, realManagerId, AssessmentAssessorRules.MustNameSelfAssessorMessage);

        Assert.True(audit.Entries.Count(item => item.Operation == "EnsureRecordingAllowed" && item.Outcome == "failure") >= 2);
        Assert.True(audit.Entries.Count(item => item.Operation == "SaveAttempt" && item.Outcome == "failure") >= 2);
        Assert.True(audit.Entries.Count(item => item.Operation == "SubmitAttemptWithContext" && item.Outcome == "failure") >= 2);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());

        SignIn(AppRoles.Hr);
        var saved = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "s05-name-self", 6, EvaluationTypes.Manager, realManagerId));
        Assert.Equal(realManagerId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == saved)).EvaluatorEmployeeId);
    }

    [Fact]
    public async Task Self_NamingSomeoneElse_IsRefused_AndNamingTheEmployeeForAnotherPersonSavesNone()
    {
        var employeeId = await SeedEmployeeAsync();
        var otherId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-self-name");
        SignIn(AppRoles.Hr);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "s05-self-name", 5, EvaluationTypes.Self, otherId)));
        Assert.Equal(AssessmentAssessorRules.SelfAssessorInvalidMessage, refused.Message);

        var saved = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "s05-self-name", 6, EvaluationTypes.Self, employeeId));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == saved)).EvaluatorEmployeeId);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Theory]
    [InlineData(EvaluationTypes.Manager)]
    [InlineData(EvaluationTypes.Peer)]
    [InlineData(EvaluationTypes.ThreeSixty)]
    public async Task HrSelfResult_IsRefused_WhenAnotherHrCanRecord(string evaluationType)
    {
        var employeeId = await SeedEmployeeAsync();
        var otherHr = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-result-" + evaluationType);
        await SeedAccountAsync("other-hr-" + evaluationType, AppRoles.Hr, otherHr, isActive: true);
        SignIn(AppRoles.Hr, employeeId);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var before = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.EnsureRecordingAllowedAsync(employeeId, "self-result-" + evaluationType, null, evaluationType, null));
        Assert.Equal(AssessmentAssessorRules.SelfResultDeniedMessage, before.Message);

        var prepare = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PrepareRecordingAssessorAsync(employeeId, evaluationType));
        Assert.Equal(AssessmentAssessorRules.SelfResultDeniedMessage, prepare.Message);

        var save = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "self-result-" + evaluationType, 5, evaluationType, null)));
        Assert.Equal(AssessmentAssessorRules.SelfResultDeniedMessage, save.Message);

        var submit = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                EvaluationType = evaluationType,
                Attempt = ScaleAttempt(employeeId, "self-result-" + evaluationType, 5, evaluationType, null)
            }));
        Assert.Equal(AssessmentAssessorRules.SelfResultDeniedMessage, submit.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
        Assert.DoesNotContain(audit.Entries, item => item.Operation is "SelfRecord" or "SelfEnteredForAnother");
    }

    [Fact]
    public async Task HrSelfResult_IsAllowedWithNotice_WhenNobodyElseCanRecord()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-result-alone");
        await SeedAccountAsync("disabled-hr", AppRoles.Hr, await SeedEmployeeAsync(), isActive: false);
        await SeedAccountAsync("same-employee-hr", AppRoles.Hr, employeeId, isActive: true);
        await SeedAccountAsync("unlinked-dm", AppRoles.DepartmentManager, employeeId: null, isActive: true);
        var ineligible = await SeedEmployeeAsync();
        await SeedAccountAsync("ineligible-dm", AppRoles.DepartmentManager, ineligible, isActive: true);
        SignIn(AppRoles.Hr, employeeId);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var decision = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Manager);
        Assert.Null(decision.EvaluatorEmployeeId);
        Assert.Equal(AssessmentAssessorRules.SelfResultNotice, decision.Notice);

        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "self-result-alone", 6, EvaluationTypes.Manager, null));
        var stored = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Null(stored.EvaluatorEmployeeId);

        var entries = audit.Entries.Where(item => item.Operation == "SelfRecord" && item.Outcome == "success").ToList();
        var entry = Assert.Single(entries);
        Assert.Equal(attemptId.ToString(), entry.EntityId);
        Assert.Equal(employeeId.ToString(), entry.Context!["employeeId"]);
        Assert.Equal(attemptId.ToString(), entry.Context["attemptId"]);
        Assert.Equal(EvaluationTypes.Manager, entry.Context["evaluationType"]);
        Assert.Equal(AuthSession.Current!.Username, entry.ActorUser);
        Assert.False(entry.Context.ContainsKey("evaluatorEmployeeId"));
        Assert.False(entry.Context.ContainsKey("assessorEmployeeId"));
    }

    [Fact]
    public async Task EligibleLinkedManager_CountsAsAnotherRecorder()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("self-result-manager");
        await SeedAccountAsync("eligible-manager", AppRoles.DepartmentManager, managerId, isActive: true);
        SignIn(AppRoles.Hr, employeeId);

        await using var db = _store.Open();
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "self-result-manager", 5, EvaluationTypes.Manager, null)));
        Assert.Equal(AssessmentAssessorRules.SelfResultDeniedMessage, refused.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task DepartmentManager_SelfForAnotherPerson_WritesOneAuditEntry_AndRefusalWritesNone()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("self-for-other");
        SignIn(AppRoles.DepartmentManager, managerId);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "self-for-other", 6, EvaluationTypes.Self, null));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).EvaluatorEmployeeId);

        var entry = Assert.Single(audit.Entries, item => item.Operation == "SelfEnteredForAnother");
        Assert.Equal("success", entry.Outcome);
        Assert.Equal(AuthSession.Current!.Username, entry.ActorUser);
        Assert.Equal(employeeId.ToString(), entry.Context!["employeeId"]);
        Assert.Equal(attemptId.ToString(), entry.Context["attemptId"]);
        Assert.Equal(EvaluationTypes.Self, entry.Context["evaluationType"]);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "self-for-other", 6, EvaluationTypes.Self, managerId)));
        Assert.Equal(AssessmentAssessorRules.SelfAssessorInvalidMessage, refused.Message);
        Assert.Equal(1, audit.Entries.Count(item => item.Operation == "SelfEnteredForAnother"));
    }

    [Fact]
    public async Task RecordSelfAssessment_ForAnotherPerson_WritesOneEntry_AndUnchangedScoresWriteNone()
    {
        var employeeId = await SeedEmployeeAsync();
        await _store.BootstrapCatalogAsync();
        SignIn(AppRoles.DepartmentManager, await SeedEmployeeAsync());
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        await using (var db = _store.Open())
            await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SelfScores(80));

        Assert.Single(audit.Entries, item => item.Operation == "SelfEnteredForAnother" && item.Outcome == "success");

        await using (var db = _store.Open())
            await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SelfScores(80));

        Assert.Single(audit.Entries, item => item.Operation == "SelfEnteredForAnother");
        await using var fresh = _store.Open();
        Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync(item => item.EmployeeId == employeeId));
    }

    [Fact]
    public async Task RecordSelfAssessment_ByHrForAnotherPerson_WritesOneEntry()
    {
        var employeeId = await SeedEmployeeAsync();
        await _store.BootstrapCatalogAsync();
        SignIn(AppRoles.Hr);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        await using (var db = _store.Open())
            await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SelfScores(75));

        var entry = Assert.Single(audit.Entries, item => item.Operation == "SelfEnteredForAnother");
        Assert.Equal(employeeId.ToString(), entry.Context!["employeeId"]);
        Assert.Equal(EvaluationTypes.Self, entry.Context["evaluationType"]);
    }

    [Fact]
    public async Task ThrowingAuditLogger_DoesNotFailSelfAssessmentOrAttemptSave()
    {
        var employeeId = await SeedEmployeeAsync();
        await _store.BootstrapCatalogAsync();
        await SeedScaleAssessmentAsync("audit-throw");
        SignIn(AppRoles.Hr);
        EncryptedAudit.Current = new ThrowingAuditLogger();

        await using (var db = _store.Open())
        {
            await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SelfScores(70));
            var attemptId = await new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "audit-throw", 6, EvaluationTypes.Self, null));
            Assert.NotEqual(Guid.Empty, attemptId);
        }

        await using var fresh = _store.Open();
        Assert.Equal(2, await fresh.AssessmentAttempts.CountAsync(item => item.EmployeeId == employeeId));
    }

    [Fact]
    public async Task PeerAppeal_HidesAssessor_AndKeepsAuditWarning()
    {
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await SeedAccountAsync("peer-sole", AppRoles.Hr, peerId, isActive: true);
        var code = await SeedBareAssessmentAsync();
        var attemptId = await SeedStoredAttemptAsync(employeeId, code, EvaluationTypes.Peer, peerId, null);
        SignIn(AppRoles.Hr);
        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض همتا"
        });

        EncryptedAudit.Current = null;
        SignIn(AppRoles.Hr, peerId);
        var assigned = await _governance.AssignReviewerAsync(appeal.Id, peerId, note: "یادداشت ارجاع");
        Assert.Equal(GovernanceAndIdpService.AppealSelfReviewAssignAuditWarning, assigned.AuditWarning);
        Assert.Equal(peerId, assigned.OriginalScorerEmployeeId);
        Assert.False(assigned.AssessorIdentityConfidential);

        SignIn(AppRoles.Employee, employeeId);
        var visible = Assert.Single(await _governance.ListAppealsAsync());
        Assert.Null(visible.OriginalScorerEmployeeId);
        Assert.True(visible.AssessorIdentityConfidential);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, visible.AssessorIdentityLabel);

        SignIn(AppRoles.Hr, peerId);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "یادداشت تصمیم"
        });
        Assert.Equal(GovernanceAndIdpService.AppealSelfReviewDecideAuditWarning, resolved.AuditWarning);
        Assert.Equal(peerId, resolved.OriginalScorerEmployeeId);
    }

    [Fact]
    public async Task Case5_UnlinkedHr_SavesWithoutAssessor()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-c5");
        SignIn(AppRoles.Hr);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var decision = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Manager);
        Assert.Null(decision.EvaluatorEmployeeId);
        Assert.Equal(AssessmentAssessorRules.UnlinkedHrNotice, decision.Notice);

        var attemptId = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "s05-c5", 5, EvaluationTypes.Peer, evaluatorId: null));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).EvaluatorEmployeeId);
    }

    [Fact]
    public async Task EligibleHr_IsRecordedByName_AndPeerAcceptedByDepartmentOrActiveProject()
    {
        var hrId = await SeedEmployeeAsync();
        var employeeId = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(hrId, employeeId);
        await SeedScaleAssessmentAsync("s05-peer-ok");
        SignIn(AppRoles.Hr, hrId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var decision = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Peer);
        Assert.Equal(hrId, decision.EvaluatorEmployeeId);
        Assert.Null(decision.Notice);
        var saved = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "s05-peer-ok", 6, EvaluationTypes.Peer, hrId));
        Assert.Equal(hrId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == saved)).EvaluatorEmployeeId);

        var other = await SeedEmployeeAsync();
        var peer = await SeedEmployeeAsync();
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, other, "عضو", 40);
        await _projects.AssignMemberAsync(project.Id, peer, "عضو", 40);
        var projectSave = await service.SaveAttemptAsync(ScaleAttempt(
            other, "s05-peer-ok", 6, EvaluationTypes.Peer, peer));
        Assert.Equal(peer, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == projectSave)).EvaluatorEmployeeId);
    }

    [Fact]
    public async Task Peer_Refused_WhenProjectOrMembershipIsInactive()
    {
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-peer-no");
        SignIn(AppRoles.Hr);

        var inactive = await _projects.CreateProjectAsync(new Project
        {
            Code = "INA-" + (++_seq),
            Title = "غیرفعال",
            Status = ProjectStatuses.Planned
        });
        await using (var db = _store.Open())
        {
            db.ProjectMembers.Add(new ProjectMember
            {
                ProjectId = inactive.Id,
                EmployeeId = employeeId,
                RoleTitle = "عضو",
                AllocationPercent = 10,
                JoinedAt = DateTime.UtcNow,
                IsActive = true
            });
            db.ProjectMembers.Add(new ProjectMember
            {
                ProjectId = inactive.Id,
                EmployeeId = peerId,
                RoleTitle = "عضو",
                AllocationPercent = 10,
                JoinedAt = DateTime.UtcNow,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        await using var write = _store.Open();
        var service = new AssessmentService(write);
        var inactiveProject = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "s05-peer-no", 5, EvaluationTypes.Peer, peerId)));
        Assert.Equal(AssessmentAssessorRules.PeerAssessorInvalidMessage, inactiveProject.Message);

        var active = await CreateActiveProjectAsync();
        var member = await _projects.AssignMemberAsync(active.Id, employeeId, "عضو", 20);
        await _projects.AssignMemberAsync(active.Id, peerId, "عضو", 20);
        await _projects.RemoveMemberAsync(member.Id);
        var inactiveMember = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "s05-peer-no", 5, EvaluationTypes.Peer, peerId)));
        Assert.Equal(AssessmentAssessorRules.PeerAssessorInvalidMessage, inactiveMember.Message);
        Assert.Equal(0, await write.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task DepartmentManager_Refused_WhenIneligibleUnlinkedOrEmptyAssessor()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-dm");

        SignIn(AppRoles.DepartmentManager);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var unlinked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Manager));
        Assert.Equal(AssessmentAssessorRules.UnlinkedAccountMessage, unlinked.Message);

        SignIn(AppRoles.DepartmentManager, managerId);
        var ineligible = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Manager));
        Assert.Equal(AssessmentAssessorRules.IneligibleAssessorMessage, ineligible.Message);

        var empty = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "s05-dm", 5, EvaluationTypes.Manager, null)));
        Assert.Equal(AssessmentAssessorRules.EmptyAssessorDeniedMessage, empty.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task ThreeSixty_RefusedOnlyWhenAssessorIsTheEmployee()
    {
        var employeeId = await SeedEmployeeAsync();
        var otherId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-360");
        SignIn(AppRoles.Hr);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var saved = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "s05-360", 6, EvaluationTypes.ThreeSixty, otherId));
        Assert.Equal(otherId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == saved)).EvaluatorEmployeeId);

        var self = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "s05-360", 6, EvaluationTypes.ThreeSixty, employeeId)));
        Assert.Equal(AssessmentAssessorRules.CannotAssessSelfMessage, self.Message);
    }

    [Fact]
    public async Task Refusal_WritesAudit_BeforeStartAndOnSave_WithoutDuplicateOnSuccess()
    {
        var employeeId = await SeedEmployeeAsync();
        var managerId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-audit");
        SignIn(AppRoles.DepartmentManager, managerId);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Peer));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.EnsureRecordingAllowedAsync(employeeId, "s05-audit", null, EvaluationTypes.Peer, managerId));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "s05-audit", 5, EvaluationTypes.Peer, managerId)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = managerId,
                Attempt = ScaleAttempt(employeeId, "s05-audit", 5, EvaluationTypes.Peer, managerId)
            }));

        Assert.Contains(audit.Entries, item => item.Operation == "PrepareRecordingAssessor" && item.Outcome == "failure");
        Assert.Contains(audit.Entries, item => item.Operation == "EnsureRecordingAllowed" && item.Outcome == "failure");
        Assert.Contains(audit.Entries, item => item.Operation == "SaveAttempt" && item.Outcome == "failure");
        Assert.Contains(audit.Entries, item => item.Operation == "SubmitAttemptWithContext" && item.Outcome == "failure");
        Assert.Equal(1, audit.Entries.Count(item => item.Operation == "SaveAttempt" && item.Outcome == "failure"));
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task ExistingPeerResult_StaysReadable_AndAppealsWorkWhenNoAssessorWasRecorded()
    {
        var employeeId = await SeedEmployeeAsync();
        var reviewerId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("no-assessor-reviewer", reviewerId);
        var code = await SeedBareAssessmentAsync();
        var historicalId = Guid.NewGuid();
        await using (var seed = _store.Open())
        {
            var assessment = await seed.Assessments.SingleAsync(item => item.Code == code);
            seed.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = historicalId,
                AssessmentId = assessment.AssessmentId,
                EmployeeId = employeeId,
                EvaluatorEmployeeId = null,
                EvaluationType = EvaluationTypes.Peer,
                Status = "Completed",
                StartedAt = DateTime.UtcNow.AddMinutes(-5),
                SubmittedAt = DateTime.UtcNow,
                TotalScore = 61
            });
            await seed.SaveChangesAsync();
        }

        SignIn(AppRoles.Hr);
        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = historicalId,
            Reason = "بدون ارزیاب"
        });
        Assert.False(appeal.OriginalScorerRecorded);
        Assert.Equal(GovernanceAndIdpService.UnknownOriginalScorerLabel, appeal.ScorerStatusLabel);
        Assert.False(appeal.AssessorIdentityConfidential);

        SignIn(AppRoles.Hr, reviewerId);
        var assigned = await _governance.AssignReviewerAsync(appeal.Id, reviewerId);
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Rejected,
            ReviewNotes = "بدون ارزیاب ثبت‌شده"
        });
        Assert.Equal(AppealStatuses.Rejected, resolved.Status);

        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAttempts.SingleAsync(item => item.AttemptId == historicalId);
        Assert.Null(stored.EvaluatorEmployeeId);
        Assert.Equal(61, stored.TotalScore);
        Assert.Equal(EvaluationTypes.Peer, stored.EvaluationType);
    }

    [Fact]
    public async Task ManagerLoopAndMissingDepartment_AreSafe_AndHrCanSaveWithoutManager()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("s05-loop");
        SignIn(AppRoles.Hr);

        var first = await SeedDepartmentAsync("حلقه-الف", null, null);
        var second = await SeedDepartmentAsync("حلقه-ب", null, first);
        await using (var db = _store.Open())
        {
            var dept = await db.Departments.SingleAsync(item => item.DepartmentId == first);
            dept.ParentDepartmentId = second;
            await db.SaveChangesAsync();
        }

        await PlaceInDepartmentAsync(employeeId, first);
        await using var write = _store.Open();
        var service = new AssessmentService(write);
        var saved = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "s05-loop", 5, EvaluationTypes.Manager, null));
        Assert.Null((await write.AssessmentAttempts.SingleAsync(item => item.AttemptId == saved)).EvaluatorEmployeeId);
    }

    private async Task AssertRefusedNamingRealManagerAsync(
        AssessmentService service,
        Guid employeeId,
        Guid realManagerId,
        string expectedMessage)
    {
        var before = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.EnsureRecordingAllowedAsync(
                employeeId, "s05-name-self", null, EvaluationTypes.Manager, realManagerId));
        Assert.Equal(expectedMessage, before.Message);

        var save = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "s05-name-self", 5, EvaluationTypes.Manager, realManagerId)));
        Assert.Equal(expectedMessage, save.Message);

        var submit = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                EvaluationType = EvaluationTypes.Manager,
                EvaluatorEmployeeId = realManagerId,
                Attempt = ScaleAttempt(employeeId, "s05-name-self", 5, EvaluationTypes.Manager, realManagerId)
            }));
        Assert.Equal(expectedMessage, submit.Message);
    }

    private async Task<PeerSeed> SeedPeerResultAsync()
    {
        SignIn(AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync();
        var peerId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("peer-hide");
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 50);
        await _projects.AssignMemberAsync(project.Id, peerId, "همتا", 20);
        var assignmentId = await SeedStoredAssignmentAsync(
            employeeId, "peer-hide", EvaluationTypes.Peer, peerId, project.Id);
        var attemptId = await SeedStoredAttemptAsync(
            employeeId, "peer-hide", EvaluationTypes.Peer, peerId, project.Id);
        await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض نتیجه همتا"
        });
        return new PeerSeed(employeeId, peerId, project.Id, assignmentId, attemptId);
    }

    private async Task<Guid> SeedStoredAttemptAsync(
        Guid employeeId,
        string assessmentCode,
        string evaluationType,
        Guid? evaluatorId,
        int? projectId)
    {
        await using var db = _store.Open();
        var assessment = await db.Assessments.SingleAsync(item => item.Code == assessmentCode);
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessment.AssessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationType = evaluationType,
            ProjectId = projectId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-8),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = 70
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedStoredAssignmentAsync(
        Guid employeeId,
        string assessmentCode,
        string evaluationType,
        Guid? evaluatorId,
        int projectId)
    {
        await using var db = _store.Open();
        var assessment = await db.Assessments.SingleAsync(item => item.Code == assessmentCode);
        var assignmentId = Guid.NewGuid();
        db.AssessmentAssignments.Add(new AssessmentAssignment
        {
            AssignmentId = assignmentId,
            EmployeeId = employeeId,
            AssessmentId = assessment.AssessmentId,
            DueDate = DateTime.Today.AddDays(3),
            AssignedAt = DateTime.UtcNow,
            ProjectId = projectId,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationType = evaluationType,
            Status = AssignmentStatuses.Assigned
        });
        await db.SaveChangesAsync();
        return assignmentId;
    }

    private async Task<string> SeedBareAssessmentAsync()
    {
        var code = "bare-" + (++_seq);
        await using var db = _store.Open();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = code,
            Title = "آزمون ساده",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1
        });
        await db.SaveChangesAsync();
        return code;
    }

    private Task SeedAppealAccountAsync(string username, Guid employeeId)
        => SeedAccountAsync(username, AppRoles.Hr, employeeId, isActive: true);

    private async Task SeedAccountAsync(string username, string roleName, Guid? employeeId, bool isActive)
    {
        await using var db = _store.Open();
        if (!await db.Roles.AnyAsync())
        {
            db.Roles.AddRange(
                new Role { RoleId = 1, Name = AppRoles.Admin },
                new Role { RoleId = 2, Name = AppRoles.Hr },
                new Role { RoleId = 3, Name = AppRoles.Viewer },
                new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
                new Role { RoleId = 5, Name = AppRoles.Employee });
            await db.SaveChangesAsync();
        }

        var roleId = await db.Roles.Where(item => item.Name == roleName).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = username,
            EmployeeId = employeeId,
            IsActive = isActive,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
    }

    private async Task<Project> CreateActiveProjectAsync()
        => await _projects.CreateProjectAsync(new Project
        {
            Code = "ACT-" + (++_seq),
            Title = "پروژه فعال",
            Status = ProjectStatuses.Active
        });

    private async Task<Guid> SeedEmployeeAsync()
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (3000000000 + n).ToString("0000000000"),
            "assessor-" + n + "@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<short> SeedDepartmentAsync(string title, Guid? managerId, short? parentId)
    {
        await using var db = _store.Open();
        var department = new Department
        {
            Title = title + "-" + (++_seq),
            IsActive = true,
            ManagerEmployeeId = managerId,
            ParentDepartmentId = parentId
        };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.DepartmentId;
    }

    private async Task PlaceInDepartmentAsync(Guid employeeId, short departmentId)
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var existing = await db.EmployeeSupplements.FirstOrDefaultAsync(item => item.EmployeeId == employeeId);
        if (existing != null)
        {
            existing.DepartmentId = departmentId;
        }
        else
        {
            db.EmployeeSupplements.Add(NewSupplement(employeeId, departmentId, null));
        }

        await db.SaveChangesAsync();
    }

    private async Task PlaceInSameDepartmentAsync(Guid first, Guid second)
    {
        var departmentId = await SeedDepartmentAsync("مشترک", null, null);
        await PlaceInDepartmentAsync(first, departmentId);
        await PlaceInDepartmentAsync(second, departmentId);
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var existing = await db.EmployeeSupplements.FirstOrDefaultAsync(item => item.EmployeeId == employeeId);
        if (existing != null)
            existing.DirectManagerEmployeeId = managerId;
        else
            db.EmployeeSupplements.Add(NewSupplement(employeeId, null, managerId));
        await db.SaveChangesAsync();
    }

    private EmployeeSupplement NewSupplement(Guid employeeId, short? departmentId, Guid? managerId)
        => new()
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "A-" + (++_seq).ToString("D5"),
            DepartmentId = departmentId,
            DirectManagerEmployeeId = managerId
        };

    private async Task EnsureLookupsAsync()
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        }

        if (!await db.InsuranceTypes.AnyAsync())
        {
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        }

        await db.SaveChangesAsync();
    }

    private async Task SeedScaleAssessmentAsync(string code, int? maxAttempts = null, int? cooldownDays = null)
    {
        await using var db = _store.Open();
        var assessment = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس ارزیاب",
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
        assessment.MaxAttempts = maxAttempts;
        assessment.RetakeCooldownDays = cooldownDays;
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedStoredSelfAttemptAsync(
        Guid employeeId,
        string assessmentCode,
        Guid? evaluatorId,
        Guid? cycleId,
        DateTime startedAt)
    {
        await using var db = _store.Open();
        var assessment = await db.Assessments.SingleAsync(item => item.Code == assessmentCode);
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessment.AssessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationType = EvaluationTypes.Self,
            EvaluationCycleId = cycleId,
            Status = "Completed",
            StartedAt = startedAt,
            SubmittedAt = startedAt,
            TotalScore = 70,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private static SelfAssessmentScores SelfScores(byte value) => new()
    {
        Discipline = value,
        Speed = value,
        Effort = value,
        Negotiation = value,
        Patience = value,
        Creativity = value,
        Punctuality = value,
        Teamwork = value,
        Accuracy = value,
        Planning = value
    };

    private static AttemptSave ScaleAttempt(
        Guid employeeId,
        string code,
        double value,
        string evaluationType,
        Guid? evaluatorId) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        SubmittedAt = DateTime.UtcNow,
        EvaluationType = evaluationType,
        EvaluatorEmployeeId = evaluatorId,
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = value } }
    };

    private static void SignIn(string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant() + "-" + (employeeId?.ToString("N")[..6] ?? "none"),
            DisplayName = role + "-" + (employeeId?.ToString("N")[..6] ?? "none"),
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
    }

    private sealed record PeerSeed(
        Guid EmployeeId,
        Guid PeerId,
        int ProjectId,
        Guid AssignmentId,
        Guid AttemptId);

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }

    private sealed class ThrowingAuditLogger : IEncryptedAuditLogger
    {
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => throw new InvalidOperationException("audit-failed");
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }
}
