using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Peer-attempt evidence hides RecordedBy and VerifiedBy with the same confidentiality
/// rule as peer assessors. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class PeerEvidenceNameConfidentialityTests : IAsyncLifetime
{
    private const string RecorderName = "ثبت‌کننده همتا";
    private const string ReviewerName = "بازبین همتا";
    private const string Hidden = AssessmentAssessorRules.ConfidentialAssessorLabel;

    private SqlitePersonnelStore _store = null!;
    private AssessmentEvidenceService _service = null!;
    private AssessmentEvidenceExecutionWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _service = new AssessmentEvidenceService(_store.Factory());
        _workspace = new AssessmentEvidenceExecutionWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData("hr")]
    [InlineData("admin")]
    [InlineData("department-manager")]
    [InlineData("viewer")]
    [InlineData("employee")]
    [InlineData("assessed-employee")]
    [InlineData("assessed-hr")]
    [InlineData("assessed-admin")]
    [InlineData("recorder")]
    [InlineData("reviewer")]
    [InlineData("hr-unlinked")]
    [InlineData("recorder-assessed")]
    public async Task PeerAttempt_ServiceListAndWorkspaceRow_HideOrShowNamesByRole(string viewer)
    {
        var seeded = await SeedVerifiedPeerEvidenceAsync();
        SignInViewer(viewer, seeded);

        var listed = Assert.Single(await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.PeerAttemptId));
        AssertNames(listed.RecordedBy, listed.VerifiedBy, ExpectedRecordedBy(viewer), ExpectedVerifiedBy(viewer));

        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = seeded.EmployeeId });
        var row = Assert.Single(snapshot.EvidenceItems, item => item.Id == seeded.EvidenceId);
        AssertNames(row.RecordedBy, row.VerifiedBy, ExpectedRecordedBy(viewer), ExpectedVerifiedBy(viewer));
    }

    [Theory]
    [InlineData("hr")]
    [InlineData("admin")]
    [InlineData("department-manager")]
    [InlineData("viewer")]
    [InlineData("employee")]
    [InlineData("assessed-employee")]
    [InlineData("assessed-hr")]
    [InlineData("assessed-admin")]
    [InlineData("recorder")]
    [InlineData("reviewer")]
    [InlineData("hr-unlinked")]
    [InlineData("recorder-assessed")]
    public async Task NonPeerAttemptsAndNoAttempt_LeaveNamesUnchangedForEveryRole(string viewer)
    {
        var employeeId = await SeedEmployeeAsync();
        var otherId = await SeedEmployeeAsync();
        SignInNamed("peer-recorder", RecorderName, AppRoles.Hr);
        var managerAttempt = await SeedAttemptAsync(employeeId, EvaluationTypes.Manager, otherId);
        var selfAttempt = await SeedAttemptAsync(employeeId, EvaluationTypes.Self, employeeId);
        var threeSixtyAttempt = await SeedAttemptAsync(employeeId, EvaluationTypes.ThreeSixty, otherId);
        var examAttempt = await SeedAttemptAsync(employeeId, EvaluationTypes.TechnicalExam, otherId);

        var manager = await RecordAndVerifyAsync(employeeId, managerAttempt, "مدیر");
        var self = await RecordAndVerifyAsync(employeeId, selfAttempt, "خود");
        var threeSixty = await RecordAndVerifyAsync(employeeId, threeSixtyAttempt, "۳۶۰");
        var exam = await RecordAndVerifyAsync(employeeId, examAttempt, "فنی");
        var none = await RecordAndVerifyAsync(employeeId, attemptId: null, "بدون تلاش");

        SignInViewer(viewer, new SeededPeerEvidence(employeeId, Guid.Empty, 0, otherId));

        foreach (var evidenceId in new[] { manager, self, threeSixty, exam, none })
        {
            var listed = Assert.Single(await _service.ListEvidenceAsync(employeeId: employeeId), item => item.Id == evidenceId);
            Assert.Equal(RecorderName, listed.RecordedBy);
            Assert.Equal(ReviewerName, listed.VerifiedBy);
        }

        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employeeId });
        Assert.Equal(5, snapshot.EvidenceItems.Count);
        Assert.All(snapshot.EvidenceItems, row =>
        {
            Assert.Equal(RecorderName, row.RecordedBy);
            Assert.Equal(ReviewerName, row.VerifiedBy);
        });
    }

    [Fact]
    public async Task RecordVerifyAndList_LeaveStoredPeerNamesUnchanged()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employeeId, EvaluationTypes.Peer, assessorId);

        SignInNamed("peer-recorder", RecorderName, AppRoles.Employee, employeeId);
        var recorded = await _service.RecordEvidenceAsync(
            employeeId, EvidenceTypes.Document, "مدرک همتا", attemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);
        Assert.Null(recorded.VerifiedBy);
        await AssertStoredNamesAsync(recorded.Id, RecorderName, verifiedBy: null);

        SignInNamed("peer-recorder", RecorderName, AppRoles.Employee, employeeId);
        var listedAfterRecord = Assert.Single(await _service.ListEvidenceAsync(employeeId: employeeId, attemptId: attemptId));
        Assert.Equal(Hidden, listedAfterRecord.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, RecorderName, verifiedBy: null);

        SignInNamed("peer-reviewer", ReviewerName, AppRoles.Hr);
        var verified = await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(RecorderName, verified.RecordedBy);
        Assert.Equal(ReviewerName, verified.VerifiedBy);
        await AssertStoredNamesAsync(recorded.Id, RecorderName, ReviewerName);

        var listedAfterVerify = Assert.Single(await _service.ListEvidenceAsync(employeeId: employeeId, attemptId: attemptId));
        Assert.Equal(RecorderName, listedAfterVerify.RecordedBy);
        Assert.Equal(ReviewerName, listedAfterVerify.VerifiedBy);
        await AssertStoredNamesAsync(recorded.Id, RecorderName, ReviewerName);
    }

    [Fact]
    public async Task WorkspaceWrappers_ReturnHiddenPeerNamesWithoutWritingTheLabel()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employeeId, EvaluationTypes.Peer, assessorId);

        SignInNamed("peer-recorder", RecorderName, AppRoles.Hr, employeeId);
        var recorded = await _workspace.RecordEvidenceAsync(new EvidenceFormDraft
        {
            EmployeeId = employeeId,
            EvidenceType = EvidenceTypes.Document,
            Title = "ثبت فضای کار",
            AttemptId = attemptId
        });
        Assert.Equal(Hidden, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, RecorderName, verifiedBy: null);

        var linked = await _workspace.AddDocumentLinkAsync(new DocumentLinkFormDraft
        {
            EmployeeId = employeeId,
            Title = "پیوند فضای کار",
            AttemptId = attemptId,
            ReferencePathOrUrl = "https://docs.example.com/peer.pdf"
        });
        Assert.Equal(Hidden, linked.RecordedBy);
        await AssertStoredNamesAsync(linked.Id, RecorderName, verifiedBy: null);

        SignInNamed("peer-assessed-admin", "مدیر ارزیابی‌شونده", AppRoles.Admin, employeeId);
        var reviewed = await _workspace.ReviewEvidenceAsync(
            recorded.Id, EvidenceVerificationStatuses.Verified, "یادداشت مدیر ارزیابی‌شونده");
        Assert.Equal(Hidden, reviewed.RecordedBy);
        Assert.Equal(Hidden, reviewed.VerifiedBy);
        await AssertStoredNamesAsync(recorded.Id, RecorderName, "مدیر ارزیابی‌شونده");
    }

    [Fact]
    public async Task EmptyPeerNameFields_StayEmpty()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employeeId, EvaluationTypes.Peer, assessorId);
        SignInHr();
        var recorded = await _service.RecordEvidenceAsync(
            employeeId, EvidenceTypes.Document, "بدون بازبین", attemptId);

        SignInNamed("peer-assessed", "کارمند ارزیابی‌شونده", AppRoles.Employee, employeeId);
        var listed = Assert.Single(await _service.ListEvidenceAsync(employeeId: employeeId, attemptId: attemptId));
        Assert.Equal(Hidden, listed.RecordedBy);
        Assert.Null(listed.VerifiedBy);

        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employeeId });
        var row = Assert.Single(snapshot.EvidenceItems, item => item.Id == recorded.Id);
        Assert.Equal(Hidden, row.RecordedBy);
        Assert.Equal("—", row.VerifiedBy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NonHrWriter_PeerEligibilityMatchesNonPeer_AndVerifyAgrees(bool anotherReviewerExists)
    {
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var peerAttempt = await SeedAttemptAsync(employeeId, EvaluationTypes.Peer, assessorId);
        var managerAttempt = await SeedAttemptAsync(employeeId, EvaluationTypes.Manager, assessorId);

        await SeedAccountAsync("peer-manager", "مدیر دپارتمان شواهد", AppRoles.DepartmentManager, employeeId: null);
        if (anotherReviewerExists)
            await SeedAccountAsync("peer-other-writer", "بازبین دیگر", AppRoles.Hr, employeeId: null);

        SignInNamed("peer-manager", "مدیر دپارتمان شواهد", AppRoles.DepartmentManager);
        var peer = await _service.RecordEvidenceAsync(
            employeeId, EvidenceTypes.Document, "همتا برای صلاحیت", peerAttempt);
        var manager = await _service.RecordEvidenceAsync(
            employeeId, EvidenceTypes.WorkSample, "مدیر برای صلاحیت", managerAttempt);

        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employeeId });
        var peerRow = Assert.Single(snapshot.EvidenceItems, item => item.Id == peer.Id);
        var managerRow = Assert.Single(snapshot.EvidenceItems, item => item.Id == manager.Id);

        Assert.Equal(managerRow.CanVerify, peerRow.CanVerify);
        Assert.Equal(managerRow.CanReject, peerRow.CanReject);
        Assert.Equal(managerRow.ReviewBlockedReason, peerRow.ReviewBlockedReason);
        Assert.Equal(managerRow.SelfReviewHint, peerRow.SelfReviewHint);
        Assert.Equal("مدیر دپارتمان شواهد", peerRow.RecordedBy);
        Assert.Equal("مدیر دپارتمان شواهد", managerRow.RecordedBy);

        if (anotherReviewerExists)
        {
            Assert.False(peerRow.CanVerify);
            Assert.False(peerRow.CanReject);
            Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, peerRow.ReviewBlockedReason);
            var blocked = await Assert.ThrowsAsync<InvalidOperationException>(
                () => _service.VerifyEvidenceAsync(peer.Id, EvidenceVerificationStatuses.Verified));
            Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, blocked.Message);
            await AssertStoredNamesAsync(peer.Id, "مدیر دپارتمان شواهد", verifiedBy: null);
        }
        else
        {
            Assert.True(peerRow.CanVerify);
            Assert.True(peerRow.CanReject);
            Assert.Equal(AssessmentEvidenceService.SelfReviewHintMessage, peerRow.SelfReviewHint);
            var missingNote = await Assert.ThrowsAsync<InvalidOperationException>(
                () => _service.VerifyEvidenceAsync(peer.Id, EvidenceVerificationStatuses.Verified));
            Assert.Equal(AssessmentEvidenceService.MissingSelfReviewNoteMessage, missingNote.Message);

            var audit = new CapturingAuditLogger();
            EncryptedAudit.Current = audit;
            var reviewed = await _service.VerifyEvidenceAsync(
                peer.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت مدیر دپارتمان");
            Assert.Equal(EvidenceVerificationStatuses.Verified, reviewed.VerificationStatus);
            Assert.Equal("مدیر دپارتمان شواهد", reviewed.RecordedBy);
            Assert.Equal("مدیر دپارتمان شواهد", reviewed.VerifiedBy);
            await AssertStoredNamesAsync(peer.Id, "مدیر دپارتمان شواهد", "مدیر دپارتمان شواهد");
        }
    }

    [Fact]
    public async Task CriterionList_DoesNotCarryPeerEvidenceNames()
    {
        var seeded = await SeedVerifiedPeerEvidenceAsync();
        SignInNamed("peer-assessed", "کارمند ارزیابی‌شونده", AppRoles.Employee, seeded.EmployeeId);
        var groups = await _service.ListEvidenceByCriterionAsync(seeded.EmployeeId, seeded.PeerAttemptId);
        var item = Assert.Single(groups.SelectMany(group => group.Evidence), row => row.EvidenceId == seeded.EvidenceId);
        Assert.Equal("مدرک همتا", item.Title);
        var names = typeof(CriterionEvidenceItem).GetProperties().Select(property => property.Name).ToArray();
        Assert.DoesNotContain("RecordedBy", names);
        Assert.DoesNotContain("VerifiedBy", names);
    }

    [Fact]
    public async Task EvidenceSearch_DoesNotMatchRecorderOrReviewerNames()
    {
        var seeded = await SeedVerifiedPeerEvidenceAsync();
        SignInNamed("peer-assessed", "کارمند ارزیابی‌شونده", AppRoles.Employee, seeded.EmployeeId);

        var byRecorder = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = seeded.EmployeeId, SearchText = RecorderName });
        Assert.Empty(byRecorder.EvidenceItems);

        var byReviewer = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = seeded.EmployeeId, SearchText = ReviewerName });
        Assert.Empty(byReviewer.EvidenceItems);
    }

    private async Task<SeededPeerEvidence> SeedVerifiedPeerEvidenceAsync()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employeeId, EvaluationTypes.Peer, assessorId);
        SignInNamed("peer-recorder", RecorderName, AppRoles.Hr);
        var recorded = await _service.RecordEvidenceAsync(
            employeeId, EvidenceTypes.Document, "مدرک همتا", attemptId);
        SignInNamed("peer-reviewer", ReviewerName, AppRoles.Hr);
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        return new SeededPeerEvidence(employeeId, attemptId, recorded.Id, assessorId);
    }

    private async Task<int> RecordAndVerifyAsync(Guid employeeId, Guid? attemptId, string title)
    {
        SignInNamed("peer-recorder", RecorderName, AppRoles.Hr);
        var recorded = await _service.RecordEvidenceAsync(
            employeeId, EvidenceTypes.Document, title, attemptId);
        SignInNamed("peer-reviewer", ReviewerName, AppRoles.Hr);
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        return recorded.Id;
    }

    private static void AssertNames(string? recordedBy, string? verifiedBy, string? expectedRecordedBy, string? expectedVerifiedBy)
    {
        Assert.Equal(expectedRecordedBy, recordedBy);
        Assert.Equal(expectedVerifiedBy, verifiedBy);
    }

    private static string ExpectedRecordedBy(string viewer) => viewer switch
    {
        "hr" or "admin" or "hr-unlinked" or "recorder" => RecorderName,
        "recorder-assessed" => Hidden,
        _ => Hidden
    };

    private static string ExpectedVerifiedBy(string viewer) => viewer switch
    {
        "hr" or "admin" or "hr-unlinked" or "reviewer" => ReviewerName,
        _ => Hidden
    };

    private void SignInViewer(string viewer, SeededPeerEvidence seeded)
    {
        PermissionRuntime.Clear();
        switch (viewer)
        {
            case "hr":
                SignInNamed("peer-hr", "منابع انسانی بیننده", AppRoles.Hr, Guid.NewGuid());
                break;
            case "admin":
                SignInNamed("peer-admin", "مدیر سامانه بیننده", AppRoles.Admin, Guid.NewGuid());
                break;
            case "department-manager":
                SignInNamed("peer-dept", "مدیر دپارتمان بیننده", AppRoles.DepartmentManager, Guid.NewGuid());
                break;
            case "viewer":
                SignInNamed("peer-viewer", "بیننده شواهد", AppRoles.Viewer, Guid.NewGuid());
                break;
            case "employee":
                SignInDirectoryReader("peer-other-employee", "کارمند دیگر", AppRoles.Employee, Guid.NewGuid());
                break;
            case "assessed-employee":
                SignInNamed("peer-assessed", "کارمند ارزیابی‌شونده", AppRoles.Employee, seeded.EmployeeId);
                break;
            case "assessed-hr":
                SignInNamed("peer-assessed-hr", "منابع انسانی ارزیابی‌شونده", AppRoles.Hr, seeded.EmployeeId);
                break;
            case "assessed-admin":
                SignInNamed("peer-assessed-admin", "مدیر ارزیابی‌شونده", AppRoles.Admin, seeded.EmployeeId);
                break;
            case "recorder":
                SignInNamed("peer-recorder", RecorderName, AppRoles.Viewer, Guid.NewGuid());
                break;
            case "reviewer":
                SignInNamed("peer-reviewer", ReviewerName, AppRoles.Viewer, Guid.NewGuid());
                break;
            case "hr-unlinked":
                SignInNamed("peer-hr-unlinked", "منابع انسانی بدون کارمند", AppRoles.Hr);
                break;
            case "recorder-assessed":
                SignInNamed("peer-recorder", RecorderName, AppRoles.Employee, seeded.EmployeeId);
                break;
            default:
                throw new InvalidOperationException(viewer);
        }
    }

    private async Task AssertStoredNamesAsync(int evidenceId, string? recordedBy, string? verifiedBy)
    {
        await using var db = _store.Open();
        var stored = await db.AssessmentEvidences.AsNoTracking().SingleAsync(item => item.Id == evidenceId);
        Assert.Equal(recordedBy, stored.RecordedBy);
        Assert.Equal(verifiedBy, stored.VerifiedBy);
        Assert.NotEqual(Hidden, stored.RecordedBy);
        if (stored.VerifiedBy != null)
            Assert.NotEqual(Hidden, stored.VerifiedBy);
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
        var employee = SqlitePersonnelStore.NewEmployee($"410000{seq:D4}", $"peer-ev-{seq}@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedAttemptAsync(Guid employeeId, string evaluationType, Guid? assessorId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "PEEREV-" + (++_seq),
            Title = "آزمون مدرک همتا",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        });
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = assessorId,
            EvaluationType = evaluationType,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            SubmittedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task SeedAccountAsync(string username, string displayName, string roleName, Guid? employeeId)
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

        if (await db.AppUsers.AnyAsync(item => item.Username == username))
            return;

        var roleId = await db.Roles.Where(item => item.Name == roleName).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = displayName,
            EmployeeId = employeeId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
    }

    private static void SignInHr()
        => SignInNamed("peer-hr-seed", "منابع انسانی", AppRoles.Hr);

    private static void SignInNamed(string username, string displayName, string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = username,
            DisplayName = displayName,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
    }

    private static void SignInDirectoryReader(string username, string displayName, string role, Guid employeeId)
    {
        var userId = Guid.NewGuid();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = username,
            DisplayName = displayName,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
        PermissionRuntime.Replace(
            userId,
            new[] { PermissionKeys.EmployeesRead, PermissionKeys.AssessmentsRead },
            lastAdminSafety: false);
    }

    private sealed record SeededPeerEvidence(Guid EmployeeId, Guid PeerAttemptId, int EvidenceId, Guid AssessorId);

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public EncryptedLoggingStatus GetStatus() => new() { Enabled = true, HasPublicKey = true, IsOperational = true };

        public void Write(EncryptedAuditWrite entry)
        {
        }

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void ReloadSettings()
        {
        }

        public void Dispose()
        {
        }
    }
}
