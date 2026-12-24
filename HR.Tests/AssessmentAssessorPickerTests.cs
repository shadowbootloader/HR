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
/// Assessor picker options, assignment eligibility, and confirmed recording audit.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentAssessorPickerTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentExecutionService _execution = null!;
    private ProjectService _projects = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _execution = new AssessmentExecutionService(_store.Factory());
        _projects = new ProjectService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Picker_IsShownOnlyForHrOrAdminRecordingSomeoneElse_AndNotForSelf()
    {
        var employee = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var hr = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

        Assert.True(AssessmentAssessorPicker.ShouldShow(new[] { AppRoles.Hr }, employee, hr, EvaluationTypes.Manager));
        Assert.True(AssessmentAssessorPicker.ShouldShow(new[] { AppRoles.Admin }, employee, hr, EvaluationTypes.Peer));
        Assert.False(AssessmentAssessorPicker.ShouldShow(new[] { AppRoles.Hr }, employee, employee, EvaluationTypes.Manager));
        Assert.False(AssessmentAssessorPicker.ShouldShow(new[] { AppRoles.Hr }, employee, hr, EvaluationTypes.Self));
        Assert.False(AssessmentAssessorPicker.ShouldShow(new[] { AppRoles.DepartmentManager }, employee, hr, EvaluationTypes.Manager));
        Assert.False(AssessmentAssessorPicker.ShouldShow(new[] { AppRoles.Employee }, employee, hr, EvaluationTypes.Manager));
        Assert.Equal(
            AssessmentAssessorPicker.ChoiceRequiredMessage,
            AssessmentAssessorPicker.StartRefusal(true, false));
        Assert.Null(AssessmentAssessorPicker.StartRefusal(true, true));
        Assert.Equal(
            AssessmentAssessorPicker.NoAssessorNotice,
            AssessmentAssessorPicker.NoticeForChoice(true, true, AssessmentAssessorRules.IneligibleHrNotice));
        Assert.Equal(
            AssessmentAssessorRules.SelfResultNotice,
            AssessmentAssessorPicker.NoticeForChoice(false, false, AssessmentAssessorRules.SelfResultNotice));
        Assert.Equal(
            AssessmentAssessorPicker.ChosenAssessorNoLongerEligibleMessage,
            AssessmentAssessorPicker.MessageForChosenAssessorRefusal(
                true, AssessmentAssessorRules.ManagerAssessorInvalidMessage));
        Assert.Equal(
            AssessmentAssessorPicker.ChosenAssessorNoLongerEligibleMessage,
            AssessmentAssessorPicker.MessageForChosenAssessorRefusal(
                true, AssessmentAssessorRules.IneligibleAssessorMessage));
        Assert.Equal(
            AssessmentAssessorRules.IneligibleAssessorMessage,
            AssessmentAssessorPicker.MessageForChosenAssessorRefusal(
                false, AssessmentAssessorRules.IneligibleAssessorMessage));
        Assert.Contains(TalentResultBasis.UnrecordedAssessorLabel, AssessmentAssessorPicker.SelfEnteredForAnotherNotice);
    }

    [Fact]
    public void LateOptionLoads_AreDropped_AndAValidChoiceSurvivesTheSamePersonAndType()
    {
        var first = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var second = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var manager = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var options = new[]
        {
            new RecordingAssessorOption { IsNoAssessor = true, FullName = AssessmentAssessorPicker.NoAssessorLabel },
            new RecordingAssessorOption { EmployeeId = manager, FullName = "مدیر", IsSuggested = true }
        };

        Assert.False(AssessmentAssessorPicker.ShouldApplyOptionsLoad(
            1, 2, first, second, EvaluationTypes.Manager, EvaluationTypes.Manager));
        Assert.False(AssessmentAssessorPicker.ShouldApplyOptionsLoad(
            2, 2, first, first, EvaluationTypes.Manager, EvaluationTypes.Peer));
        Assert.True(AssessmentAssessorPicker.ShouldApplyOptionsLoad(
            3, 3, first, first, EvaluationTypes.Manager, EvaluationTypes.Manager));
        Assert.True(AssessmentAssessorPicker.ChoiceStillValid(manager, false, options));
        Assert.True(AssessmentAssessorPicker.ChoiceStillValid(null, true, options));
        Assert.False(AssessmentAssessorPicker.ChoiceStillValid(second, false, options));
        Assert.Contains(AssessmentAssessorPicker.SuggestedSuffix, options[1].DisplayLabel);
        Assert.DoesNotContain(manager.ToString(), options[1].DisplayLabel);
    }

    [Fact]
    public void Search_KeepsTheCurrentChoiceVisible_AndDropsAChoiceThatIsGone()
    {
        var manager = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var other = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var none = new RecordingAssessorOption { IsNoAssessor = true, FullName = AssessmentAssessorPicker.NoAssessorLabel };
        var chosen = new RecordingAssessorOption { EmployeeId = manager, FullName = "مدیر مستقیم", Department = "مالی" };
        var unmatched = new RecordingAssessorOption { EmployeeId = other, FullName = "همتا دیگر", Department = "فروش" };
        var options = new[] { none, chosen, unmatched };

        var keptPerson = AssessmentAssessorPicker.FilterVisibleOptions(
            options, "فروش", choiceMade: true, choseNoAssessor: false, chosenEmployeeId: manager);
        Assert.Contains(keptPerson, item => item.EmployeeId == manager);
        Assert.Contains(keptPerson, item => item.EmployeeId == other);
        Assert.Equal(manager, AssessmentAssessorPicker.CurrentChoice(
            keptPerson, true, false, manager)!.EmployeeId);

        var keptNone = AssessmentAssessorPicker.FilterVisibleOptions(
            options, "فروش", choiceMade: true, choseNoAssessor: true, chosenEmployeeId: null);
        Assert.Contains(keptNone, item => item.IsNoAssessor);
        Assert.True(AssessmentAssessorPicker.CurrentChoice(keptNone, true, true, null)!.IsNoAssessor);

        var noChoice = AssessmentAssessorPicker.FilterVisibleOptions(
            options, "فروش", choiceMade: false, choseNoAssessor: false, chosenEmployeeId: null);
        Assert.DoesNotContain(noChoice, item => item.EmployeeId == manager);
        Assert.Null(AssessmentAssessorPicker.CurrentChoice(noChoice, false, false, null));

        var gone = AssessmentAssessorPicker.FilterVisibleOptions(
            new[] { none, unmatched }, "فروش", choiceMade: true, choseNoAssessor: false, chosenEmployeeId: manager);
        Assert.DoesNotContain(gone, item => item.EmployeeId == manager);
        Assert.Null(AssessmentAssessorPicker.CurrentChoice(gone, true, false, manager));
    }

    [Fact]
    public async Task Options_FollowEachType_ExcludeTheEmployeeDeletedAndEndedPeople_AndMarkTheSuggestedManager()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "اصلی", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "مستقیم", "مدیر واحد");
        var peerDeptId = await SeedEmployeeAsync("همتا", "دپارتمان", "کارشناس");
        var peerProjectId = await SeedEmployeeAsync("همتا", "پروژه", "کارشناس");
        var outsiderId = await SeedEmployeeAsync("غریبه", "دیگر", "کارشناس");
        var deletedId = await SeedEmployeeAsync("حذف", "شده", "کارشناس");
        var endedId = await SeedEmployeeAsync("پایان", "همکاری", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس منابع");
        await SetDirectManagerAsync(employeeId, managerId);
        await PlaceInSameDepartmentAsync(employeeId, peerDeptId);
        var project = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 40);
        await _projects.AssignMemberAsync(project.Id, peerProjectId, "عضو", 40);
        await MarkDeletedAsync(deletedId);
        await EndEmploymentAsync(endedId);
        SignIn(AppRoles.Hr, hrId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);

        var managerOptions = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Manager);
        Assert.Contains(managerOptions, item => item.IsNoAssessor);
        var suggested = Assert.Single(managerOptions, item => item.EmployeeId == managerId);
        Assert.True(suggested.IsSuggested);
        Assert.Contains("مدیر واحد", suggested.DisplayLabel);
        Assert.DoesNotContain(managerOptions, item => item.EmployeeId == employeeId);
        Assert.DoesNotContain(managerOptions, item => item.EmployeeId == peerDeptId);
        Assert.Null(managerOptions.FirstOrDefault(item => item.IsSuggested && item.EmployeeId != managerId));

        var peerOptions = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Peer);
        Assert.Contains(peerOptions, item => item.EmployeeId == peerDeptId);
        Assert.Contains(peerOptions, item => item.EmployeeId == peerProjectId);
        Assert.DoesNotContain(peerOptions, item => item.EmployeeId == outsiderId);
        Assert.DoesNotContain(peerOptions, item => item.EmployeeId == employeeId);
        Assert.DoesNotContain(peerOptions, item => item.EmployeeId == deletedId);
        Assert.DoesNotContain(peerOptions, item => item.EmployeeId == endedId);

        var threeSixty = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.ThreeSixty);
        Assert.Contains(threeSixty, item => item.EmployeeId == outsiderId);
        Assert.Contains(threeSixty, item => item.EmployeeId == managerId);
        Assert.DoesNotContain(threeSixty, item => item.EmployeeId == employeeId);
        Assert.DoesNotContain(threeSixty, item => item.EmployeeId == deletedId);
        Assert.DoesNotContain(threeSixty, item => item.EmployeeId == endedId);
        Assert.All(threeSixty.Where(item => !item.IsNoAssessor), item => Assert.False(item.IsSuggested));

        var technical = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.TechnicalExam);
        Assert.Contains(technical, item => item.EmployeeId == outsiderId);
        Assert.DoesNotContain(technical, item => item.EmployeeId == employeeId);
        Assert.Contains(technical, item => item.IsNoAssessor);
    }

    [Fact]
    public async Task Options_AreRefusedToADepartmentManager_AndToHrAboutThemselves()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "هدف", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "دپارتمان", "مدیر");
        await SeedScaleAssessmentAsync("picker-deny");

        SignIn(AppRoles.DepartmentManager, managerId);
        Assert.True(PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite));
        Assert.True(AuthSession.Current!.CanManagePeople);
        Assert.False(AppRoles.CanManagePeople(AuthSession.Current.Roles));
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var denied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Peer));
        Assert.Equal(AssessmentAssessorPicker.OptionsDeniedMessage, denied.Message);
        Assert.DoesNotContain(employeeId.ToString(), denied.Message);

        SignIn(AppRoles.Hr, hrId);
        var self = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ListRecordingAssessorOptionsAsync(hrId, EvaluationTypes.Peer));
        Assert.Equal(AssessmentAssessorPicker.OptionsSelfDeniedMessage, self.Message);

        SignIn(AppRoles.Hr, employeeId);
        var assessedHr = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Peer));
        Assert.Equal(AssessmentAssessorPicker.OptionsSelfDeniedMessage, assessedHr.Message);
    }

    [Fact]
    public async Task PeerOptions_StayHiddenFromCallersOutsideHr_AndDoNotRevealAPreviousAssessor()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "همتاپوش", "کارشناس");
        var previousPeerId = await SeedEmployeeAsync("همتا", "قبلی", "کارشناس");
        var otherPeerId = await SeedEmployeeAsync("همتا", "دیگر", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "دپارتمان", "مدیر");
        await PlaceInSameDepartmentAsync(employeeId, previousPeerId, otherPeerId);
        await SeedScaleAssessmentAsync("picker-peer-hide");
        SignIn(AppRoles.Hr);
        await using (var db = _store.Open())
        {
            await new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                employeeId, "picker-peer-hide", 6, EvaluationTypes.Peer, previousPeerId));
        }

        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;
        SignIn(AppRoles.DepartmentManager, managerId);
        await using var read = _store.Open();
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(read).ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Peer));
        Assert.Equal(AssessmentAssessorPicker.OptionsDeniedMessage, refused.Message);
        Assert.DoesNotContain(previousPeerId.ToString(), refused.Message);
        Assert.DoesNotContain("همتا قبلی", refused.Message);
        Assert.All(audit.Entries, entry =>
        {
            Assert.DoesNotContain(previousPeerId.ToString(), entry.Message ?? string.Empty);
            Assert.DoesNotContain(previousPeerId.ToString(), entry.EntityId ?? string.Empty);
            if (entry.Context == null)
                return;
            foreach (var value in entry.Context.Values)
                Assert.DoesNotContain(previousPeerId.ToString(), value ?? string.Empty);
        });

        SignIn(AppRoles.Hr);
        var options = await new AssessmentService(read).ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Peer);
        Assert.Contains(options, item => item.EmployeeId == previousPeerId);
        Assert.Contains(options, item => item.EmployeeId == otherPeerId);
        Assert.All(options, item =>
        {
            Assert.DoesNotContain("قبلاً", item.DisplayLabel);
            Assert.DoesNotContain("ارزیابی کرده", item.DisplayLabel);
        });
        Assert.DoesNotContain(options, item => item.DisplayLabel.Contains("ارزیاب قبلی", StringComparison.Ordinal));
    }

    [Fact]
    public async Task IneligibleChosenAssessor_IsRefusedAtStartAndSave_WithNothingSaved()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "شروع", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "اولیه", "مدیر");
        var otherManagerId = await SeedEmployeeAsync("مدیر", "بعدی", "مدیر");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("picker-stale");
        SignIn(AppRoles.Hr, hrId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.EnsureRecordingAllowedAsync(employeeId, "picker-stale", null, EvaluationTypes.Manager, managerId);

        await SetDirectManagerAsync(employeeId, otherManagerId);
        var start = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.EnsureRecordingAllowedAsync(employeeId, "picker-stale", null, EvaluationTypes.Manager, managerId));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, start.Message);
        Assert.Equal(
            AssessmentAssessorPicker.ChosenAssessorNoLongerEligibleMessage,
            AssessmentAssessorPicker.MessageForChosenAssessorRefusal(true, start.Message));
        Assert.NotEqual(AssessmentAssessorRules.IneligibleAssessorMessage, start.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());

        var save = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "picker-stale", 7, EvaluationTypes.Manager, managerId)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, save.Message);
        Assert.Equal(
            AssessmentAssessorPicker.ChosenAssessorNoLongerEligibleMessage,
            AssessmentAssessorPicker.MessageForChosenAssessorRefusal(true, save.Message));
        Assert.DoesNotContain(AssessmentAssessorRules.IneligibleAssessorMessage, save.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
        Assert.Equal(0, await db.AssessmentAnswers.CountAsync());
    }

    [Fact]
    public async Task SelfEnteredForAnother_GivesTheUnrecordedAssessorNotice_ToHrAndDepartmentManager()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "خوددیگر", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "دپارتمان", "مدیر");
        await SeedScaleAssessmentAsync("picker-self-notice");

        await using var db = _store.Open();
        var service = new AssessmentService(db);

        SignIn(AppRoles.Hr, hrId);
        var hrOther = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Self);
        Assert.Null(hrOther.EvaluatorEmployeeId);
        Assert.Equal(AssessmentAssessorPicker.SelfEnteredForAnotherNotice, hrOther.Notice);
        Assert.Contains(TalentResultBasis.UnrecordedAssessorLabel, hrOther.Notice);

        SignIn(AppRoles.Hr, employeeId);
        var own = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Self);
        Assert.Equal(employeeId, own.EvaluatorEmployeeId);
        Assert.Null(own.Notice);

        SignIn(AppRoles.DepartmentManager, managerId);
        var managerOther = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Self);
        Assert.Null(managerOther.EvaluatorEmployeeId);
        Assert.Equal(AssessmentAssessorPicker.SelfEnteredForAnotherNotice, managerOther.Notice);

        SignIn(AppRoles.DepartmentManager, employeeId);
        var managerOwn = await service.PrepareRecordingAssessorAsync(employeeId, EvaluationTypes.Self);
        Assert.Equal(employeeId, managerOwn.EvaluatorEmployeeId);
        Assert.Null(managerOwn.Notice);

        SignIn(AppRoles.Hr, hrId);
        var saved = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "picker-self-notice", 6, EvaluationTypes.Self, null));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == saved)).EvaluatorEmployeeId);
        Assert.False(AssessmentAssessorPicker.ShouldShow(
            new[] { AppRoles.Hr }, employeeId, hrId, EvaluationTypes.Self));
    }

    [Fact]
    public async Task Save_UsesTheChosenAssessor_TheNoAssessorChoice_AndRefusesSomeoneWhoBecameIneligible()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "ثبت", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "اول", "مدیر");
        var otherManagerId = await SeedEmployeeAsync("مدیر", "دوم", "مدیر");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("picker-save");
        SignIn(AppRoles.Hr, hrId);

        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var chosen = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "picker-save", 6, EvaluationTypes.Manager, managerId));
        Assert.Equal(managerId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == chosen)).EvaluatorEmployeeId);

        var none = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "picker-save", 5, EvaluationTypes.Manager, null));
        Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == none)).EvaluatorEmployeeId);

        await SetDirectManagerAsync(employeeId, otherManagerId);
        var stale = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "picker-save", 7, EvaluationTypes.Manager, managerId)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, stale.Message);
        Assert.Equal(2, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task Assignments_AreRefusedOrAcceptedOnEachPath_IncludingReopen_AndOldRowsStayUnchanged()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "اختصاص", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "واجد", "مدیر");
        var strangerId = await SeedEmployeeAsync("غریبه", "فاقد", "کارشناس");
        var peerId = await SeedEmployeeAsync("همتا", "واجد", "کارشناس");
        await SetDirectManagerAsync(employeeId, managerId);
        await PlaceInSameDepartmentAsync(employeeId, peerId);
        await SeedScaleAssessmentAsync("asg-mgr");
        await SeedScaleAssessmentAsync("asg-peer");
        await SeedScaleAssessmentAsync("asg-360");
        await SeedScaleAssessmentAsync("asg-tech");
        await SeedScaleAssessmentAsync("asg-reopen");
        await SeedScaleAssessmentAsync("asg-legacy");
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;
        SignIn(AppRoles.Hr);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.AssignContextualAsync(AssignRequest(employeeId, "asg-mgr", EvaluationTypes.Manager, strangerId)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, refused.Message);
        Assert.DoesNotContain(strangerId.ToString(), refused.Message);
        Assert.Contains(audit.Entries, item => item.Operation == "Assign" && item.Outcome == "failure");
        Assert.DoesNotContain(audit.Entries, item =>
            item.Operation == "Assign" && (item.Message?.Contains(strangerId.ToString()) ?? false));

        var accepted = await _execution.AssignContextualAsync(
            AssignRequest(employeeId, "asg-mgr", EvaluationTypes.Manager, managerId));
        Assert.Equal(managerId, accepted.EvaluatorEmployeeId);

        var empty = await _execution.AssignContextualAsync(
            AssignRequest(employeeId, "asg-peer", EvaluationTypes.Peer, null));
        Assert.Null(empty.EvaluatorEmployeeId);

        var peer = await _execution.AssignContextualAsync(
            AssignRequest(employeeId, "asg-360", EvaluationTypes.ThreeSixty, strangerId));
        Assert.Equal(strangerId, peer.EvaluatorEmployeeId);

        var technical = await _execution.AssignContextualAsync(
            AssignRequest(employeeId, "asg-tech", EvaluationTypes.TechnicalExam, employeeId));
        Assert.Null(technical.EvaluatorEmployeeId);

        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            await service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "asg-tech", 6, EvaluationTypes.TechnicalExam, null));
            var completed = await db.AssessmentAssignments.SingleAsync(item => item.Assessment.Code == "asg-tech");
            Assert.Equal(AssignmentStatuses.Submitted, completed.Status);
        }

        Guid historicalId;
        DateTime historicalAssignedAt;
        await using (var seed = _store.Open())
        {
            var assessment = await seed.Assessments.SingleAsync(item => item.Code == "asg-reopen");
            historicalId = Guid.NewGuid();
            historicalAssignedAt = DateTime.UtcNow.AddDays(-2);
            seed.AssessmentAssignments.Add(new AssessmentAssignment
            {
                AssignmentId = historicalId,
                EmployeeId = employeeId,
                AssessmentId = assessment.AssessmentId,
                DueDate = DateTime.Today.AddDays(-1),
                AssignedAt = historicalAssignedAt,
                EvaluatorEmployeeId = strangerId,
                EvaluationType = EvaluationTypes.Manager,
                Status = AssignmentStatuses.Submitted
            });
            seed.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                AssessmentId = assessment.AssessmentId,
                EmployeeId = employeeId,
                EvaluatorEmployeeId = strangerId,
                EvaluationType = EvaluationTypes.Manager,
                Status = "Completed",
                StartedAt = DateTime.UtcNow.AddDays(-2),
                SubmittedAt = DateTime.UtcNow.AddDays(-1),
                TotalScore = 50
            });
            await seed.SaveChangesAsync();
        }

        await using (var read = _store.Open())
        {
            var stored = await read.AssessmentAssignments.SingleAsync(item => item.AssignmentId == historicalId);
            Assert.Equal(strangerId, stored.EvaluatorEmployeeId);
            Assert.Equal(AssignmentStatuses.Submitted, stored.Status);
        }

        var reopen = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.AssignContextualAsync(AssignRequest(employeeId, "asg-reopen", EvaluationTypes.Manager, strangerId)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, reopen.Message);

        await using (var unchanged = _store.Open())
        {
            var stored = await unchanged.AssessmentAssignments.SingleAsync(item => item.AssignmentId == historicalId);
            Assert.Equal(strangerId, stored.EvaluatorEmployeeId);
            Assert.Equal(AssignmentStatuses.Submitted, stored.Status);
            Assert.Equal(historicalAssignedAt, stored.AssignedAt);
        }

        var reopened = await _execution.AssignContextualAsync(
            AssignRequest(employeeId, "asg-reopen", EvaluationTypes.Manager, managerId));
        Assert.Equal(managerId, reopened.EvaluatorEmployeeId);
        Assert.Equal(AssignmentStatuses.Assigned, reopened.Status);

        Guid legacyId;
        await using (var seed = _store.Open())
        {
            var assessment = await seed.Assessments.SingleAsync(item => item.Code == "asg-legacy");
            legacyId = Guid.NewGuid();
            seed.AssessmentAssignments.Add(new AssessmentAssignment
            {
                AssignmentId = legacyId,
                EmployeeId = employeeId,
                AssessmentId = assessment.AssessmentId,
                DueDate = DateTime.Today.AddDays(-1),
                AssignedAt = DateTime.UtcNow.AddDays(-3),
                EvaluatorEmployeeId = strangerId,
                EvaluationType = EvaluationTypes.Peer,
                Status = AssignmentStatuses.Submitted
            });
            seed.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                AssessmentId = assessment.AssessmentId,
                EmployeeId = employeeId,
                EvaluatorEmployeeId = strangerId,
                EvaluationType = EvaluationTypes.Peer,
                Status = "Completed",
                StartedAt = DateTime.UtcNow.AddDays(-3),
                SubmittedAt = DateTime.UtcNow.AddDays(-2),
                TotalScore = 40
            });
            await seed.SaveChangesAsync();
        }

        await using (var serviceDb = _store.Open())
        {
            var service = new AssessmentService(serviceDb);
            await service.AssignAsync(employeeId, "asg-legacy", DateTime.Today.AddDays(4));
            Assert.Equal(AssessmentAssessorRules.StoredAssessorNoLongerEligibleNotice, service.LastAssignmentNotice);
            Assert.DoesNotContain(strangerId.ToString(), service.LastAssignmentNotice);
            Assert.DoesNotContain("غریبه", service.LastAssignmentNotice);
        }

        await using var legacyRead = _store.Open();
        var legacy = await legacyRead.AssessmentAssignments.SingleAsync(item => item.AssignmentId == legacyId);
        Assert.Null(legacy.EvaluatorEmployeeId);
        Assert.Equal(AssignmentStatuses.Assigned, legacy.Status);
        Assert.Equal(EvaluationTypes.Peer, legacy.EvaluationType);
        Assert.Null(legacy.CompletedAttemptId);
        var legacyAttempt = await legacyRead.AssessmentAttempts.SingleAsync(item =>
            item.EmployeeId == employeeId && item.Assessment.Code == "asg-legacy");
        Assert.Equal(strangerId, legacyAttempt.EvaluatorEmployeeId);
    }

    [Fact]
    public async Task ConfirmedAndUnconfirmedAudit_CoverAllThreeSavePaths_WithoutFailingTheSavedResult()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "ممیزی", "کارشناس");
        var otherId = await SeedEmployeeAsync("کارمند", "دیگر", "کارشناس");
        await SeedScaleAssessmentAsync("audit-self");
        await _store.BootstrapCatalogAsync();
        SignIn(AppRoles.Hr, employeeId);

        var confirming = new ConfirmingAuditLogger(true);
        EncryptedAudit.Current = confirming;
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            var selfRecord = await service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "audit-self", 6, EvaluationTypes.Manager, null));
            Assert.Null(service.LastRecordingAuditWarning);
            Assert.Single(confirming.Entries, item => item.Operation == "SelfRecord" && item.EntityId == selfRecord.ToString());

            SignIn(AppRoles.Hr, otherId);
            var entered = await service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "audit-self", 5, EvaluationTypes.Self, null));
            Assert.Null(service.LastRecordingAuditWarning);
            Assert.Single(confirming.Entries, item => item.Operation == "SelfEnteredForAnother" && item.EntityId == entered.ToString());
        }

        SignIn(AppRoles.Hr, otherId);
        var submitted = await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            Attempt = ScaleAttempt(employeeId, "audit-self", 4, EvaluationTypes.Self, null)
        });
        Assert.Null(_execution.LastRecordingAuditWarning);
        Assert.Single(confirming.Entries, item => item.Operation == "SelfEnteredForAnother" && item.EntityId == submitted.ToString());

        await using (var db = _store.Open())
        {
            var warning = await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SelfScores(70));
            Assert.Null(warning);
        }

        Assert.Equal(1, confirming.Entries.Count(item => item.Operation == "SelfRecord"));
        Assert.Equal(3, confirming.Entries.Count(item => item.Operation == "SelfEnteredForAnother"));

        var refusing = new ConfirmingAuditLogger(false);
        EncryptedAudit.Current = refusing;
        SignIn(AppRoles.Hr, employeeId);
        Guid failedConfirmId;
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            failedConfirmId = await service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "audit-self", 8, EvaluationTypes.Peer, null));
            Assert.Equal(AssessmentAssessorPicker.RecordingAuditWarning, service.LastRecordingAuditWarning);
            Assert.Equal(1, await db.AssessmentAttempts.CountAsync(item => item.AttemptId == failedConfirmId));
        }

        Assert.Contains(refusing.Entries, item => item.Outcome == "failure" && item.Context!["auditConfirmed"] == "false");

        SignIn(AppRoles.Hr, otherId);
        var submitWarningId = await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            Attempt = ScaleAttempt(employeeId, "audit-self", 3, EvaluationTypes.Self, null)
        });
        Assert.Equal(AssessmentAssessorPicker.SelfAssessmentAuditWarning, _execution.LastRecordingAuditWarning);
        Assert.NotEqual(Guid.Empty, submitWarningId);

        await using (var db = _store.Open())
        {
            var warning = await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SelfScores(71));
            Assert.Equal(AssessmentAssessorPicker.SelfAssessmentAuditWarning, warning);
            Assert.Equal(2, await db.AssessmentAttempts.CountAsync(item =>
                item.EmployeeId == employeeId && item.Assessment.Code == SelfAssessmentCatalog.Code));
        }

        EncryptedAudit.Current = new ConfirmingAuditLogger(true);
        await using (var db = _store.Open())
        {
            var unchanged = await new AssessmentService(db).RecordSelfAssessmentAsync(employeeId, SelfScores(71));
            Assert.Null(unchanged);
        }

        var beforeRefuse = refusing.Entries.Count;
        SignIn(AppRoles.DepartmentManager, otherId);
        await using (var db = _store.Open())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new AssessmentService(db).SaveAttemptAsync(ScaleAttempt(
                    employeeId, "audit-self", 9, EvaluationTypes.Self, otherId)));
        }

        Assert.DoesNotContain(refusing.Entries.Skip(beforeRefuse), item => item.Operation is "SelfRecord" or "SelfEnteredForAnother");
    }

    [Fact]
    public void AssessmentCenterPage_KeepsCycleTypeAndPrepareOrder_AndAddsThePicker()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));

        Assert.Contains("x:Name=\"RecordingCycle\"", xaml);
        Assert.Contains("x:Name=\"RecordingEvalType\"", xaml);
        Assert.Contains("x:Name=\"RecordingAssessor\"", xaml);
        Assert.Contains("x:Name=\"AssessorSearch\"", xaml);
        Assert.Contains("AssessmentAssessorPicker.ShouldShow", code);
        Assert.Contains("ListRecordingAssessorOptionsAsync", code);
        Assert.Contains("AssessmentAssessorPicker.ShouldApplyOptionsLoad", code);
        Assert.Contains("PrepareRecordingAssessorAsync", code);
        Assert.Contains("EnsureRecordingAllowedAsync", code);
        Assert.Contains("LastRecordingAuditWarning", code);
        Assert.Contains("AssessmentCenterPersonLoad.ShouldApply", code);
        Assert.Contains("AssessmentRecordingChoices.ShouldApplyLoad", code);
        Assert.Contains("ChosenAssessorNoLongerEligibleMessage", code);
        Assert.Contains("MessageForChosenAssessorRefusal", code);
        Assert.Contains("AssessmentAssessorPicker.FilterVisibleOptions", code);
        Assert.Contains("decision.Notice", code);
        Assert.Contains("RecordingAssessor.ItemsSource = null", code);

        var shell = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentTestShellPage.xaml.cs"));
        Assert.Contains("_session.Status = AssessmentStatus.InProgress;", shell);
        Assert.Contains("BtnNext.IsEnabled = true;", shell);
        Assert.Contains("MessageBox.Show(ex.Message, \"ثبت ارزیابی\"", shell);
    }

    private static ContextualAssignmentRequest AssignRequest(
        Guid employeeId,
        string code,
        string evaluationType,
        Guid? evaluatorId)
        => new()
        {
            EmployeeId = employeeId,
            AssessmentCode = code,
            DueDate = DateTime.Today.AddDays(3),
            EvaluationType = evaluationType,
            EvaluatorEmployeeId = evaluatorId
        };

    private async Task<Guid> SeedEmployeeAsync(string first, string last, string position)
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (4000000000 + n).ToString("0000000000"),
            "picker-" + n + "@example.com");
        employee.FirstName = first;
        employee.LastName = last;
        db.Employees.Add(employee);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = position,
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "P-" + n.ToString("D5")
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task MarkDeletedAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var employee = await db.Employees.SingleAsync(item => item.EmployeeId == employeeId);
        employee.IsDeleted = true;
        await db.SaveChangesAsync();
    }

    private async Task EndEmploymentAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
        supplement.EndDate = DateTime.Today.AddDays(-1);
        await db.SaveChangesAsync();
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await using var db = _store.Open();
        var existing = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
        existing.DirectManagerEmployeeId = managerId;
        await db.SaveChangesAsync();
    }

    private async Task PlaceInSameDepartmentAsync(params Guid[] employeeIds)
    {
        await using var db = _store.Open();
        var department = new Department { Title = "مشترک-" + (++_seq), IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        foreach (var employeeId in employeeIds)
        {
            var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
            supplement.DepartmentId = department.DepartmentId;
        }

        await db.SaveChangesAsync();
    }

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

    private async Task SeedScaleAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        db.Assessments.Add(AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس انتخاب ارزیاب",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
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
        }, "seed"));
        await db.SaveChangesAsync();
    }

    private Task<Project> CreateActiveProjectAsync()
        => _projects.CreateProjectAsync(new Project
        {
            Code = "PKR-" + (++_seq),
            Title = "پروژه انتخاب",
            Status = ProjectStatuses.Active
        });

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

    private static void SignIn(string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant() + "-picker",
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

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }

    private sealed class ConfirmingAuditLogger : IEncryptedAuditLogger
    {
        private readonly bool _confirm;
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public ConfirmingAuditLogger(bool confirm) => _confirm = confirm;
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
        {
            Entries.Add(entry);
            return Task.FromResult(_confirm);
        }
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }
}
