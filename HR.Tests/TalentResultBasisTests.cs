using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Basis, uncounted-attempt notices, and self/manager warnings. Scores and placement stay unchanged.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class TalentResultBasisTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private NineBoxTalentService _talent = null!;
    private CareerDevelopmentWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _talent = new NineBoxTalentService(_store.Factory());
        _workspace = new CareerDevelopmentWorkspaceService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Threshold_IsNamedConstantOnZeroToHundredScale()
    {
        Assert.Equal(20, TalentResultBasis.SelfManagerScoreDifferenceThreshold);
        Assert.False(TalentResultBasis.HasStrongSelfManagerDifference(50, 69.99));
        Assert.True(TalentResultBasis.HasStrongSelfManagerDifference(50, 70));
        Assert.True(TalentResultBasis.HasStrongSelfManagerDifference(50, 71));
    }

    [Fact]
    public void AssessorType_UnknownWhenBlankOrUndefined_DoesNotInferSelf()
    {
        Assert.Equal(TalentResultBasis.UnknownAssessorTypeLabel, TalentResultBasis.AssessorTypeLabel(null));
        Assert.Equal(TalentResultBasis.UnknownAssessorTypeLabel, TalentResultBasis.AssessorTypeLabel(""));
        Assert.Equal(TalentResultBasis.UnknownAssessorTypeLabel, TalentResultBasis.AssessorTypeLabel("Unknown"));
        Assert.Equal("خودارزیابی", TalentResultBasis.AssessorTypeLabel(EvaluationTypes.Self, Guid.NewGuid()));
        Assert.Equal("ارزیابی مدیر", TalentResultBasis.AssessorTypeLabel(EvaluationTypes.Manager));
        Assert.False(TalentResultBasis.IsKnownAssessorType(null));
        Assert.Equal(EvaluationTypes.Self, EvaluationTypes.Normalize(null));
    }

    [Fact]
    public void MissingScore_IsDash_GenuineZero_IsZero()
    {
        Assert.Equal(CareerDevelopmentUiLabels.EmptyScore, TalentResultBasis.FormatScoreOrMissing(null));
        Assert.Equal("۰", TalentResultBasis.FormatScoreOrMissing(0));
        Assert.Equal("۰", CareerDevelopmentUiLabels.FormatScore(0d));
        Assert.Equal(CareerDevelopmentUiLabels.EmptyScore, CareerDevelopmentUiLabels.FormatScore((double?)null));
    }

    [Fact]
    public async Task NineBoxBasis_ShowsAttemptCycleAssessorCountAndMissingInputs()
    {
        var empId = await SeedEmployeeAsync("مبنا", "نه خانه");
        var cycleId = await SeedEvaluationCycleAsync("CYC-BASIS", "دوره مبنا");
        var performanceId = await SeedAssessmentAsync("perf-basis", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-basis", EvaluationAxes.Potential);
        var counted = await SeedSubmittedAttemptAsync(performanceId, empId, 88, CycleAt(1), cycleId, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(performanceId, empId, 86, CycleAt(2), cycleId: null, EvaluationTypes.Self);
        var potentialAttempt = await SeedSubmittedAttemptAsync(potentialId, empId, 91, CycleAt(3), cycleId, EvaluationTypes.Peer);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(9, placement.BoxNumber);
        Assert.Equal(87, placement.PerformanceScore);
        Assert.Equal(91, placement.PotentialScore);
        Assert.Equal(3, placement.Basis.ValidAttemptCount);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == counted && item.AssessorType == EvaluationTypes.Manager);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == potentialAttempt);
        Assert.Contains("دوره مبنا", placement.Basis.CountedAttempts.Select(item => item.CycleLabel));
        Assert.Contains(placement.Basis.CountedAttempts, item => item.CycleLabel == TalentResultBasis.MissingCycleLabel);
        Assert.Contains("ارزیابی همتا", placement.Basis.AssessorTypeLabel, StringComparison.Ordinal);
        Assert.Contains("چرخه ارزیابی", placement.Basis.MissingInputs);
        Assert.DoesNotContain(NineBoxTalentService.InsufficientPerformanceReason, placement.Basis.MissingInputs);
        Assert.Contains("عملکرد:", placement.Basis.SummaryLabel, StringComparison.Ordinal);
        Assert.Contains("استعداد:", placement.Basis.SummaryLabel, StringComparison.Ordinal);
        Assert.Contains("چرخه لحاظ‌شده", placement.Basis.CardSummaryLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(counted.ToString("N")[..8], placement.Basis.CardSummaryLabel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NineBoxBasis_UnknownAssessorType_IsReportedUnknown()
    {
        var empId = await SeedEmployeeAsync("نامشخص", "ارزیاب");
        var performanceId = await SeedAssessmentAsync("perf-unk", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-unk", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, empId, 80, CycleAt(1), evaluationType: "");
        await SeedSubmittedAttemptAsync(performanceId, empId, 82, CycleAt(2), evaluationType: "NotAType");
        await SeedSubmittedAttemptAsync(potentialId, empId, 85, CycleAt(3), evaluationType: "");

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.All(placement.Basis.CountedAttempts, item =>
        {
            Assert.Null(item.AssessorType);
            Assert.Equal(TalentResultBasis.UnknownAssessorTypeLabel, item.AssessorTypeLabel);
        });
        Assert.Equal(TalentResultBasis.UnknownAssessorTypeLabel, placement.Basis.AssessorTypeLabel);
        Assert.Null(placement.Basis.AssessorType);
    }

    [Fact]
    public async Task NineBoxBasis_MissingInputs_WhenPerformanceOrPotentialAbsent()
    {
        var empId = await SeedEmployeeAsync("ناقص", "ورودی");
        var performanceId = await SeedAssessmentAsync("perf-miss", EvaluationAxes.Performance);
        await SeedSubmittedAttemptAsync(performanceId, empId, 70, CycleAt(1));

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.InsufficientData, placement.PlacementStatus);
        Assert.Equal(70, placement.PerformanceScore);
        Assert.Null(placement.PotentialScore);
        Assert.Contains(NineBoxTalentService.InsufficientPerformanceReason, placement.Basis.MissingInputs);
        Assert.Contains(NineBoxTalentService.InsufficientPotentialReason, placement.Basis.MissingInputs);
        Assert.Equal(1, placement.Basis.ValidAttemptCount);
        Assert.Equal("۷۰", CareerDevelopmentUiLabels.FormatScore(placement.PerformanceScore));
        Assert.Equal(CareerDevelopmentUiLabels.EmptyScore, CareerDevelopmentUiLabels.FormatScore(placement.PotentialScore));
    }

    [Fact]
    public async Task UncountedAttemptsNotice_WhenLaterAttemptInCycleIsTheOnlyOneCounted()
    {
        var empId = await SeedEmployeeAsync("تکرار", "چرخه");
        var cycleA = await SeedEvaluationCycleAsync("CYC-U1", "دوره یک");
        var cycleB = await SeedEvaluationCycleAsync("CYC-U2", "دوره دو");
        var performanceId = await SeedAssessmentAsync("perf-uncount", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-uncount", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, empId, 40, CycleAt(1), cycleA, EvaluationTypes.Self);
        var latest = await SeedSubmittedAttemptAsync(performanceId, empId, 90, CycleAt(2), cycleA, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(performanceId, empId, 88, CycleAt(3), cycleB, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(potentialId, empId, 90, CycleAt(4), cycleB, EvaluationTypes.Manager);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(89, placement.PerformanceScore);
        Assert.Equal(2, placement.PerformanceView.ValidCycleCount);
        Assert.Equal(3, placement.PerformanceView.ValidAttemptCount);
        Assert.Equal(9, placement.BoxNumber);
        Assert.True(placement.Basis.HasUncountedAttempts);
        Assert.Contains("دوره یک", placement.Basis.UncountedAttemptsNotice, StringComparison.Ordinal);
        Assert.Contains("لحاظ نشده‌اند", placement.Basis.UncountedAttemptsNotice, StringComparison.Ordinal);
        Assert.Equal(4, placement.Basis.ValidAttemptCount);
        Assert.Equal(3, placement.Basis.CountedAttempts.Count);
        Assert.Contains("تلاش معتبر: ۴", placement.Basis.SummaryLabel, StringComparison.Ordinal);
        Assert.Contains("لحاظ‌شده: ۳", placement.Basis.SummaryLabel, StringComparison.Ordinal);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == latest);
        Assert.DoesNotContain(placement.Basis.CountedAttempts, item => item.Score == 40 && item.Axis == EvaluationAxes.Performance);
    }

    [Fact]
    public async Task SelfManagerWarning_BelowAtAndAboveThreshold_AndWhenOneSideAbsent()
    {
        var cycleId = await SeedEvaluationCycleAsync("CYC-DIFF", "دوره اختلاف");
        var assessmentId = await SeedAssessmentAsync("perf-diff", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-diff", EvaluationAxes.Potential);

        var below = await SeedReadyPairAsync("زیر", assessmentId, potentialId, cycleId, self: 50, manager: 69.99);
        var at = await SeedReadyPairAsync("آستانه", assessmentId, potentialId, cycleId, self: 50, manager: 70);
        var above = await SeedReadyPairAsync("بالا", assessmentId, potentialId, cycleId, self: 50, manager: 71);
        var oneSide = await SeedEmployeeAsync("یک", "سو");
        await SeedSubmittedAttemptAsync(assessmentId, oneSide, 90, CycleAt(1), cycleId, EvaluationTypes.Self);
        await SeedSubmittedAttemptAsync(assessmentId, oneSide, 90, CycleAt(2), await SeedEvaluationCycleAsync("CYC-DIFF-2", "دوره دوم"), EvaluationTypes.Self);
        await SeedSubmittedAttemptAsync(potentialId, oneSide, 90, CycleAt(3), cycleId, EvaluationTypes.Manager);

        var belowPlacement = await _talent.EvaluateNineBoxAsync(below);
        var atPlacement = await _talent.EvaluateNineBoxAsync(at);
        var abovePlacement = await _talent.EvaluateNineBoxAsync(above);
        var oneSidePlacement = await _talent.EvaluateNineBoxAsync(oneSide);

        Assert.False(belowPlacement.Basis.HasSelfManagerDifference);
        Assert.Null(belowPlacement.Basis.SelfManagerDifferenceWarning);
        Assert.True(atPlacement.Basis.HasSelfManagerDifference);
        Assert.Contains(TalentResultBasis.SelfManagerDifferenceWarning, atPlacement.Basis.SelfManagerDifferenceWarning);
        Assert.True(abovePlacement.Basis.HasSelfManagerDifference);
        Assert.False(oneSidePlacement.Basis.HasSelfManagerDifference);

        Assert.Equal(PlacementStatus.Placed, atPlacement.PlacementStatus);
        Assert.Equal(70, atPlacement.PerformanceView.Score);
        Assert.Equal(atPlacement.BoxNumber, (await _talent.EvaluateNineBoxAsync(at)).BoxNumber);
    }

    [Fact]
    public async Task SelfManagerWarning_DoesNotCompareDifferentCyclesOrScales()
    {
        var empId = await SeedEmployeeAsync("مقیاس", "جدا");
        var cycleA = await SeedEvaluationCycleAsync("CYC-SC-A", "دوره الف");
        var cycleB = await SeedEvaluationCycleAsync("CYC-SC-B", "دوره ب");
        var normalized = await SeedAssessmentAsync("perf-norm", EvaluationAxes.Performance, normalizeTo100: true);
        var raw = await SeedAssessmentAsync("perf-raw", EvaluationAxes.Performance, normalizeTo100: false);
        var potentialId = await SeedAssessmentAsync("pot-scale", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(normalized, empId, 90, CycleAt(1), cycleA, EvaluationTypes.Self, empId);
        await SeedSubmittedAttemptAsync(raw, empId, 10, CycleAt(2), cycleA, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(normalized, empId, 88, CycleAt(3), cycleB, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(potentialId, empId, 90, CycleAt(4), cycleA, EvaluationTypes.Manager);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.False(placement.Basis.HasSelfManagerDifference);
        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
    }

    [Fact]
    public async Task SelfWithoutRecordedAssessor_IsNotDescribedAsSelfAssessment()
    {
        var empId = await SeedEmployeeAsync("ثبت", "نشده");
        var cycleId = await SeedEvaluationCycleAsync("CYC-UNREC", "دوره ارزیاب");
        var performanceId = await SeedAssessmentAsync("perf-unrec", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-unrec", EvaluationAxes.Potential);
        var unrecorded = await SeedSubmittedAttemptAsync(performanceId, empId, 88, CycleAt(1), cycleId, EvaluationTypes.Self);
        await SeedSubmittedAttemptAsync(performanceId, empId, 86, CycleAt(2), await SeedEvaluationCycleAsync("CYC-UNREC-2", "دوره دوم"), EvaluationTypes.Self, empId);
        await SeedSubmittedAttemptAsync(potentialId, empId, 90, CycleAt(3), cycleId, EvaluationTypes.Manager);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(87, placement.PerformanceScore);
        Assert.Contains(placement.Basis.CountedAttempts, item =>
            item.AttemptId == unrecorded
            && item.AssessorType == EvaluationTypes.Self
            && item.AssessorTypeLabel == TalentResultBasis.UnrecordedAssessorLabel);
        Assert.Contains(placement.Basis.CountedAttempts, item =>
            item.AssessorType == EvaluationTypes.Self
            && item.AssessorTypeLabel == "خودارزیابی");
        Assert.Contains(TalentResultBasis.UnrecordedAssessorLabel, placement.Basis.AssessorTypeLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("خودارزیابی", placement.Basis.CountedAttempts.Single(item => item.AttemptId == unrecorded).AssessorTypeLabel, StringComparison.Ordinal);
        Assert.Equal(TalentResultBasis.UnrecordedAssessorLabel, TalentResultBasis.AssessorTypeLabel(EvaluationTypes.Self));
        Assert.Equal("ارزیابی مدیر", TalentResultBasis.AssessorTypeLabel(EvaluationTypes.Manager));
        Assert.Equal("ارزیابی همتا", TalentResultBasis.AssessorTypeLabel(EvaluationTypes.Peer));
    }

    [Fact]
    public async Task SelfManagerWarning_IgnoresSelfRowsWithNoRecordedAssessor_AndDoesNotChangeScores()
    {
        var empId = await SeedEmployeeAsync("هشدار", "بدون‌ارزیاب");
        var cycleId = await SeedEvaluationCycleAsync("CYC-WARN-U", "دوره هشدار");
        var performanceId = await SeedAssessmentAsync("perf-warn-u", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-warn-u", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, empId, 40, CycleAt(1), cycleId, EvaluationTypes.Self);
        await SeedSubmittedAttemptAsync(performanceId, empId, 90, CycleAt(2), cycleId, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(performanceId, empId, 90, CycleAt(3), await SeedEvaluationCycleAsync("CYC-WARN-U2", "دوره هشدار دوم"), EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(potentialId, empId, 90, CycleAt(4), cycleId, EvaluationTypes.Manager);

        var placement = await _talent.EvaluateNineBoxAsync(empId);
        var again = await _talent.EvaluateNineBoxAsync(empId);

        Assert.False(placement.Basis.HasSelfManagerDifference);
        Assert.Null(placement.Basis.SelfManagerDifferenceWarning);
        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(90, placement.PerformanceScore);
        Assert.Equal(90, placement.PotentialScore);
        Assert.Equal(9, placement.BoxNumber);
        Assert.Equal(placement.PerformanceScore, again.PerformanceScore);
        Assert.Equal(placement.BoxNumber, again.BoxNumber);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AssessorTypeLabel == "ارزیابی مدیر");
    }

    [Fact]
    public async Task ReadinessBasis_SelfWithoutRecordedAssessor_UsesUnrecordedLabel()
    {
        var empId = await SeedEmployeeAsync("آمادگی", "بدون‌ارزیاب");
        var cycleId = await SeedEvaluationCycleAsync("CYC-IDP-U", "دوره آمادگی ارزیاب");
        var assessmentId = await SeedAssessmentAsync(TalentResultBasis.PromotionSuccessionCode, EvaluationAxes.Potential);
        var attemptId = await SeedSubmittedAttemptAsync(assessmentId, empId, 92, CycleAt(1), cycleId, EvaluationTypes.Self);
        await _workspace.CreateIdpAsync(new IdpFormDraft
        {
            EmployeeId = empId,
            EvaluationCycleId = cycleId,
            TargetRoleTitle = "سرپرست",
            ReadinessLevel = ReadinessLevels.Developing
        });

        var row = Assert.Single((await _workspace.LoadIdpsAsync()).Plans);

        Assert.Equal(attemptId, row.ReadinessBasis.AttemptId);
        Assert.Equal(TalentResultBasis.UnrecordedAssessorLabel, row.ReadinessBasis.AssessorTypeLabel);
        Assert.Contains(TalentResultBasis.UnrecordedAssessorLabel, row.ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("خودارزیابی", row.ReadinessBasis.AssessorTypeLabel, StringComparison.Ordinal);
        Assert.Equal(ReadinessLevels.Developing, row.ReadinessLevel);
    }

    [Fact]
    public async Task GenuineZero_IsKept_MissingIsNotZero()
    {
        var zeroId = await SeedEmployeeAsync("صفر", "واقعی");
        var missingId = await SeedEmployeeAsync("فاقد", "نمره");
        var performanceId = await SeedAssessmentAsync("perf-zero", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-zero", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, zeroId, 0, CycleAt(1));
        await SeedSubmittedAttemptAsync(performanceId, zeroId, 0, CycleAt(2));
        await SeedSubmittedAttemptAsync(potentialId, zeroId, 0, CycleAt(3));

        var zero = await _talent.EvaluateNineBoxAsync(zeroId);
        var missing = await _talent.EvaluateNineBoxAsync(missingId);
        var views = await _workspace.GetThreeViewsAsync(zeroId);
        var missingViews = await _workspace.GetThreeViewsAsync(missingId);

        Assert.Equal(0, zero.PerformanceScore);
        Assert.Equal(0, zero.PotentialScore);
        Assert.Equal(PlacementStatus.Placed, zero.PlacementStatus);
        Assert.Equal(1, zero.BoxNumber);
        Assert.Equal("۰", views.PerformanceScoreLabel);
        Assert.Equal("۰", views.PotentialScoreLabel);
        Assert.Null(missing.PerformanceScore);
        Assert.Null(missing.PotentialScore);
        Assert.Equal(CareerDevelopmentUiLabels.EmptyScore, missingViews.PerformanceScoreLabel);
        Assert.Equal(CareerDevelopmentUiLabels.EmptyScore, missingViews.PotentialScoreLabel);
        Assert.NotEqual("۰", missingViews.PerformanceScoreLabel);
    }

    [Fact]
    public async Task PlacementAndScores_MatchLatestAttemptPerCycle_WhenNoticeAndWarningArePresent()
    {
        var empId = await SeedEmployeeAsync("ثابت", "نمره");
        var cycleA = await SeedEvaluationCycleAsync("CYC-KEEP-A", "دوره نگهداشت الف");
        var cycleB = await SeedEvaluationCycleAsync("CYC-KEEP-B", "دوره نگهداشت ب");
        var performanceId = await SeedAssessmentAsync("perf-keep", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-keep", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, empId, 40, CycleAt(1), cycleA, EvaluationTypes.Self, empId);
        await SeedSubmittedAttemptAsync(performanceId, empId, 90, CycleAt(2), cycleA, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(performanceId, empId, 80, CycleAt(3), cycleB, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(potentialId, empId, 70, CycleAt(4), cycleB, EvaluationTypes.Self, empId);

        var placement = await _talent.EvaluateNineBoxAsync(empId);
        var org = await _talent.GetOrganizationNineBoxAsync();
        var card = (await _workspace.LoadNineBoxAsync()).Boxes.SelectMany(item => item.Employees).Single(item => item.EmployeeId == empId);

        Assert.Equal(85, placement.PerformanceScore);
        Assert.Equal(70, placement.PotentialScore);
        Assert.Equal(TalentBand.High, placement.PerformanceBand);
        Assert.Equal(TalentBand.Medium, placement.PotentialBand);
        Assert.Equal(6, placement.BoxNumber);
        Assert.True(placement.Basis.HasUncountedAttempts);
        Assert.True(placement.Basis.HasSelfManagerDifference);
        Assert.Equal(placement.BoxNumber, org.Placements.Single(item => item.EmployeeId == empId).BoxNumber);
        Assert.Equal(placement.PerformanceScore, card.PerformanceView.Score);
        Assert.Equal(placement.PotentialScore, card.PotentialView.Score);
        Assert.Contains("عملکرد:", card.BasisLabel, StringComparison.Ordinal);
        Assert.Contains("چرخه لحاظ‌شده", card.BasisLabel, StringComparison.Ordinal);
        Assert.Contains("عملکرد:", (await _workspace.GetThreeViewsAsync(empId)).ResultBasisLabel, StringComparison.Ordinal);
        Assert.Contains("استعداد:", (await _workspace.GetThreeViewsAsync(empId)).ResultBasisLabel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadinessBasis_IsManual_ShowsCycleAssessorUnknownAndDoesNotComputeLevel()
    {
        var empId = await SeedEmployeeAsync("آماده", "دستی");
        var cycleId = await SeedEvaluationCycleAsync("CYC-IDP-B", "دوره آمادگی");
        var assessmentId = await SeedAssessmentAsync(TalentResultBasis.PromotionSuccessionCode, EvaluationAxes.Potential);
        var attemptId = await SeedSubmittedAttemptAsync(assessmentId, empId, 92, CycleAt(1), cycleId, EvaluationTypes.Manager);
        var created = await _workspace.CreateIdpAsync(new IdpFormDraft
        {
            EmployeeId = empId,
            EvaluationCycleId = cycleId,
            TargetRoleTitle = "سرپرست",
            ReadinessLevel = ReadinessLevels.Developing
        });

        var listed = await _workspace.LoadIdpsAsync();
        var row = Assert.Single(listed.Plans);

        Assert.Equal(created.Id, row.Id);
        Assert.Equal(ReadinessLevels.Developing, row.ReadinessLevel);
        Assert.Equal("در حال توسعه", row.ReadinessLabel);
        Assert.Contains(TalentResultBasis.ManualReadinessNote, row.ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.Equal(cycleId, row.ReadinessBasis.EvaluationCycleId);
        Assert.Equal("دوره آمادگی", row.ReadinessBasis.CycleLabel);
        Assert.Equal(1, row.ReadinessBasis.ValidAttemptCount);
        Assert.Equal(attemptId, row.ReadinessBasis.AttemptId);
        Assert.Equal("ارزیابی مدیر", row.ReadinessBasis.AssessorTypeLabel);
        Assert.Contains("سطح دستی", row.ReadinessBasis.AttemptLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(ReadinessLevels.ReadyNow, row.ReadinessLevel);
    }

    [Fact]
    public async Task ReadinessBasis_NotYetAssessed_IsMissing_NotZero()
    {
        var empId = await SeedEmployeeAsync("ارزیابی", "نشده");
        await _workspace.CreateIdpAsync(new IdpFormDraft
        {
            EmployeeId = empId,
            TargetRoleTitle = "نقش",
            ReadinessLevel = ReadinessLevels.NotYetAssessed
        });

        var row = Assert.Single((await _workspace.LoadIdpsAsync()).Plans);
        Assert.Equal("ارزیابی‌نشده", row.ReadinessLabel);
        Assert.Contains("سطح آمادگی ارزیابی‌نشده", row.ReadinessBasis.MissingInputs);
        Assert.Contains("چرخه ارزیابی", row.ReadinessBasis.MissingInputs);
        Assert.Equal(TalentResultBasis.UnknownAssessorTypeLabel, row.ReadinessBasis.AssessorTypeLabel);
        Assert.Equal(0, row.ReadinessBasis.ValidAttemptCount);
        Assert.Equal(TalentResultBasis.MissingAttemptLabel + " · سطح دستی", row.ReadinessBasis.AttemptLabel);
        Assert.Contains(TalentResultBasis.MissingPromotionAttemptIndependentLabel, row.ReadinessBasis.MissingInputs);
        Assert.NotEqual(TalentResultBasis.NoMissingInputsLabel, row.ReadinessBasis.MissingInputsLabel);
    }

    [Fact]
    public async Task NineBoxBasis_ListsEveryCountedPerformanceAndPotentialInput_IncludingContributingGeneral()
    {
        var empId = await SeedEmployeeAsync("ورودی", "کامل");
        var cycleA = await SeedEvaluationCycleAsync("CYC-IN-A", "دوره ورودی الف");
        var cycleB = await SeedEvaluationCycleAsync("CYC-IN-B", "دوره ورودی ب");
        var performanceId = await SeedAssessmentAsync("perf-inputs", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-inputs", EvaluationAxes.Potential);
        var generalCountedId = await SeedAssessmentAsync("gen-inputs", EvaluationAxes.General);
        var generalIgnoredId = await SeedAssessmentAsync("gen-skip", EvaluationAxes.General);
        var perfA = await SeedSubmittedAttemptAsync(performanceId, empId, 81, CycleAt(1), cycleA, EvaluationTypes.Manager);
        var perfB = await SeedSubmittedAttemptAsync(performanceId, empId, 83, CycleAt(2), cycleB, EvaluationTypes.Self);
        var potentialAttempt = await SeedSubmittedAttemptAsync(potentialId, empId, 70, CycleAt(3), cycleA, EvaluationTypes.Peer);
        var competencyId = await SeedCompetencyAsync("learn-basis", "چابکی");
        var contributing = await SeedSubmittedAttemptAsync(generalCountedId, empId, 50, CycleAt(4), cycleB, EvaluationTypes.Manager);
        await SeedDimensionScoreAsync(contributing, competencyId, "learn", 88);
        var ignored = await SeedSubmittedAttemptAsync(generalIgnoredId, empId, 10, CycleAt(5), cycleB, EvaluationTypes.Self);

        var placement = await _talent.EvaluateNineBoxAsync(empId);
        var views = await _workspace.GetThreeViewsAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(82, placement.PerformanceScore);
        Assert.Equal(79, placement.PotentialScore);
        Assert.Equal(2, placement.PerformanceView.ValidCycleCount);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == perfA && item.Axis == EvaluationAxes.Performance);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == perfB && item.Axis == EvaluationAxes.Performance);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == potentialAttempt && item.Axis == EvaluationAxes.Potential);
        Assert.Contains(placement.Basis.CountedAttempts, item => item.AttemptId == contributing && item.Axis == EvaluationAxes.General);
        Assert.DoesNotContain(placement.Basis.CountedAttempts, item => item.AttemptId == ignored);
        Assert.Contains("دوره ورودی الف", placement.Basis.SummaryLabel, StringComparison.Ordinal);
        Assert.Contains("دوره ورودی ب", placement.Basis.SummaryLabel, StringComparison.Ordinal);
        Assert.Contains("عملکرد:", views.ResultBasisLabel, StringComparison.Ordinal);
        Assert.Contains("استعداد:", views.ResultBasisLabel, StringComparison.Ordinal);
        Assert.Contains("شایستگی", views.ResultBasisLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(ignored.ToString("N")[..8], views.ResultBasisLabel, StringComparison.Ordinal);
        var card = (await _workspace.LoadNineBoxAsync()).Boxes.SelectMany(item => item.Employees).Single(item => item.EmployeeId == empId);
        Assert.Contains("۲ چرخه لحاظ‌شده", card.BasisLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(perfA.ToString("N")[..8], card.BasisLabel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ViewerAndSelfScoped_DoNotReceiveReadinessAttemptDetails_ManagerDoes()
    {
        var empId = await SeedEmployeeAsync("محدود", "دسترسی");
        var cycleId = await SeedEvaluationCycleAsync("CYC-SEC", "دوره محرمانه");
        var assessmentId = await SeedAssessmentAsync(TalentResultBasis.PromotionSuccessionCode, EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(assessmentId, empId, 40, CycleAt(1), cycleId, EvaluationTypes.Self, empId);
        await SeedSubmittedAttemptAsync(assessmentId, empId, 90, CycleAt(2), cycleId, EvaluationTypes.Manager);
        await _workspace.CreateIdpAsync(new IdpFormDraft
        {
            EmployeeId = empId,
            EvaluationCycleId = cycleId,
            TargetRoleTitle = "نقش محرمانه",
            ReadinessLevel = ReadinessLevels.Developing
        });

        SignIn(AppRoles.Viewer);
        AssertRestrictedReadiness(Assert.Single((await _workspace.LoadIdpsAsync()).Plans), cycleId);

        AuthSession.SignIn(new CurrentUser
        {
            Username = "self-idp",
            DisplayName = "کارمند",
            EmployeeId = empId,
            Roles = new[] { AppRoles.Employee }
        });
        AssertRestrictedReadiness(Assert.Single((await _workspace.LoadIdpsAsync()).Plans), cycleId);

        SignIn(AppRoles.Hr);
        var managerRow = Assert.Single((await _workspace.LoadIdpsAsync()).Plans);
        Assert.Equal(2, managerRow.ReadinessBasis.ValidAttemptCount);
        Assert.NotEmpty(managerRow.ReadinessBasis.CountedAttempts);
        Assert.Contains("۹۰", managerRow.ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.True(managerRow.ReadinessBasis.HasSelfManagerDifference);
        Assert.Contains("مدیر:", managerRow.SelfManagerDifferenceWarning, StringComparison.Ordinal);
        Assert.DoesNotContain(TalentResultBasis.RestrictedAssessmentDetailsLabel, managerRow.ReadinessBasisLabel, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    [InlineData(AppRoles.Employee)]
    public async Task ServiceMethods_RefuseTalentBasisWithoutWrite(string? role)
    {
        var empId = await SeedEmployeeAsync("محرمانه", "مبنا");
        await SeedReadyAxesAsync(empId);
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var expected = role == null ? SignInRequired : PeopleDenied;
        var nine = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _talent.EvaluateNineBoxAsync(empId));
        var views = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _talent.GetEmployeeThreeViewsAsync(empId));
        var org = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _talent.GetOrganizationNineBoxAsync());
        Assert.Equal(expected, nine.Message);
        Assert.Equal(expected, views.Message);
        Assert.Equal(expected, org.Message);

        if (role == null)
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.GetThreeViewsAsync(empId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadNineBoxAsync());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadIdpsAsync());
        }
        else
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.GetThreeViewsAsync(empId));
            var grid = await _workspace.LoadNineBoxAsync();
            Assert.False(grid.CanViewTalent);
            Assert.Empty(grid.Boxes);
        }
    }

    [Fact]
    public async Task SelfScopedUser_CannotLoadAnotherEmployeesReadinessBasis()
    {
        var selfId = await SeedEmployeeAsync("خود", "مبنا");
        var otherId = await SeedEmployeeAsync("دیگر", "مبنا");
        await _workspace.CreateIdpAsync(new IdpFormDraft { EmployeeId = selfId, TargetRoleTitle = "نقش خود", ReadinessLevel = ReadinessLevels.Developing });
        await _workspace.CreateIdpAsync(new IdpFormDraft { EmployeeId = otherId, TargetRoleTitle = "نقش دیگر", ReadinessLevel = ReadinessLevels.ReadyNow });

        AuthSession.SignIn(new CurrentUser
        {
            Username = "self-basis",
            DisplayName = "کاربر خود",
            EmployeeId = selfId,
            Roles = Array.Empty<string>()
        });

        var own = await _workspace.LoadIdpsAsync();
        Assert.Equal("نقش خود", Assert.Single(own.Plans).TargetRoleTitle);
        Assert.Contains(TalentResultBasis.ManualReadinessNote, own.Plans[0].ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.Contains(TalentResultBasis.RestrictedAssessmentDetailsLabel, own.Plans[0].ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.Empty(own.Plans[0].ReadinessBasis.CountedAttempts);
        Assert.Null(own.Plans[0].SelfManagerDifferenceWarning);
        Assert.Null(own.Plans[0].UncountedAttemptsNotice);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.LoadIdpsAsync(new IdpListFilter { EmployeeId = otherId }));
    }

    private async Task<Guid> SeedReadyPairAsync(
        string lastName,
        Guid performanceId,
        Guid potentialId,
        Guid cycleId,
        double self,
        double manager)
    {
        var empId = await SeedEmployeeAsync("اختلاف", lastName);
        await SeedSubmittedAttemptAsync(performanceId, empId, self, CycleAt(1), cycleId, EvaluationTypes.Self, empId);
        await SeedSubmittedAttemptAsync(performanceId, empId, manager, CycleAt(2), cycleId, EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(performanceId, empId, manager, CycleAt(3), await SeedEvaluationCycleAsync("CYC-" + lastName, "دوره " + lastName), EvaluationTypes.Manager);
        await SeedSubmittedAttemptAsync(potentialId, empId, 90, CycleAt(4), cycleId, EvaluationTypes.Manager);
        return empId;
    }

    private static void AssertRestrictedReadiness(IdpListRow row, Guid cycleId)
    {
        Assert.Equal(ReadinessLevels.Developing, row.ReadinessLevel);
        Assert.Equal(cycleId, row.ReadinessBasis.EvaluationCycleId);
        Assert.Equal("دوره محرمانه", row.ReadinessBasis.CycleLabel);
        Assert.Contains(TalentResultBasis.ManualReadinessNote, row.ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.Contains(TalentResultBasis.RestrictedAssessmentDetailsLabel, row.ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.Equal(0, row.ReadinessBasis.ValidAttemptCount);
        Assert.Empty(row.ReadinessBasis.CountedAttempts);
        Assert.Null(row.ReadinessBasis.AttemptId);
        Assert.Null(row.UncountedAttemptsNotice);
        Assert.Null(row.SelfManagerDifferenceWarning);
        Assert.DoesNotContain("۹۰", row.ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("۴۰", row.ReadinessBasisLabel, StringComparison.Ordinal);
        Assert.False(row.ReadinessBasis.HasUncountedAttempts);
        Assert.False(row.ReadinessBasis.HasSelfManagerDifference);
    }

    private async Task SeedReadyAxesAsync(Guid employeeId)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var performanceId = await SeedAssessmentAsync("perf-" + suffix, EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-" + suffix, EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, employeeId, 90, CycleAt(1));
        await SeedSubmittedAttemptAsync(performanceId, employeeId, 90, CycleAt(2));
        await SeedSubmittedAttemptAsync(potentialId, employeeId, 90, CycleAt(3));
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
        var emp = SqlitePersonnelStore.NewEmployee($"330000{seq:D4}", $"basis-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync(string code, string axis, bool normalizeTo100 = true)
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
            NormalizeTo100 = normalizeTo100,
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
        string? evaluationType = null,
        Guid? evaluatorEmployeeId = null)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = totalScore,
            EvaluationCycleId = cycleId,
            EvaluationType = evaluationType ?? EvaluationTypes.Self,
            EvaluatorEmployeeId = evaluatorEmployeeId,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task SeedDimensionScoreAsync(Guid attemptId, Guid competencyId, string dimensionKey, double score)
    {
        await using var db = _store.Open();
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = dimensionKey,
            CompetencyId = competencyId,
            RawScore = score,
            MaxScore = 100,
            NormalizedScore = score
        });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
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
            CreatedBy = "basis-test"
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
            Username = "basis-" + role,
            DisplayName = "مبنا",
            Roles = new[] { role }
        });
}
