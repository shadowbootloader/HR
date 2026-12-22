using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class CareerDevelopmentWorkspaceServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private CareerDevelopmentWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new CareerDevelopmentWorkspaceService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void ValidateDrafts_AndPersianLabels()
    {
        Assert.Equal(CareerDevelopmentWorkspaceService.MissingEmployeeMessage, CareerDevelopmentWorkspaceService.ValidateIdpDraft(null));
        Assert.Equal(CareerDevelopmentWorkspaceService.MissingRoleMessage, CareerDevelopmentWorkspaceService.ValidateIdpDraft(new IdpFormDraft
        {
            EmployeeId = Guid.NewGuid()
        }));
        Assert.Null(CareerDevelopmentWorkspaceService.ValidateIdpDraft(new IdpFormDraft
        {
            EmployeeId = Guid.NewGuid(),
            TargetRoleTitle = "سرپرست"
        }));
        Assert.Equal(CareerDevelopmentWorkspaceService.MissingReasonMessage, CareerDevelopmentWorkspaceService.ValidateAppealDraft(new SubmitAppealRequest
        {
            EmployeeId = Guid.NewGuid(),
            AttemptId = Guid.NewGuid()
        }));
        Assert.Equal("ستاره", NineBoxCatalog.Describe(9).Fa);
        Assert.Equal("نیازمند بهبود فوری", NineBoxCatalog.Describe(1).Fa);
        Assert.Contains("خانه ۹", NineBoxCatalog.GovernanceDisclaimerFa, StringComparison.Ordinal);
        Assert.Contains("خانه ۱", NineBoxCatalog.GovernanceDisclaimerFa, StringComparison.Ordinal);
        Assert.Equal("فعال", CareerDevelopmentUiLabels.IdpStatus(IdpStatuses.Active));
        Assert.Equal("ثبت‌شده", CareerDevelopmentUiLabels.AppealStatus(AppealStatuses.Submitted));
        Assert.Equal("۱۲", CareerDevelopmentUiLabels.ToPersianDigits(12));
        Assert.Equal(IdpStatuses.Active, CareerDevelopmentUiLabels.IdpStatusValue("فعال"));
        Assert.Equal(AppealStatuses.UnderReview, CareerDevelopmentUiLabels.AppealStatusValue("در حال بررسی"));
    }

    [Fact]
    public async Task LoadNineBox_PlacesEmployeesFiltersDepartmentAndCycleAndKeepsInsufficientData()
    {
        var deptA = await SeedDepartmentAsync("فناوری");
        var deptB = await SeedDepartmentAsync("مالی");
        var star = await SeedEmployeeAsync("آوا", "ستاره", deptA);
        var low = await SeedEmployeeAsync("بابک", "بهبود", deptB);
        var incomplete = await SeedEmployeeAsync("سیما", "ناکافی", deptA);
        var cycleA = await SeedEvaluationCycleAsync("CYC-A", "دوره الف");
        var cycleB = await SeedEvaluationCycleAsync("CYC-B", "دوره ب");

        await SeedReadyAxesAsync(star, 90, 90);
        await SeedReadyAxesAsync(low, 40, 40);
        var performanceId = await SeedAssessmentAsync("perf-incomplete", EvaluationAxes.Performance);
        await SeedSubmittedAttemptAsync(performanceId, incomplete, 70, CycleAt(1));
        await TagEmployeeCycleAsync(star, cycleA);
        await TagEmployeeCycleAsync(incomplete, cycleA);
        await TagEmployeeCycleAsync(low, cycleB);

        var talent = new NineBoxTalentService(_store.Factory());
        await talent.RecordCriticalityAsync(new CriticalityAssessmentDraft
        {
            EmployeeId = star,
            RoleCriticalityLevel = 5,
            KnowledgeScarcityLevel = 4,
            ReplacementRiskLevel = 5,
            Notes = "نقش کلیدی"
        });

        var all = await _workspace.LoadNineBoxAsync();
        Assert.True(all.CanViewTalent);
        Assert.True(all.CanManage);
        Assert.Equal(3, all.Metrics.EmployeeCount);
        Assert.Equal(2, all.Metrics.PlacedCount);
        Assert.Equal(1, all.Metrics.InsufficientDataCount);
        Assert.Equal(1, all.Metrics.HighRetentionRiskCount);
        Assert.Contains("خانه ۹", all.GovernanceDisclaimerFa, StringComparison.Ordinal);
        Assert.Contains("ارتقای خودکار نیست", all.GovernanceDisclaimerFa, StringComparison.Ordinal);
        Assert.Contains("خاتمه همکاری خودکار نیست", all.GovernanceDisclaimerFa, StringComparison.Ordinal);
        Assert.Equal(9, all.Boxes.Count);
        Assert.Contains(all.Boxes.Single(item => item.BoxNumber == 9).Employees, item => item.EmployeeId == star && item.BoxNumber == 9);
        Assert.Contains(all.Boxes.Single(item => item.BoxNumber == 1).Employees, item => item.EmployeeId == low);
        var starCard = all.Boxes.Single(item => item.BoxNumber == 9).Employees.Single(item => item.EmployeeId == star);
        Assert.Equal("ریسک نگهداشت بالا", starCard.RetentionRiskLabel);
        Assert.True(starCard.CriticalityView.HasEvidence);
        Assert.Equal(90, starCard.PerformanceView.Score);
        Assert.Equal(90, starCard.PotentialView.Score);
        Assert.NotEqual(starCard.PerformanceView.Score, (double)starCard.CriticalityView.SummaryScore!.Value);
        Assert.False(starCard.AutomaticPromotion);
        Assert.False(starCard.AutomaticTermination);
        var insufficient = Assert.Single(all.InsufficientData);
        Assert.Equal(incomplete, insufficient.EmployeeId);
        Assert.Equal(PlacementStatus.InsufficientData, insufficient.PlacementStatus);
        Assert.Contains(NineBoxTalentService.InsufficientPerformanceReason, insufficient.InsufficientReason);

        var deptFiltered = await _workspace.LoadNineBoxAsync(new NineBoxGridFilter { DepartmentId = deptA });
        Assert.Equal(2, deptFiltered.Metrics.EmployeeCount);
        Assert.DoesNotContain(deptFiltered.Boxes.SelectMany(item => item.Employees), item => item.EmployeeId == low);
        Assert.Contains(deptFiltered.InsufficientData, item => item.EmployeeId == incomplete);

        var cycleFiltered = await _workspace.LoadNineBoxAsync(new NineBoxGridFilter { EvaluationCycleId = cycleA });
        Assert.Contains(cycleFiltered.Boxes.SelectMany(item => item.Employees), item => item.EmployeeId == star);
        Assert.Contains(cycleFiltered.InsufficientData, item => item.EmployeeId == incomplete);
        Assert.DoesNotContain(cycleFiltered.Boxes.SelectMany(item => item.Employees), item => item.EmployeeId == low);

        var search = await _workspace.LoadNineBoxAsync(new NineBoxGridFilter { SearchText = "ستاره" });
        Assert.Equal(star, Assert.Single(search.Boxes.Single(item => item.BoxNumber == 9).Employees).EmployeeId);
    }

    [Fact]
    public async Task GetThreeViews_KeepsPerformancePotentialAndCriticalitySeparate()
    {
        var employeeId = await SeedEmployeeAsync("نیما", "کاظمی");
        await SeedReadyAxesAsync(employeeId, 90, 42);
        var talent = new NineBoxTalentService(_store.Factory());
        await talent.RecordCriticalityAsync(new CriticalityAssessmentDraft
        {
            EmployeeId = employeeId,
            RoleCriticalityLevel = 5,
            KnowledgeScarcityLevel = 5,
            ReplacementRiskLevel = 5
        });

        var views = await _workspace.GetThreeViewsAsync(employeeId);
        Assert.Equal(employeeId, views.EmployeeId);
        Assert.Equal(90, views.Views.PerformanceView.Score);
        Assert.Equal(42, views.Views.PotentialView.Score);
        Assert.Equal(100m, views.Views.CriticalityView.SummaryScore);
        Assert.NotEqual(views.Views.PerformanceView.Score, views.Views.PotentialView.Score);
        Assert.False(views.AutomaticPromotion);
        Assert.False(views.AutomaticTermination);
        Assert.Contains("ریسک نگهداشت بالا", views.RetentionRiskLabel, StringComparison.Ordinal);
        Assert.Null(typeof(TalentThreeViewSnapshot).GetProperty("CompositeScore"));
        Assert.Null(typeof(TalentThreeViewSnapshot).GetProperty("OverallScore"));
    }

    [Fact]
    public async Task IdpCrud_ListsCreatesEditsAndTransitionsStatus()
    {
        var employeeId = await SeedEmployeeAsync("نرگس", "موسوی");
        var cycleId = await SeedEvaluationCycleAsync("CYC-IDP", "دوره توسعه");

        var created = await _workspace.CreateIdpAsync(new IdpFormDraft
        {
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            TargetRoleTitle = "سرپرست تیم فنی",
            TargetCareerTrack = CareerTracks.Management,
            ReadinessLevel = ReadinessLevels.Developing,
            Status = IdpStatuses.Draft,
            NextReviewDate = new DateTime(2026, 9, 1)
        });
        Assert.True(created.Id > 0);
        Assert.Equal("سرپرست تیم فنی", created.TargetRoleTitle);

        var action = await _workspace.SaveActionItemAsync(new IdpActionItemInput
        {
            PlanId = created.Id,
            CurrentLevel = 2,
            TargetLevel = 4,
            ActionType = IdpActionTypes.Coaching,
            Description = "جلسات کوچینگ ماهانه"
        });
        Assert.Equal(IdpActionStatuses.Planned, action.Status);

        var listed = await _workspace.LoadIdpsAsync();
        Assert.True(listed.CanManage);
        Assert.False(listed.CatalogIsEmpty);
        var row = Assert.Single(listed.Plans);
        Assert.Equal("نرگس موسوی", row.EmployeeName);
        Assert.Equal("پیش‌نویس", row.StatusLabel);
        Assert.Equal(1, row.ActionItemCount);

        var search = await _workspace.LoadIdpsAsync(new IdpListFilter { SearchText = "سرپرست" });
        Assert.Single(search.Plans);

        var updated = await _workspace.UpdateIdpAsync(new IdpFormDraft
        {
            Id = created.Id,
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            TargetRoleTitle = "مدیر فنی",
            TargetCareerTrack = CareerTracks.Management,
            ReadinessLevel = ReadinessLevels.ReadySoon,
            Status = IdpStatuses.Draft,
            NextReviewDate = new DateTime(2026, 12, 1)
        });
        Assert.Equal("مدیر فنی", updated.TargetRoleTitle);
        Assert.Equal(ReadinessLevels.ReadySoon, updated.ReadinessLevel);

        var activated = await _workspace.TransitionIdpStatusAsync(created.Id, "فعال");
        Assert.Equal(IdpStatuses.Active, activated.Status);

        var active = await _workspace.LoadIdpsAsync(new IdpListFilter { Status = CareerDevelopmentUiLabels.IdpStatus(IdpStatuses.Active) });
        var activeRow = Assert.Single(active.Plans);
        Assert.Equal("فعال", activeRow.StatusLabel);
        Assert.Equal("#00E5D4", activeRow.StatusBorder);

        var completedItem = await _workspace.CompleteActionItemAsync(action.Id, "اثر کوچینگ مشاهده شد.");
        Assert.Equal(IdpActionStatuses.Completed, completedItem.Status);

        var reviewed = await _workspace.TransitionIdpStatusAsync(created.Id, IdpStatuses.Reviewed);
        Assert.Equal(IdpStatuses.Reviewed, reviewed.Status);
    }

    [Fact]
    public async Task AppealsAndCalibration_SubmitReviewResolveAndKeepHistory()
    {
        var employeeId = await SeedEmployeeAsync("سارا", "کریمی");
        var evaluatorId = await SeedEmployeeAsync("حسین", "جعفری");
        var reviewerId = await SeedEmployeeAsync("نگار", "مرادی");
        var assessmentId = await SeedAssessmentAsync("gov-career", EvaluationAxes.Performance);
        var attemptId = await SeedSubmittedAttemptAsync(assessmentId, employeeId, 68.5, DateTime.UtcNow, evaluatorId: evaluatorId);

        var submitted = await _workspace.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "مستندات پروژه در ارزیابی لحاظ نشده است",
            EvidenceSummary = "گزارش فاز دوم"
        });
        Assert.Equal(AppealStatuses.Submitted, submitted.Status);

        var listed = await _workspace.LoadAppealsAsync();
        Assert.True(listed.CanSubmitAppeal);
        var row = Assert.Single(listed.Appeals);
        Assert.Equal("ثبت‌شده", row.StatusLabel);
        Assert.True(row.CanAssignReviewer);

        var assigned = await _workspace.AssignReviewerAsync(submitted.Id, reviewerId);
        Assert.Equal(AppealStatuses.UnderReview, assigned.Status);
        Assert.Equal(reviewerId, assigned.ReviewerEmployeeId);

        var underReview = await _workspace.LoadAppealsAsync(new AppealListFilter { Status = "در حال بررسی" });
        Assert.Equal(submitted.Id, Assert.Single(underReview.Appeals).Id);

        var resolved = await _workspace.ResolveAppealAsync(new ResolveAppealRequest
        {
            AppealId = submitted.Id,
            Status = AppealStatuses.Adjusted,
            ReviewNotes = "شواهد پروژه باید در نمره لحاظ شود.",
            ResolutionDecision = "تعدیل نمره",
            NewScore = 74.5m,
            AdjustmentReason = "لحاظ مستندات پروژه"
        });
        Assert.Equal(AppealStatuses.Adjusted, resolved.Status);

        var history = await _workspace.LoadAppealHistoryAsync(submitted.Id);
        Assert.NotEmpty(history);
        Assert.Contains(history, item => item.AppealId == submitted.Id && item.NewScore == 74.5m);

        var calibrated = await _workspace.RecordCalibrationAsync(new CalibrationAdjustmentRequest
        {
            AttemptId = attemptId,
            NewScore = 76m,
            Reason = "هم‌ترازسازی کمیته استعداد",
            ApprovedBy = "مدیر منابع انسانی"
        });
        Assert.True(calibrated.IsCalibrationAdjustment);

        var snapshot = await _workspace.LoadAppealsAsync();
        Assert.Equal("تعدیل‌شده", Assert.Single(snapshot.Appeals).StatusLabel);
        Assert.Contains(snapshot.History, item => item.IsCalibrationAdjustment && item.KindLabel == "کالیبراسیون");
        Assert.Contains(snapshot.History, item => !item.IsCalibrationAdjustment);
        Assert.Equal(1, snapshot.Metrics.CalibrationCount);
        Assert.Equal(0, snapshot.Metrics.OpenAppealCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task AccessGuard_RejectsSignedOutAndRestrictsViewer(string? role)
    {
        var employeeId = await SeedEmployeeAsync("محرمانه", "دسترسی");
        await SeedReadyAxesAsync(employeeId, 80, 80);
        var plan = await _workspace.CreateIdpAsync(new IdpFormDraft
        {
            EmployeeId = employeeId,
            TargetRoleTitle = "کارشناس",
            TargetCareerTrack = CareerTracks.Specialist,
            ReadinessLevel = ReadinessLevels.Developing
        });
        var assessmentId = await SeedAssessmentAsync("auth-career", EvaluationAxes.General);
        var attemptId = await SeedSubmittedAttemptAsync(assessmentId, employeeId, 70, DateTime.UtcNow);
        var appeal = await _workspace.SubmitAppealAsync(new SubmitAppealRequest
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            Reason = "اعتراض تست دسترسی"
        });

        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var nine = await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => _workspace.GetThreeViewsAsync(employeeId));
        var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.CreateIdpAsync(new IdpFormDraft { EmployeeId = employeeId, TargetRoleTitle = "نقش" }));
        var update = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.UpdateIdpAsync(new IdpFormDraft { Id = plan.Id, EmployeeId = employeeId, TargetRoleTitle = "نقش" }));
        var transition = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.TransitionIdpStatusAsync(plan.Id, IdpStatuses.Active));
        var assign = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.AssignReviewerAsync(appeal.Id, employeeId));
        var resolve = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.ResolveAppealAsync(new ResolveAppealRequest
            {
                AppealId = appeal.Id,
                Status = AppealStatuses.Upheld,
                ReviewNotes = "تست"
            }));
        var calibrate = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.RecordCalibrationAsync(new CalibrationAdjustmentRequest
            {
                AttemptId = attemptId,
                NewScore = 71m,
                Reason = "تست",
                ApprovedBy = "مدیر"
            }));

        if (role == null)
        {
            Assert.Equal(SignInRequired, nine.Message);
            Assert.Equal(SignInRequired, create.Message);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadNineBoxAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadIdpsAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadAppealsAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                _workspace.SubmitAppealAsync(new SubmitAppealRequest
                {
                    EmployeeId = employeeId,
                    AttemptId = attemptId,
                    Reason = "تست"
                }));
        }
        else
        {
            Assert.Equal(PeopleDenied, nine.Message);
            Assert.Equal(PeopleDenied, create.Message);
            Assert.Equal(PeopleDenied, update.Message);
            Assert.Equal(PeopleDenied, transition.Message);
            Assert.Equal(PeopleDenied, assign.Message);
            Assert.Equal(PeopleDenied, resolve.Message);
            Assert.Equal(PeopleDenied, calibrate.Message);

            var grid = await _workspace.LoadNineBoxAsync();
            Assert.False(grid.CanViewTalent);
            Assert.False(grid.CanManage);
            Assert.Equal(CareerDevelopmentUiLabels.ConfidentialTalentMessage, grid.AccessMessage);
            Assert.Empty(grid.Boxes);

            var idps = await _workspace.LoadIdpsAsync();
            Assert.False(idps.CanManage);
            Assert.NotEmpty(idps.Plans);
            Assert.All(idps.Plans, item => Assert.False(item.CanManage));

            var appeals = await _workspace.LoadAppealsAsync();
            Assert.False(appeals.CanManage);
            Assert.True(appeals.CanSubmitAppeal);
            Assert.All(appeals.Appeals, item =>
            {
                Assert.False(item.CanManage);
                Assert.False(item.CanResolve);
            });
        }
    }

    [Fact]
    public async Task Viewer_CanReadIdpsAndAppealsWithoutTalentGrid()
    {
        var employeeId = await SeedEmployeeAsync("خوانا", "بیننده");
        await _workspace.CreateIdpAsync(new IdpFormDraft
        {
            EmployeeId = employeeId,
            TargetRoleTitle = "کارشناس ارشد",
            Status = IdpStatuses.Active
        });
        SignIn(AppRoles.Viewer);

        var grid = await _workspace.LoadNineBoxAsync();
        Assert.False(grid.CanViewTalent);
        var idps = await _workspace.LoadIdpsAsync();
        Assert.Equal("کارشناس ارشد", Assert.Single(idps.Plans).TargetRoleTitle);
        var appeals = await _workspace.LoadAppealsAsync();
        Assert.True(appeals.CanSubmitAppeal);
    }

    [Fact]
    public async Task SelfScopedUser_SeesOnlyOwnIdpsAndAppeals()
    {
        var selfId = await SeedEmployeeAsync("خود", "کاربر");
        var otherId = await SeedEmployeeAsync("دیگر", "کاربر");
        await _workspace.CreateIdpAsync(new IdpFormDraft { EmployeeId = selfId, TargetRoleTitle = "نقش خود" });
        await _workspace.CreateIdpAsync(new IdpFormDraft { EmployeeId = otherId, TargetRoleTitle = "نقش دیگر" });
        var assessmentId = await SeedAssessmentAsync("self-career", EvaluationAxes.General);
        var selfAttempt = await SeedSubmittedAttemptAsync(assessmentId, selfId, 70, DateTime.UtcNow);
        var otherAttempt = await SeedSubmittedAttemptAsync(assessmentId, otherId, 71, DateTime.UtcNow);
        await _workspace.SubmitAppealAsync(new SubmitAppealRequest { EmployeeId = selfId, AttemptId = selfAttempt, Reason = "اعتراض خود" });
        await _workspace.SubmitAppealAsync(new SubmitAppealRequest { EmployeeId = otherId, AttemptId = otherAttempt, Reason = "اعتراض دیگر" });

        AuthSession.SignIn(new CurrentUser
        {
            Username = "self-user",
            DisplayName = "کاربر خود",
            EmployeeId = selfId,
            Roles = Array.Empty<string>()
        });

        var idps = await _workspace.LoadIdpsAsync();
        Assert.Equal("نقش خود", Assert.Single(idps.Plans).TargetRoleTitle);
        var appeals = await _workspace.LoadAppealsAsync();
        Assert.Equal("اعتراض خود", Assert.Single(appeals.Appeals).Reason);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.LoadIdpsAsync(new IdpListFilter { EmployeeId = otherId }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.SubmitAppealAsync(new SubmitAppealRequest
            {
                EmployeeId = otherId,
                AttemptId = otherAttempt,
                Reason = "اعتراض غیرمجاز"
            }));
    }

    [Fact]
    public void Constructor_RejectsNullFactory()
        => Assert.Throws<ArgumentNullException>(() => new CareerDevelopmentWorkspaceService(null!));

    private async Task SeedReadyAxesAsync(Guid employeeId, double performanceScore, double potentialScore)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var performanceId = await SeedAssessmentAsync("perf-" + suffix, EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-" + suffix, EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, employeeId, performanceScore, CycleAt(1));
        await SeedSubmittedAttemptAsync(performanceId, employeeId, performanceScore, CycleAt(2));
        await SeedSubmittedAttemptAsync(potentialId, employeeId, potentialScore, CycleAt(3));
    }

    private async Task TagEmployeeCycleAsync(Guid employeeId, Guid cycleId)
    {
        var assessmentId = await SeedAssessmentAsync("cycle-tag-" + Guid.NewGuid().ToString("N")[..8], EvaluationAxes.General);
        await SeedSubmittedAttemptAsync(assessmentId, employeeId, 50, CycleAt(4), cycleId);
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department
        {
            Title = $"{title}-{++_seq}",
            IsActive = true
        };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short? departmentId = null)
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
        var emp = SqlitePersonnelStore.NewEmployee($"320000{seq:D4}", $"career-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);

        if (departmentId.HasValue)
        {
            db.EmployeeSupplements.Add(new EmployeeSupplement
            {
                EmployeeSupplementId = Guid.NewGuid(),
                EmployeeId = emp.EmployeeId,
                PositionTitle = "کارشناس",
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2024, 1, 1),
                Salary = 10000000m,
                PersonnelCode = $"C-{seq:D5}",
                DepartmentId = departmentId
            });
        }

        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync(string code, string axis)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = code,
            Category = "استعداد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            EvaluationAxis = axis,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<Guid> SeedSubmittedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        double totalScore,
        DateTime submittedAt,
        Guid? cycleId = null,
        Guid? evaluatorId = null)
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
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = totalScore,
            EvaluationCycleId = cycleId,
            AttemptNumber = 1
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
            CreatedBy = "career-test"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private static DateTime CycleAt(int month)
        => new(2026, month, 1, 10, 0, 0, DateTimeKind.Utc);

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
