using System.Diagnostics;
using System.Security.Cryptography;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class CycleLockAppealWindowTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private GovernanceAndIdpService _service = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _service = new GovernanceAndIdpService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void AppealWindow_LastDayIsEndDatePlusFourteen_AndDefaultEndDateHasNoLimit()
    {
        Assert.Equal(14, AppealWindow.AppealWindowDays);
        Assert.Equal(14, GovernanceAndIdpService.AppealWindowDays);

        var endDate = new DateTime(2026, 6, 1, 18, 45, 0);
        var lastAllowed = new DateTime(2026, 6, 15);
        Assert.Equal(lastAllowed, AppealWindow.LastAllowedDay(endDate));
        Assert.True(AppealWindow.IsOpen(endDate, lastAllowed));
        Assert.True(AppealWindow.IsOpen(endDate, lastAllowed.AddHours(23)));
        Assert.False(AppealWindow.IsOpen(endDate, lastAllowed.AddDays(1)));
        Assert.True(AppealWindow.IsOpen(null, lastAllowed.AddDays(30)));
        Assert.True(AppealWindow.IsOpen(default(DateTime), lastAllowed.AddDays(30)));
        Assert.Null(AppealWindow.LastAllowedDay(null));
        Assert.Null(AppealWindow.LastAllowedDay(default(DateTime)));
        Assert.Equal(string.Empty, AppealWindow.FormLabel(null));
        Assert.Contains(CareerDevelopmentUiLabels.FormatDate(lastAllowed), AppealWindow.ClosedMessage(lastAllowed));
        Assert.Contains(CareerDevelopmentUiLabels.FormatDate(lastAllowed), AppealWindow.FormLabel(endDate, lastAllowed));
        Assert.Contains("گذشته است", AppealWindow.FormLabel(endDate, lastAllowed.AddDays(1)));
    }

    [Fact]
    public async Task RecordCalibrationAdjustmentAsync_RefusedWhenCycleClosed_LeavesScoreAndAuditUnchanged()
    {
        var employeeId = await SeedEmployeeAsync("بسته", "کالیبر");
        var cycleId = await SeedCycleAsync("CYC-CAL-CL", EvaluationCycleStatuses.Closed, DateTime.Today.AddDays(10));
        var assessmentId = await SeedAssessmentAsync("cal-closed");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, 70.0, cycleId);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
            {
                AttemptId = attemptId,
                NewScore = 81m,
                Reason = "کالیبراسیون پس از بستن دوره",
                ApprovedBy = "کمیته"
            }));
        Assert.Equal(GovernanceAndIdpService.ClosedCycleCalibrationRefusedMessage, refused.Message);

        await using var db = _store.Open();
        var attempt = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(70.0, attempt.TotalScore);
        Assert.Empty(await db.ScoreAdjustmentAudits.Where(item => item.AttemptId == attemptId).ToListAsync());
    }

    [Theory]
    [InlineData(EvaluationCycleStatuses.Active)]
    [InlineData(EvaluationCycleStatuses.Planned)]
    public async Task RecordCalibrationAdjustmentAsync_AllowedWhenCycleOpen(string status)
    {
        var employeeId = await SeedEmployeeAsync("باز", "کالیبر");
        var cycleId = await SeedCycleAsync("CYC-CAL-" + status, status, DateTime.Today.AddDays(10));
        var assessmentId = await SeedAssessmentAsync("cal-" + status);
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, 70.0, cycleId);

        var audit = await _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
        {
            AttemptId = attemptId,
            NewScore = 74m,
            Reason = "کالیبراسیون دوره باز",
            ApprovedBy = "کمیته"
        });

        Assert.True(audit.IsCalibrationAdjustment);
        Assert.Equal(74m, audit.NewScore);
        await using var db = _store.Open();
        Assert.Equal(74.0, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == attemptId)).TotalScore);
    }

    [Fact]
    public async Task RecordCalibrationAdjustmentAsync_AllowedWhenAttemptHasNoCycle()
    {
        var employeeId = await SeedEmployeeAsync("بدون", "دوره");
        var assessmentId = await SeedAssessmentAsync("cal-nocycle");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, 66.0, cycleId: null);

        var audit = await _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
        {
            AttemptId = attemptId,
            NewScore = 69m,
            Reason = "کالیبراسیون بدون دوره",
            ApprovedBy = "کمیته"
        });

        Assert.Equal(69m, audit.NewScore);
    }

    [Fact]
    public async Task SubmitAppealAsync_AllowedOnLastDay_AndRefusedTheDayAfterWithoutSaving()
    {
        var today = DateTime.Today;
        var employeeId = await SeedEmployeeAsync("مهلت", "اعتراض");
        var assessmentId = await SeedAssessmentAsync("appeal-window");
        var lastDayCycle = await SeedCycleAsync(
            "CYC-WIN-LAST",
            EvaluationCycleStatuses.Active,
            today.AddDays(-AppealWindow.AppealWindowDays));
        var expiredCycle = await SeedCycleAsync(
            "CYC-WIN-LATE",
            EvaluationCycleStatuses.Active,
            today.AddDays(-(AppealWindow.AppealWindowDays + 1)));
        var lastDayAttempt = await SeedAttemptAsync(assessmentId, employeeId, 71.0, lastDayCycle);
        var expiredAttempt = await SeedAttemptAsync(assessmentId, employeeId, 72.0, expiredCycle);

        var allowed = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = lastDayAttempt,
            Reason = "اعتراض در آخرین روز مهلت"
        });
        Assert.Equal(AppealStatuses.Submitted, allowed.Status);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = employeeId,
                AttemptId = expiredAttempt,
                Reason = "اعتراض پس از مهلت"
            }));
        Assert.Equal(AppealWindow.ClosedMessage(today.AddDays(-1)), refused.Message);
        Assert.Contains(CareerDevelopmentUiLabels.FormatDate(today.AddDays(-1)), refused.Message);

        await using var db = _store.Open();
        Assert.Equal(1, await db.AssessmentAppeals.CountAsync());
        Assert.False(await db.AssessmentAppeals.AnyAsync(item => item.AttemptId == expiredAttempt));
    }

    [Fact]
    public async Task SubmitAppealAsync_NoCycleOrDefaultEndDate_HasNoWindowLimit()
    {
        var employeeId = await SeedEmployeeAsync("آزاد", "مهلت");
        var assessmentId = await SeedAssessmentAsync("appeal-unlimited");
        var defaultCycle = await SeedCycleAsync("CYC-WIN-DEF", EvaluationCycleStatuses.Closed, default);
        var noCycleAttempt = await SeedAttemptAsync(assessmentId, employeeId, 60.0, cycleId: null);
        var defaultAttempt = await SeedAttemptAsync(assessmentId, employeeId, 61.0, defaultCycle);

        var noCycle = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = noCycleAttempt,
            Reason = "اعتراض بدون دوره"
        });
        var defaultEnd = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = defaultAttempt,
            Reason = "اعتراض با تاریخ پایان پیش‌فرض"
        });

        Assert.Equal(AppealStatuses.Submitted, noCycle.Status);
        Assert.Equal(AppealStatuses.Submitted, defaultEnd.Status);
    }

    [Fact]
    public async Task AppealFiledInTime_CanBeAssignedUpheldAndAdjustedAfterCycleCloses()
    {
        var employeeId = await SeedEmployeeAsync("پس", "ازبستن");
        var reviewerId = await SeedEmployeeAsync("بازبین", "مستقل");
        var cycleId = await SeedCycleAsync("CYC-DECIDE", EvaluationCycleStatuses.Active, DateTime.Today.AddDays(5));
        var assessmentId = await SeedAssessmentAsync("appeal-after-close");
        var upholdAttempt = await SeedAttemptAsync(assessmentId, employeeId, 64.0, cycleId);
        var adjustAttempt = await SeedAttemptAsync(assessmentId, employeeId, 65.0, cycleId);

        var upholdAppeal = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = upholdAttempt,
            Reason = "اعتراض به‌موقع برای تایید"
        });
        var adjustAppeal = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = adjustAttempt,
            Reason = "اعتراض به‌موقع برای تعدیل"
        });

        await CloseCycleAndExpireWindowAsync(cycleId);

        var assigned = await _service.AssignReviewerAsync(upholdAppeal.Id, reviewerId);
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
        var upheld = await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = upholdAppeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "نمره اولیه پس از بستن دوره تایید شد."
        });
        Assert.Equal(AppealStatuses.Upheld, upheld.Status);
        Assert.Equal(64.0, upheld.AttemptTotalScore);

        await _service.AssignReviewerAsync(adjustAppeal.Id, reviewerId);
        var adjusted = await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = adjustAppeal.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "تعدیل پس از بستن دوره و پایان مهلت",
            NewScore = 78.5m,
            AdjustmentReason = "تعدیل اعتراض پس از بسته‌شدن دوره",
            ApprovedBy = "کمیته بازبینی"
        });
        Assert.Equal(AppealStatuses.Adjusted, adjusted.Status);
        Assert.Equal(78.5, adjusted.AttemptTotalScore);

        var audits = await _service.ListScoreAuditHistoryAsync(attemptId: adjustAttempt, appealId: adjustAppeal.Id);
        var audit = Assert.Single(audits);
        Assert.Equal(65.00m, audit.OldScore);
        Assert.Equal(78.50m, audit.NewScore);
        Assert.False(audit.IsCalibrationAdjustment);

        await using var db = _store.Open();
        Assert.Equal(64.0, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == upholdAttempt)).TotalScore);
        Assert.Equal(78.5, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == adjustAttempt)).TotalScore);
    }

    [Fact]
    public async Task SelfReview_NullLogger_KeepsDecisionAndReturnsAssignAndDecideWarnings()
    {
        var setup = await SeedSoleScorerAppealAsync();
        EncryptedAudit.Current = null;
        SignInScorer(setup.EvaluatorId);

        var assigned = await _service.AssignReviewerAsync(setup.AppealId, setup.EvaluatorId, note: "یادداشت ارجاع");
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
        Assert.Equal(GovernanceAndIdpService.AppealSelfReviewAssignAuditWarning, assigned.AuditWarning);

        var resolved = await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = setup.AppealId,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "یادداشت تصمیم"
        });
        Assert.Equal(AppealStatuses.Upheld, resolved.Status);
        Assert.Equal(GovernanceAndIdpService.AppealSelfReviewDecideAuditWarning, resolved.AuditWarning);

        await using var db = _store.Open();
        var stored = await db.AssessmentAppeals.SingleAsync(item => item.Id == setup.AppealId);
        Assert.Equal(AppealStatuses.Upheld, stored.Status);
        Assert.Contains("یادداشت تصمیم", stored.ReviewNotes);
    }

    [Fact]
    public async Task SelfReview_ThrowingLogger_KeepsDecisionAndReturnsWarning()
    {
        var setup = await SeedSoleScorerAppealAsync();
        EncryptedAudit.Current = new ThrowingAuditLogger();
        SignInScorer(setup.EvaluatorId);

        var assigned = await _service.AssignReviewerAsync(setup.AppealId, setup.EvaluatorId, note: "یادداشت ارجاع");
        Assert.Equal(GovernanceAndIdpService.AppealSelfReviewAssignAuditWarning, assigned.AuditWarning);

        var resolved = await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = setup.AppealId,
            Status = AppealStatuses.Rejected,
            ReviewNotes = "یادداشت تصمیم"
        });
        Assert.Equal(AppealStatuses.Rejected, resolved.Status);
        Assert.Equal(GovernanceAndIdpService.AppealSelfReviewDecideAuditWarning, resolved.AuditWarning);
    }

    [Fact]
    public async Task SelfReview_LoggingDisabled_KeepsDecisionAndReturnsWarning()
    {
        await AssertSelfReviewWarningWithLoggerAsync(enabled: false, withKey: true);
    }

    [Fact]
    public async Task SelfReview_MissingPublicKey_KeepsDecisionAndReturnsWarning()
    {
        await AssertSelfReviewWarningWithLoggerAsync(enabled: true, withKey: false);
    }

    [Fact]
    public async Task SelfReview_FullQueue_KeepsDecisionAndReturnsWarning()
    {
        var setup = await SeedSoleScorerAppealAsync();
        var root = Path.Combine(Path.GetTempPath(), "hr-elog-full-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owner = RSA.Create(3072);
        var store = new EncryptedLogStore(root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = owner.ExportRSAPublicKeyPem(),
            QueueCapacity = 16,
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        var fifo = Path.Combine(store.LogDirectory, $"audit-{DateTime.UtcNow:yyyyMMdd}.elog.jsonl");
        Directory.CreateDirectory(store.LogDirectory);
        Assert.Equal(0, StartMkfifo(fifo));

        EncryptedAudit.Current = logger;
        try
        {
            Assert.True(SpinUntilQueued(logger, () => logger.Write(SampleWrite("stall")), expectedQueuedAtLeast: 1));
            for (var i = 0; i < 16; i++)
                logger.Write(SampleWrite("fill-" + i));
            Assert.True(logger.GetStatus().QueuedCount >= 16);

            SignInScorer(setup.EvaluatorId);
            var assigned = await _service.AssignReviewerAsync(setup.AppealId, setup.EvaluatorId, note: "یادداشت ارجاع");
            Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
            Assert.Equal(GovernanceAndIdpService.AppealSelfReviewAssignAuditWarning, assigned.AuditWarning);
            Assert.True(logger.GetStatus().DroppedCount > 0);
        }
        finally
        {
            TryUnblockFifo(fifo);
            EncryptedAudit.ResetForTests();
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }
    }

    [Fact]
    public async Task SelfReview_WorkingLogger_ReturnsNoWarning()
    {
        var setup = await SeedSoleScorerAppealAsync();
        var root = Path.Combine(Path.GetTempPath(), "hr-elog-ok-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owner = RSA.Create(3072);
        var store = new EncryptedLogStore(root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = owner.ExportRSAPublicKeyPem(),
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        EncryptedAudit.Current = logger;
        SignInScorer(setup.EvaluatorId);

        try
        {
            var assigned = await _service.AssignReviewerAsync(setup.AppealId, setup.EvaluatorId, note: "یادداشت ارجاع");
            Assert.Null(assigned.AuditWarning);
            var resolved = await _service.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = setup.AppealId,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "یادداشت تصمیم"
            });
            Assert.Null(resolved.AuditWarning);
            Assert.True(logger.GetStatus().WrittenCount >= 2);
        }
        finally
        {
            EncryptedAudit.ResetForTests();
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }
    }

    [Fact]
    public async Task SelfReview_WorkerWriteFailure_KeepsDecisionAndReturnsWarning()
    {
        var setup = await SeedSoleScorerAppealAsync();
        var root = Path.Combine(Path.GetTempPath(), "hr-elog-fail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owner = RSA.Create(3072);
        var store = new EncryptedLogStore(root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = owner.ExportRSAPublicKeyPem(),
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        Directory.CreateDirectory(store.LogDirectory);
        EncryptedAudit.Current = logger;
        SignInScorer(setup.EvaluatorId);

        try
        {
            Directory.Delete(store.LogDirectory, recursive: true);
            File.WriteAllText(store.LogDirectory, "not-a-directory");

            var assigned = await _service.AssignReviewerAsync(setup.AppealId, setup.EvaluatorId, note: "یادداشت ارجاع");
            Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
            Assert.Equal(GovernanceAndIdpService.AppealSelfReviewAssignAuditWarning, assigned.AuditWarning);

            await using var db = _store.Open();
            Assert.Equal(AppealStatuses.UnderReview, (await db.AssessmentAppeals.SingleAsync(item => item.Id == setup.AppealId)).Status);
        }
        finally
        {
            EncryptedAudit.ResetForTests();
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }
    }

    [Fact]
    public async Task OrdinaryReview_DoesNotReturnAuditWarning_EvenWhenLoggerIsMissing()
    {
        var employeeId = await SeedEmployeeAsync("عادی", "بازبینی");
        var reviewerId = await SeedEmployeeAsync("مستقل", "بازبین");
        var assessmentId = await SeedAssessmentAsync("appeal-ordinary");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, 73.0, cycleId: null);
        var appeal = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض بازبینی عادی"
        });
        EncryptedAudit.Current = null;

        var assigned = await _service.AssignReviewerAsync(appeal.Id, reviewerId);
        Assert.Null(assigned.AuditWarning);
        var resolved = await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "بازبینی عادی بدون خودبازبینی"
        });
        Assert.Equal(AppealStatuses.Upheld, resolved.Status);
        Assert.Null(resolved.AuditWarning);
    }

    [Fact]
    public async Task Workspace_ShowsLastAppealDay_PassedNotice_AndHidesWhenUnlimited()
    {
        var today = DateTime.Today;
        var employeeId = await SeedEmployeeAsync("نمایش", "مهلت");
        var assessmentId = await SeedAssessmentAsync("appeal-ui");
        var openCycle = await SeedCycleAsync("CYC-UI-OPEN", EvaluationCycleStatuses.Active, today);
        var passedCycle = await SeedCycleAsync(
            "CYC-UI-LATE",
            EvaluationCycleStatuses.Active,
            today.AddDays(-(AppealWindow.AppealWindowDays + 1)));
        var openAttempt = await SeedAttemptAsync(assessmentId, employeeId, 70.0, openCycle);
        var passedAttempt = await SeedAttemptAsync(assessmentId, employeeId, 71.0, passedCycle);
        var unlimitedAttempt = await SeedAttemptAsync(assessmentId, employeeId, 72.0, cycleId: null);

        var workspace = new CareerDevelopmentWorkspaceService(_store.Factory());
        var snapshot = await workspace.LoadAppealsAsync();
        var open = Assert.Single(snapshot.Attempts, item => item.AttemptId == openAttempt);
        var passed = Assert.Single(snapshot.Attempts, item => item.AttemptId == passedAttempt);
        var unlimited = Assert.Single(snapshot.Attempts, item => item.AttemptId == unlimitedAttempt);

        var openLast = today.AddDays(AppealWindow.AppealWindowDays);
        Assert.Equal(openLast, open.AppealLastAllowedDay);
        Assert.False(open.AppealWindowPassed);
        Assert.Equal(AppealWindow.FormLabel(today, today), open.AppealWindowLabel);
        Assert.Contains(CareerDevelopmentUiLabels.FormatDate(openLast), open.AppealWindowLabel);

        Assert.True(passed.AppealWindowPassed);
        Assert.Contains("گذشته است", passed.AppealWindowLabel);
        Assert.Contains(CareerDevelopmentUiLabels.FormatDate(today.AddDays(-1)), passed.AppealWindowLabel);

        Assert.Null(unlimited.AppealLastAllowedDay);
        Assert.False(unlimited.AppealWindowPassed);
        Assert.Equal(string.Empty, unlimited.AppealWindowLabel);
    }

    private async Task AssertSelfReviewWarningWithLoggerAsync(bool enabled, bool withKey)
    {
        var setup = await SeedSoleScorerAppealAsync();
        var root = Path.Combine(Path.GetTempPath(), "hr-elog-off-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owner = RSA.Create(3072);
        var store = new EncryptedLogStore(root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = enabled,
            PublicKeyPem = withKey ? owner.ExportRSAPublicKeyPem() : null,
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        EncryptedAudit.Current = logger;
        SignInScorer(setup.EvaluatorId);

        try
        {
            var assigned = await _service.AssignReviewerAsync(setup.AppealId, setup.EvaluatorId, note: "یادداشت ارجاع");
            Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
            Assert.Equal(GovernanceAndIdpService.AppealSelfReviewAssignAuditWarning, assigned.AuditWarning);

            var resolved = await _service.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = setup.AppealId,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "یادداشت تصمیم"
            });
            Assert.Equal(AppealStatuses.Upheld, resolved.Status);
            Assert.Equal(GovernanceAndIdpService.AppealSelfReviewDecideAuditWarning, resolved.AuditWarning);
        }
        finally
        {
            EncryptedAudit.ResetForTests();
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }
    }

    private async Task<(int AppealId, Guid EvaluatorId)> SeedSoleScorerAppealAsync()
    {
        var employeeId = await SeedEmployeeAsync("تنها", "نمره");
        var evaluatorId = await SeedEmployeeAsync("تنها", "ارزیاب");
        await SeedAppealAccountAsync("cycle-scorer", "نمره‌دهنده قواعد", evaluatorId);
        var assessmentId = await SeedAssessmentAsync("appeal-self-" + (++_seq));
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, 66.0, cycleId: null, evaluatorId, EvaluationTypes.Manager);
        SignInHr();
        var appeal = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض خودبازبینی"
        });
        return (appeal.Id, evaluatorId);
    }

    private async Task CloseCycleAndExpireWindowAsync(Guid cycleId)
    {
        await using var db = _store.Open();
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == cycleId);
        cycle.Status = EvaluationCycleStatuses.Closed;
        cycle.IsActive = false;
        cycle.EndDate = DateTime.Today.AddDays(-(AppealWindow.AppealWindowDays + 3));
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var emp = SqlitePersonnelStore.NewEmployee($"510000{seq:D4}", $"cycle-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = "آزمون " + code,
            Category = "حاکمیتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<Guid> SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        double totalScore,
        Guid? cycleId,
        Guid? evaluatorId = null,
        string evaluationType = EvaluationTypes.Self)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = evaluatorId,
            EvaluationType = evaluationType,
            EvaluationCycleId = cycleId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-20),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = totalScore
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedCycleAsync(string code, string status, DateTime endDate)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = code,
            StartDate = endDate == default ? default : endDate.AddMonths(-1),
            EndDate = endDate,
            Status = status,
            IsActive = status != EvaluationCycleStatuses.Closed,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "cycle-test"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task SeedAppealAccountAsync(string username, string displayName, Guid employeeId)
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

        var roleId = await db.Roles.Where(item => item.Name == AppRoles.Hr).Select(item => item.RoleId).SingleAsync();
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

    private static EncryptedAuditWrite SampleWrite(string operation) => new()
    {
        Category = "HR.Tests",
        Operation = operation,
        Message = operation
    };

    private static bool SpinUntilQueued(EncryptedAuditLoggerService logger, Action write, int expectedQueuedAtLeast)
    {
        write();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            if (logger.GetStatus().QueuedCount >= expectedQueuedAtLeast)
                return true;
            Thread.Sleep(10);
        }

        return logger.GetStatus().QueuedCount >= expectedQueuedAtLeast;
    }

    private static int StartMkfifo(string path)
    {
        var start = new ProcessStartInfo
        {
            FileName = "mkfifo",
            ArgumentList = { path },
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("mkfifo failed to start");
        process.WaitForExit(5000);
        return process.ExitCode;
    }

    private static void TryUnblockFifo(string path)
    {
        try
        {
            using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[4096];
            while (reader.Read(buffer, 0, buffer.Length) > 0)
            {
            }
        }
        catch (Exception)
        {
        }
    }

    private static void SignInHr()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "cycle-hr",
            DisplayName = "کارشناس منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInScorer(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "cycle-scorer",
            DisplayName = "نمره‌دهنده قواعد",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Hr }
        });
    }

    private sealed class ThrowingAuditLogger : IEncryptedAuditLogger
    {
        public EncryptedLoggingStatus GetStatus() => new();

        public void Write(EncryptedAuditWrite entry)
            => throw new InvalidOperationException("audit-write-failed");

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void ReloadSettings()
        {
        }

        public void Dispose()
        {
        }
    }
}
