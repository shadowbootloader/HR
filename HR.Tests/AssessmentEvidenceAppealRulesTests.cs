using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class AssessmentEvidenceAppealRulesTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentEvidenceService _evidence = null!;
    private AssessmentEvidenceExecutionWorkspaceService _workspace = null!;
    private GovernanceAndIdpService _governance = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _evidence = new AssessmentEvidenceService(_store.Factory());
        _workspace = new AssessmentEvidenceExecutionWorkspaceService(_store.Factory());
        _governance = new GovernanceAndIdpService(_store.Factory());
        SignInSubmitter();
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task Submitter_CannotVerifyOrRejectOwnEvidence()
    {
        var employee = await SeedEmployeeAsync();
        await SeedReviewerAccountsAsync(includeSecondWriter: true);
        var evidence = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "مدرک خود");

        var verify = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, verify.Message);

        var reject = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(
                evidence.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "دلیل"));
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, reject.Message);
    }

    [Fact]
    public async Task OtherPermittedUser_CanVerifyAndRejectWithReason()
    {
        var employee = await SeedEmployeeAsync();
        var first = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "برای تأیید");
        var second = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.WorkSample, "برای رد");

        SignInReviewer();
        var verified = await _evidence.VerifyEvidenceAsync(first.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(EvidenceVerificationStatuses.Verified, verified.VerificationStatus);

        var rejected = await _evidence.VerifyEvidenceAsync(
            second.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "ناقص است");
        Assert.Equal(EvidenceVerificationStatuses.Rejected, rejected.VerificationStatus);
    }

    [Fact]
    public async Task Reject_RequiresNonBlankReason()
    {
        var employee = await SeedEmployeeAsync();
        var evidence = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "رد بدون دلیل");
        SignInReviewer();

        var blank = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "   "));
        Assert.Equal(AssessmentEvidenceService.MissingRejectReasonMessage, blank.Message);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _workspace.ReviewEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Rejected));
        Assert.Equal(AssessmentEvidenceService.MissingRejectReasonMessage, missing.Message);
    }

    [Fact]
    public async Task Reject_WritesReasonToAuditLog_AndRefusedRejectDoesNot()
    {
        var employee = await SeedEmployeeAsync();
        var evidence = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "رد با دلیل");
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        SignInReviewer();
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "  "));
        Assert.Equal(AssessmentEvidenceService.MissingRejectReasonMessage, refused.Message);
        Assert.DoesNotContain(audit.Entries, item => item.Outcome == "success" && item.Operation == "Reject");

        var rejected = await _evidence.VerifyEvidenceAsync(
            evidence.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "  مدرک ناقص است  ");
        Assert.Equal(EvidenceVerificationStatuses.Rejected, rejected.VerificationStatus);
        Assert.Null(rejected.Description);

        var entry = Assert.Single(audit.Entries, item => item.Outcome == "success" && item.Operation == "Reject");
        Assert.Equal("Assessments.Evidence", entry.Category);
        Assert.Equal("AssessmentEvidence", entry.EntityType);
        Assert.Equal(evidence.Id.ToString(), entry.EntityId);
        Assert.Equal(EvidenceVerificationStatuses.Pending, entry.Context!["oldStatus"]);
        Assert.Equal(EvidenceVerificationStatuses.Rejected, entry.Context["newStatus"]);
        Assert.Equal("مدرک ناقص است", entry.Context["reason"]);
    }

    [Fact]
    public async Task MissingSubmitter_AllowsAnyPermittedReviewer()
    {
        var employee = await SeedEmployeeAsync();
        var evidenceId = await SeedEvidenceWithoutSubmitterAsync(employee);
        SignInReviewer();

        var verified = await _evidence.VerifyEvidenceAsync(evidenceId, EvidenceVerificationStatuses.Verified);
        Assert.Equal(EvidenceVerificationStatuses.Verified, verified.VerificationStatus);

        var otherId = await SeedEvidenceWithoutSubmitterAsync(employee);
        var rejected = await _evidence.VerifyEvidenceAsync(
            otherId, EvidenceVerificationStatuses.Rejected, rejectReason: "دلیل");
        Assert.Equal(EvidenceVerificationStatuses.Rejected, rejected.VerificationStatus);

        SignInWithoutEvidencePermissions();
        var blockedId = await SeedEvidenceWithoutSubmitterAsync(employee);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _evidence.VerifyEvidenceAsync(blockedId, EvidenceVerificationStatuses.Verified));
    }

    [Fact]
    public async Task EvidenceActions_RequirePermission_AndSelfScopeAppliesToReads()
    {
        var employee = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var evidence = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "مجوز");
        var attemptId = await SeedAttemptAsync(employee, totalScore: 80);

        SignInWithoutEvidencePermissions();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "ثبت"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _evidence.ListEvidenceAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _evidence.VerifyEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Verified));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _evidence.VerifyEvidenceAsync(
                evidence.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "دلیل"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _evidence.CheckEvidenceCoverageAsync(attemptId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _evidence.ListEvidenceByCriterionAsync(employee));

        SignInSelf(employee);
        Assert.Equal(evidence.Id, Assert.Single(await _evidence.ListEvidenceAsync()).Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _evidence.ListEvidenceAsync(employeeId: other));
        SignInSelf(other);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "ثبت خود"));
    }

    [Fact]
    public void EffectiveStatus_TreatsExpiryInstantAsStillValid()
    {
        var boundary = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(
            EvidenceVerificationStatuses.Verified,
            EvidenceVerificationStatuses.EffectiveStatus(
                EvidenceVerificationStatuses.Verified, boundary, boundary));
        Assert.Equal(
            EvidenceVerificationStatuses.Pending,
            EvidenceVerificationStatuses.EffectiveStatus(
                EvidenceVerificationStatuses.Pending, boundary, boundary));
        Assert.Equal(
            EvidenceVerificationStatuses.Expired,
            EvidenceVerificationStatuses.EffectiveStatus(
                EvidenceVerificationStatuses.Verified, boundary, boundary.AddTicks(1)));
        Assert.Equal(
            EvidenceVerificationStatuses.Expired,
            EvidenceVerificationStatuses.EffectiveStatus(
                EvidenceVerificationStatuses.Pending, boundary, boundary.AddTicks(1)));
        Assert.Equal(
            EvidenceVerificationStatuses.Rejected,
            EvidenceVerificationStatuses.EffectiveStatus(
                EvidenceVerificationStatuses.Rejected, boundary.AddDays(-1), boundary));
    }

    [Fact]
    public async Task ExpiredEvidence_IsShownAndCountedAsExpired()
    {
        var employee = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employee, totalScore: 70);
        var live = await _evidence.RecordEvidenceAsync(
            employee, EvidenceTypes.Document, "معتبر", attemptId, validUntil: DateTime.UtcNow.AddDays(2));
        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(live.Id, EvidenceVerificationStatuses.Verified);

        var expiredId = await SeedExpiredEvidenceAsync(
            employee, attemptId, EvidenceVerificationStatuses.Verified, DateTime.UtcNow.AddMinutes(-5));
        var boundaryId = await SeedExpiredEvidenceAsync(
            employee, attemptId, EvidenceVerificationStatuses.Pending, DateTime.UtcNow.AddMinutes(5));

        var listedExpired = await _evidence.ListEvidenceAsync(
            attemptId: attemptId, verificationStatus: EvidenceVerificationStatuses.Expired);
        Assert.Equal(expiredId, Assert.Single(listedExpired).Id);

        var listedVerified = await _evidence.ListEvidenceAsync(
            attemptId: attemptId, verificationStatus: EvidenceVerificationStatuses.Verified);
        Assert.Equal(live.Id, Assert.Single(listedVerified).Id);

        var coverage = await _evidence.CheckEvidenceCoverageAsync(attemptId);
        Assert.Equal(3, coverage.TotalCount);
        Assert.Equal(1, coverage.VerifiedCount);
        Assert.Equal(1, coverage.PendingCount);
        Assert.Equal(1, coverage.ExpiredCount);
        Assert.Equal(1, coverage.ActiveVerifiedCount);

        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employee });
        Assert.Equal(1, snapshot.EvidenceMetrics.ExpiredEvidence);
        Assert.Contains(snapshot.EvidenceItems, item => item.Id == expiredId && item.StatusLabel == "منقضی");
        Assert.Contains(snapshot.EvidenceItems, item => item.Id == boundaryId && item.StatusLabel == "در انتظار بررسی");
        Assert.Contains(snapshot.EvidenceItems, item => item.Id == live.Id && item.StatusLabel == "تأییدشده");
    }

    [Fact]
    public async Task Evidence_IsGroupedUnderLinkedCompetencyWithEffectiveStatus()
    {
        var employee = await SeedEmployeeAsync();
        var lead = await SeedCompetencyAsync("lead", "رهبری");
        var comm = await SeedCompetencyAsync("comm", "ارتباط");
        var leadEvidence = await _evidence.RecordEvidenceAsync(
            employee, EvidenceTypes.BehavioralExample, "جلسه تیم", competencyId: lead);
        var commEvidence = await _evidence.RecordEvidenceAsync(
            employee, EvidenceTypes.Document, "گزارش ارتباط", competencyId: comm);
        var unlinked = await _evidence.RecordEvidenceAsync(
            employee, EvidenceTypes.Approval, "بدون پیوند");
        await SeedExpiredEvidenceAsync(
            employee, null, EvidenceVerificationStatuses.Verified, DateTime.UtcNow.AddDays(-1), lead, "منقضی رهبری");

        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(leadEvidence.Id, EvidenceVerificationStatuses.Verified);

        var groups = await _evidence.ListEvidenceByCriterionAsync(employee);
        var leadGroup = Assert.Single(groups, item => item.CompetencyId == lead);
        Assert.Equal("رهبری", leadGroup.CriterionTitle);
        Assert.Equal(2, leadGroup.Evidence.Count);
        Assert.Contains(leadGroup.Evidence, item => item.EvidenceId == leadEvidence.Id && item.EffectiveStatus == EvidenceVerificationStatuses.Verified);
        Assert.Contains(leadGroup.Evidence, item => item.Title == "منقضی رهبری" && item.EffectiveStatus == EvidenceVerificationStatuses.Expired);
        Assert.DoesNotContain(leadGroup.Evidence, item => item.EvidenceId == commEvidence.Id);

        var commGroup = Assert.Single(groups, item => item.CompetencyId == comm);
        Assert.Equal(commEvidence.Id, Assert.Single(commGroup.Evidence).EvidenceId);
        Assert.Equal(EvidenceVerificationStatuses.Pending, commGroup.Evidence[0].EffectiveStatus);

        var unlinkedGroup = Assert.Single(groups, item => item.CompetencyId == null);
        Assert.Equal(unlinked.Id, Assert.Single(unlinkedGroup.Evidence).EvidenceId);

        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employee });
        var uiLead = Assert.Single(snapshot.CriterionEvidenceGroups, item => item.CompetencyId == lead);
        Assert.Contains(uiLead.Evidence, item => item.Title == "جلسه تیم" && item.StatusLabel == "تأییدشده");
        Assert.Contains(uiLead.Evidence, item => item.Title == "منقضی رهبری" && item.StatusLabel == "منقضی");
    }

    [Fact]
    public async Task EvidenceActions_DoNotChangeAttemptScore()
    {
        var employee = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employee, totalScore: 81.5);
        var evidence = await _evidence.RecordEvidenceAsync(
            employee, EvidenceTypes.Document, "بدون اثر نمره", attemptId);
        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Verified);

        var second = await RecordAsSubmitterAsync(employee, attemptId);
        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(
            second.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "رد شد");

        await using var db = _store.Open();
        var score = await db.AssessmentAttempts.Where(item => item.AttemptId == attemptId)
            .Select(item => item.TotalScore)
            .SingleAsync();
        Assert.Equal(81.5, score);
    }

    [Fact]
    public async Task OriginalScorer_CannotReviewAppeal_OtherReviewerCan()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        var reviewerId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-appeal-reviewer", "بازبین اعتراض", AppRoles.Hr, reviewerId, isActive: true);
        var assessmentId = await SeedAssessmentAsync();
        var attemptId = await SeedAttemptAsync(
            employeeId, totalScore: 66, evaluatorId: evaluatorId, evaluationType: EvaluationTypes.Manager);
        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض به نمره"
        });

        SignInScorer(evaluatorId);
        var assign = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.AssignReviewerAsync(appeal.Id, reviewerId));
        Assert.Equal(GovernanceAndIdpService.OriginalScorerCannotReviewAppealMessage, assign.Message);
        var resolve = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "بررسی توسط نمره‌دهنده"
            }));
        Assert.Equal(GovernanceAndIdpService.OriginalScorerCannotReviewAppealMessage, resolve.Message);

        SignInIndependentReviewer(reviewerId);
        var assigned = await _governance.AssignReviewerAsync(appeal.Id, reviewerId);
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Rejected,
            ReviewNotes = "نمره اولیه درست است"
        });
        Assert.Equal(AppealStatuses.Rejected, resolved.Status);

        await using var db = _store.Open();
        var score = await db.AssessmentAttempts.Where(item => item.AttemptId == attemptId)
            .Select(item => item.TotalScore)
            .SingleAsync();
        Assert.Equal(66, score);
    }

    [Theory]
    [InlineData(EvaluationTypes.Manager)]
    [InlineData(EvaluationTypes.Peer)]
    [InlineData(EvaluationTypes.ThreeSixty)]
    public async Task UnknownScorer_AllowsPermittedReviewerAndBlocksAppellant(string evaluationType)
    {
        var employeeId = await SeedEmployeeAsync();
        var reviewerId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-appeal-reviewer", "بازبین اعتراض", AppRoles.Hr, reviewerId, isActive: true);
        var attemptId = await SeedAttemptAsync(
            employeeId, totalScore: 60, evaluatorId: null, evaluationType: evaluationType);
        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض بدون ارزیاب"
        });
        Assert.False(appeal.OriginalScorerRecorded);
        Assert.Equal(GovernanceAndIdpService.UnknownOriginalScorerLabel, appeal.ScorerStatusLabel);

        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        SignInScorer(employeeId);
        var appellant = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "خود معترض"
            }));
        Assert.Equal(GovernanceAndIdpService.AppellantCannotReviewAppealMessage, appellant.Message);
        Assert.DoesNotContain(audit.Entries, item => item.Outcome == "success" && item.Context != null && item.Context.ContainsKey("scorerRecorded"));

        SignInIndependentReviewer(reviewerId);
        var assigned = await _governance.AssignReviewerAsync(appeal.Id, reviewerId);
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "بازبین مجاز"
        });
        Assert.Equal(AppealStatuses.Upheld, resolved.Status);

        var entries = audit.Entries.Where(item => item.Outcome == "success" && item.Context != null && item.Context["scorerRecorded"] == "false").ToList();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, item =>
        {
            Assert.Equal(appeal.Id.ToString(), item.Context!["appealId"]);
            Assert.Equal(attemptId.ToString(), item.Context["attemptId"]);
            Assert.Equal(GovernanceAndIdpService.UnknownOriginalScorerLabel, item.Message);
        });
        Assert.Equal(AppealStatuses.Submitted, entries[0].Context!["oldStatus"]);
        Assert.Equal(AppealStatuses.UnderReview, entries[0].Context!["newStatus"]);
        Assert.Equal(AppealStatuses.UnderReview, entries[1].Context!["oldStatus"]);
        Assert.Equal(AppealStatuses.Upheld, entries[1].Context!["newStatus"]);
    }

    [Fact]
    public async Task SingleAdmin_SelfReviewRequiresNote_AndWritesAudit()
    {
        var employee = await SeedEmployeeAsync();
        await SeedReviewerAccountsAsync(includeSecondWriter: false);
        var verifyItem = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "تأیید خود");
        var rejectItem = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.WorkSample, "رد خود");
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        var missingVerify = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(verifyItem.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.MissingSelfReviewNoteMessage, missingVerify.Message);
        var missingReject = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(rejectItem.Id, EvidenceVerificationStatuses.Rejected));
        Assert.Equal(AssessmentEvidenceService.MissingRejectReasonMessage, missingReject.Message);
        Assert.DoesNotContain(audit.Entries, item => item.Outcome == "success" && item.Operation == "SelfReview");

        var verified = await _evidence.VerifyEvidenceAsync(
            verifyItem.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت تأیید");
        var rejected = await _evidence.VerifyEvidenceAsync(
            rejectItem.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "یادداشت رد");
        Assert.Equal(EvidenceVerificationStatuses.Verified, verified.VerificationStatus);
        Assert.Equal(EvidenceVerificationStatuses.Rejected, rejected.VerificationStatus);

        var entries = audit.Entries.Where(item => item.Operation == "SelfReview" && item.Outcome == "success").ToList();
        Assert.Equal(2, entries.Count);
        Assert.Equal("یادداشت تأیید", entries[0].Context!["note"]);
        Assert.Equal("true", entries[0].Context!["noOtherReviewer"]);
        Assert.Equal(EvidenceVerificationStatuses.Verified, entries[0].Context!["newStatus"]);
        Assert.Equal("یادداشت رد", entries[1].Context!["note"]);
        Assert.Equal(EvidenceVerificationStatuses.Rejected, entries[1].Context!["newStatus"]);
    }

    [Fact]
    public async Task SecondReviewer_InactiveOrWithoutWrite_DoesNotCount_CustomGrantDoes()
    {
        var employee = await SeedEmployeeAsync();
        await SeedReviewerAccountsAsync(includeSecondWriter: false);
        await SeedAccountAsync("inactive-hr", "غیرفعال", AppRoles.Hr, isActive: false);
        await SeedAccountAsync("viewer-only", "بیننده", AppRoles.Viewer, isActive: true);
        var evidence = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "فقط یک بازبین");
        EncryptedAudit.Current = new CapturingAuditLogger();

        var allowed = await _evidence.VerifyEvidenceAsync(
            evidence.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت");
        Assert.Equal(EvidenceVerificationStatuses.Verified, allowed.VerificationStatus);

        var grantedId = await SeedAccountAsync("granted-writer", "نویسنده سفارشی", AppRoles.Employee, isActive: true);
        await SeedWriteGrantAsync(grantedId);
        SignInSubmitter();
        var second = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "بازبین سفارشی");
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(second.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت"));
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, blocked.Message);
    }

    [Fact]
    public async Task WorkspaceRow_ShowsBlockedReasonOrSelfReviewHint()
    {
        var employee = await SeedEmployeeAsync();
        await SeedReviewerAccountsAsync(includeSecondWriter: false);
        await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "ردیف خودبازبینی");

        var solo = await _workspace.LoadSnapshotAsync(evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employee });
        var soloRow = Assert.Single(solo.EvidenceItems);
        Assert.True(soloRow.CanVerify);
        Assert.Equal(AssessmentEvidenceService.SelfReviewHintMessage, soloRow.SelfReviewHint);
        Assert.True(string.IsNullOrEmpty(soloRow.ReviewBlockedReason));

        await SeedAccountAsync("rules-reviewer", "بازبین قواعد", AppRoles.Hr, isActive: true);
        var blocked = await _workspace.LoadSnapshotAsync(evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employee });
        var blockedRow = Assert.Single(blocked.EvidenceItems);
        Assert.False(blockedRow.CanVerify);
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, blockedRow.ReviewBlockedReason);
        Assert.True(string.IsNullOrEmpty(blockedRow.SelfReviewHint));
    }

    [Fact]
    public async Task SoleAdmin_Scorer_RequiresNote_AndStoresIt()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, evaluatorId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 66, evaluatorId, EvaluationTypes.Manager);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;
        SignInScorer(evaluatorId);

        var assignMissing = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.AssignReviewerAsync(appeal.Id, evaluatorId));
        Assert.Equal(GovernanceAndIdpService.MissingAppealSelfReviewNoteMessage, assignMissing.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "  "
            }));
        Assert.DoesNotContain(audit.Entries, item => item.Outcome == "success" && item.Operation == "SelfReview");

        var assigned = await _governance.AssignReviewerAsync(appeal.Id, evaluatorId, note: "یادداشت ارجاع");
        Assert.Equal("یادداشت ارجاع", assigned.ReviewNotes);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Rejected,
            ReviewNotes = "یادداشت تصمیم"
        });
        Assert.Contains("یادداشت ارجاع", resolved.ReviewNotes);
        Assert.Contains("یادداشت تصمیم", resolved.ReviewNotes);

        var entries = audit.Entries.Where(item => item.Operation == "SelfReview" && item.Outcome == "success").ToList();
        Assert.Equal(2, entries.Count);
        Assert.Equal("scorer", entries[0].Context!["reason"]);
        Assert.Equal("یادداشت ارجاع", entries[0].Context!["note"]);
        Assert.Equal("true", entries[0].Context!["noOtherReviewer"]);
        Assert.Equal(appeal.Id.ToString(), entries[0].Context!["appealId"]);
        Assert.Equal(attemptId.ToString(), entries[0].Context!["attemptId"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SoleAdmin_Appellant_RequiresNote_AndStoresIt(bool scorerKnown)
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = scorerKnown ? await SeedEmployeeAsync() : (Guid?)null;
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, employeeId, isActive: true);
        var attemptId = await SeedAttemptAsync(
            employeeId, 61, evaluatorId, scorerKnown ? EvaluationTypes.Manager : EvaluationTypes.Peer);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        SignInScorer(employeeId);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.AssignReviewerAsync(appeal.Id, employeeId));
        var assigned = await _governance.AssignReviewerAsync(appeal.Id, employeeId, note: "یادداشت معترض");
        Assert.Equal("یادداشت معترض", assigned.ReviewNotes);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "تصمیم معترض"
        });
        Assert.Contains("یادداشت معترض", resolved.ReviewNotes);
        Assert.Contains("تصمیم معترض", resolved.ReviewNotes);
    }

    [Fact]
    public async Task SecondEligibleAccount_BlocksScorerAndAppellant_AndSucceedsWithoutSelfReview()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        var reviewerId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-appeal-reviewer", "بازبین اعتراض", AppRoles.Hr, reviewerId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 64, evaluatorId, EvaluationTypes.Manager);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        SignInScorer(evaluatorId);
        var scorer = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.AssignReviewerAsync(appeal.Id, reviewerId, note: "یادداشت"));
        Assert.Equal(GovernanceAndIdpService.OriginalScorerCannotReviewAppealMessage, scorer.Message);

        SignInScorer(employeeId);
        var appellant = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "یادداشت معترض"
            }));
        Assert.Equal(GovernanceAndIdpService.AppellantCannotReviewAppealMessage, appellant.Message);

        SignInIndependentReviewer(reviewerId);
        await _governance.AssignReviewerAsync(appeal.Id, reviewerId);
        await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "بازبین دیگر"
        });
        Assert.DoesNotContain(audit.Entries, item => item.Operation == "SelfReview" && item.Outcome == "success");
    }

    [Fact]
    public async Task IneligibleSecondAccounts_DoNotCountAsAppealReviewers()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, evaluatorId, isActive: true);
        await SeedAppealAccountAsync("inactive-hr", "غیرفعال", AppRoles.Hr, await SeedEmployeeAsync(), isActive: false);
        await SeedAppealAccountAsync("viewer-only", "بیننده", AppRoles.Viewer, await SeedEmployeeAsync(), isActive: true);
        await SeedAppealAccountAsync("other-scorer", "ارزیاب دیگر", AppRoles.Hr, evaluatorId, isActive: true);
        await SeedAppealAccountAsync("appellant-user", "معترض", AppRoles.Hr, employeeId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 63, evaluatorId, EvaluationTypes.Manager);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        SignInScorer(evaluatorId);

        var assigned = await _governance.AssignReviewerAsync(appeal.Id, evaluatorId, note: "تنها بازبین");
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
    }

    [Fact]
    public async Task SelfEvaluation_SoleAdminWhoIsTheEmployee_CanDecideWithNote()
    {
        var employeeId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, employeeId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 70, evaluatorId: null, EvaluationTypes.Self);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        SignInScorer(employeeId);

        var assigned = await _governance.AssignReviewerAsync(appeal.Id, employeeId, note: "خودارزیابی");
        Assert.Equal(employeeId, assigned.ReviewerEmployeeId);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "تصمیم خودارزیابی"
        });
        Assert.Contains("خودارزیابی", resolved.ReviewNotes);
        Assert.Contains("تصمیم خودارزیابی", resolved.ReviewNotes);
    }

    [Fact]
    public async Task AssignNote_SurvivesDecide_AndIsStoredWhenAuditLoggerIsMissing()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, evaluatorId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 68, evaluatorId, EvaluationTypes.Manager);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        EncryptedAudit.Current = null;
        SignInScorer(evaluatorId);

        await _governance.AssignReviewerAsync(appeal.Id, evaluatorId, note: "یادداشت ماندگار");
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Rejected,
            ReviewNotes = "تصمیم ماندگار"
        });
        Assert.Contains("یادداشت ماندگار", resolved.ReviewNotes);
        Assert.Contains("تصمیم ماندگار", resolved.ReviewNotes);
    }

    [Fact]
    public async Task AppealWorkspaceRow_ShowsBlockedReasonOrSelfReviewHint()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, evaluatorId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 69, evaluatorId, EvaluationTypes.Manager);
        await SubmitAppealAsync(employeeId, attemptId);
        SignInScorer(evaluatorId);
        var workspace = new CareerDevelopmentWorkspaceService(_store.Factory());

        var solo = await workspace.LoadAppealsAsync();
        var soloRow = Assert.Single(solo.Appeals);
        Assert.True(soloRow.CanAssignReviewer);
        Assert.Equal(GovernanceAndIdpService.AppealSelfReviewHintMessage, soloRow.SelfReviewHint);

        await SeedAppealAccountAsync("rules-appeal-reviewer", "بازبین اعتراض", AppRoles.Hr, await SeedEmployeeAsync(), isActive: true);
        var blocked = await workspace.LoadAppealsAsync();
        var blockedRow = Assert.Single(blocked.Appeals);
        Assert.False(blockedRow.CanResolve);
        Assert.Equal(GovernanceAndIdpService.OriginalScorerCannotReviewAppealMessage, blockedRow.ReviewBlockedReason);
    }

    [Fact]
    public async Task EvidenceNote_IsUnusedWhenVerifierDidNotSubmitTheItem()
    {
        var employee = await SeedEmployeeAsync();
        var evidence = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "یادداشت اضافه");
        SignInReviewer();
        await _workspace.ReviewEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Verified, "یادداشت لازم نیست");
        Assert.False(_workspace.NoteWasUsed);

        SignInSubmitter();
        var rejected = await _evidence.RecordEvidenceAsync(employee, EvidenceTypes.Document, "رد با دلیل");
        SignInReviewer();
        await _workspace.ReviewEvidenceAsync(rejected.Id, EvidenceVerificationStatuses.Rejected, "دلیل رد");
        Assert.True(_workspace.NoteWasUsed);
    }

    [Fact]
    public async Task AssignNoteOverLimit_IsRefused_AndAppealIsUnchanged()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, evaluatorId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 66, evaluatorId, EvaluationTypes.Manager);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        SignInScorer(evaluatorId);

        var tooLong = new string('ا', GovernanceAndIdpService.ReviewNotesMaxLength + 1);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.AssignReviewerAsync(appeal.Id, evaluatorId, note: tooLong));
        Assert.Equal(GovernanceAndIdpService.ReviewNotesTooLongMessage, refused.Message);

        await using var db = _store.Open();
        var stored = await db.AssessmentAppeals.SingleAsync(item => item.Id == appeal.Id);
        Assert.Equal(AppealStatuses.Submitted, stored.Status);
        Assert.Null(stored.ReviewerEmployeeId);
        Assert.Null(stored.ReviewNotes);
    }

    [Fact]
    public async Task DecideTextContainingAssignNote_IsStoredOnce()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, evaluatorId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 66, evaluatorId, EvaluationTypes.Manager);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        SignInScorer(evaluatorId);

        await _governance.AssignReviewerAsync(appeal.Id, evaluatorId, note: "یادداشت ارجاع");
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "یادداشت ارجاع و تصمیم"
        });
        Assert.Equal("یادداشت ارجاع و تصمیم", resolved.ReviewNotes);
    }

    [Fact]
    public async Task CombinedNoteOverLimit_IsRefused_AndAssignNoteStays()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        await SeedAppealAccountAsync("rules-scorer", "نمره‌دهنده قواعد", AppRoles.Hr, evaluatorId, isActive: true);
        var attemptId = await SeedAttemptAsync(employeeId, 66, evaluatorId, EvaluationTypes.Manager);
        var appeal = await SubmitAppealAsync(employeeId, attemptId);
        SignInScorer(evaluatorId);

        var assignNote = new string('ب', 600);
        await _governance.AssignReviewerAsync(appeal.Id, evaluatorId, note: assignNote);
        var decideNote = new string('پ', 500);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Upheld,
                ReviewNotes = decideNote
            }));
        Assert.Equal(GovernanceAndIdpService.ReviewNotesTooLongMessage, refused.Message);

        await using var db = _store.Open();
        var stored = await db.AssessmentAppeals.SingleAsync(item => item.Id == appeal.Id);
        Assert.Equal(AppealStatuses.UnderReview, stored.Status);
        Assert.Equal(assignNote, stored.ReviewNotes);
    }

    [Fact]
    public async Task AppealActions_RequirePermission()
    {
        var employeeId = await SeedEmployeeAsync();
        var evaluatorId = await SeedEmployeeAsync();
        var reviewerId = await SeedEmployeeAsync();
        var assessmentId = await SeedAssessmentAsync();
        var attemptId = await SeedAttemptAsync(
            employeeId, totalScore: 70, evaluatorId: evaluatorId, evaluationType: EvaluationTypes.Manager);
        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض مجوز"
        });

        SignInWithoutAppealPermissions();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = employeeId,
                AttemptId = attemptId,
                Reason = "ثبت غیرمجاز"
            }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _governance.ListAppealsAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.AssignReviewerAsync(appeal.Id, reviewerId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "غیرمجاز"
            }));
    }

    private async Task<AssessmentEvidence> RecordAsSubmitterAsync(Guid employeeId, Guid attemptId)
    {
        SignInSubmitter();
        return await _evidence.RecordEvidenceAsync(
            employeeId, EvidenceTypes.WorkSample, "ردشونده", attemptId);
    }

    private async Task<AssessmentAppealDto> SubmitAppealAsync(Guid employeeId, Guid attemptId)
        => await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض آزمون"
        });

    private Task<Guid> SeedAppealAccountAsync(
        string username,
        string displayName,
        string roleName,
        Guid? employeeId,
        bool isActive)
        => SeedAccountAsync(username, displayName, roleName, isActive, employeeId);

    private async Task SeedReviewerAccountsAsync(bool includeSecondWriter)
    {
        await SeedAccountAsync("rules-submitter", "ثبت‌کننده قواعد", AppRoles.Hr, isActive: true);
        if (includeSecondWriter)
            await SeedAccountAsync("rules-reviewer", "بازبین قواعد", AppRoles.Hr, isActive: true);
    }

    private async Task<Guid> SeedAccountAsync(
        string username,
        string displayName,
        string roleName,
        bool isActive,
        Guid? employeeId = null)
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
            DisplayName = displayName,
            EmployeeId = employeeId,
            IsActive = isActive,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private async Task SeedWriteGrantAsync(Guid userId)
    {
        await using var db = _store.Open();
        db.UserPermissionOverrides.Add(new UserPermissionOverride
        {
            Id = Guid.NewGuid(),
            AppUserId = userId,
            PermissionKey = PermissionKeys.AssessmentsWrite,
            Effect = PermissionOverrideEffects.Allow,
            UpdatedAt = DateTime.UtcNow
        });
        db.UserPermissionOverrides.Add(new UserPermissionOverride
        {
            Id = Guid.NewGuid(),
            AppUserId = userId,
            PermissionKey = PermissionKeys.AssessmentsVerifyEvidence,
            Effect = PermissionOverrideEffects.Allow,
            UpdatedAt = DateTime.UtcNow
        });
        db.UserPermissionOverrides.Add(new UserPermissionOverride
        {
            Id = Guid.NewGuid(),
            AppUserId = userId,
            PermissionKey = PermissionKeys.EmployeesRead,
            Effect = PermissionOverrideEffects.Allow,
            UpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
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

        var seq = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee($"410000{seq:D4}", $"rules-{seq}@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync()
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "RULE-" + (++_seq),
            Title = "آزمون قواعد",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<Guid> SeedAttemptAsync(
        Guid employeeId,
        double totalScore,
        Guid? evaluatorId = null,
        string evaluationType = EvaluationTypes.Self)
    {
        var assessmentId = await SeedAssessmentAsync();
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationType = evaluationType,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = totalScore
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code + "-" + (++_seq),
            Title = title,
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<int> SeedEvidenceWithoutSubmitterAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var evidence = new AssessmentEvidence
        {
            EmployeeId = employeeId,
            EvidenceType = EvidenceTypes.Document,
            Title = "بدون ثبت‌کننده",
            RecordedAt = DateTime.UtcNow,
            RecordedBy = null,
            VerificationStatus = EvidenceVerificationStatuses.Pending
        };
        db.AssessmentEvidences.Add(evidence);
        await db.SaveChangesAsync();
        return evidence.Id;
    }

    private async Task<int> SeedExpiredEvidenceAsync(
        Guid employeeId,
        Guid? attemptId,
        string status,
        DateTime validUntil,
        Guid? competencyId = null,
        string title = "منقضی")
    {
        await using var db = _store.Open();
        var evidence = new AssessmentEvidence
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            CompetencyId = competencyId,
            EvidenceType = EvidenceTypes.Document,
            Title = title,
            RecordedAt = DateTime.UtcNow.AddDays(-10),
            RecordedBy = "ثبت‌کننده قدیمی",
            VerificationStatus = status,
            VerifiedBy = status == EvidenceVerificationStatuses.Verified ? "بازبین قدیمی" : null,
            VerifiedAt = status == EvidenceVerificationStatuses.Verified ? DateTime.UtcNow.AddDays(-9) : null,
            ValidUntil = validUntil
        };
        db.AssessmentEvidences.Add(evidence);
        await db.SaveChangesAsync();
        return evidence.Id;
    }

    private static void SignInSubmitter()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "rules-submitter",
            DisplayName = "ثبت‌کننده قواعد",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInReviewer()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "rules-reviewer",
            DisplayName = "بازبین قواعد",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInScorer(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "rules-scorer",
            DisplayName = "نمره‌دهنده قواعد",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInIndependentReviewer(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "rules-appeal-reviewer",
            DisplayName = "بازبین اعتراض",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInSelf(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "rules-self",
            DisplayName = "کاربر خود",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
    }

    private static void SignInWithoutEvidencePermissions()
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "rules-no-evidence",
            DisplayName = "بدون مجوز مدرک",
            Roles = new[] { AppRoles.Viewer }
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.EmployeesRead }, lastAdminSafety: false);
    }

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();

        public EncryptedLoggingStatus GetStatus() => new();

        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void ReloadSettings()
        {
        }

        public void Dispose()
        {
        }
    }

    private static void SignInWithoutAppealPermissions()
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "rules-no-appeal",
            DisplayName = "بدون مجوز اعتراض",
            Roles = new[] { AppRoles.Viewer }
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.EmployeesRead }, lastAdminSafety: false);
    }
}
