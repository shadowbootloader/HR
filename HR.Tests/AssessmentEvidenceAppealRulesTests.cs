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
    public async Task MissingSubmitter_BlocksVerifyAndReject()
    {
        var employee = await SeedEmployeeAsync();
        var evidenceId = await SeedEvidenceWithoutSubmitterAsync(employee);
        SignInReviewer();

        var verify = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(evidenceId, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.MissingSubmitterMessage, verify.Message);

        var reject = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(
                evidenceId, EvidenceVerificationStatuses.Rejected, rejectReason: "دلیل"));
        Assert.Equal(AssessmentEvidenceService.MissingSubmitterMessage, reject.Message);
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

    [Fact]
    public async Task MissingOriginalScorer_BlocksAppealReview()
    {
        var employeeId = await SeedEmployeeAsync();
        var reviewerId = await SeedEmployeeAsync();
        var assessmentId = await SeedAssessmentAsync();
        var attemptId = await SeedAttemptAsync(
            employeeId, totalScore: 60, evaluatorId: null, evaluationType: EvaluationTypes.Manager);
        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض بدون ارزیاب"
        });

        SignInIndependentReviewer(reviewerId);
        var assign = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.AssignReviewerAsync(appeal.Id, reviewerId));
        Assert.Equal(GovernanceAndIdpService.MissingOriginalScorerMessage, assign.Message);
        var resolve = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _governance.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "بدون نمره‌دهنده"
            }));
        Assert.Equal(GovernanceAndIdpService.MissingOriginalScorerMessage, resolve.Message);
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
