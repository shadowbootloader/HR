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
        SignIn(AppRoles.Hr);
        await _committee.DeclareConflictAsync(opened.Id, world.Members[0], "رابطه خانوادگی", CancellationToken.None);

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

        SignIn(AppRoles.DepartmentManager, world.Members[1]);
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
        var closed = await _committee.CloseAsync(opened.Id, CancellationToken.None);
        Assert.Equal(DecisionCaseStatuses.Returned, closed.Status);
        Assert.Equal(1, closed.ApproveVoteCount);
        Assert.Equal(3, closed.EligibleVoteCount);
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
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.DepartmentManager }, PermissionKeys.CommitteeVote));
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
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _committee.GetCaseAsync(opened.Id));
        Assert.Equal(DecisionCommitteeService.ReadDeniedMessage, denied.Message);
    }

    private async Task<DecisionCaseRecord> OpenCaseAsync(CommitteeWorld world)
    {
        SignIn(AppRoles.Hr);
        return await _committee.OpenAsync(new DecisionCaseDraft
        {
            CommitteeId = world.CommitteeId,
            EmployeeId = world.SubjectId,
            CaseType = DecisionCaseTypes.Promotion
        }, CancellationToken.None);
    }

    private async Task VoteAsAsync(Guid memberId, Guid caseId, string vote)
    {
        SignIn(AppRoles.DepartmentManager, memberId);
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

        return new CommitteeWorld(committee.Id, subject.EmployeeId, reviewer.EmployeeId, members, rows);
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

    private static void SignIn(string role, Guid? employeeId = null)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });

    private sealed record CommitteeWorld(
        Guid CommitteeId,
        Guid SubjectId,
        Guid ReviewerId,
        Guid[] Members,
        List<DecisionCommitteeMemberRecord> MemberRows);
}
