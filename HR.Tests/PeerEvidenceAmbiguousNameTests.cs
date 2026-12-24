using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Peer evidence names stay visible to a non-HR viewer only when the stored text
/// uniquely identifies that viewer's account. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class PeerEvidenceAmbiguousNameTests : IAsyncLifetime
{
    private const string Hidden = AssessmentAssessorRules.ConfidentialAssessorLabel;
    private const string SharedDisplay = "نام مشترک شواهد";
    private const string UniqueDisplay = "نام یکتای شواهد";
    private const string UniqueUsername = "unique-peer-user";

    private SqlitePersonnelStore _store = null!;
    private AssessmentEvidenceService _service = null!;
    private AssessmentEvidenceExecutionWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _service = new AssessmentEvidenceService(_store.Factory());
        _workspace = new AssessmentEvidenceExecutionWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task UniqueOwnDisplayName_IsShownOnListRecordVerifyAndWorkspaceRow()
    {
        var seeded = await SeedPeerAttemptAsync();
        var recorder = await SeedAccountAsync("peer-unique-recorder", UniqueDisplay, AppRoles.DepartmentManager);
        var reviewer = await SeedAccountAsync("peer-unique-reviewer", "بازبین یکتا", AppRoles.DepartmentManager);

        SignInAccount(recorder, "peer-unique-recorder", UniqueDisplay, AppRoles.DepartmentManager);
        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "ثبت نام یکتا", seeded.AttemptId);
        Assert.Equal(UniqueDisplay, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, UniqueDisplay, verifiedBy: null);

        var listedAfterRecord = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(UniqueDisplay, listedAfterRecord.RecordedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, recorded.Id, UniqueDisplay, "—");

        SignInAccount(reviewer, "peer-unique-reviewer", "بازبین یکتا", AppRoles.DepartmentManager);
        var verified = await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(Hidden, verified.RecordedBy);
        Assert.Equal("بازبین یکتا", verified.VerifiedBy);
        await AssertStoredNamesAsync(recorded.Id, UniqueDisplay, "بازبین یکتا");

        var listedAfterVerify = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listedAfterVerify.RecordedBy);
        Assert.Equal("بازبین یکتا", listedAfterVerify.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, recorded.Id, Hidden, "بازبین یکتا");
    }

    [Fact]
    public async Task UniqueOwnUsername_IsShownWhenDisplayNameIsBlank()
    {
        var seeded = await SeedPeerAttemptAsync();
        var recorder = await SeedAccountAsync(UniqueUsername, displayName: null, AppRoles.DepartmentManager);
        SignInAccount(recorder, UniqueUsername, displayName: "", AppRoles.DepartmentManager);

        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "ثبت نام کاربری", seeded.AttemptId);
        Assert.Equal(UniqueUsername, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, UniqueUsername, verifiedBy: null);

        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(UniqueUsername, listed.RecordedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, recorded.Id, UniqueUsername, "—");

        var reviewer = await SeedAccountAsync("peer-username-reviewer", displayName: null, AppRoles.DepartmentManager);
        SignInAccount(reviewer, "peer-username-reviewer", displayName: "", AppRoles.DepartmentManager);
        var verified = await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(Hidden, verified.RecordedBy);
        Assert.Equal("peer-username-reviewer", verified.VerifiedBy);
        await AssertStoredNamesAsync(recorded.Id, UniqueUsername, "peer-username-reviewer");

        var listedAfterVerify = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listedAfterVerify.RecordedBy);
        Assert.Equal("peer-username-reviewer", listedAfterVerify.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, recorded.Id, Hidden, "peer-username-reviewer");
    }

    [Theory]
    [InlineData("owner-a")]
    [InlineData("owner-b")]
    public async Task SharedDisplayName_HidesRecordedByAndVerifiedByFromBothAccounts(string viewer)
    {
        var seeded = await SeedVerifiedSharedNameEvidenceAsync();
        var ownerA = seeded.OwnerA;
        var ownerB = seeded.OwnerB;
        if (viewer == "owner-a")
            SignInAccount(ownerA, "peer-shared-a", SharedDisplay, AppRoles.DepartmentManager);
        else
            SignInAccount(ownerB, "peer-shared-b", SharedDisplay, AppRoles.DepartmentManager);

        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listed.RecordedBy);
        Assert.Equal(Hidden, listed.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, seeded.EvidenceId, Hidden, Hidden);

        SignInAccount(ownerA, "peer-shared-a", SharedDisplay, AppRoles.DepartmentManager);
        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "ثبت نام مشترک", seeded.AttemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, SharedDisplay, verifiedBy: null);

        SignInHr();
        var pending = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "بازبینی نام مشترک", seeded.AttemptId);
        SignInAccount(ownerA, "peer-shared-a", SharedDisplay, AppRoles.DepartmentManager);
        var verified = await _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(Hidden, verified.VerifiedBy);
        await AssertStoredNamesAsync(pending.Id, "منابع انسانی", SharedDisplay);
    }

    [Fact]
    public async Task OtherAccountsUsernameEqualsMyDisplayName_HidesTheName()
    {
        var seeded = await SeedPeerAttemptAsync();
        var mine = await SeedAccountAsync("peer-display-owner", "cross-name", AppRoles.DepartmentManager);
        await SeedAccountAsync("cross-name", "دیگری", AppRoles.Viewer);
        await InsertVerifiedEvidenceAsync(seeded, recordedBy: "cross-name", verifiedBy: "cross-name");

        SignInAccount(mine, "peer-display-owner", "cross-name", AppRoles.DepartmentManager);
        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listed.RecordedBy);
        Assert.Equal(Hidden, listed.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, listed.Id, Hidden, Hidden);

        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "ثبت نام متقاطع", seeded.AttemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, "cross-name", verifiedBy: null);

        SignInHr();
        var pending = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "بازبینی نام متقاطع", seeded.AttemptId);
        SignInAccount(mine, "peer-display-owner", "cross-name", AppRoles.DepartmentManager);
        var verified = await _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(Hidden, verified.VerifiedBy);
        await AssertStoredNamesAsync(pending.Id, "منابع انسانی", "cross-name");
    }

    [Fact]
    public async Task NamesDifferingOnlyByLetterCase_AreHidden()
    {
        var seeded = await SeedPeerAttemptAsync();
        var mine = await SeedAccountAsync("peer-case-owner", "Case Name", AppRoles.DepartmentManager);
        await SeedAccountAsync("peer-case-other", "case name", AppRoles.Viewer);
        await InsertVerifiedEvidenceAsync(seeded, recordedBy: "Case Name", verifiedBy: "Case Name");

        SignInAccount(mine, "peer-case-owner", "Case Name", AppRoles.DepartmentManager);
        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listed.RecordedBy);
        Assert.Equal(Hidden, listed.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, listed.Id, Hidden, Hidden);

        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "ثبت اختلاف حروف", seeded.AttemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);

        SignInHr();
        var pending = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "بازبینی اختلاف حروف", seeded.AttemptId);
        SignInAccount(mine, "peer-case-owner", "Case Name", AppRoles.DepartmentManager);
        var verified = await _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(Hidden, verified.VerifiedBy);
        await AssertStoredNamesAsync(pending.Id, "منابع انسانی", "Case Name");
    }

    [Fact]
    public async Task DeactivatedMatchingAccount_HidesRecordedByAndVerifiedBy()
    {
        var seeded = await SeedPeerAttemptAsync();
        var mine = await SeedAccountAsync("peer-active-owner", UniqueDisplay, AppRoles.DepartmentManager);
        await SeedAccountAsync("peer-inactive-twin", UniqueDisplay, AppRoles.Viewer, isActive: false);
        SignInAccount(mine, "peer-active-owner", UniqueDisplay, AppRoles.DepartmentManager);

        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "ثبت با حساب غیرفعال", seeded.AttemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, UniqueDisplay, verifiedBy: null);

        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listed.RecordedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, recorded.Id, Hidden, "—");

        var reviewer = await SeedAccountAsync("peer-active-reviewer", "بازبین فعال", AppRoles.DepartmentManager);
        await SeedAccountAsync("peer-inactive-reviewer", "بازبین فعال", AppRoles.Viewer, isActive: false);
        SignInHr();
        var pending = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "بازبینی با حساب غیرفعال", seeded.AttemptId);
        SignInAccount(reviewer, "peer-active-reviewer", "بازبین فعال", AppRoles.DepartmentManager);
        var verified = await _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(Hidden, verified.VerifiedBy);
        await AssertStoredNamesAsync(pending.Id, "منابع انسانی", "بازبین فعال");

        var listedAfterVerify = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId),
            item => item.Id == pending.Id);
        Assert.Equal(Hidden, listedAfterVerify.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, pending.Id, Hidden, Hidden);
    }

    [Fact]
    public async Task DeactivatedUsernameEqualsMyDisplayName_HidesTheName()
    {
        var seeded = await SeedPeerAttemptAsync();
        var mine = await SeedAccountAsync("peer-display-live", "cross-inactive", AppRoles.DepartmentManager);
        await SeedAccountAsync("cross-inactive", "دیگری غیرفعال", AppRoles.Viewer, isActive: false);
        await InsertVerifiedEvidenceAsync(seeded, recordedBy: "cross-inactive", verifiedBy: "cross-inactive");

        SignInAccount(mine, "peer-display-live", "cross-inactive", AppRoles.DepartmentManager);
        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listed.RecordedBy);
        Assert.Equal(Hidden, listed.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, listed.Id, Hidden, Hidden);

        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "ثبت نام کاربری غیرفعال", seeded.AttemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, "cross-inactive", verifiedBy: null);

        SignInHr();
        var pending = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "بازبینی نام کاربری غیرفعال", seeded.AttemptId);
        SignInAccount(mine, "peer-display-live", "cross-inactive", AppRoles.DepartmentManager);
        var verified = await _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(Hidden, verified.VerifiedBy);
        await AssertStoredNamesAsync(pending.Id, "منابع انسانی", "cross-inactive");
    }

    [Fact]
    public async Task SessionNameWithoutMatchingAccount_OrWithoutUserId_IsHidden()
    {
        var seeded = await SeedPeerAttemptAsync();
        SignInNamed("peer-no-account", UniqueDisplay, AppRoles.DepartmentManager, Guid.NewGuid());
        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "بدون حساب فعال", seeded.AttemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, UniqueDisplay, verifiedBy: null);

        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listed.RecordedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, recorded.Id, Hidden, "—");

        await SeedAccountAsync("peer-no-userid", UniqueDisplay, AppRoles.DepartmentManager);
        SignInNamed("peer-no-userid", UniqueDisplay, AppRoles.DepartmentManager);
        var listedWithoutId = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listedWithoutId.RecordedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, recorded.Id, Hidden, "—");
    }

    [Fact]
    public async Task OtherPersonsUniqueName_OrUnmatchedName_IsHidden()
    {
        var seeded = await SeedPeerAttemptAsync();
        var mine = await SeedAccountAsync("peer-viewer-self", "بیننده خود", AppRoles.DepartmentManager);
        await SeedAccountAsync("peer-other-author", "نویسنده دیگر", AppRoles.Viewer);
        var evidenceId = await InsertVerifiedEvidenceAsync(
            seeded, recordedBy: "نویسنده دیگر", verifiedBy: "نام بدون حساب");

        SignInAccount(mine, "peer-viewer-self", "بیننده خود", AppRoles.DepartmentManager);
        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId),
            item => item.Id == evidenceId);
        Assert.Equal(Hidden, listed.RecordedBy);
        Assert.Equal(Hidden, listed.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, evidenceId, Hidden, Hidden);
    }

    [Fact]
    public async Task MatchingAccountWithNoRolesAndNoEmployee_StillMakesTheNameAmbiguous()
    {
        var seeded = await SeedPeerAttemptAsync();
        var mine = await SeedAccountAsync("peer-roleless-owner", SharedDisplay, AppRoles.DepartmentManager);
        await SeedAccountAsync("peer-roleless-twin", SharedDisplay, roleName: null, employeeId: null);
        await InsertVerifiedEvidenceAsync(seeded, recordedBy: SharedDisplay, verifiedBy: SharedDisplay);

        SignInAccount(mine, "peer-roleless-owner", SharedDisplay, AppRoles.DepartmentManager);
        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        Assert.Equal(Hidden, listed.RecordedBy);
        Assert.Equal(Hidden, listed.VerifiedBy);
        await AssertWorkspaceNamesAsync(seeded.EmployeeId, listed.Id, Hidden, Hidden);

        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "ثبت با حساب بدون نقش", seeded.AttemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);
    }

    [Theory]
    [InlineData("hr")]
    [InlineData("admin")]
    [InlineData("assessed-hr")]
    [InlineData("assessed-admin")]
    public async Task HrAdminStillSeeAllNames_AssessedEmployeeSeesNone(string viewer)
    {
        var seeded = await SeedVerifiedSharedNameEvidenceAsync();
        switch (viewer)
        {
            case "hr":
                SignInNamed("peer-hr-all", "منابع انسانی همه", AppRoles.Hr, Guid.NewGuid());
                break;
            case "admin":
                SignInNamed("peer-admin-all", "مدیر همه", AppRoles.Admin, Guid.NewGuid());
                break;
            case "assessed-hr":
                SignInNamed("peer-assessed-hr", "منابع انسانی ارزیابی‌شونده", AppRoles.Hr, seeded.EmployeeId);
                break;
            default:
                SignInNamed("peer-assessed-admin", "مدیر ارزیابی‌شونده", AppRoles.Admin, seeded.EmployeeId);
                break;
        }

        var listed = Assert.Single(
            await _service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId));
        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = seeded.EmployeeId });
        var row = Assert.Single(snapshot.EvidenceItems, item => item.Id == seeded.EvidenceId);

        if (viewer is "hr" or "admin")
        {
            Assert.Equal(SharedDisplay, listed.RecordedBy);
            Assert.Equal("بازبین منابع انسانی", listed.VerifiedBy);
            Assert.Equal(SharedDisplay, row.RecordedBy);
            Assert.Equal("بازبین منابع انسانی", row.VerifiedBy);
        }
        else
        {
            Assert.Equal(Hidden, listed.RecordedBy);
            Assert.Equal(Hidden, listed.VerifiedBy);
            Assert.Equal(Hidden, row.RecordedBy);
            Assert.Equal(Hidden, row.VerifiedBy);
        }
    }

    [Theory]
    [InlineData("Mystery")]
    [InlineData("peer-like")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("Self")]
    [InlineData("self")]
    [InlineData(" Manager ")]
    [InlineData("ThreeSixty")]
    [InlineData("TechnicalExam")]
    [InlineData("Peer")]
    [InlineData("peer")]
    public async Task UnknownBlankAndMissingTypes_HideLikePeer_DefinedNonPeerTypesStayVisible(string? evaluationType)
    {
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var storedType = evaluationType ?? EvaluationTypes.Peer;
        var attemptId = await SeedAttemptAsync(employeeId, storedType, assessorId);

        var mine = await SeedAccountAsync("peer-type-viewer", UniqueDisplay, AppRoles.DepartmentManager);
        await SeedAccountAsync("peer-type-author", "نویسنده نوع", AppRoles.Hr);
        SignInHr();
        var recorded = await _service.RecordEvidenceAsync(
            employeeId, EvidenceTypes.Document, "نوع ارزیابی", attemptId);
        SignInNamed("peer-type-author", "نویسنده نوع", AppRoles.Hr);
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        if (evaluationType == null)
            await DeleteAttemptKeepingEvidenceAsync(attemptId);

        SignInAccount(mine, "peer-type-viewer", UniqueDisplay, AppRoles.DepartmentManager);
        var listed = Assert.Single(await _service.ListEvidenceAsync(employeeId: employeeId), item => item.Id == recorded.Id);
        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employeeId });
        var row = Assert.Single(snapshot.EvidenceItems, item => item.Id == recorded.Id);

        var hide = evaluationType is null
            || string.IsNullOrWhiteSpace(evaluationType)
            || evaluationType.Trim().Equals("Peer", StringComparison.OrdinalIgnoreCase)
            || evaluationType is "Mystery" or "peer-like";
        if (hide)
        {
            Assert.Equal(Hidden, listed.RecordedBy);
            Assert.Equal(Hidden, listed.VerifiedBy);
            Assert.Equal(Hidden, row.RecordedBy);
            Assert.Equal(Hidden, row.VerifiedBy);
        }
        else
        {
            Assert.Equal("منابع انسانی", listed.RecordedBy);
            Assert.Equal("نویسنده نوع", listed.VerifiedBy);
            Assert.Equal("منابع انسانی", row.RecordedBy);
            Assert.Equal("نویسنده نوع", row.VerifiedBy);
        }
    }

    [Theory]
    [InlineData("owner-a")]
    [InlineData("owner-b")]
    public async Task SharedDisplayName_LeavesReviewRightsAndStoredNamesUnchanged(string viewer)
    {
        var seeded = await SeedPeerAttemptAsync();
        var ownerA = await SeedAccountAsync("peer-review-a", SharedDisplay, AppRoles.DepartmentManager);
        var ownerB = await SeedAccountAsync("peer-review-b", SharedDisplay, AppRoles.DepartmentManager);
        SignInAccount(ownerA, "peer-review-a", SharedDisplay, AppRoles.DepartmentManager);

        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "صلاحیت نام مشترک", seeded.AttemptId);
        Assert.Equal(Hidden, recorded.RecordedBy);
        await AssertStoredNamesAsync(recorded.Id, SharedDisplay, verifiedBy: null);

        if (viewer == "owner-b")
            SignInAccount(ownerB, "peer-review-b", SharedDisplay, AppRoles.DepartmentManager);

        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = seeded.EmployeeId });
        var row = Assert.Single(snapshot.EvidenceItems, item => item.Id == recorded.Id);
        Assert.Equal(Hidden, row.RecordedBy);
        Assert.True(row.CanVerify);
        Assert.True(row.CanReject);
        Assert.Equal(string.Empty, row.ReviewBlockedReason);
        Assert.Equal(AssessmentEvidenceService.SelfReviewHintMessage, row.SelfReviewHint);

        var missingNote = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.MissingSelfReviewNoteMessage, missingNote.Message);
        await AssertStoredNamesAsync(recorded.Id, SharedDisplay, verifiedBy: null);

        var workspaceMissingNote = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _workspace.ReviewEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.MissingSelfReviewNoteMessage, workspaceMissingNote.Message);
        await AssertStoredNamesAsync(recorded.Id, SharedDisplay, verifiedBy: null);

        await SeedAccountAsync("peer-review-other", "بازبین دیگر نام", AppRoles.Hr);
        var blockedSnapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = seeded.EmployeeId });
        var blockedRow = Assert.Single(blockedSnapshot.EvidenceItems, item => item.Id == recorded.Id);
        Assert.Equal(Hidden, blockedRow.RecordedBy);
        Assert.False(blockedRow.CanVerify);
        Assert.False(blockedRow.CanReject);
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, blockedRow.ReviewBlockedReason);
        Assert.Equal(string.Empty, blockedRow.SelfReviewHint);

        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, blocked.Message);
        await AssertStoredNamesAsync(recorded.Id, SharedDisplay, verifiedBy: null);
    }

    [Fact]
    public async Task ListWithManyPeerRows_LoadsAccountsAtMostOnce()
    {
        var seeded = await SeedPeerAttemptAsync();
        var mine = await SeedAccountAsync("peer-count-owner", UniqueDisplay, AppRoles.DepartmentManager);
        SignInHr();
        for (var i = 0; i < 5; i++)
        {
            var recorded = await _service.RecordEvidenceAsync(
                seeded.EmployeeId, EvidenceTypes.Document, "ردیف " + i, seeded.AttemptId);
            SignInNamed("peer-amb-hr-reviewer", "بازبین منابع انسانی", AppRoles.Hr);
            await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
            SignInHr();
        }

        SignInAccount(mine, "peer-count-owner", UniqueDisplay, AppRoles.DepartmentManager);
        var interceptor = new AppUserQueryCounter();
        var service = new AssessmentEvidenceService(_store.Factory(interceptor));
        interceptor.Watch();
        var listed = await service.ListEvidenceAsync(employeeId: seeded.EmployeeId, attemptId: seeded.AttemptId);
        Assert.Equal(5, listed.Count);
        Assert.All(listed, item =>
        {
            Assert.Equal(Hidden, item.RecordedBy);
            Assert.Equal(Hidden, item.VerifiedBy);
        });
        Assert.Equal(1, interceptor.AppUserQueries);
    }

    private async Task<SeededSharedEvidence> SeedVerifiedSharedNameEvidenceAsync()
    {
        var seeded = await SeedPeerAttemptAsync();
        var ownerA = await SeedAccountAsync("peer-shared-a", SharedDisplay, AppRoles.DepartmentManager);
        var ownerB = await SeedAccountAsync("peer-shared-b", SharedDisplay, AppRoles.DepartmentManager);
        SignInAccount(ownerA, "peer-shared-a", SharedDisplay, AppRoles.DepartmentManager);
        var recorded = await _service.RecordEvidenceAsync(
            seeded.EmployeeId, EvidenceTypes.Document, "مدرک نام مشترک", seeded.AttemptId);
        SignInNamed("peer-amb-hr-reviewer", "بازبین منابع انسانی", AppRoles.Hr);
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);
        return new SeededSharedEvidence(seeded.EmployeeId, seeded.AttemptId, recorded.Id, ownerA, ownerB);
    }

    private async Task<int> InsertVerifiedEvidenceAsync(SeededAttempt seeded, string recordedBy, string verifiedBy)
    {
        await using var db = _store.Open();
        var evidence = new AssessmentEvidence
        {
            EmployeeId = seeded.EmployeeId,
            AttemptId = seeded.AttemptId,
            EvidenceType = EvidenceTypes.Document,
            Title = "مدرک درج‌شده",
            RecordedAt = DateTime.UtcNow,
            RecordedBy = recordedBy,
            VerificationStatus = EvidenceVerificationStatuses.Verified,
            VerifiedBy = verifiedBy,
            VerifiedAt = DateTime.UtcNow
        };
        db.AssessmentEvidences.Add(evidence);
        await db.SaveChangesAsync();
        return evidence.Id;
    }

    private async Task AssertWorkspaceNamesAsync(Guid employeeId, int evidenceId, string recordedBy, string verifiedBy)
    {
        var snapshot = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = employeeId });
        var row = Assert.Single(snapshot.EvidenceItems, item => item.Id == evidenceId);
        Assert.Equal(recordedBy, row.RecordedBy);
        Assert.Equal(verifiedBy, row.VerifiedBy);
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

    private async Task<SeededAttempt> SeedPeerAttemptAsync()
    {
        var employeeId = await SeedEmployeeAsync();
        var assessorId = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employeeId, EvaluationTypes.Peer, assessorId);
        return new SeededAttempt(employeeId, attemptId);
    }

    private async Task DeleteAttemptKeepingEvidenceAsync(Guid attemptId)
    {
        await using var db = _store.Open();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;");
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM AssessmentAttempt WHERE AttemptId = {0}", attemptId);
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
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
        var employee = SqlitePersonnelStore.NewEmployee($"420000{seq:D4}", $"peer-amb-{seq}@example.com");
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
            Code = "PEERAMB-" + (++_seq),
            Title = "آزمون نام مبهم",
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

    private async Task<Guid> SeedAccountAsync(
        string username,
        string? displayName,
        string? roleName,
        Guid? employeeId = null,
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
        if (!string.IsNullOrWhiteSpace(roleName))
        {
            var roleId = await db.Roles.Where(item => item.Name == roleName).Select(item => item.RoleId).SingleAsync();
            db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        }

        await db.SaveChangesAsync();
        return userId;
    }

    private static void SignInHr()
        => SignInNamed("peer-amb-hr", "منابع انسانی", AppRoles.Hr);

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

    private sealed record SeededAttempt(Guid EmployeeId, Guid AttemptId);

    private sealed record SeededSharedEvidence(
        Guid EmployeeId,
        Guid AttemptId,
        int EvidenceId,
        Guid OwnerA,
        Guid OwnerB);

    private sealed class AppUserQueryCounter : DbCommandInterceptor
    {
        private bool _watching;

        public int AppUserQueries { get; private set; }

        public void Watch()
        {
            _watching = true;
            AppUserQueries = 0;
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
            if (_watching && command.CommandText.Contains("AppUser", StringComparison.OrdinalIgnoreCase))
                AppUserQueries++;
        }
    }
}
