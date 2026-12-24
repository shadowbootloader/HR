using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Append-only evidence decision history. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentEvidenceHistoryTests : IAsyncLifetime
{
    private const string Hidden = AssessmentAssessorRules.ConfidentialAssessorLabel;
    private const string UniqueDisplay = "نام یکتای تاریخچه";
    private const string SharedDisplay = "نام مشترک تاریخچه";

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

    [Fact]
    public void HistoryMessages_CoverPendingDecidedAndIncompleteFirstRow()
    {
        Assert.Equal(
            AssessmentEvidenceHistoryMessages.PendingWithoutDecision,
            AssessmentEvidenceHistoryMessages.EmptyHistoryMessage(EvidenceVerificationStatuses.Pending, 0));
        Assert.Equal(
            AssessmentEvidenceHistoryMessages.DecidedWithoutHistory,
            AssessmentEvidenceHistoryMessages.EmptyHistoryMessage(EvidenceVerificationStatuses.Verified, 0));
        Assert.Equal(
            AssessmentEvidenceHistoryMessages.DecidedWithoutHistory,
            AssessmentEvidenceHistoryMessages.EmptyHistoryMessage(EvidenceVerificationStatuses.Rejected, 0));
        Assert.Null(AssessmentEvidenceHistoryMessages.EmptyHistoryMessage(EvidenceVerificationStatuses.Verified, 1));
        Assert.Equal(
            AssessmentEvidenceHistoryMessages.EarlierDecisionsNotRecorded,
            AssessmentEvidenceHistoryMessages.IncompleteHistoryMessage(EvidenceVerificationStatuses.Verified, 1));
        Assert.Equal(
            AssessmentEvidenceHistoryMessages.EarlierDecisionsNotRecorded,
            AssessmentEvidenceHistoryMessages.IncompleteHistoryMessage(null, 1));
        Assert.Null(AssessmentEvidenceHistoryMessages.IncompleteHistoryMessage(EvidenceVerificationStatuses.Pending, 1));
        Assert.Equal(
            "این شاهد پیش از راه‌اندازی تاریخچه بررسی شده است؛ سابقه‌ای برای آن ثبت نشده است.",
            AssessmentEvidenceHistoryMessages.DecidedWithoutHistory);
    }

    [Fact]
    public void FormatDateTime_ConvertsStoredUtcClockTimeToLocal()
    {
        var unspecifiedUtc = new DateTime(2026, 3, 21, 8, 15, 0, DateTimeKind.Unspecified);
        var expected = EvidenceExecutionUiLabels.ToPersianDigits(
            unspecifiedUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm"));
        Assert.Equal(expected, EvidenceExecutionUiLabels.FormatDateTime(unspecifiedUtc));
        Assert.Equal("—", EvidenceExecutionUiLabels.FormatDateTime(null));
        Assert.Equal(
            EvidenceExecutionUiLabels.ToPersianDigits(unspecifiedUtc.ToString("yyyy/MM/dd")),
            EvidenceExecutionUiLabels.FormatDate(unspecifiedUtc));
    }

    [Fact]
    public void HistoryLoad_RejectsStaleClicksAndPageReloads()
    {
        Assert.True(AssessmentEvidenceHistoryLoad.ShouldApply(4, 4, 2, 2, 7, 7, historyStillOpen: true));
        Assert.False(AssessmentEvidenceHistoryLoad.ShouldApply(4, 5, 2, 2, 7, 7, historyStillOpen: true));
        Assert.False(AssessmentEvidenceHistoryLoad.ShouldApply(4, 4, 2, 3, 7, 7, historyStillOpen: true));
        Assert.False(AssessmentEvidenceHistoryLoad.ShouldApply(4, 4, 2, 2, 7, 8, historyStillOpen: true));
        Assert.False(AssessmentEvidenceHistoryLoad.ShouldApply(4, 4, 2, 2, 7, 7, historyStillOpen: false));
    }

    [Fact]
    public async Task RecordEvidence_DoesNotWriteAHistoryRow()
    {
        var employee = await SeedEmployeeAsync();
        var recorded = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "ثبت بدون سابقه");
        Assert.Equal(0, await CountEventsAsync(recorded.Id));
    }

    [Fact]
    public async Task VerifyRejectAndSelfReview_EachWriteOneMatchingRow()
    {
        var employee = await SeedEmployeeAsync();
        var verifyItem = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "تأیید عادی");
        var rejectItem = await _service.RecordEvidenceAsync(employee, EvidenceTypes.WorkSample, "رد عادی");
        SignInReviewer();

        var verified = await _service.VerifyEvidenceAsync(
            verifyItem.Id, EvidenceVerificationStatuses.Verified, rejectReason: "  یادداشت ذخیره‌نشده  ");
        Assert.False(_service.NoteWasUsed);
        var verifyEvent = Assert.Single(await LoadEventsAsync(verifyItem.Id));
        Assert.Equal(EvidenceVerificationStatuses.Pending, verifyEvent.FromStatus);
        Assert.Equal(EvidenceVerificationStatuses.Verified, verifyEvent.ToStatus);
        Assert.Equal(verified.VerifiedBy, verifyEvent.Actor);
        Assert.Equal(verified.VerifiedAt, verifyEvent.OccurredAt);
        Assert.Null(verifyEvent.Reason);
        Assert.Null(verifyEvent.SelfReviewNote);

        var rejected = await _service.VerifyEvidenceAsync(
            rejectItem.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "  مدرک ناقص  ");
        Assert.True(_service.NoteWasUsed);
        var rejectEvent = Assert.Single(await LoadEventsAsync(rejectItem.Id));
        Assert.Equal(EvidenceVerificationStatuses.Pending, rejectEvent.FromStatus);
        Assert.Equal(EvidenceVerificationStatuses.Rejected, rejectEvent.ToStatus);
        Assert.Equal(rejected.VerifiedBy, rejectEvent.Actor);
        Assert.Equal(rejected.VerifiedAt, rejectEvent.OccurredAt);
        Assert.Equal("مدرک ناقص", rejectEvent.Reason);
        Assert.Null(rejectEvent.SelfReviewNote);

        var selfVerify = await SeedSelfReviewEvidenceAsync("خودتأیید");
        EncryptedAudit.Current = new CapturingAuditLogger();
        SignInHrLinked(selfVerify.EmployeeId);
        var selfVerified = await _service.VerifyEvidenceAsync(
            selfVerify.Id, EvidenceVerificationStatuses.Verified, rejectReason: "  یادداشت تأیید خود  ");
        Assert.True(_service.NoteWasUsed);
        var selfVerifyEvent = Assert.Single(await LoadEventsAsync(selfVerify.Id));
        Assert.Equal(selfVerified.VerifiedBy, selfVerifyEvent.Actor);
        Assert.Equal(selfVerified.VerifiedAt, selfVerifyEvent.OccurredAt);
        Assert.Null(selfVerifyEvent.Reason);
        Assert.Equal("یادداشت تأیید خود", selfVerifyEvent.SelfReviewNote);

        var selfReject = await SeedSelfReviewEvidenceAsync("خودرد");
        SignInHrLinked(selfReject.EmployeeId);
        var selfRejected = await _service.VerifyEvidenceAsync(
            selfReject.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "  یادداشت رد خود  ");
        var selfRejectEvent = Assert.Single(await LoadEventsAsync(selfReject.Id));
        Assert.Equal(EvidenceVerificationStatuses.Rejected, selfRejectEvent.ToStatus);
        Assert.Equal(selfRejected.VerifiedBy, selfRejectEvent.Actor);
        Assert.Equal(selfRejected.VerifiedAt, selfRejectEvent.OccurredAt);
        Assert.Null(selfRejectEvent.Reason);
        Assert.Equal("یادداشت رد خود", selfRejectEvent.SelfReviewNote);
    }

    [Fact]
    public async Task SecondDecision_AddsARowAndLeavesTheFirstUnchanged()
    {
        var employee = await SeedEmployeeAsync();
        var recorded = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "دو تصمیم");
        SignInReviewer();
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        var first = Assert.Single(await LoadEventsAsync(recorded.Id));
        var snapshot = Snapshot(first);

        await _service.VerifyEvidenceAsync(
            recorded.Id, EvidenceVerificationStatuses.Verified, rejectReason: "تأیید دوباره");
        var rows = await LoadEventsAsync(recorded.Id);
        Assert.Equal(2, rows.Count);
        Assert.Equal(snapshot, Snapshot(rows[0]));
        Assert.Equal(EvidenceVerificationStatuses.Verified, rows[1].FromStatus);
        Assert.Equal(EvidenceVerificationStatuses.Verified, rows[1].ToStatus);
        Assert.Null(rows[1].Reason);
        Assert.Null(rows[1].SelfReviewNote);
    }

    [Fact]
    public async Task RefusedReview_FailingSave_AndUnconfirmedSelfReview_LeaveNoRowAndNoStatusChange()
    {
        var employee = await SeedEmployeeAsync();
        await SeedHrAccountAsync("history-hr", "مدارک منابع انسانی");
        await SeedHrAccountAsync("history-reviewer", "بازبین تاریخچه");
        SignInHrLinked(employee);
        var blocked = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "رد شده قبل از ذخیره");
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(blocked.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, refused.Message);
        await AssertUnchangedPendingAsync(blocked.Id);

        SignInReviewer();
        var pending = await _service.RecordEvidenceAsync(employee, EvidenceTypes.WorkSample, "رد بدون دلیل");
        SignInReviewer();
        var missingReason = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "  "));
        Assert.Equal(AssessmentEvidenceService.MissingRejectReasonMessage, missingReason.Message);
        await AssertUnchangedPendingAsync(pending.Id);

        SignInHr();
        var saveFailItem = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Approval, "ذخیره ناموفق");
        var failing = new AssessmentEvidenceService(_store.Factory(new FailOnSaveChangesInterceptor(1)));
        SignInReviewer();
        var saveFailed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => failing.VerifyEvidenceAsync(saveFailItem.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal("forced-assessment-persistence-failure", saveFailed.Message);
        await AssertUnchangedPendingAsync(saveFailItem.Id);

        var selfItem = await SeedSelfReviewEvidenceAsync("خودبازبینی ناموفق");
        EncryptedAudit.Current = null;
        SignInHrLinked(selfItem.EmployeeId);
        var unconfirmed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.VerifyEvidenceAsync(
                selfItem.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت خودبازبینی"));
        Assert.Equal(AssessmentEvidenceService.SelfReviewAuditUnconfirmedMessage, unconfirmed.Message);
        Assert.False(_service.NoteWasUsed);
        await AssertUnchangedPendingAsync(selfItem.Id);
    }

    [Fact]
    public async Task HistoryRead_RefusesMissingPermissionAndOutOfScopeIds()
    {
        var own = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var ownEvidence = await _service.RecordEvidenceAsync(own, EvidenceTypes.Document, "خود");
        var otherEvidence = await _service.RecordEvidenceAsync(other, EvidenceTypes.WorkSample, "دیگر");
        SignInReviewer();
        await _service.VerifyEvidenceAsync(ownEvidence.Id, EvidenceVerificationStatuses.Verified);
        await _service.VerifyEvidenceAsync(otherEvidence.Id, EvidenceVerificationStatuses.Verified);

        AuthSession.ResetForTests();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.GetEvidenceHistoryAsync(ownEvidence.Id));

        SignInDirectoryWithoutAssessmentsRead(own);
        Assert.Single((await _service.GetEvidenceHistoryAsync(ownEvidence.Id)).Events);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.GetEvidenceHistoryAsync(otherEvidence.Id));

        SignInDirectoryWithoutAssessmentsRead(employeeId: null);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.GetEvidenceHistoryAsync(ownEvidence.Id));

        SignInSelfScoped(own);
        var ownHistory = await _service.GetEvidenceHistoryAsync(ownEvidence.Id);
        Assert.Equal(ownEvidence.Id, ownHistory.EvidenceId);
        Assert.Single(ownHistory.Events);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.GetEvidenceHistoryAsync(otherEvidence.Id));

        SignInEmployeeReader(own);
        Assert.Single((await _service.GetEvidenceHistoryAsync(ownEvidence.Id)).Events);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.GetEvidenceHistoryAsync(otherEvidence.Id));

        SignInDepartmentManager();
        var listed = await _service.ListEvidenceAsync(employeeId: other);
        Assert.Contains(listed, item => item.Id == otherEvidence.Id);
        Assert.Single((await _service.GetEvidenceHistoryAsync(otherEvidence.Id)).Events);
    }

    [Theory]
    [InlineData("hr", true)]
    [InlineData("admin", true)]
    [InlineData("unique-own", true)]
    [InlineData("shared-display", false)]
    [InlineData("deactivated-twin", false)]
    public async Task HistoryActor_FollowsPeerNameRules(string viewer, bool visible)
    {
        var seeded = await SeedPeerHistoryAsync(viewer);
        SignInHistoryViewer(viewer, seeded);
        var history = await _service.GetEvidenceHistoryAsync(seeded.EvidenceId);
        var row = Assert.Single(history.Events);
        Assert.Equal(visible ? seeded.ReviewerName : Hidden, row.Actor);
        await AssertStoredActorAsync(seeded.EvidenceId, seeded.ReviewerName);
    }

    [Theory]
    [InlineData("Mystery")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UnknownOrBlankEvaluationType_HidesHistoryActorFromNonHr(string evaluationType)
    {
        var employee = await SeedEmployeeAsync();
        var assessor = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employee, evaluationType, assessor);
        var recorder = await SeedAccountAsync("hist-unknown-recorder", "ثبت‌کننده ناشناس", AppRoles.Hr);
        var reviewer = await SeedAccountAsync("hist-unknown-reviewer", "بازبین ناشناس", AppRoles.Hr);
        SignInAccount(recorder, "hist-unknown-recorder", "ثبت‌کننده ناشناس", AppRoles.Hr);
        var recorded = await _service.RecordEvidenceAsync(
            employee, EvidenceTypes.Document, "نوع ناشناس", attemptId);
        SignInAccount(reviewer, "hist-unknown-reviewer", "بازبین ناشناس", AppRoles.Hr);
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);

        SignInNamed("hist-unknown-viewer", "بیننده نوع ناشناس", AppRoles.DepartmentManager);
        var hidden = Assert.Single((await _service.GetEvidenceHistoryAsync(recorded.Id)).Events);
        Assert.Equal(Hidden, hidden.Actor);

        SignInHr();
        var shown = Assert.Single((await _service.GetEvidenceHistoryAsync(recorded.Id)).Events);
        Assert.Equal("بازبین ناشناس", shown.Actor);
    }

    [Fact]
    public async Task EvidenceWithoutAttempt_ShowsHistoryActorAsMaskEvidenceDoes()
    {
        var employee = await SeedEmployeeAsync();
        var recorded = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "بدون تلاش");
        SignInReviewer();
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);

        SignInNamed("hist-viewer", "بیننده تاریخچه", AppRoles.Viewer);
        var history = Assert.Single((await _service.GetEvidenceHistoryAsync(recorded.Id)).Events);
        Assert.Equal("بازبین تاریخچه", history.Actor);

        var evidence = new AssessmentEvidence
        {
            EmployeeId = employee,
            AttemptId = null,
            RecordedBy = "مدارک منابع انسانی",
            VerifiedBy = "بازبین تاریخچه"
        };
        AssessmentAssessorRules.MaskEvidence(evidence, evaluationType: EvaluationTypes.Peer, Array.Empty<PeerEvidenceNameAccount>());
        Assert.Equal("بازبین تاریخچه", evidence.VerifiedBy);
    }

    [Fact]
    public async Task OlderEventByADifferentActor_IsMaskedIndependentlyOfVerifiedBy()
    {
        var seeded = await SeedPeerAttemptAsync();
        var firstReviewer = await SeedAccountAsync("hist-first-reviewer", "بازبین نخست", AppRoles.DepartmentManager);
        var secondReviewer = await SeedAccountAsync("hist-second-reviewer", UniqueDisplay, AppRoles.DepartmentManager);
        SignInHr();
        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "دو بازبین", seeded.AttemptId);
        SignInAccount(firstReviewer, "hist-first-reviewer", "بازبین نخست", AppRoles.DepartmentManager);
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        SignInAccount(secondReviewer, "hist-second-reviewer", UniqueDisplay, AppRoles.DepartmentManager);
        await _service.VerifyEvidenceAsync(
            recorded.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "رد دوم");

        var history = await _service.GetEvidenceHistoryAsync(recorded.Id);
        Assert.Equal(2, history.Events.Count);
        Assert.Equal(Hidden, history.Events[0].Actor);
        Assert.Equal(UniqueDisplay, history.Events[1].Actor);
        Assert.Null(history.Events[0].Text);
        Assert.Equal("رد دوم", history.Events[1].Text);
        await AssertStoredActorAsync(recorded.Id, "بازبین نخست", eventIndex: 0);
        await AssertStoredActorAsync(recorded.Id, UniqueDisplay, eventIndex: 1);

        await using var db = _store.Open();
        var stored = await db.AssessmentEvidences.AsNoTracking().SingleAsync(item => item.Id == recorded.Id);
        Assert.Equal(UniqueDisplay, stored.VerifiedBy);
    }

    [Fact]
    public async Task HistoryActorLookup_UsesEventActorWhenCurrentNamesAreBlank()
    {
        var seeded = await SeedPeerAttemptAsync();
        var reviewer = await SeedAccountAsync("hist-blank-reviewer", UniqueDisplay, AppRoles.DepartmentManager);
        SignInHr();
        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "بازیگر رویداد", seeded.AttemptId);
        SignInAccount(reviewer, "hist-blank-reviewer", UniqueDisplay, AppRoles.DepartmentManager);
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);

        await using (var db = _store.Open())
        {
            var evidence = await db.AssessmentEvidences.SingleAsync(item => item.Id == recorded.Id);
            evidence.RecordedBy = null;
            evidence.VerifiedBy = null;
            await db.SaveChangesAsync();
        }

        var history = Assert.Single((await _service.GetEvidenceHistoryAsync(recorded.Id)).Events);
        Assert.Equal(UniqueDisplay, history.Actor);
        await AssertStoredActorAsync(recorded.Id, UniqueDisplay);
    }

    [Fact]
    public async Task ReasonAndNote_AreReturnedOnlyToWritersWhoCanSeeTheActor()
    {
        var employee = await SeedEmployeeAsync();
        var assessor = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employee, EvaluationTypes.Peer, assessor);
        var recorded = await _service.RecordEvidenceAsync(
            employee, EvidenceTypes.Document, "متن محرمانه", attemptId);
        SignInReviewer();
        await _service.VerifyEvidenceAsync(
            recorded.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "دلیل با نام بازبین تاریخچه");

        SignInHr();
        var hr = Assert.Single((await _service.GetEvidenceHistoryAsync(recorded.Id)).Events);
        Assert.Equal("دلیل با نام بازبین تاریخچه", hr.Text);

        SignInNamed("hist-viewer-text", "بیننده متن", AppRoles.Viewer);
        var viewer = Assert.Single((await _service.GetEvidenceHistoryAsync(recorded.Id)).Events);
        Assert.Null(viewer.Text);

        SignInEmployeeReader(employee);
        var self = Assert.Single((await _service.GetEvidenceHistoryAsync(recorded.Id)).Events);
        Assert.Null(self.Text);

        var unique = await SeedAccountAsync("hist-text-owner", UniqueDisplay, AppRoles.DepartmentManager);
        SignInHr();
        var uniqueItem = await _service.RecordEvidenceAsync(
            employee, EvidenceTypes.WorkSample, "متن نام یکتا", attemptId);
        SignInAccount(unique, "hist-text-owner", UniqueDisplay, AppRoles.DepartmentManager);
        await _service.VerifyEvidenceAsync(
            uniqueItem.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "دلیل خود بازبین");
        var ownVisible = Assert.Single((await _service.GetEvidenceHistoryAsync(uniqueItem.Id)).Events);
        Assert.Equal(UniqueDisplay, ownVisible.Actor);
        Assert.Equal("دلیل خود بازبین", ownVisible.Text);

        SignInNamed("hist-other-writer", "نویسنده دیگر", AppRoles.DepartmentManager);
        var hiddenActor = Assert.Single((await _service.GetEvidenceHistoryAsync(uniqueItem.Id)).Events);
        Assert.Equal(Hidden, hiddenActor.Actor);
        Assert.Null(hiddenActor.Text);
    }

    [Fact]
    public async Task MissingHistory_ReturnsTheThreePersianMessagesWithoutInventingRows()
    {
        var employee = await SeedEmployeeAsync();
        var pending = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "هنوز بررسی نشده");
        var pendingHistory = await _service.GetEvidenceHistoryAsync(pending.Id);
        Assert.Empty(pendingHistory.Events);
        Assert.Equal(AssessmentEvidenceHistoryMessages.PendingWithoutDecision, pendingHistory.EmptyMessage);
        Assert.Null(pendingHistory.IncompleteHistoryMessage);

        var decided = await InsertDecidedEvidenceWithoutHistoryAsync(employee);
        var decidedHistory = await _service.GetEvidenceHistoryAsync(decided);
        Assert.Empty(decidedHistory.Events);
        Assert.Equal(AssessmentEvidenceHistoryMessages.DecidedWithoutHistory, decidedHistory.EmptyMessage);
        Assert.Equal(0, await CountEventsAsync(decided));

        var incomplete = await InsertHistoryStartingFromVerifiedAsync(employee);
        var incompleteHistory = await _service.GetEvidenceHistoryAsync(incomplete);
        Assert.Single(incompleteHistory.Events);
        Assert.Null(incompleteHistory.EmptyMessage);
        Assert.Equal(
            AssessmentEvidenceHistoryMessages.EarlierDecisionsNotRecorded,
            incompleteHistory.IncompleteHistoryMessage);
        Assert.Equal(1, await CountEventsAsync(incomplete));
    }

    [Fact]
    public async Task LoadSnapshot_DoesNotQueryTheHistoryTable()
    {
        var employee = await SeedEmployeeAsync();
        var recorded = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "بدون پرس‌وجوی تاریخچه");
        SignInReviewer();
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);

        var recorder = new HistoryTableInterceptor();
        var workspace = new AssessmentEvidenceExecutionWorkspaceService(_store.Factory(recorder));
        SignInHr();
        recorder.Watch();
        await workspace.LoadSnapshotAsync(evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employee });
        Assert.DoesNotContain(
            recorder.CommandTexts,
            sql => sql.Contains("AssessmentEvidenceVerificationEvent", StringComparison.OrdinalIgnoreCase));

        recorder.Watch();
        var history = await workspace.GetEvidenceHistoryAsync(recorded.Id);
        Assert.Single(history.Events);
        Assert.Contains(
            recorder.CommandTexts,
            sql => sql.Contains("AssessmentEvidenceVerificationEvent", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EvidencePage_QueriesHistoryOnlyWhenOpened()
    {
        var root = FindRepoRoot();
        var page = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentEvidenceExecutionPage.xaml.cs"));
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentEvidenceExecutionPage.xaml"));
        var workspace = File.ReadAllText(Path.Combine(
            root, "HR.Core", "Services", "Assessments", "AssessmentEvidenceExecutionWorkspaceService.cs"));
        Assert.Contains("تاریخچه بررسی", xaml, StringComparison.Ordinal);
        Assert.Contains("ToggleEvidenceHistory_Click", page, StringComparison.Ordinal);
        Assert.Contains("GetEvidenceHistoryAsync", page, StringComparison.Ordinal);
        Assert.Contains("AssessmentEvidenceHistoryLoad.ShouldApply", page, StringComparison.Ordinal);
        Assert.DoesNotContain("GetEvidenceHistoryAsync", ExtractMethod(workspace, "LoadSnapshotAsync"), StringComparison.Ordinal);
        Assert.DoesNotContain("GetEvidenceHistoryAsync", ExtractMethod(page, "ReloadAsync"), StringComparison.Ordinal);
    }

    private async Task AssertUnchangedPendingAsync(int evidenceId)
    {
        await using var db = _store.Open();
        var stored = await db.AssessmentEvidences.AsNoTracking().SingleAsync(item => item.Id == evidenceId);
        Assert.Equal(EvidenceVerificationStatuses.Pending, stored.VerificationStatus);
        Assert.Null(stored.VerifiedBy);
        Assert.Null(stored.VerifiedAt);
        Assert.Equal(0, await db.AssessmentEvidenceVerificationEvents.CountAsync(item => item.EvidenceId == evidenceId));
    }

    private async Task<int> CountEventsAsync(int evidenceId)
    {
        await using var db = _store.Open();
        return await db.AssessmentEvidenceVerificationEvents.CountAsync(item => item.EvidenceId == evidenceId);
    }

    private async Task<List<AssessmentEvidenceVerificationEvent>> LoadEventsAsync(int evidenceId)
    {
        await using var db = _store.Open();
        return await db.AssessmentEvidenceVerificationEvents.AsNoTracking()
            .Where(item => item.EvidenceId == evidenceId)
            .OrderBy(item => item.OccurredAt)
            .ThenBy(item => item.Id)
            .ToListAsync();
    }

    private async Task AssertStoredActorAsync(int evidenceId, string actor, int eventIndex = 0)
    {
        var rows = await LoadEventsAsync(evidenceId);
        Assert.Equal(actor, rows[eventIndex].Actor);
        Assert.NotEqual(Hidden, rows[eventIndex].Actor);
    }

    private static string Snapshot(AssessmentEvidenceVerificationEvent item)
        => string.Join("|",
            item.Id,
            item.EvidenceId,
            item.FromStatus,
            item.ToStatus,
            item.Actor,
            item.Reason,
            item.SelfReviewNote,
            item.OccurredAt.ToString("o"));

    private async Task<AssessmentEvidence> SeedSelfReviewEvidenceAsync(string title)
    {
        var employee = await SeedEmployeeAsync();
        await SeedHrAccountAsync("history-hr", "مدارک منابع انسانی");
        await DeactivateAccountAsync("history-reviewer");
        SignInHrLinked(employee);
        return await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, title);
    }

    private async Task<int> InsertDecidedEvidenceWithoutHistoryAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var evidence = new AssessmentEvidence
        {
            EmployeeId = employeeId,
            EvidenceType = EvidenceTypes.Document,
            Title = "بررسی پیش از تاریخچه",
            RecordedAt = DateTime.UtcNow.AddDays(-3),
            RecordedBy = "ثبت قدیمی",
            VerificationStatus = EvidenceVerificationStatuses.Verified,
            VerifiedBy = "بازبین قدیمی",
            VerifiedAt = DateTime.UtcNow.AddDays(-2)
        };
        db.AssessmentEvidences.Add(evidence);
        await db.SaveChangesAsync();
        return evidence.Id;
    }

    private async Task<int> InsertHistoryStartingFromVerifiedAsync(Guid employeeId)
    {
        var evidenceId = await InsertDecidedEvidenceWithoutHistoryAsync(employeeId);
        await using var db = _store.Open();
        db.AssessmentEvidenceVerificationEvents.Add(new AssessmentEvidenceVerificationEvent
        {
            EvidenceId = evidenceId,
            FromStatus = EvidenceVerificationStatuses.Verified,
            ToStatus = EvidenceVerificationStatuses.Rejected,
            Actor = "بازبین قدیمی",
            Reason = "رد بعدی",
            OccurredAt = DateTime.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();
        return evidenceId;
    }

    private async Task<SeededPeerHistory> SeedPeerHistoryAsync(string viewer)
    {
        var seeded = await SeedPeerAttemptAsync();
        var recorder = await SeedAccountAsync("hist-peer-recorder", "ثبت‌کننده همتا", AppRoles.Hr);
        var reviewerName = viewer switch
        {
            "shared-display" => SharedDisplay,
            "deactivated-twin" => "نام دوقلو",
            _ => UniqueDisplay
        };
        var reviewerUsername = viewer switch
        {
            "shared-display" => "hist-shared-a",
            "deactivated-twin" => "hist-twin-owner",
            _ => "hist-peer-reviewer"
        };
        var reviewer = await SeedAccountAsync(reviewerUsername, reviewerName, AppRoles.DepartmentManager);
        if (viewer == "shared-display")
            await SeedAccountAsync("hist-shared-b", SharedDisplay, AppRoles.Viewer);
        if (viewer == "deactivated-twin")
            await SeedAccountAsync("hist-twin-inactive", "نام دوقلو", AppRoles.Viewer, isActive: false);

        SignInAccount(recorder, "hist-peer-recorder", "ثبت‌کننده همتا", AppRoles.Hr);
        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "سابقه همتا", seeded.AttemptId);
        SignInAccount(reviewer, reviewerUsername, reviewerName, AppRoles.DepartmentManager);
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        return new SeededPeerHistory(
            seeded.EmployeeId,
            recorded.Id,
            reviewerName,
            reviewerUsername,
            reviewer);
    }

    private void SignInHistoryViewer(string viewer, SeededPeerHistory seeded)
    {
        switch (viewer)
        {
            case "hr":
                SignInHr();
                break;
            case "admin":
                SignInNamed("hist-admin", "مدیر سامانه", AppRoles.Admin);
                break;
            case "unique-own":
            case "shared-display":
            case "deactivated-twin":
                SignInAccount(
                    seeded.ReviewerUserId,
                    seeded.ReviewerUsername,
                    seeded.ReviewerName,
                    AppRoles.DepartmentManager);
                break;
            default:
                throw new InvalidOperationException(viewer);
        }
    }

    private async Task<SeededAttempt> SeedPeerAttemptAsync()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employeeId, EvaluationTypes.Peer, assessorId);
        return new SeededAttempt(employeeId, attemptId);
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
        var employee = SqlitePersonnelStore.NewEmployee($"430000{seq:D4}", $"hist-ev-{seq}@example.com");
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
            Code = "HIST-" + (++_seq),
            Title = "آزمون تاریخچه",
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

    private async Task SeedHrAccountAsync(string username, string displayName)
        => await SeedAccountAsync(username, displayName, AppRoles.Hr);

    private async Task DeactivateAccountAsync(string username)
    {
        await using var db = _store.Open();
        var user = await db.AppUsers.SingleOrDefaultAsync(item => item.Username == username);
        if (user == null)
            return;
        user.IsActive = false;
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedAccountAsync(
        string username,
        string? displayName,
        string? roleName,
        bool isActive = true)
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

        var existing = await db.AppUsers.SingleOrDefaultAsync(item => item.Username == username);
        if (existing != null)
        {
            existing.IsActive = isActive;
            existing.DisplayName = displayName;
            await db.SaveChangesAsync();
            return existing.AppUserId;
        }

        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = displayName,
            IsActive = isActive,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        if (!string.IsNullOrWhiteSpace(roleName))
        {
            var roleId = await db.Roles.Where(item => item.Name == roleName).Select(item => item.RoleId).SingleAsync();
            db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        }

        await db.SaveChangesAsync();
        return userId;
    }

    private static void SignInHr()
        => SignInNamed("history-hr", "مدارک منابع انسانی", AppRoles.Hr);

    private static void SignInReviewer()
        => SignInNamed("history-reviewer", "بازبین تاریخچه", AppRoles.Hr);

    private static void SignInDepartmentManager()
        => SignInNamed("history-dept", "مدیر دپارتمان تاریخچه", AppRoles.DepartmentManager);

    private static void SignInHrLinked(Guid employeeId)
        => SignInNamed("history-hr", "مدارک منابع انسانی", AppRoles.Hr, employeeId);

    private static void SignInEmployeeReader(Guid employeeId)
        => SignInNamed("history-employee", "کارمند خواننده", AppRoles.Employee, employeeId);

    private static void SignInSelfScoped(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "history-self",
            DisplayName = "کاربر خود",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
    }

    private static void SignInDirectoryWithoutAssessmentsRead(Guid? employeeId)
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "history-directory",
            DisplayName = "فهرست بدون ارزیابی",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Viewer }
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.EmployeesRead }, lastAdminSafety: false);
    }

    private static void SignInAccount(Guid userId, string username, string displayName, string role)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = username,
            DisplayName = displayName,
            Roles = new[] { role }
        });
    }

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

    private static string ExtractMethod(string source, string methodName)
    {
        var start = source.IndexOf(methodName, StringComparison.Ordinal);
        Assert.True(start >= 0, methodName);
        return source.Substring(start, Math.Min(1800, source.Length - start));
    }

    private sealed record SeededAttempt(Guid EmployeeId, Guid AttemptId);

    private sealed record SeededPeerHistory(
        Guid EmployeeId,
        int EvidenceId,
        string ReviewerName,
        string ReviewerUsername,
        Guid ReviewerUserId);

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public EncryptedLoggingStatus GetStatus() => new();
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

    private sealed class HistoryTableInterceptor : DbCommandInterceptor
    {
        private bool _watching;
        public List<string> CommandTexts { get; } = new();

        public void Watch()
        {
            _watching = true;
            CommandTexts.Clear();
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Observe(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        private void Observe(DbCommand command)
        {
            if (_watching)
                CommandTexts.Add(command.CommandText);
        }
    }
}
