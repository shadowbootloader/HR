using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Keep answers after an assessor refusal, and make a repeated save idempotent.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentAssessorRefusalRecoveryTests : IAsyncLifetime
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
        AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task RefusedSave_StoresNothing_ThenAnotherEligibleAssessorKeepsEveryAnswer()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "پاسخ", "کارشناس");
        var firstManagerId = await SeedEmployeeAsync("مدیر", "اول", "مدیر");
        var secondManagerId = await SeedEmployeeAsync("مدیر", "دوم", "مدیر");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SetDirectManagerAsync(employeeId, firstManagerId);
        await SeedScaleAssessmentAsync("keep-answers");
        SignIn(AppRoles.Hr, hrId);

        var startedAt = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc);
        var cycle = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "KEEP-1",
            Title = "چرخه بازیابی",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true
        });
        var cycleId = cycle.Id;
        var recovery = AssessmentTestSaveRecovery.Start(
            employeeId, hrId, new[] { AppRoles.Hr }, EvaluationTypes.Manager, cycleId, firstManagerId, startedAt);
        var answers = Answers(7);

        await SetDirectManagerAsync(employeeId, secondManagerId);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(SaveFrom(recovery, "keep-answers", answers, startedAt)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, refused.Message);
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());
        Assert.Equal(0, await db.AssessmentAnswers.CountAsync());

        Assert.True(recovery.OpenPickerAfterRefusal(refused.Message));
        Assert.True(recovery.PickerVisible);
        Assert.False(recovery.ChoiceMade);
        Assert.Null(recovery.CurrentChoice);
        Assert.Equal(startedAt, recovery.StartedAt);
        Assert.Equal(cycleId, recovery.EvaluationCycleId);
        Assert.Equal(EvaluationTypes.Manager, recovery.EvaluationType);
        Assert.Equal(employeeId, recovery.EmployeeId);

        var options = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Manager);
        recovery.ApplyOptions(recovery.BeginOptionsLoad(), options);
        Assert.False(recovery.ChoiceMade);
        Assert.Null(recovery.CurrentChoice);
        Assert.Contains(options, item => item.EmployeeId == secondManagerId && item.IsSuggested);
        Assert.DoesNotContain(recovery.VisibleOptions, item => item.IsSuggested && recovery.CurrentChoice == item);

        recovery.Choose(options.Single(item => item.EmployeeId == secondManagerId));
        var savedId = await service.SaveAttemptAsync(SaveFrom(recovery, "keep-answers", answers, startedAt));
        recovery.MarkSaved();

        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAttempts.Include(item => item.Answers).SingleAsync();
        Assert.Equal(savedId, stored.AttemptId);
        Assert.Equal(recovery.AttemptId, stored.AttemptId);
        Assert.Equal(secondManagerId, stored.EvaluatorEmployeeId);
        Assert.Equal(employeeId, stored.EmployeeId);
        Assert.Equal(EvaluationTypes.Manager, stored.EvaluationType);
        Assert.Equal(cycleId, stored.EvaluationCycleId);
        Assert.Equal(startedAt, stored.StartedAt);
        Assert.Equal(7, stored.Answers.Single().NumericValue);
        Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task RefusedSave_ThenNoAssessor_StoresTheOriginalAnswers()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "بدون", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "قبلی", "مدیر");
        var nextManagerId = await SeedEmployeeAsync("مدیر", "بعدی", "مدیر");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("keep-none");
        SignIn(AppRoles.Hr, hrId);

        var startedAt = new DateTime(2026, 6, 2, 10, 0, 0, DateTimeKind.Utc);
        var recovery = AssessmentTestSaveRecovery.Start(
            employeeId, hrId, new[] { AppRoles.Hr }, EvaluationTypes.Manager, null, managerId, startedAt);

        await SetDirectManagerAsync(employeeId, nextManagerId);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(SaveFrom(recovery, "keep-none", Answers(6), startedAt)));
        Assert.Equal(0, await db.AssessmentAttempts.CountAsync());

        Assert.True(recovery.OpenPickerAfterRefusal(refused.Message));
        var options = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Manager);
        recovery.ApplyOptions(recovery.BeginOptionsLoad(), options);
        recovery.Choose(options.Single(item => item.IsNoAssessor));
        Assert.Equal(AssessmentAssessorPicker.NoAssessorNotice, recovery.NoticeBeforeSave());

        var savedId = await service.SaveAttemptAsync(SaveFrom(recovery, "keep-none", Answers(6), startedAt));
        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAttempts.Include(item => item.Answers).SingleAsync(item => item.AttemptId == savedId);
        Assert.Null(stored.EvaluatorEmployeeId);
        Assert.Equal(6, stored.Answers.Single().NumericValue);
        Assert.Equal(startedAt, stored.StartedAt);
        Assert.Equal(employeeId, stored.EmployeeId);
        Assert.Equal(EvaluationTypes.Manager, stored.EvaluationType);
    }

    [Fact]
    public void FreshChoice_IsRequired_NothingIsPreselected_AndSaveWithoutAChoiceIsRefused()
    {
        var employeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var hrId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var managerId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var recovery = AssessmentTestSaveRecovery.Start(
            employeeId, hrId, new[] { AppRoles.Hr }, EvaluationTypes.Manager, null, managerId, DateTime.UtcNow);

        Assert.False(recovery.PickerVisible);
        Assert.True(recovery.OpenPickerAfterRefusal(AssessmentAssessorRules.ManagerAssessorInvalidMessage));
        Assert.False(recovery.ChoiceMade);
        Assert.False(recovery.ChoseNoAssessor);
        Assert.Null(recovery.ChosenAssessorId);
        Assert.Null(recovery.CurrentChoice);
        Assert.Equal(AssessmentAssessorPicker.ChoiceRequiredMessage, recovery.ChoiceRefusal());
        Assert.Null(recovery.NoticeBeforeSave());

        var options = new[]
        {
            new RecordingAssessorOption { IsNoAssessor = true, FullName = AssessmentAssessorPicker.NoAssessorLabel },
            new RecordingAssessorOption { EmployeeId = managerId, FullName = "مدیر", IsSuggested = true }
        };
        recovery.ApplyOptions(recovery.BeginOptionsLoad(), options);
        Assert.False(recovery.ChoiceMade);
        Assert.Null(recovery.CurrentChoice);
        Assert.Equal(AssessmentAssessorPicker.ChoiceRequiredMessage, recovery.ChoiceRefusal());
        Assert.False(recovery.ChoseNoAssessor);
    }

    [Fact]
    public void SecondAssessorRefusal_ClearsTheChoice_AndAsksAgain()
    {
        var employeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var hrId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var first = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var second = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var recovery = AssessmentTestSaveRecovery.Start(
            employeeId, hrId, new[] { AppRoles.Admin }, EvaluationTypes.Manager, null, first, DateTime.UtcNow);
        Assert.True(recovery.OpenPickerAfterRefusal(AssessmentAssessorPicker.ChosenAssessorNoLongerEligibleMessage));

        var options = new[]
        {
            new RecordingAssessorOption { IsNoAssessor = true, FullName = AssessmentAssessorPicker.NoAssessorLabel },
            new RecordingAssessorOption { EmployeeId = second, FullName = "مدیر دوم" }
        };
        recovery.ApplyOptions(recovery.BeginOptionsLoad(), options);
        recovery.Choose(options[1]);
        Assert.True(recovery.ChoiceMade);
        Assert.Equal(second, recovery.EvaluatorForSave());

        Assert.True(recovery.OpenPickerAfterRefusal(AssessmentAssessorRules.ManagerAssessorInvalidMessage));
        Assert.True(recovery.PickerVisible);
        Assert.False(recovery.ChoiceMade);
        Assert.Null(recovery.ChosenAssessorId);
        Assert.Equal(AssessmentAssessorPicker.ChoiceRequiredMessage, recovery.ChoiceRefusal());
    }

    [Fact]
    public void OnlyAssessorRefusals_OpenThePicker()
    {
        var employeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var hrId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var recovery = AssessmentTestSaveRecovery.Start(
            employeeId, hrId, new[] { AppRoles.Hr }, EvaluationTypes.Peer, null, Guid.NewGuid(), DateTime.UtcNow);

        Assert.False(recovery.OpenPickerAfterRefusal(AssessmentAttemptPersistence.MaxAttemptsReachedMessage));
        Assert.False(recovery.OpenPickerAfterRefusal(AssessmentAttemptPersistence.RetakeCooldownMessage));
        Assert.False(recovery.OpenPickerAfterRefusal(AssessmentAttemptPersistence.ClosedCycleMessage));
        Assert.False(recovery.OpenPickerAfterRefusal("خطای پایگاه داده"));
        Assert.False(recovery.PickerVisible);

        Assert.True(recovery.OpenPickerAfterRefusal(AssessmentAssessorRules.PeerAssessorInvalidMessage));
        Assert.True(recovery.PickerVisible);
    }

    [Fact]
    public async Task HrAndAdminSeeThePicker_DepartmentManagerAndOthersDoNot_AndOptionsStayRefused()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "نقش", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "نقش", "مدیر");
        await SeedScaleAssessmentAsync("keep-roles");

        var hr = AssessmentTestSaveRecovery.Start(
            employeeId, managerId, new[] { AppRoles.Hr }, EvaluationTypes.Manager, null, managerId, DateTime.UtcNow);
        var admin = AssessmentTestSaveRecovery.Start(
            employeeId, managerId, new[] { AppRoles.Admin }, EvaluationTypes.Peer, null, managerId, DateTime.UtcNow);
        var department = AssessmentTestSaveRecovery.Start(
            employeeId, managerId, new[] { AppRoles.DepartmentManager }, EvaluationTypes.Manager, null, managerId, DateTime.UtcNow);
        var employee = AssessmentTestSaveRecovery.Start(
            employeeId, managerId, new[] { AppRoles.Employee }, EvaluationTypes.Manager, null, managerId, DateTime.UtcNow);

        Assert.True(hr.PickerApplies);
        Assert.True(admin.PickerApplies);
        Assert.False(department.PickerApplies);
        Assert.False(employee.PickerApplies);
        Assert.False(department.OpenPickerAfterRefusal(AssessmentAssessorRules.IneligibleAssessorMessage));
        Assert.False(department.PickerVisible);
        Assert.Equal(
            AssessmentAssessorRules.IneligibleAssessorMessage,
            department.DisplayMessageForRefusal(AssessmentAssessorRules.IneligibleAssessorMessage));

        SignIn(AppRoles.DepartmentManager, managerId);
        await using var db = _store.Open();
        var denied = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(db).ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Peer));
        Assert.Equal(AssessmentAssessorPicker.OptionsDeniedMessage, denied.Message);
        Assert.DoesNotContain(managerId.ToString(), denied.Message);
    }

    [Fact]
    public void LateOptionsLoad_DoesNotOverwriteANewerLoad_AndAFailedLoadCanBeRetried()
    {
        var employeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var hrId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var recovery = AssessmentTestSaveRecovery.Start(
            employeeId, hrId, new[] { AppRoles.Hr }, EvaluationTypes.ThreeSixty, null, Guid.NewGuid(), DateTime.UtcNow);
        recovery.OpenPickerAfterRefusal(AssessmentAssessorRules.CannotAssessSelfMessage);

        var first = recovery.BeginOptionsLoad();
        Assert.False(recovery.CanSave);
        var second = recovery.BeginOptionsLoad();
        recovery.ApplyOptions(first, new[]
        {
            new RecordingAssessorOption { EmployeeId = Guid.NewGuid(), FullName = "کهنه" }
        });
        Assert.Empty(recovery.Options);
        recovery.FailOptionsLoad(second, "فهرست نیامد");
        Assert.Equal("فهرست نیامد", recovery.OptionsLoadError);
        Assert.True(recovery.CanRetryOptionsLoad);
        Assert.Empty(recovery.Options);

        var retry = recovery.BeginOptionsLoad();
        recovery.ApplyOptions(retry, new[]
        {
            new RecordingAssessorOption { IsNoAssessor = true, FullName = AssessmentAssessorPicker.NoAssessorLabel }
        });
        Assert.Null(recovery.OptionsLoadError);
        Assert.Single(recovery.Options);
        Assert.False(recovery.ChoiceMade);
    }

    [Fact]
    public async Task RepeatedSave_SequentialAndConcurrent_WritesOneResultAndOneRecordingAudit()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "تکرار", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SeedScaleAssessmentAsync("keep-idempotent");
        SignIn(AppRoles.Hr, hrId);

        var audit = new ConfirmingAuditLogger();
        EncryptedAudit.Current = audit;
        var attemptId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 6, 3, 8, 0, 0, DateTimeKind.Utc);
        var save = ScaleAttempt(employeeId, "keep-idempotent", 5, EvaluationTypes.Self, null, attemptId, startedAt);

        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            var first = await service.SaveAttemptAsync(save);
            var second = await service.SaveAttemptAsync(save);
            Assert.Equal(first, second);
            Assert.Equal(attemptId, first);
            Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
        }

        Assert.Equal(1, audit.Entries.Count(item => item.Operation == "SelfEnteredForAnother" && item.Outcome == "success"));
        Assert.Equal(1, audit.Entries.Count(item => item.Operation == "SaveAttempt" && item.Outcome == "success"));

        var path = Path.Combine(Path.GetTempPath(), "hr-replay-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var options = FileOptions(path);
            Guid concurrentEmployeeId;
            await using (var seed = new OfflinePersonnelDbContext(options))
            {
                await seed.Database.EnsureCreatedAsync();
                concurrentEmployeeId = await SeedFileStoreAsync(seed);
            }

            var concurrentId = Guid.NewGuid();
            var concurrentSave = ScaleAttempt(
                concurrentEmployeeId, "keep-file", 6, EvaluationTypes.Self, null, concurrentId, startedAt.AddMinutes(1));
            var concurrentAudit = new ConfirmingAuditLogger();
            EncryptedAudit.Current = concurrentAudit;
            var firstTask = SaveOnFileAsync(options, concurrentSave);
            var secondTask = SaveOnFileAsync(options, concurrentSave);
            var ids = await Task.WhenAll(firstTask, secondTask);
            Assert.Equal(ids[0], ids[1]);
            Assert.Equal(concurrentId, ids[0]);

            await using var read = new OfflinePersonnelDbContext(options);
            Assert.Equal(1, await read.AssessmentAttempts.CountAsync(item => item.AttemptId == concurrentId));
            Assert.Equal(1, concurrentAudit.Entries.Count(item =>
                item.Operation == "SelfEnteredForAnother" && item.Outcome == "success"));
            Assert.Equal(1, concurrentAudit.Entries.Count(item =>
                item.Operation == "SaveAttempt" && item.Outcome == "success"));
        }
        finally
        {
            TryDelete(path);
        }
    }

    [Fact]
    public async Task RepeatSave_WritesOneSuccessAudit_OnBothServices_AndStillLogsFailures()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "ممیزی‌تکرار", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SeedScaleAssessmentAsync("keep-audit-both");
        SignIn(AppRoles.Hr, hrId);

        var audit = new ConfirmingAuditLogger();
        EncryptedAudit.Current = audit;
        var attemptId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 6, 6, 8, 0, 0, DateTimeKind.Utc);
        var save = ScaleAttempt(employeeId, "keep-audit-both", 5, EvaluationTypes.Self, null, attemptId, startedAt);

        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(attemptId, await service.SaveAttemptAsync(save));
            Assert.Equal(attemptId, await service.SaveAttemptAsync(save));
        }

        var execution = new AssessmentExecutionService(_store.Factory());
        var executionId = Guid.NewGuid();
        var executionSave = new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            Attempt = ScaleAttempt(employeeId, "keep-audit-both", 6, EvaluationTypes.Self, null, executionId, startedAt.AddMinutes(2))
        };
        Assert.Equal(executionId, await execution.SubmitAttemptWithContextAsync(executionSave));
        Assert.Equal(executionId, await execution.SubmitAttemptWithContextAsync(executionSave));

        Assert.Equal(1, audit.Entries.Count(item => item.Operation == "SaveAttempt" && item.Outcome == "success"));
        Assert.Equal(1, audit.Entries.Count(item => item.Operation == "SubmitAttemptWithContext" && item.Outcome == "success"));
        Assert.Equal(2, audit.Entries.Count(item => item.Operation == "SelfEnteredForAnother" && item.Outcome == "success"));

        var mismatched = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(_store.Open()).SaveAttemptAsync(ScaleAttempt(
                hrId, "keep-audit-both", 5, EvaluationTypes.Self, null, attemptId, startedAt)));
        Assert.Equal(AssessmentAttemptPersistence.MismatchedAttemptIdMessage, mismatched.Message);
        Assert.Contains(audit.Entries, item =>
            item.Operation == "SaveAttempt" && item.Outcome == "failure"
            && item.Message == AssessmentAttemptPersistence.MismatchedAttemptIdMessage);

        var refusedId = Guid.NewGuid();
        var strangerId = await SeedEmployeeAsync("غریبه", "ممیزی", "کارشناس");
        var refused = ScaleAttempt(employeeId, "keep-audit-both", 7, EvaluationTypes.Manager, strangerId, refusedId, startedAt.AddMinutes(4));
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(refused));
            var managerId = await SeedEmployeeAsync("مدیر", "ممیزی", "مدیر");
            await SetDirectManagerAsync(employeeId, managerId);
            refused.EvaluatorEmployeeId = managerId;
            Assert.Equal(refusedId, await service.SaveAttemptAsync(refused));
        }

        Assert.Equal(1, audit.Entries.Count(item => item.Operation == "SaveAttempt" && item.Outcome == "failure"
            && item.Message == AssessmentAssessorRules.ManagerAssessorInvalidMessage));
        Assert.Equal(2, audit.Entries.Count(item => item.Operation == "SaveAttempt" && item.Outcome == "success"));
    }

    [Fact]
    public async Task RepeatSave_AfterTheFirstLookup_ReturnsTheCommittedResult_OnBothServices()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "دروازه", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SeedScaleAssessmentAsync("keep-gate", maxAttempts: 1);
        SignIn(AppRoles.Hr, hrId);

        var attemptId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 6, 7, 9, 0, 0, DateTimeKind.Utc);
        var save = ScaleAttempt(employeeId, "keep-gate", 5, EvaluationTypes.Self, null, attemptId, startedAt);

        try
        {
            AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = async () =>
            {
                AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
                await using var first = _store.Open();
                await new AssessmentService(first).SaveAttemptAsync(save);
            };

            await using (var second = _store.Open())
            {
                var replayed = await new AssessmentService(second).SaveAttemptAsync(save);
                Assert.Equal(attemptId, replayed);
                Assert.Equal(1, await second.AssessmentAttempts.CountAsync());
            }
        }
        finally
        {
            AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
        }

        var executionId = Guid.NewGuid();
        var executionSave = new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            Attempt = ScaleAttempt(employeeId, "keep-gate", 6, EvaluationTypes.Self, null, executionId, startedAt.AddMinutes(3))
        };
        await SeedScaleAssessmentAsync("keep-gate-exec", maxAttempts: 1);
        executionSave.Attempt.AssessmentCode = "keep-gate-exec";

        try
        {
            AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = async () =>
            {
                AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
                await new AssessmentExecutionService(_store.Factory()).SubmitAttemptWithContextAsync(executionSave);
            };

            var executionReplay = await new AssessmentExecutionService(_store.Factory())
                .SubmitAttemptWithContextAsync(executionSave);
            Assert.Equal(executionId, executionReplay);
            await using var read = _store.Open();
            Assert.Equal(1, await read.AssessmentAttempts.CountAsync(item => item.AttemptId == executionId));
        }
        finally
        {
            AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
        }
    }

    [Fact]
    public async Task RepeatSave_MatchesTheAssessorThatWasStored_AndRefusesADifferentOne()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "بازنویسی", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "اصلی", "مدیر");
        var otherManagerId = await SeedEmployeeAsync("مدیر", "دیگر", "مدیر");
        await SetDirectManagerAsync(employeeId, managerId);
        await SeedScaleAssessmentAsync("keep-tech-own");
        await SeedScaleAssessmentAsync("keep-hr-self");
        await SeedScaleAssessmentAsync("keep-stale-repeat");
        SignIn(AppRoles.Hr, employeeId);

        var startedAt = new DateTime(2026, 6, 8, 10, 0, 0, DateTimeKind.Utc);
        var techId = Guid.NewGuid();
        var tech = ScaleAttempt(employeeId, "keep-tech-own", 5, EvaluationTypes.TechnicalExam, employeeId, techId, startedAt);
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(techId, await service.SaveAttemptAsync(tech));
            Assert.Equal(techId, await service.SaveAttemptAsync(tech));
            Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == techId)).EvaluatorEmployeeId);
        }

        SignIn(AppRoles.Hr, employeeId);
        var selfId = Guid.NewGuid();
        var selfResult = ScaleAttempt(employeeId, "keep-hr-self", 6, EvaluationTypes.Manager, managerId, selfId, startedAt.AddMinutes(1));
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(selfId, await service.SaveAttemptAsync(selfResult));
            Assert.Equal(selfId, await service.SaveAttemptAsync(selfResult));
            Assert.Null((await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == selfId)).EvaluatorEmployeeId);
        }

        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        SignIn(AppRoles.Hr, hrId);
        var staleId = Guid.NewGuid();
        var stale = ScaleAttempt(employeeId, "keep-stale-repeat", 7, EvaluationTypes.Manager, managerId, staleId, startedAt.AddMinutes(2));
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(staleId, await service.SaveAttemptAsync(stale));
            await SetDirectManagerAsync(employeeId, otherManagerId);
            Assert.Equal(staleId, await service.SaveAttemptAsync(stale));

            var other = ScaleAttempt(employeeId, "keep-stale-repeat", 7, EvaluationTypes.Manager, otherManagerId, staleId, startedAt.AddMinutes(2));
            var refused = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() => service.SaveAttemptAsync(other));
            Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAssessorMessage, refused.Message);
            Assert.Equal(managerId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == staleId)).EvaluatorEmployeeId);
        }
    }

    [Fact]
    public async Task RepeatSave_SameAnswersInAnyOrder_Succeed_AndEditedAnswersThrowWithoutWriting()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "پاسخ‌تکرار", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SeedMixedAssessmentAsync("keep-answers-repeat");
        SignIn(AppRoles.Hr, hrId);

        var audit = new ConfirmingAuditLogger();
        EncryptedAudit.Current = audit;
        var attemptId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 6, 9, 8, 0, 0, DateTimeKind.Utc);
        var original = MixedAttempt(employeeId, "keep-answers-repeat", attemptId, startedAt, "a", 4, "متن");
        var reordered = MixedAttempt(employeeId, "keep-answers-repeat", attemptId, startedAt, "a", 4, "متن");
        reordered.Answers.Reverse();
        reordered.TotalScore = 99;
        reordered.LevelLabel = "جعلی";
        reordered.Summary = "جعلی";
        reordered.StartedAt = startedAt.AddHours(3);
        reordered.SubmittedAt = startedAt.AddHours(4);

        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(attemptId, await service.SaveAttemptAsync(original));
            var stored = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
            Assert.Equal(attemptId, await service.SaveAttemptAsync(reordered));
            Assert.Equal(stored.TotalScore, service.LastSavedAttempt!.TotalScore);
            Assert.Equal(stored.LevelLabel, service.LastSavedAttempt.LevelLabel);
            Assert.Equal(stored.Summary, service.LastSavedAttempt.Summary);
        }

        var blankId = Guid.NewGuid();
        var blank = MixedAttempt(employeeId, "keep-answers-repeat", blankId, startedAt.AddMinutes(5), "a", 4, "   ");
        var missingText = MixedAttempt(employeeId, "keep-answers-repeat", blankId, startedAt.AddMinutes(5), "a", 4, null);
        missingText.Answers.RemoveAll(item => item.QuestionCode == "q3");
        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(blankId, await service.SaveAttemptAsync(blank));
            Assert.Equal(blankId, await service.SaveAttemptAsync(missingText));
        }

        var execution = new AssessmentExecutionService(_store.Factory());
        var executionId = Guid.NewGuid();
        var executionSave = new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            Attempt = MixedAttempt(employeeId, "keep-answers-repeat", executionId, startedAt.AddMinutes(1), "b", 6, "دیگر")
        };
        Assert.Equal(executionId, await execution.SubmitAttemptWithContextAsync(executionSave));
        executionSave.Attempt.Answers.Reverse();
        Assert.Equal(executionId, await execution.SubmitAttemptWithContextAsync(executionSave));

        await AssertEditedRepeatRejected(employeeId, "keep-answers-repeat", attemptId, startedAt, MixedAttempt(employeeId, "keep-answers-repeat", attemptId, startedAt, "b", 4, "متن"));
        await AssertEditedRepeatRejected(employeeId, "keep-answers-repeat", attemptId, startedAt, MixedAttempt(employeeId, "keep-answers-repeat", attemptId, startedAt, "a", 7, "متن"));
        await AssertEditedRepeatRejected(employeeId, "keep-answers-repeat", attemptId, startedAt, MixedAttempt(employeeId, "keep-answers-repeat", attemptId, startedAt, "a", 4, "ویرایش"));
        var removed = MixedAttempt(employeeId, "keep-answers-repeat", attemptId, startedAt, "a", 4, "متن");
        removed.Answers.RemoveAll(item => item.QuestionCode == "q3");
        await AssertEditedRepeatRejected(employeeId, "keep-answers-repeat", attemptId, startedAt, removed);
        var added = MixedAttempt(employeeId, "keep-answers-repeat", attemptId, startedAt, "a", 4, "متن");
        added.Answers.Add(new AnswerSave { QuestionCode = "q4", TextValue = "اضافه" });
        await AssertEditedRepeatRejected(employeeId, "keep-answers-repeat", attemptId, startedAt, added);

        var executionEdited = new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            Attempt = MixedAttempt(employeeId, "keep-answers-repeat", executionId, startedAt.AddMinutes(1), "a", 6, "دیگر")
        };
        var executionError = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() =>
            execution.SubmitAttemptWithContextAsync(executionEdited));
        Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage, executionError.Message);

        Assert.Equal(2, audit.Entries.Count(item => item.Operation == "SaveAttempt" && item.Outcome == "success"));
        Assert.True(audit.Entries.Count(item =>
            item.Operation == "SaveAttempt"
            && item.Outcome == "failure"
            && item.Message == AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage) >= 5);
        Assert.Equal(1, audit.Entries.Count(item =>
            item.Operation == "SubmitAttemptWithContext"
            && item.Outcome == "failure"
            && item.Message == AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage));
    }

    [Fact]
    public async Task RepeatSave_AfterALostReply_AcceptsTheSameAnswers_AndRejectsAnEditedAnswer()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "گم‌شده", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SeedScaleAssessmentAsync("keep-lost-reply");
        SignIn(AppRoles.Hr, hrId);
        var audit = new ConfirmingAuditLogger();
        EncryptedAudit.Current = audit;
        var attemptId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 6, 10, 9, 0, 0, DateTimeKind.Utc);
        var save = ScaleAttempt(employeeId, "keep-lost-reply", 5, EvaluationTypes.Self, null, attemptId, startedAt);

        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(attemptId, await service.SaveAttemptAsync(save));
            Assert.Equal(attemptId, await service.SaveAttemptAsync(save));
            var edited = ScaleAttempt(employeeId, "keep-lost-reply", 8, EvaluationTypes.Self, null, attemptId, startedAt);
            var error = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() => service.SaveAttemptAsync(edited));
            Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage, error.Message);
            Assert.Equal(attemptId, error.AttemptId);
            Assert.DoesNotContain(hrId.ToString(), error.Message);
            Assert.DoesNotContain(employeeId.ToString(), error.ToString());
        }

        await using var fresh = _store.Open();
        var stored = await fresh.AssessmentAttempts.Include(item => item.Answers).SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(5, stored.Answers.Single().NumericValue);
        Assert.Equal(1, await fresh.AssessmentAttempts.CountAsync(item => item.AttemptId == attemptId));
        Assert.Equal(1, audit.Entries.Count(item => item.Operation == "SaveAttempt" && item.Outcome == "success"));
        Assert.Equal(1, audit.Entries.Count(item =>
            item.Operation == "SaveAttempt"
            && item.Outcome == "failure"
            && item.Message == AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage));
    }

    [Fact]
    public async Task OverlappingSaves_WithDifferentAnswers_KeepOneResult_AndRejectTheOther()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "همپوشان", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SeedScaleAssessmentAsync("keep-overlap", maxAttempts: 1);
        SignIn(AppRoles.Hr, hrId);
        var attemptId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 6, 11, 10, 0, 0, DateTimeKind.Utc);
        var first = ScaleAttempt(employeeId, "keep-overlap", 5, EvaluationTypes.Self, null, attemptId, startedAt);
        var second = ScaleAttempt(employeeId, "keep-overlap", 8, EvaluationTypes.Self, null, attemptId, startedAt);

        try
        {
            AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = async () =>
            {
                AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
                await using var db = _store.Open();
                await new AssessmentService(db).SaveAttemptAsync(first);
            };

            await using var later = _store.Open();
            var error = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() =>
                new AssessmentService(later).SaveAttemptAsync(second));
            Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage, error.Message);
            Assert.Equal(1, await later.AssessmentAttempts.CountAsync(item => item.AttemptId == attemptId));
            Assert.Equal(5, (await later.AssessmentAnswers.SingleAsync(item => item.AttemptId == attemptId)).NumericValue);
        }
        finally
        {
            AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
        }

        await SeedScaleAssessmentAsync("keep-overlap-exec", maxAttempts: 1);
        var executionId = Guid.NewGuid();
        var executionFirst = new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            Attempt = ScaleAttempt(employeeId, "keep-overlap-exec", 4, EvaluationTypes.Self, null, executionId, startedAt)
        };
        var executionSecond = new ContextualAttemptSave
        {
            EvaluationType = EvaluationTypes.Self,
            Attempt = ScaleAttempt(employeeId, "keep-overlap-exec", 9, EvaluationTypes.Self, null, executionId, startedAt)
        };
        try
        {
            AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = async () =>
            {
                AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
                await new AssessmentExecutionService(_store.Factory()).SubmitAttemptWithContextAsync(executionFirst);
            };
            var error = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() =>
                new AssessmentExecutionService(_store.Factory()).SubmitAttemptWithContextAsync(executionSecond));
            Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage, error.Message);
        }
        finally
        {
            AssessmentAttemptPersistence.AfterUnmatchedReplayLookupForTests = null;
        }
    }

    [Fact]
    public async Task RepeatSave_StillWorksAfterTheDefinitionIsEditedOrRetired()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "تعریف", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SeedScaleAssessmentAsync("keep-edited-def");
        await SeedScaleAssessmentAsync("keep-retired-def");
        SignIn(AppRoles.Hr, hrId);
        var startedAt = new DateTime(2026, 6, 12, 11, 0, 0, DateTimeKind.Utc);
        var editedId = Guid.NewGuid();
        var retiredId = Guid.NewGuid();
        var edited = ScaleAttempt(employeeId, "keep-edited-def", 5, EvaluationTypes.Self, null, editedId, startedAt);
        var retired = ScaleAttempt(employeeId, "keep-retired-def", 6, EvaluationTypes.Self, null, retiredId, startedAt);

        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(editedId, await service.SaveAttemptAsync(edited));
            Assert.Equal(retiredId, await service.SaveAttemptAsync(retired));
        }

        await using (var db = _store.Open())
        {
            var assessment = await db.Assessments.Include(item => item.Questions).SingleAsync(item => item.Code == "keep-edited-def");
            assessment.Questions.Single().Text = "نمره ویرایش‌شده";
            assessment.Title = "عنوان تازه";
            var retiredAssessment = await db.Assessments.SingleAsync(item => item.Code == "keep-retired-def");
            retiredAssessment.Status = AssessmentStatuses.Retired;
            retiredAssessment.IsActive = false;
            await db.SaveChangesAsync();
        }

        await using (var db = _store.Open())
        {
            var service = new AssessmentService(db);
            Assert.Equal(editedId, await service.SaveAttemptAsync(edited));
            Assert.Equal(retiredId, await service.SaveAttemptAsync(retired));
            var editedAnswers = ScaleAttempt(employeeId, "keep-edited-def", 9, EvaluationTypes.Self, null, editedId, startedAt);
            var error = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() => service.SaveAttemptAsync(editedAnswers));
            Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage, error.Message);
        }
    }

    [Fact]
    public async Task RepeatSave_AssessorDifference_UsesTheDedicatedException_AndHidesOtherRows()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "ارزیاب‌تکرار", "کارشناس");
        var otherId = await SeedEmployeeAsync("کارمند", "دیگر", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "اصلی", "مدیر");
        var otherManagerId = await SeedEmployeeAsync("مدیر", "دیگر", "مدیر");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SetDirectManagerAsync(employeeId, managerId);
        await SetDirectManagerAsync(otherId, managerId);
        await SeedScaleAssessmentAsync("keep-assessor-repeat");
        SignIn(AppRoles.Hr, hrId);

        var attemptId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 6, 13, 12, 0, 0, DateTimeKind.Utc);
        var save = ScaleAttempt(employeeId, "keep-assessor-repeat", 5, EvaluationTypes.Manager, managerId, attemptId, startedAt);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        Assert.Equal(attemptId, await service.SaveAttemptAsync(save));
        var stored = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);

        await SetDirectManagerAsync(employeeId, otherManagerId);
        var assessorOnly = ScaleAttempt(employeeId, "keep-assessor-repeat", 5, EvaluationTypes.Manager, otherManagerId, attemptId, startedAt);
        var assessorError = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() => service.SaveAttemptAsync(assessorOnly));
        Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAssessorMessage, assessorError.Message);
        Assert.Equal(stored.TotalScore, assessorError.TotalScore);
        AssertNoAssessorLeak(assessorError, managerId, otherManagerId, "مدیر");

        var both = ScaleAttempt(employeeId, "keep-assessor-repeat", 8, EvaluationTypes.Manager, otherManagerId, attemptId, startedAt);
        var bothError = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() => service.SaveAttemptAsync(both));
        Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage, bothError.Message);
        AssertNoAssessorLeak(bothError, managerId, otherManagerId, "مدیر");

        var otherEmployee = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(otherId, "keep-assessor-repeat", 5, EvaluationTypes.Manager, managerId, attemptId, startedAt)));
        Assert.Equal(AssessmentAttemptPersistence.MismatchedAttemptIdMessage, otherEmployee.Message);
        Assert.DoesNotContain(stored.TotalScore!.Value.ToString("0.#"), otherEmployee.Message);

        SignIn(AppRoles.Employee, employeeId);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "keep-assessor-repeat", 8, EvaluationTypes.Manager, managerId, attemptId, startedAt)));
        Assert.DoesNotContain(stored.Summary ?? "___", denied.Message);
        Assert.Equal(managerId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).EvaluatorEmployeeId);
        Assert.Equal(5, (await db.AssessmentAnswers.SingleAsync(item => item.AttemptId == attemptId)).NumericValue);
    }

    [Fact]
    public void AlreadySavedException_FinishesThePage_WithoutOpeningThePicker()
    {
        var employeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var hrId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var recovery = AssessmentTestSaveRecovery.Start(
            employeeId, hrId, new[] { AppRoles.Hr }, EvaluationTypes.Manager, null, Guid.NewGuid(), DateTime.UtcNow);
        recovery.OpenPickerAfterRefusal(AssessmentAssessorRules.ManagerAssessorInvalidMessage);
        Assert.True(recovery.PickerVisible);

        var exception = new AttemptAlreadySavedException(
            recovery.AttemptId,
            AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage,
            72.5,
            "ثبت",
            "خلاصه ذخیره‌شده",
            new DateTime(2026, 6, 14, 8, 30, 0, DateTimeKind.Utc));
        recovery.MarkAlreadySaved(exception);
        Assert.True(recovery.Saved);
        Assert.False(recovery.CanSave);
        Assert.False(recovery.PickerVisible);
        Assert.False(recovery.OpenPickerAfterRefusal(exception.Message));
        Assert.False(recovery.OpenPickerAfterRefusal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAssessorMessage));
        var dialog = recovery.FormatStoredResultDialog(exception.Message);
        Assert.Contains(AssessmentTestSaveRecovery.StoredResultLabel, dialog);
        Assert.Contains("خلاصه ذخیره‌شده", dialog);
        Assert.Contains("72.5", dialog);
        Assert.Contains("ثبت", dialog);
        Assert.DoesNotContain(hrId.ToString(), dialog);
    }

    [Fact]
    public async Task AttemptId_BelongingToAnotherEmployeeAssessmentOrContext_IsRefused()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "شناسه", "کارشناس");
        var otherId = await SeedEmployeeAsync("کارمند", "دیگر", "کارشناس");
        var managerId = await SeedEmployeeAsync("مدیر", "شناسه", "مدیر");
        await SetDirectManagerAsync(employeeId, managerId);
        await SetDirectManagerAsync(otherId, managerId);
        await SeedScaleAssessmentAsync("keep-id-a");
        await SeedScaleAssessmentAsync("keep-id-b");
        SignIn(AppRoles.Hr);

        var attemptId = Guid.NewGuid();
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "keep-id-a", 5, EvaluationTypes.Manager, managerId, attemptId, DateTime.UtcNow));

        var otherEmployee = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                otherId, "keep-id-a", 5, EvaluationTypes.Manager, managerId, attemptId, DateTime.UtcNow)));
        Assert.Equal(AssessmentAttemptPersistence.MismatchedAttemptIdMessage, otherEmployee.Message);

        var otherAssessment = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "keep-id-b", 5, EvaluationTypes.Manager, managerId, attemptId, DateTime.UtcNow)));
        Assert.Equal(AssessmentAttemptPersistence.MismatchedAttemptIdMessage, otherAssessment.Message);

        var otherType = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(
                employeeId, "keep-id-a", 5, EvaluationTypes.Peer, managerId, attemptId, DateTime.UtcNow)));
        Assert.Equal(AssessmentAttemptPersistence.MismatchedAttemptIdMessage, otherType.Message);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task RepeatedSave_SucceedsWhenMaxAttemptsIsOne_AndWhenACooldownApplies()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "سقف", "کارشناس");
        var hrId = await SeedEmployeeAsync("منبع", "انسانی", "کارشناس");
        await SeedScaleAssessmentAsync("keep-max", maxAttempts: 1, cooldownDays: 7);
        SignIn(AppRoles.Hr, hrId);

        var attemptId = Guid.NewGuid();
        var startedAt = new DateTime(2026, 6, 4, 11, 0, 0, DateTimeKind.Utc);
        var save = ScaleAttempt(employeeId, "keep-max", 4, EvaluationTypes.Self, null, attemptId, startedAt);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var first = await service.SaveAttemptAsync(save);
        var repeated = await service.SaveAttemptAsync(save);
        Assert.Equal(first, repeated);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());

        var fresh = ScaleAttempt(employeeId, "keep-max", 8, EvaluationTypes.Self, null, Guid.NewGuid(), startedAt.AddHours(1));
        var maxed = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(fresh));
        Assert.Equal(AssessmentAttemptPersistence.MaxAttemptsReachedMessage, maxed.Message);

        var assessment = await db.Assessments.SingleAsync(item => item.Code == "keep-max");
        assessment.MaxAttempts = 3;
        await db.SaveChangesAsync();
        var cooled = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(fresh));
        Assert.Equal(AssessmentAttemptPersistence.RetakeCooldownMessage, cooled.Message);

        var again = await service.SaveAttemptAsync(save);
        Assert.Equal(first, again);
        Assert.Equal(1, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public async Task CallersWithoutAnAttemptId_StillCreateANewResult_AndAResendOfStartedAtIsRefused()
    {
        var employeeId = await SeedEmployeeAsync("کارمند", "قدیم", "کارشناس");
        await SeedScaleAssessmentAsync("keep-legacy");
        SignIn(AppRoles.Hr, employeeId);

        var startedAt = new DateTime(2026, 6, 5, 12, 0, 0, DateTimeKind.Utc);
        await using var db = _store.Open();
        var service = new AssessmentService(db);
        var first = ScaleAttempt(employeeId, "keep-legacy", 5, EvaluationTypes.Self, employeeId, null, startedAt);
        var firstId = await service.SaveAttemptAsync(first);
        var second = ScaleAttempt(employeeId, "keep-legacy", 6, EvaluationTypes.Self, employeeId, null, startedAt.AddMinutes(5));
        var secondId = await service.SaveAttemptAsync(second);
        Assert.NotEqual(firstId, secondId);
        Assert.Equal(2, await db.AssessmentAttempts.CountAsync());

        var resend = ScaleAttempt(employeeId, "keep-legacy", 7, EvaluationTypes.Self, employeeId, null, startedAt);
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(resend));
        Assert.Equal(AssessmentAttemptPersistence.DuplicateAttemptMessage, duplicate.Message);
        Assert.Equal(2, await db.AssessmentAttempts.CountAsync());
    }

    [Fact]
    public void TestShellAndCenter_WireRecoveryPickerAttemptIdAndKeepSavingGuards()
    {
        var root = FindRepoRoot();
        var shellXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentTestShellPage.xaml"));
        var shell = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentTestShellPage.xaml.cs"));
        var center = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", shellXaml);
        Assert.Contains("x:Name=\"AssessorRecoveryPanel\"", shellXaml);
        Assert.Contains("x:Name=\"AssessorSearch\"", shellXaml);
        Assert.Contains("x:Name=\"RecordingAssessor\"", shellXaml);
        Assert.Contains("x:Name=\"BtnRetryAssessorOptions\"", shellXaml);
        Assert.Contains("AssessmentTestSaveRecovery.Start", center);
        Assert.Contains("AttemptId = recovery.AttemptId", center);
        Assert.Contains("EvaluatorEmployeeId = recovery.EvaluatorForSave()", center);
        Assert.Contains("recovery.MarkSaved()", center);
        Assert.Contains("ListRecordingAssessorOptionsAsync", center);
        Assert.Contains("ChoiceRefusal()", shell);
        Assert.Contains("NoticeBeforeSave()", shell);
        Assert.Contains("OpenPickerAfterRefusal", shell);
        Assert.Contains("FilterVisibleOptions", File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "AssessmentTestSaveRecovery.cs")));
        Assert.Contains("ShouldApplyOptionsLoad", shell);
        Assert.Contains("if (!AssessmentAccess.CanStartAttempt || _saving) return;", shell);
        Assert.Contains("_saving = true;", shell);
        Assert.Contains("if (_recovery?.Saved == true)", shell);
        Assert.Contains("LastAssignmentNotice", center);
        Assert.Contains("AttemptAlreadySavedException", shell);
        Assert.Contains("MarkAlreadySaved", shell);
        Assert.Contains("FormatStoredResultDialog", shell);
        Assert.Contains("نتیجه ثبت‌شده", File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "AssessmentTestSaveRecovery.cs")));
        Assert.Contains("LastSavedAttempt", center);
    }

    private static AttemptSave SaveFrom(
        AssessmentTestSaveRecovery recovery,
        string code,
        List<AnswerSave> answers,
        DateTime startedAt) => new()
    {
        AttemptId = recovery.AttemptId,
        EmployeeId = recovery.EmployeeId,
        AssessmentCode = code,
        StartedAt = recovery.StartedAt,
        SubmittedAt = startedAt.AddMinutes(20),
        EvaluationType = recovery.EvaluationType,
        EvaluationCycleId = recovery.EvaluationCycleId,
        EvaluatorEmployeeId = recovery.EvaluatorForSave(),
        Answers = answers
    };

    private static List<AnswerSave> Answers(double value)
        => new() { new AnswerSave { QuestionCode = "q1", NumericValue = value } };

    private async Task AssertEditedRepeatRejected(
        Guid employeeId,
        string code,
        Guid attemptId,
        DateTime startedAt,
        AttemptSave edited)
    {
        await using var db = _store.Open();
        var before = await db.AssessmentAttempts.Include(item => item.Answers).SingleAsync(item => item.AttemptId == attemptId);
        var error = await Assert.ThrowsAsync<AttemptAlreadySavedException>(() =>
            new AssessmentService(db).SaveAttemptAsync(edited));
        Assert.Equal(AssessmentAttemptPersistence.AttemptAlreadySavedDifferentAnswersMessage, error.Message);
        Assert.Equal(before.TotalScore, error.TotalScore);
        await using var fresh = _store.Open();
        var after = await fresh.AssessmentAttempts.Include(item => item.Answers).SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(before.Answers.Count, after.Answers.Count);
        Assert.Equal(
            before.Answers.Select(item => (item.NumericValue, item.TextValue, item.OptionId)).OrderBy(item => item.NumericValue).ToList(),
            after.Answers.Select(item => (item.NumericValue, item.TextValue, item.OptionId)).OrderBy(item => item.NumericValue).ToList());
    }

    private static void AssertNoAssessorLeak(AttemptAlreadySavedException error, Guid first, Guid second, string name)
    {
        var text = error.Message + error.Summary + error.LevelLabel + error;
        Assert.DoesNotContain(first.ToString(), text);
        Assert.DoesNotContain(second.ToString(), text);
        Assert.DoesNotContain(name, error.Message);
    }

    private static AttemptSave MixedAttempt(
        Guid employeeId,
        string code,
        Guid attemptId,
        DateTime startedAt,
        string option,
        double numeric,
        string? text) => new()
    {
        AttemptId = attemptId,
        EmployeeId = employeeId,
        AssessmentCode = code,
        StartedAt = startedAt,
        SubmittedAt = startedAt.AddMinutes(10),
        EvaluationType = EvaluationTypes.Self,
        Answers =
        {
            new AnswerSave { QuestionCode = "q1", OptionCode = option },
            new AnswerSave { QuestionCode = "q2", NumericValue = numeric },
            new AnswerSave { QuestionCode = "q3", TextValue = text }
        }
    };

    private async Task SeedMixedAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        db.Assessments.Add(AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "آزمون ترکیبی",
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
                    QuestionType = "SingleChoice",
                    Text = "گزینه",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    Options =
                    {
                        new OptionRecord { Code = "a", Text = "الف", Score = 1, SortOrder = 1 },
                        new OptionRecord { Code = "b", Text = "ب", Score = 2, SortOrder = 2 }
                    }
                },
                new QuestionRecord
                {
                    Code = "q2",
                    SortOrder = 2,
                    QuestionType = "Scale",
                    Text = "نمره",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = 0,
                    MaxValue = 10
                },
                new QuestionRecord
                {
                    Code = "q3",
                    SortOrder = 3,
                    QuestionType = "TextShort",
                    Text = "متن",
                    IsRequired = false,
                    CountsTowardTotal = false,
                    Weight = 0
                }
            }
        }, "seed"));
        await db.SaveChangesAsync();
    }

    private static AttemptSave ScaleAttempt(
        Guid employeeId,
        string code,
        double value,
        string evaluationType,
        Guid? evaluatorId,
        Guid? attemptId,
        DateTime startedAt) => new()
    {
        AttemptId = attemptId,
        EmployeeId = employeeId,
        AssessmentCode = code,
        StartedAt = startedAt,
        SubmittedAt = startedAt.AddMinutes(15),
        EvaluationType = evaluationType,
        EvaluatorEmployeeId = evaluatorId,
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = value } }
    };

    private async Task<Guid> SeedFileStoreAsync(OfflinePersonnelDbContext db)
    {
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        var employee = SqlitePersonnelStore.NewEmployee("4300000001", "keep-file@example.com");
        var hr = SqlitePersonnelStore.NewEmployee("4300000002", "keep-file-hr@example.com");
        db.Employees.AddRange(employee, hr);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "KF-1"
        });
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = hr.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "KF-2"
        });
        db.Assessments.Add(AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = "keep-file",
            Title = "مقیاس همزمان",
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
        SignIn(AppRoles.Hr, hr.EmployeeId);
        return employee.EmployeeId;
    }

    private static DbContextOptions<PersonnelDbContext> FileOptions(string path)
        => new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Cache = SqliteCacheMode.Shared,
                DefaultTimeout = 30
            }.ToString())
            .Options;

    private static async Task<Guid> SaveOnFileAsync(DbContextOptions<PersonnelDbContext> options, AttemptSave save)
    {
        await using var db = new OfflinePersonnelDbContext(options);
        return await new AssessmentService(db).SaveAttemptAsync(save);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { }
        try { File.Delete(path + "-wal"); } catch (IOException) { }
        try { File.Delete(path + "-shm"); } catch (IOException) { }
    }

    private async Task<Guid> SeedEmployeeAsync(string first, string last, string position)
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (4100000000 + n).ToString("0000000000"),
            "keep-" + n + "@example.com");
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
            PersonnelCode = "K-" + n.ToString("D5")
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await using var db = _store.Open();
        var existing = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
        existing.DirectManagerEmployeeId = managerId;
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

    private async Task SeedScaleAssessmentAsync(string code, int? maxAttempts = null, int? cooldownDays = null)
    {
        await using var db = _store.Open();
        var entity = AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس بازیابی ارزیاب",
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
        }, "seed");
        entity.MaxAttempts = maxAttempts;
        entity.RetakeCooldownDays = cooldownDays;
        db.Assessments.Add(entity);
        await db.SaveChangesAsync();
    }

    private static void SignIn(string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant() + "-keep",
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

    private sealed class ConfirmingAuditLogger : IEncryptedAuditLogger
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
