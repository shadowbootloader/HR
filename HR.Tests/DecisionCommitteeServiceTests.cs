using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-L05 decision committee, quorum, votes, and conflict of interest.
/// Appeal stays independent. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class DecisionCommitteeServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private DecisionCommitteeService _committee = null!;
    private GovernanceAndIdpService _governance = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        EncryptedAudit.ResetForTests();
        EncryptedAudit.Current = new ConfirmingAuditLogger();
        _store = await SqlitePersonnelStore.CreateAsync();
        await SeedLookupsAsync();
        _committee = new DecisionCommitteeService(_store.Factory());
        _governance = new GovernanceAndIdpService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task Close_RefusesShortQuorum()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[1], opened.Id, DecisionCaseVotes.Approve);

        SignIn(AppRoles.Hr);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.CloseAsync(opened.Id, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.ShortQuorumMessage, error.Message);

        await using var db = _store.Open();
        var stored = await db.DecisionCases.AsNoTracking().SingleAsync(item => item.Id == opened.Id);
        Assert.Equal(DecisionCaseStatuses.Pending, stored.Status);
        Assert.Null(stored.ClosedAt);
    }

    [Fact]
    public async Task InactiveMember_CannotVote_AndDoesNotCountTowardQuorum()
    {
        var world = await SeedCommitteeAsync();
        SignIn(AppRoles.Hr);
        await _committee.SetMemberActiveAsync(world.MemberRows[2].Id, false);
        var opened = await OpenCaseAsync(world);

        var inactive = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VoteAsAsync(world.Members[2], opened.Id, DecisionCaseVotes.Approve));
        Assert.Equal(DecisionCommitteeService.InactiveMemberMessage, inactive.Message);

        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[1], opened.Id, DecisionCaseVotes.Approve);
        SignIn(AppRoles.Hr);
        var quorum = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.CloseAsync(opened.Id, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.ShortQuorumMessage, quorum.Message);
    }

    [Fact]
    public async Task ConflictedMember_CannotVote()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        await DeclareOwnConflictAsync(world.Members[0], opened.Id, "رابطه خانوادگی");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve));
        Assert.Equal(DecisionCommitteeService.ConflictedMemberCannotVoteMessage, error.Message);

        await using var db = _store.Open();
        Assert.Equal(0, await db.DecisionCaseVotes.CountAsync());
    }

    [Fact]
    public async Task DuplicateVote_IsRejected_AndOriginalVoteStays()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve));
        Assert.Equal(DecisionCommitteeService.DuplicateVoteMessage, duplicate.Message);

        await using var db = _store.Open();
        var votes = await db.DecisionCaseVotes.AsNoTracking().Where(item => item.CaseId == opened.Id).ToListAsync();
        Assert.Single(votes);
        Assert.Equal(DecisionCaseVotes.Approve, votes[0].Vote);
    }

    [Fact]
    public async Task ContradictoryVote_CannotReplaceExistingVote()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);

        var contradictory = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Reject));
        Assert.Equal(DecisionCommitteeService.DuplicateVoteMessage, contradictory.Message);

        SignInVote(world.Members[1]);
        var otherMember = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.VoteAsync(opened.Id, new DecisionVoteDraft
            {
                MemberEmployeeId = world.Members[0],
                Vote = DecisionCaseVotes.Reject,
                Reason = "رأی دیگری"
            }, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.CannotVoteForAnotherMessage, otherMember.Message);

        await using var db = _store.Open();
        var stored = await db.DecisionCaseVotes.AsNoTracking().SingleAsync(item => item.CaseId == opened.Id);
        Assert.Equal(world.Members[0], stored.MemberEmployeeId);
        Assert.Equal(DecisionCaseVotes.Approve, stored.Vote);
    }

    [Fact]
    public async Task CaseEmployee_CannotVoteOnOwnCase()
    {
        var world = await SeedCommitteeAsync();
        SignIn(AppRoles.Hr);
        await _committee.AddMemberAsync(new DecisionCommitteeMemberDraft
        {
            CommitteeId = world.CommitteeId,
            EmployeeId = world.SubjectId,
            Role = "Member",
            IsActive = true
        });
        var opened = await OpenCaseAsync(world);

        SignIn(AppRoles.DepartmentManager, world.SubjectId);
        PermissionRuntime.Replace(
            Guid.Empty,
            new[] { PermissionKeys.CommitteeVote, PermissionKeys.DashboardSelf },
            lastAdminSafety: false);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.VoteAsync(opened.Id, new DecisionVoteDraft
            {
                MemberEmployeeId = world.SubjectId,
                Vote = DecisionCaseVotes.Approve
            }, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.CaseEmployeeCannotVoteMessage, error.Message);
    }

    [Fact]
    public async Task Abstain_DoesNotCountAsApprove()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[1], opened.Id, DecisionCaseVotes.Abstain);
        await VoteAsAsync(world.Members[2], opened.Id, DecisionCaseVotes.Abstain);

        SignIn(AppRoles.Hr);
        var inconclusive = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.CloseAsync(opened.Id, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.InconclusiveCloseMessage, inconclusive.Message);

        var returned = await _committee.ReturnAsync(opened.Id, "آرای ممتنع اکثریت دارد", CancellationToken.None);
        Assert.Equal(DecisionCaseStatuses.Returned, returned.Status);
        Assert.Equal(1, returned.ApproveVoteCount);
        Assert.Equal(3, returned.EligibleVoteCount);
    }

    [Fact]
    public async Task SuccessfulAppealPath_StaysIndependentOfCommittee()
    {
        var world = await SeedCommitteeAsync();
        var attemptId = await SeedAttemptAsync(world.SubjectId, 80);
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Reject);
        await VoteAsAsync(world.Members[1], opened.Id, DecisionCaseVotes.Reject);
        await VoteAsAsync(world.Members[2], opened.Id, DecisionCaseVotes.Abstain);
        SignIn(AppRoles.Hr);
        var closed = await _committee.CloseAsync(opened.Id, CancellationToken.None);
        Assert.Equal(DecisionCaseStatuses.Rejected, closed.Status);

        var appeal = await _governance.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = world.SubjectId,
            AttemptId = attemptId,
            Reason = "اعتراض مستقل از کمیته"
        });
        await _governance.AssignReviewerAsync(appeal.Id, world.ReviewerId);
        var resolved = await _governance.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "اعتراض پس از رد کمیته هم قابل رسیدگی است."
        });

        Assert.Equal(AppealStatuses.Upheld, resolved.Status);
        await using var db = _store.Open();
        Assert.Equal(DecisionCaseStatuses.Rejected,
            (await db.DecisionCases.AsNoTracking().SingleAsync(item => item.Id == opened.Id)).Status);
        Assert.Equal(AppealStatuses.Upheld,
            (await db.AssessmentAppeals.AsNoTracking().SingleAsync(item => item.Id == appeal.Id)).Status);
        Assert.Equal(1, await db.AssessmentAppeals.CountAsync());
        Assert.Equal(1, await db.DecisionCases.CountAsync());
    }

    [Fact]
    public async Task RejectedCase_LeavesScoresUnchanged()
    {
        var world = await SeedCommitteeAsync();
        var attemptId = await SeedAttemptAsync(world.SubjectId, 77.5);
        var salary = await SeedSalaryAsync(world.SubjectId, 41_000_000m);
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Reject);
        await VoteAsAsync(world.Members[1], opened.Id, DecisionCaseVotes.Reject);
        await VoteAsAsync(world.Members[2], opened.Id, DecisionCaseVotes.Reject);

        SignIn(AppRoles.Hr);
        var closed = await _committee.CloseAsync(opened.Id, CancellationToken.None);
        Assert.Equal(DecisionCaseStatuses.Rejected, closed.Status);

        await using var db = _store.Open();
        Assert.Equal(77.5, (await db.AssessmentAttempts.AsNoTracking().SingleAsync(item => item.AttemptId == attemptId)).TotalScore);
        Assert.Equal(salary, (await db.EmployeeSupplements.AsNoTracking().SingleAsync(item => item.EmployeeId == world.SubjectId)).Salary);
        Assert.Empty(await db.ScoreAdjustmentAudits.AsNoTracking().ToListAsync());
        Assert.Equal(0, await db.EvaluationAggregates.CountAsync());
    }

    [Fact]
    public async Task ApprovedCase_RequiresMinApproveVotes_AndDoesNotWritePay()
    {
        var world = await SeedCommitteeAsync();
        var salary = await SeedSalaryAsync(world.SubjectId, 39_000_000m);
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[1], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[2], opened.Id, DecisionCaseVotes.Abstain);

        SignIn(AppRoles.Hr);
        var closed = await _committee.CloseAsync(opened.Id, CancellationToken.None);
        Assert.Equal(DecisionCaseStatuses.Approved, closed.Status);

        await using var db = _store.Open();
        Assert.Equal(salary, (await db.EmployeeSupplements.AsNoTracking().SingleAsync(item => item.EmployeeId == world.SubjectId)).Salary);
    }

    [Fact]
    public async Task OpenAndClose_RequireDecide_VoteRequiresVotePermission()
    {
        var world = await SeedCommitteeAsync();
        SignIn(AppRoles.Employee, world.SubjectId);
        var openDenied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _committee.OpenAsync(new DecisionCaseDraft
            {
                CommitteeId = world.CommitteeId,
                EmployeeId = world.SubjectId,
                EvaluationCycleId = world.CycleId,
                CaseType = DecisionCaseTypes.Promotion
            }, CancellationToken.None));
        Assert.Equal(PermissionService.DeniedMessage, openDenied.Message);

        SignIn(AppRoles.Hr);
        var opened = await OpenCaseAsync(world);
        SignIn(AppRoles.Viewer);
        var voteDenied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _committee.VoteAsync(opened.Id, new DecisionVoteDraft { Vote = DecisionCaseVotes.Approve }, CancellationToken.None));
        Assert.Equal(PermissionService.DeniedMessage, voteDenied.Message);

        SignIn(AppRoles.DepartmentManager, world.Members[0]);
        var closeDenied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _committee.CloseAsync(opened.Id, CancellationToken.None));
        Assert.Equal(PermissionService.DeniedMessage, closeDenied.Message);

        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Hr }, PermissionKeys.CommitteeDecide));
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Hr }, PermissionKeys.CommitteeVote));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.DepartmentManager }, PermissionKeys.CommitteeVote));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.DepartmentManager }, PermissionKeys.CommitteeDecide));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Employee }, PermissionKeys.CommitteeVote));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Viewer }, PermissionKeys.CommitteeDecide));
    }

    [Fact]
    public async Task DefaultCommittee_UsesQuorumThreeAndMinApproveTwo()
    {
        var committee = await _committee.EnsureDefaultCommitteeAsync();
        Assert.Equal(DecisionCommitteeService.DefaultQuorum, committee.Quorum);
        Assert.Equal(DecisionCommitteeService.DefaultMinApproveVotes, committee.MinApproveVotes);
        Assert.Equal(3, committee.Quorum);
        Assert.Equal(2, committee.MinApproveVotes);
    }

    [Fact]
    public async Task MemberWithoutCommitteeScope_CannotReadAnotherEmployeesCase()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        var outsider = await SeedEmployeeAsync("بیرون");

        SignIn(AppRoles.DepartmentManager, outsider.EmployeeId);
        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.CommitteeVote }, lastAdminSafety: false);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _committee.GetCaseAsync(opened.Id));
        Assert.Equal(DecisionCommitteeService.ReadDeniedMessage, denied.Message);
    }

    [Fact]
    public async Task Subject_SeesOutcomeOnlyAfterClose()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[1], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[2], opened.Id, DecisionCaseVotes.Abstain);

        SignIn(AppRoles.Employee, world.SubjectId);
        var pendingDenied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _committee.GetCaseAsync(opened.Id));
        Assert.Equal(DecisionCommitteeService.ReadDeniedMessage, pendingDenied.Message);

        SignIn(AppRoles.Hr);
        await _committee.CloseAsync(opened.Id, CancellationToken.None);

        SignIn(AppRoles.Employee, world.SubjectId);
        var outcome = await _committee.GetCaseAsync(opened.Id);
        Assert.True(outcome.OutcomeOnly);
        Assert.Equal(DecisionCaseStatuses.Approved, outcome.Status);
        Assert.Empty(outcome.Votes);
        Assert.Empty(outcome.Conflicts);
        Assert.Empty(outcome.Minutes);
        Assert.Equal(0, outcome.EligibleVoteCount);
        Assert.Equal(0, outcome.ApproveVoteCount);
    }

    [Fact]
    public async Task InactiveAndConflictedMembers_CannotReadVotes()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);

        SignIn(AppRoles.Hr);
        await _committee.SetMemberActiveAsync(world.MemberRows[1].Id, false);
        SignInVote(world.Members[1]);
        var inactive = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _committee.GetCaseAsync(opened.Id));
        Assert.Equal(DecisionCommitteeService.ReadDeniedMessage, inactive.Message);

        await DeclareOwnConflictAsync(world.Members[2], opened.Id, "تعارض");
        SignInVote(world.Members[2]);
        var conflicted = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _committee.GetCaseAsync(opened.Id));
        Assert.Equal(DecisionCommitteeService.ReadDeniedMessage, conflicted.Message);

        SignInVote(world.Members[0]);
        var visible = await _committee.GetCaseAsync(opened.Id);
        Assert.False(visible.OutcomeOnly);
        Assert.Single(visible.Votes);
    }

    [Fact]
    public async Task DecideHolder_CannotOpenOrCloseOwnCase_OrCloseAfterConflict()
    {
        var world = await SeedCommitteeAsync();
        SignIn(AppRoles.Hr, world.SubjectId);
        var openDenied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.OpenAsync(new DecisionCaseDraft
            {
                CommitteeId = world.CommitteeId,
                EmployeeId = world.SubjectId,
                EvaluationCycleId = world.CycleId,
                CaseType = DecisionCaseTypes.Promotion
            }, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.DecideHolderSubjectMessage, openDenied.Message);

        SignIn(AppRoles.Hr);
        var opened = await OpenCaseAsync(world);
        SignIn(AppRoles.Hr, world.SubjectId);
        var closeDenied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.CloseAsync(opened.Id, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.DecideHolderSubjectMessage, closeDenied.Message);

        SignIn(AppRoles.Hr);
        await _committee.AddMemberAsync(new DecisionCommitteeMemberDraft
        {
            CommitteeId = world.CommitteeId,
            EmployeeId = world.ReviewerId,
            Role = "Chair",
            IsActive = true
        });
        SignIn(AppRoles.Hr, world.ReviewerId);
        await _committee.DeclareConflictAsync(opened.Id, world.ReviewerId, "تعارض رئیس", CancellationToken.None);
        var conflictClose = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.CloseAsync(opened.Id, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.DecideHolderConflictMessage, conflictClose.Message);
    }

    [Fact]
    public async Task CreateCommittee_RejectsQuorumBelowThreeOrMinApproveBelowTwo()
    {
        SignIn(AppRoles.Hr);
        var quorum = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.CreateCommitteeAsync(new DecisionCommitteeDraft
            {
                Code = "Q2-" + (++_seq),
                Title = "حد نصاب کم",
                Quorum = 2,
                MinApproveVotes = 2
            }));
        Assert.Equal(DecisionCommitteeService.InvalidQuorumMessage, quorum.Message);

        var approve = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.CreateCommitteeAsync(new DecisionCommitteeDraft
            {
                Code = "A1-" + (++_seq),
                Title = "موافق کم",
                Quorum = 3,
                MinApproveVotes = 1
            }));
        Assert.Equal(DecisionCommitteeService.InvalidMinApproveMessage, approve.Message);
    }

    [Fact]
    public async Task ConflictOnBehalf_RequiresAuditEntry()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        SignIn(AppRoles.Hr);
        await _committee.DeclareConflictAsync(opened.Id, world.Members[0], "اعلام به‌نیابت", CancellationToken.None);
        Assert.Contains(audit.Entries, item =>
            item.Operation == "DeclareConflictOnBehalf"
            && item.Message == "اعلام به‌نیابت");

        EncryptedAudit.Current = new ConfirmingAuditLogger(false);
        var failed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.DeclareConflictAsync(opened.Id, world.Members[1], "ممیزی ناموفق", CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.ConflictOnBehalfAuditFailedMessage, failed.Message);

        await using var db = _store.Open();
        Assert.Equal(1, await db.DecisionCaseConflicts.CountAsync(item => item.CaseId == opened.Id));
    }

    [Fact]
    public async Task Open_RequiresCycleId_AndStoresIt()
    {
        var world = await SeedCommitteeAsync();
        SignIn(AppRoles.Hr);
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.OpenAsync(new DecisionCaseDraft
            {
                CommitteeId = world.CommitteeId,
                EmployeeId = world.SubjectId,
                CaseType = DecisionCaseTypes.Promotion
            }, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.MissingCycleMessage, missing.Message);

        var opened = await OpenCaseAsync(world);
        Assert.Equal(world.CycleId, opened.EvaluationCycleId);
        await using var db = _store.Open();
        Assert.Equal(world.CycleId,
            (await db.DecisionCases.AsNoTracking().SingleAsync(item => item.Id == opened.Id)).EvaluationCycleId);
    }

    [Fact]
    public async Task MinutesAndMemberActive_UseTheCaseLock()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        SignIn(AppRoles.Hr);
        var minutes = await _committee.RecordMinutesAsync(opened.Id, "صورتجلسه قفل");
        Assert.Equal("صورتجلسه قفل", minutes.Body);

        await _committee.SetMemberActiveAsync(world.MemberRows[2].Id, false);
        var inactive = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VoteAsAsync(world.Members[2], opened.Id, DecisionCaseVotes.Approve));
        Assert.Equal(DecisionCommitteeService.InactiveMemberMessage, inactive.Message);

        var coordinator = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Assessments", "DecisionCommitteeService.cs"));
        Assert.Contains("RecordMinutesCoreAsync", coordinator);
        Assert.Contains("DecisionCaseCoordinator.ExecuteAsync(db, caseId", coordinator);
        Assert.Contains("DecisionCaseCoordinator.ExecuteManyAsync(db, pendingCaseIds", coordinator);
        Assert.Contains("EvaluationCycleAggregationCoordinator.ExecuteAsync", coordinator);
        Assert.Contains("ExecuteCycleThenCaseAsync", coordinator);
    }

    [Fact]
    public async Task CommitteeWriters_LockCycleBeforeCase()
    {
        var world = await SeedCommitteeAsync();
        var order = new List<string>();
        EvaluationCycleAggregationCoordinator.AfterLockProbe = id =>
        {
            order.Add("cycle:" + id);
            return Task.CompletedTask;
        };
        DecisionCaseCoordinator.AfterLockProbe = id =>
        {
            order.Add("case:" + id);
            return Task.CompletedTask;
        };
        try
        {
            var opened = await OpenCaseAsync(world);
            Assert.Contains(order, item => item.StartsWith("cycle:", StringComparison.Ordinal));
            order.Clear();

            await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);
            Assert.Equal("cycle:" + world.CycleId, order[0]);
            Assert.Equal("case:" + opened.Id, order[1]);
            order.Clear();

            SignIn(AppRoles.Hr);
            await _committee.RecordMinutesAsync(opened.Id, "صورتجلسه ترتیب قفل");
            Assert.Equal("cycle:" + world.CycleId, order[0]);
            Assert.Equal("case:" + opened.Id, order[1]);
        }
        finally
        {
            EvaluationCycleAggregationCoordinator.AfterLockProbe = null;
            DecisionCaseCoordinator.AfterLockProbe = null;
            SignIn(AppRoles.Hr);
        }
    }

    [Fact]
    public async Task ClosedOrFinalizedCycle_RefusesOpenVoteAndClose()
    {
        var world = await SeedCommitteeAsync();
        var closedCycle = await SeedCycleAsync("بسته", EvaluationCycleStatuses.Closed, null);
        SignIn(AppRoles.Hr);
        var openClosed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.OpenAsync(new DecisionCaseDraft
            {
                CommitteeId = world.CommitteeId,
                EmployeeId = world.SubjectId,
                EvaluationCycleId = closedCycle,
                CaseType = DecisionCaseTypes.Bonus
            }, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.ClosedCycleMessage, openClosed.Message);

        var finalized = await SeedCycleAsync("نهایی", EvaluationCycleStatuses.Active, EvaluationCycleLifecycleStatuses.Finalized);
        var openFinal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.OpenAsync(new DecisionCaseDraft
            {
                CommitteeId = world.CommitteeId,
                EmployeeId = world.SubjectId,
                EvaluationCycleId = finalized,
                CaseType = DecisionCaseTypes.Bonus
            }, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.FinalizedCycleMessage, openFinal.Message);

        var active = await SeedCycleAsync("فعال", EvaluationCycleStatuses.Active, EvaluationCycleLifecycleStatuses.Open);
        var opened = await _committee.OpenAsync(new DecisionCaseDraft
        {
            CommitteeId = world.CommitteeId,
            EmployeeId = world.SubjectId,
            EvaluationCycleId = active,
            CaseType = DecisionCaseTypes.Bonus
        }, CancellationToken.None);

        await using (var db = _store.Open())
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == active);
            cycle.Status = EvaluationCycleStatuses.Closed;
            await db.SaveChangesAsync();
        }

        var voteDenied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve));
        Assert.Equal(DecisionCommitteeService.ClosedCycleMessage, voteDenied.Message);

        SignIn(AppRoles.Hr);
        var closeDenied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _committee.CloseAsync(opened.Id, CancellationToken.None));
        Assert.Equal(DecisionCommitteeService.ClosedCycleMessage, closeDenied.Message);
    }

    [Fact]
    public async Task ConcurrentClose_OnSqlite_DoesNotOverwrite()
    {
        var world = await SeedCommitteeAsync();
        var opened = await OpenCaseAsync(world);
        await VoteAsAsync(world.Members[0], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[1], opened.Id, DecisionCaseVotes.Approve);
        await VoteAsAsync(world.Members[2], opened.Id, DecisionCaseVotes.Abstain);

        SignIn(AppRoles.Hr);
        var first = WrapClose(opened.Id);
        var second = WrapClose(opened.Id);
        var outcomes = await Task.WhenAll(first, second);
        Assert.Equal(1, outcomes.Count(item => item.Record != null));
        Assert.Equal(1, outcomes.Count(item => item.Error is InvalidOperationException));

        await using var db = _store.Open();
        var stored = await db.DecisionCases.AsNoTracking().SingleAsync(item => item.Id == opened.Id);
        Assert.Equal(DecisionCaseStatuses.Approved, stored.Status);
        Assert.NotNull(stored.ClosedAt);
    }

    private async Task<DecisionCaseRecord> OpenCaseAsync(CommitteeWorld world)
    {
        SignIn(AppRoles.Hr);
        return await _committee.OpenAsync(new DecisionCaseDraft
        {
            CommitteeId = world.CommitteeId,
            EmployeeId = world.SubjectId,
            EvaluationCycleId = world.CycleId,
            CaseType = DecisionCaseTypes.Promotion
        }, CancellationToken.None);
    }

    private async Task VoteAsAsync(Guid memberId, Guid caseId, string vote)
    {
        SignInVote(memberId);
        await _committee.VoteAsync(caseId, new DecisionVoteDraft
        {
            MemberEmployeeId = memberId,
            Vote = vote,
            Reason = vote
        }, CancellationToken.None);
    }

    private async Task<CommitteeWorld> SeedCommitteeAsync()
    {
        SignIn(AppRoles.Hr);
        var committee = await _committee.CreateCommitteeAsync(new DecisionCommitteeDraft
        {
            Code = "C-" + (++_seq),
            Title = "کمیته آزمون",
            Quorum = 0,
            MinApproveVotes = 0,
            IsActive = true
        });
        Assert.Equal(3, committee.Quorum);
        Assert.Equal(2, committee.MinApproveVotes);

        var subject = await SeedEmployeeAsync("موضوع");
        var reviewer = await SeedEmployeeAsync("بازبین");
        var members = new[]
        {
            (await SeedEmployeeAsync("عضو۱")).EmployeeId,
            (await SeedEmployeeAsync("عضو۲")).EmployeeId,
            (await SeedEmployeeAsync("عضو۳")).EmployeeId
        };
        var rows = new List<DecisionCommitteeMemberRecord>();
        foreach (var memberId in members)
        {
            rows.Add(await _committee.AddMemberAsync(new DecisionCommitteeMemberDraft
            {
                CommitteeId = committee.Id,
                EmployeeId = memberId,
                Role = "Member",
                IsActive = true
            }));
        }

        var cycleId = await SeedCycleAsync("فعال", EvaluationCycleStatuses.Active, EvaluationCycleLifecycleStatuses.Open);
        return new CommitteeWorld(committee.Id, subject.EmployeeId, reviewer.EmployeeId, members, rows, cycleId);
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        await db.SaveChangesAsync();
    }

    private async Task<Employee> SeedEmployeeAsync(string lastName)
    {
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (2100000000 + n).ToString(),
            $"committee-{n}@example.com");
        employee.LastName = lastName;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee;
    }

    private async Task<Guid> SeedAttemptAsync(Guid employeeId, double totalScore)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "COM-" + (++_seq),
            Title = "آزمون کمیته",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        });
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = totalScore
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<decimal> SeedSalaryAsync(Guid employeeId, decimal salary)
    {
        await using var db = _store.Open();
        var deptId = await db.Departments.Select(item => item.DepartmentId).FirstOrDefaultAsync();
        if (deptId == 0)
        {
            var dept = new Department { Title = "کمیته", IsActive = true };
            db.Departments.Add(dept);
            await db.SaveChangesAsync();
            deptId = dept.DepartmentId;
        }

        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            PersonnelCode = "C" + (++_seq).ToString("D6"),
            DepartmentId = deptId,
            Salary = salary
        });
        await db.SaveChangesAsync();
        return salary;
    }

    private async Task DeclareOwnConflictAsync(Guid memberId, Guid caseId, string reason)
    {
        SignInVote(memberId);
        await _committee.DeclareConflictAsync(caseId, memberId, reason, CancellationToken.None);
    }

    private async Task<Guid> SeedCycleAsync(string title, string status, string? lifecycle)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = "CY-" + (++_seq),
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = status,
            LifecycleStatus = lifecycle,
            IsActive = status != EvaluationCycleStatuses.Closed,
            CreatedAt = DateTime.UtcNow
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task<(DecisionCaseRecord? Record, Exception? Error)> WrapClose(Guid caseId)
    {
        try
        {
            var record = await new DecisionCommitteeService(_store.Factory())
                .CloseAsync(caseId, CancellationToken.None);
            return (record, null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

    private static void SignInVote(Guid employeeId)
    {
        SignIn(AppRoles.Hr, employeeId);
        PermissionRuntime.Replace(
            Guid.Empty,
            new[] { PermissionKeys.CommitteeVote },
            lastAdminSafety: false);
    }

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

    private sealed record CommitteeWorld(
        Guid CommitteeId,
        Guid SubjectId,
        Guid ReviewerId,
        Guid[] Members,
        List<DecisionCommitteeMemberRecord> MemberRows,
        Guid CycleId);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("ریشه مخزن پیدا نشد.");
    }

    private sealed class ConfirmingAuditLogger : IEncryptedAuditLogger
    {
        private readonly bool _confirm;
        public ConfirmingAuditLogger(bool confirm = true) => _confirm = confirm;
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) { }
        public Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
            => Task.FromResult(_confirm);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
        {
            Entries.Add(entry);
            return Task.FromResult(true);
        }
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }
}
