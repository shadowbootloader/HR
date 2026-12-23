using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class GovernanceAndIdpServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private GovernanceAndIdpService _service = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _service = new GovernanceAndIdpService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task SubmitAppealAsync_ValidatesAndPersistsSubmittedAppeal()
    {
        var employeeId = await SeedEmployeeAsync("سارا", "کریمی");
        var otherEmployeeId = await SeedEmployeeAsync("امیر", "احمدی");
        var deletedEmployeeId = await SeedEmployeeAsync("حذف‌شده", "کاربر", isDeleted: true);
        var assessmentId = await SeedAssessmentAsync("gov-submit");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, evaluatorId: otherEmployeeId, totalScore: 68.5);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = employeeId,
                AttemptId = attemptId,
                Reason = "   "
            }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = otherEmployeeId,
                AttemptId = attemptId,
                Reason = "آزمون متعلق به فرد دیگری است"
            }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = deletedEmployeeId,
                AttemptId = attemptId,
                Reason = "کارمند حذف شده است"
            }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = employeeId,
                AttemptId = Guid.NewGuid(),
                Reason = "آزمون وجود ندارد"
            }));

        var created = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "  مستندات پروژه در ارزیابی لحاظ نشده است  ",
            EvidenceSummary = "  لینک گزارش تحویل فاز دوم  "
        });

        Assert.True(created.Id > 0);
        Assert.Equal(employeeId, created.EmployeeId);
        Assert.Equal("سارا کریمی", created.EmployeeName);
        Assert.Equal(attemptId, created.AttemptId);
        Assert.Equal(68.5, created.AttemptTotalScore);
        Assert.Equal("مستندات پروژه در ارزیابی لحاظ نشده است", created.Reason);
        Assert.Equal("لینک گزارش تحویل فاز دوم", created.EvidenceSummary);
        Assert.Equal(AppealStatuses.Submitted, created.Status);
        Assert.Null(created.ReviewerEmployeeId);
        Assert.Null(created.ResolvedAt);
    }

    [Fact]
    public async Task AssignReviewerAsync_EnforcesIndependentReviewerAndMovesToUnderReview()
    {
        var employeeId = await SeedEmployeeAsync("مهدی", "نوری");
        var evaluatorId = await SeedEmployeeAsync("حسین", "جعفری");
        var independentReviewerId = await SeedEmployeeAsync("نگار", "مرادی");
        var assessmentId = await SeedAssessmentAsync("gov-reviewer");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, evaluatorId: evaluatorId, totalScore: 71.0);

        var appeal = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "نمره بخش فنی با شواهد هم‌خوانی ندارد"
        });

        // Must reject original evaluator as reviewer (independent reviewer rule)
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.AssignReviewerAsync(appeal.Id, evaluatorId));

        // Must reject self-review
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.AssignReviewerAsync(appeal.Id, employeeId));

        // Independent reviewer succeeds and moves status to UnderReview
        var assigned = await _service.AssignReviewerAsync(appeal.Id, independentReviewerId);

        Assert.Equal(independentReviewerId, assigned.ReviewerEmployeeId);
        Assert.Equal("نگار مرادی", assigned.ReviewerEmployeeName);
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
    }

    [Fact]
    public async Task ResolveAppealAsync_UpheldAndRejected_DoNotModifyScoreOrCreateAudit()
    {
        var employeeId = await SeedEmployeeAsync("الهام", "شریفی");
        var evaluatorId = await SeedEmployeeAsync("رضا", "کاظمی");
        var reviewerId = await SeedEmployeeAsync("مینا", "فرهادی");
        var assessmentId = await SeedAssessmentAsync("gov-upheld-rejected");
        var attempt1 = await SeedAttemptAsync(assessmentId, employeeId, evaluatorId: evaluatorId, totalScore: 74.0);
        var attempt2 = await SeedAttemptAsync(assessmentId, employeeId, evaluatorId: evaluatorId, totalScore: 62.0);

        var appeal1 = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attempt1,
            Reason = "درخواست بازبینی معیار اول"
        });
        await _service.AssignReviewerAsync(appeal1.Id, reviewerId);

        var upheld = await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal1.Id,
            Status = AppealStatuses.Upheld,
            ReviewNotes = "ارزیابی اولیه مطابق شواهد تایید شد.",
            ResolutionDecision = "تایید نمره اولیه"
        });

        Assert.Equal(AppealStatuses.Upheld, upheld.Status);
        Assert.Equal("ارزیابی اولیه مطابق شواهد تایید شد.", upheld.ReviewNotes);
        Assert.Equal("تایید نمره اولیه", upheld.ResolutionDecision);
        Assert.NotNull(upheld.ResolvedAt);
        Assert.Equal(74.0, upheld.AttemptTotalScore);

        // Already resolved appeal cannot be assigned or resolved again
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.AssignReviewerAsync(appeal1.Id, reviewerId));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal1.Id,
                Status = AppealStatuses.Rejected,
                ReviewNotes = "تلاش مجدد"
            }));

        var appeal2 = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attempt2,
            Reason = "اعتراض بدون مستندات"
        });
        var rejected = await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal2.Id,
            Status = AppealStatuses.Rejected,
            ReviewNotes = "مستندات کافی ارائه نشد."
        });

        Assert.Equal(AppealStatuses.Rejected, rejected.Status);
        Assert.Equal(62.0, rejected.AttemptTotalScore);
        Assert.Empty(await _service.ListScoreAuditHistoryAsync(attemptId: attempt1));
        Assert.Empty(await _service.ListScoreAuditHistoryAsync(attemptId: attempt2));
    }

    [Fact]
    public async Task ResolveAppealAsync_Adjusted_UpdatesAttemptScoreAndWritesAuditAtomically()
    {
        var employeeId = await SeedEmployeeAsync("پویا", "زندی");
        var evaluatorId = await SeedEmployeeAsync("کامران", "ملکی");
        var reviewerId = await SeedEmployeeAsync("هانیه", "صادقی");
        var assessmentId = await SeedAssessmentAsync("gov-adjusted");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, evaluatorId: evaluatorId, totalScore: 65.25);

        var appeal = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "خطا در جمع امتیاز بخش عملی"
        });
        await _service.AssignReviewerAsync(appeal.Id, reviewerId);

        // Missing NewScore must fail
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Adjusted,
                ReviewNotes = "نیاز به تعدیل نمره"
            }));

        var resolved = await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "پس از بررسی مستندات، امتیاز بخش عملی اصلاح شد.",
            ResolutionDecision = "افزایش نمره به ۸۲.۵",
            NewScore = 82.50m,
            AdjustmentReason = "اصلاح امتیاز بخش عملی پس از بازبینی مستقل",
            ApprovedBy = "کمیته بازبینی منابع انسانی"
        });

        Assert.Equal(AppealStatuses.Adjusted, resolved.Status);
        Assert.Equal(82.5, resolved.AttemptTotalScore);
        Assert.NotNull(resolved.ResolvedAt);

        await using (var db = _store.Open())
        {
            var persistedAttempt = await db.AssessmentAttempts.SingleAsync(a => a.AttemptId == attemptId);
            Assert.Equal(82.5, persistedAttempt.TotalScore);
        }

        var audits = await _service.ListScoreAuditHistoryAsync(attemptId: attemptId, appealId: appeal.Id);
        var audit = Assert.Single(audits);
        Assert.Equal(attemptId, audit.AttemptId);
        Assert.Equal(appeal.Id, audit.AppealId);
        Assert.Equal(65.25m, audit.OldScore);
        Assert.Equal(82.50m, audit.NewScore);
        Assert.Equal("اصلاح امتیاز بخش عملی پس از بازبینی مستقل", audit.Reason);
        Assert.Equal("کمیته بازبینی منابع انسانی", audit.ApprovedBy);
        Assert.False(string.IsNullOrWhiteSpace(audit.ChangedBy));
        Assert.False(audit.IsCalibrationAdjustment);
    }

    [Fact]
    public async Task RecordCalibrationAdjustmentAsync_RequiresReasonAndApprover_AndWritesAuditTrail()
    {
        var employeeId = await SeedEmployeeAsync("فرهاد", "یوسفی");
        var evaluatorId = await SeedEmployeeAsync("محسن", "اکبری");
        var reviewerId = await SeedEmployeeAsync("لیلا", "باقری");
        var assessmentId = await SeedAssessmentAsync("gov-calibration");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, evaluatorId: evaluatorId, totalScore: 70.0);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
            {
                AttemptId = attemptId,
                NewScore = 75.0m,
                Reason = "",
                ApprovedBy = "مدیر کمیته"
            }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
            {
                AttemptId = attemptId,
                NewScore = 75.0m,
                Reason = "هم‌ترازی بین‌واحدی",
                ApprovedBy = "   "
            }));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
            {
                AttemptId = attemptId,
                NewScore = -1m,
                Reason = "نمره منفی نامعتبر",
                ApprovedBy = "مدیر کمیته"
            }));

        // 1. Calibration adjustment
        var calibration = await _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest
        {
            AttemptId = attemptId,
            NewScore = 76.50m,
            Reason = "هم‌ترازی امتیاز در جلسه کالیبراسیون فصلی",
            ApprovedBy = "رئیس کمیته کالیبراسیون"
        });

        Assert.True(calibration.Id > 0);
        Assert.Equal(attemptId, calibration.AttemptId);
        Assert.Null(calibration.AppealId);
        Assert.Equal(70.00m, calibration.OldScore);
        Assert.Equal(76.50m, calibration.NewScore);
        Assert.Equal("هم‌ترازی امتیاز در جلسه کالیبراسیون فصلی", calibration.Reason);
        Assert.Equal("رئیس کمیته کالیبراسیون", calibration.ApprovedBy);
        Assert.True(calibration.IsCalibrationAdjustment);

        // 2. Subsequent appeal adjustment on same attempt to verify combined audit trail
        var appeal = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "بازبینی نهایی پس از کالیبراسیون"
        });
        await _service.AssignReviewerAsync(appeal.Id, reviewerId);
        await _service.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = appeal.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "تعدیل تکمیلی",
            NewScore = 80.00m
        });

        var allAudits = await _service.ListScoreAuditHistoryAsync(attemptId: attemptId);
        Assert.Equal(2, allAudits.Count);
        Assert.Equal(80.00m, allAudits[0].NewScore);
        Assert.Equal(76.50m, allAudits[0].OldScore);
        Assert.False(allAudits[0].IsCalibrationAdjustment);

        var calibrationOnly = await _service.ListScoreAuditHistoryAsync(attemptId: attemptId, isCalibrationOnly: true);
        Assert.Single(calibrationOnly);
        Assert.Equal(calibration.Id, calibrationOnly[0].Id);

        var appealOnly = await _service.ListScoreAuditHistoryAsync(attemptId: attemptId, isCalibrationOnly: false);
        Assert.Single(appealOnly);
        Assert.Equal(appeal.Id, appealOnly[0].AppealId);
    }

    [Fact]
    public async Task ListAppealsAsync_FiltersByEmployeeStatusAndAttempt()
    {
        var emp1 = await SeedEmployeeAsync("آرش", "توکلی");
        var emp2 = await SeedEmployeeAsync("شیوا", "رحیمی");
        var reviewer = await SeedEmployeeAsync("بهرام", "نعمتی");
        var assessmentId = await SeedAssessmentAsync("gov-list-appeals");
        var attempt1 = await SeedAttemptAsync(assessmentId, emp1, evaluatorId: null, totalScore: 60.0);
        var attempt2 = await SeedAttemptAsync(assessmentId, emp2, evaluatorId: null, totalScore: 65.0);

        var a1 = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = emp1,
            AttemptId = attempt1,
            Reason = "اعتراض اول"
        });
        var a2 = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = emp2,
            AttemptId = attempt2,
            Reason = "اعتراض دوم"
        });
        await _service.AssignReviewerAsync(a2.Id, reviewer);

        Assert.Equal(2, (await _service.ListAppealsAsync()).Count);
        Assert.Equal(a1.Id, Assert.Single(await _service.ListAppealsAsync(employeeId: emp1)).Id);
        Assert.Equal(a2.Id, Assert.Single(await _service.ListAppealsAsync(status: AppealStatuses.UnderReview)).Id);
        Assert.Equal(a1.Id, Assert.Single(await _service.ListAppealsAsync(attemptId: attempt1)).Id);
    }

    [Fact]
    public async Task IdpLifecycle_CreateUpdateReadinessAddUpdateAndCompleteActionItems()
    {
        var employeeId = await SeedEmployeeAsync("نرگس", "موسوی");
        var cycleId = await SeedEvaluationCycleAsync("CYC-IDP-2026", "دوره ارزیابی سال ۱۴۰۵");
        var compLead = await SeedCompetencyAsync("idp-leadership", "رهبری تیم");
        var compArch = await SeedCompetencyAsync("idp-architecture", "معماری نرم‌افزار");

        // Reject invalid track/readiness
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateIdpAsync(new CreateIdpRequest
            {
                EmployeeId = employeeId,
                TargetRoleTitle = "سرپرست فنی",
                TargetCareerTrack = "InvalidTrack",
                ReadinessLevel = ReadinessLevels.Developing
            }));

        var plan = await _service.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            TargetRoleTitle = "سرپرست تیم فنی",
            TargetCareerTrack = CareerTracks.Management,
            ReadinessLevel = ReadinessLevels.Developing,
            Status = IdpStatuses.Active,
            NextReviewDate = new DateTime(2026, 9, 1)
        });

        Assert.True(plan.Id > 0);
        Assert.Equal(employeeId, plan.EmployeeId);
        Assert.Equal("نرگس موسوی", plan.EmployeeName);
        Assert.Equal(cycleId, plan.EvaluationCycleId);
        Assert.Equal("دوره ارزیابی سال ۱۴۰۵", plan.EvaluationCycleTitle);
        Assert.Equal(CareerTracks.Management, plan.TargetCareerTrack);
        Assert.Equal(ReadinessLevels.Developing, plan.ReadinessLevel);
        Assert.Equal(IdpStatuses.Active, plan.Status);
        Assert.False(string.IsNullOrWhiteSpace(plan.CreatedBy));

        // Update readiness across levels
        var readySoon = await _service.UpdateReadinessAsync(new UpdateReadinessRequest
        {
            PlanId = plan.Id,
            ReadinessLevel = ReadinessLevels.ReadySoon,
            NextReviewDate = new DateTime(2026, 12, 1)
        });
        Assert.Equal(ReadinessLevels.ReadySoon, readySoon.ReadinessLevel);
        Assert.Equal(new DateTime(2026, 12, 1), readySoon.NextReviewDate);

        var readyNow = await _service.UpdateReadinessAsync(new UpdateReadinessRequest
        {
            PlanId = plan.Id,
            ReadinessLevel = ReadinessLevels.ReadyNow,
            Status = IdpStatuses.Reviewed
        });
        Assert.Equal(ReadinessLevels.ReadyNow, readyNow.ReadinessLevel);
        Assert.Equal(IdpStatuses.Reviewed, readyNow.Status);

        // Action item level 1..5 validation
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _service.AddOrUpdateActionItemAsync(new IdpActionItemInput
            {
                PlanId = plan.Id,
                CompetencyId = compLead,
                CurrentLevel = 0,
                TargetLevel = 4,
                ActionType = IdpActionTypes.Coaching,
                Description = "سطح نامعتبر"
            }));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _service.AddOrUpdateActionItemAsync(new IdpActionItemInput
            {
                PlanId = plan.Id,
                CompetencyId = compLead,
                CurrentLevel = 2,
                TargetLevel = 6,
                ActionType = IdpActionTypes.Coaching,
                Description = "سطح هدف نامعتبر"
            }));

        // Add action items
        var item1 = await _service.AddOrUpdateActionItemAsync(new IdpActionItemInput
        {
            PlanId = plan.Id,
            CompetencyId = compLead,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Coaching,
            Description = "جلسات کوچینگ ماهانه با مدیر فنی",
            OwnerName = "مدیر فنی",
            DueDate = new DateTime(2026, 8, 15),
            SuccessCriteria = "هدایت موفق دو اسپرینت متوالی"
        });
        Assert.True(item1.Id > 0);
        Assert.Equal("idp-leadership", item1.CompetencyCode);
        Assert.Equal(IdpActionStatuses.Planned, item1.Status);

        // Update existing action item
        var updatedItem1 = await _service.AddOrUpdateActionItemAsync(new IdpActionItemInput
        {
            Id = item1.Id,
            PlanId = plan.Id,
            CompetencyId = compLead,
            CurrentLevel = 3,
            TargetLevel = 5,
            ActionType = IdpActionTypes.Mentoring,
            Description = "منتورینگ تخصصی رهبری تیم",
            OwnerName = "معاون مهندسی",
            DueDate = new DateTime(2026, 10, 1),
            SuccessCriteria = "بازخورد بالای ۴ از اعضای تیم",
            Status = IdpActionStatuses.InProgress
        });
        Assert.Equal(item1.Id, updatedItem1.Id);
        Assert.Equal(3, updatedItem1.CurrentLevel);
        Assert.Equal(5, updatedItem1.TargetLevel);
        Assert.Equal(IdpActionTypes.Mentoring, updatedItem1.ActionType);
        Assert.Equal(IdpActionStatuses.InProgress, updatedItem1.Status);

        var item2 = await _service.AddOrUpdateActionItemAsync(new IdpActionItemInput
        {
            PlanId = plan.Id,
            CompetencyId = compArch,
            CurrentLevel = 3,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Project,
            Description = "طراحی معماری ماژول گزارش‌گیری"
        });

        // Complete action item with effectiveness note
        var completedItem1 = await _service.CompleteActionItemAsync(
            item1.Id,
            "عملکرد تیم در دو اسپرینت اخیر به شکل محسوسی بهبود یافت.");
        Assert.Equal(IdpActionStatuses.Completed, completedItem1.Status);
        Assert.Equal("عملکرد تیم در دو اسپرینت اخیر به شکل محسوسی بهبود یافت.", completedItem1.EffectivenessNote);

        // ListEmployeeIdpsAsync returns plan + ordered action items
        var plans = await _service.ListEmployeeIdpsAsync(employeeId);
        var loaded = Assert.Single(plans);
        Assert.Equal(plan.Id, loaded.Id);
        Assert.Equal(ReadinessLevels.ReadyNow, loaded.ReadinessLevel);
        Assert.Equal(2, loaded.ActionItems.Count);
        Assert.Equal(item1.Id, loaded.ActionItems[0].Id);
        Assert.Equal(IdpActionStatuses.Completed, loaded.ActionItems[0].Status);
        Assert.Equal(item2.Id, loaded.ActionItems[1].Id);
        Assert.Equal("idp-architecture", loaded.ActionItems[1].CompetencyCode);
    }

    [Fact]
    public async Task AuthGuards_EnforceAuthenticationAndPeopleManagementAcrossAllMethods()
    {
        var employeeId = await SeedEmployeeAsync("سهیل", "حسینی");
        var reviewerId = await SeedEmployeeAsync("آزاده", "غلامی");
        var assessmentId = await SeedAssessmentAsync("gov-auth");
        var attemptId = await SeedAttemptAsync(assessmentId, employeeId, evaluatorId: null, totalScore: 72.0);

        var appeal = await _service.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض تست دسترسی"
        });
        var plan = await _service.CreateIdpAsync(new CreateIdpRequest
        {
            EmployeeId = employeeId,
            TargetRoleTitle = "کارشناس ارشد",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing
        });
        var actionItem = await _service.AddOrUpdateActionItemAsync(new IdpActionItemInput
        {
            PlanId = plan.Id,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Training,
            Description = "دوره تخصصی"
        });

        // 1. Unauthenticated must be rejected on ALL 11 methods
        AuthSession.SignOut();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.SubmitAppealAsync(new SubmitAppealRequest { EmployeeId = employeeId, AttemptId = attemptId, Reason = "تست" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.AssignReviewerAsync(appeal.Id, reviewerId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.ResolveAppealAsync(new ResolveAppealRequest { AppealId = appeal.Id, Status = AppealStatuses.Upheld, ReviewNotes = "تست" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest { AttemptId = attemptId, NewScore = 75m, Reason = "تست", ApprovedBy = "مدیر" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListAppealsAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListScoreAuditHistoryAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.CreateIdpAsync(new CreateIdpRequest { EmployeeId = employeeId, TargetRoleTitle = "نقش", TargetCareerTrack = CareerTracks.Specialist, ReadinessLevel = ReadinessLevels.Developing }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.UpdateReadinessAsync(new UpdateReadinessRequest { PlanId = plan.Id, ReadinessLevel = ReadinessLevels.ReadySoon }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.AddOrUpdateActionItemAsync(new IdpActionItemInput { PlanId = plan.Id, CurrentLevel = 2, TargetLevel = 3, ActionType = IdpActionTypes.Training, Description = "تست" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.CompleteActionItemAsync(actionItem.Id, "تست"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.ListEmployeeIdpsAsync(employeeId));

        // 2. Viewer can read, but is rejected on all people-management mutations
        SignInViewer();

        Assert.NotEmpty(await _service.ListAppealsAsync());
        Assert.Empty(await _service.ListScoreAuditHistoryAsync());
        Assert.NotEmpty(await _service.ListEmployeeIdpsAsync(employeeId));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.AssignReviewerAsync(appeal.Id, reviewerId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.ResolveAppealAsync(new ResolveAppealRequest { AppealId = appeal.Id, Status = AppealStatuses.Upheld, ReviewNotes = "تست" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.RecordCalibrationAdjustmentAsync(new CalibrationAdjustmentRequest { AttemptId = attemptId, NewScore = 75m, Reason = "تست", ApprovedBy = "مدیر" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.CreateIdpAsync(new CreateIdpRequest { EmployeeId = employeeId, TargetRoleTitle = "نقش", TargetCareerTrack = CareerTracks.Specialist, ReadinessLevel = ReadinessLevels.Developing }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.UpdateReadinessAsync(new UpdateReadinessRequest { PlanId = plan.Id, ReadinessLevel = ReadinessLevels.ReadySoon }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.AddOrUpdateActionItemAsync(new IdpActionItemInput { PlanId = plan.Id, CurrentLevel = 2, TargetLevel = 3, ActionType = IdpActionTypes.Training, Description = "تست" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.CompleteActionItemAsync(actionItem.Id, "تست"));
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, bool isDeleted = false)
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
        var emp = SqlitePersonnelStore.NewEmployee($"300000{seq:D4}", $"gov-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        emp.IsDeleted = isDeleted;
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
            Title = $"آزمون {code}",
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
        Guid? evaluatorId,
        double? totalScore)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = evaluatorId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-20),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = totalScore
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<Guid> SeedEvaluationCycleAsync(string code, string title)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 3, 21),
            EndDate = new DateTime(2027, 3, 20),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "gov-test"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "توسعه فردی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "gov-hr",
            DisplayName = "کارشناس منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInViewer()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "gov-viewer",
            DisplayName = "بیننده سیستم",
            Roles = new[] { AppRoles.Viewer }
        });
    }
}
