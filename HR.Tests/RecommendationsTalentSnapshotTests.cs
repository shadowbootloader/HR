using System.Data.Common;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Talent recommendations read cycle snapshot job profiles when one cycle is selected.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class RecommendationsTalentSnapshotTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private RecommendationsWorkspaceService _workspace = null!;
    private JobProfileService _profiles = null!;
    private NineBoxTalentService _talent = null!;
    private EvaluationCycleService _cycles = null!;
    private EvaluationCyclesWorkspaceService _cycleWorkspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _workspace = new RecommendationsWorkspaceService(factory);
        _profiles = new JobProfileService(factory);
        _talent = new NineBoxTalentService(factory);
        _cycles = new EvaluationCycleService(factory);
        _cycleWorkspace = new EvaluationCyclesWorkspaceService(factory);
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task OldCycleWithoutSnapshot_KeepsPinnedLiveTalentRowsAndMetrics()
    {
        var seeded = await SeedStarAsync();
        var cycle = await CreatePlannedCycleAsync("CY-OLD", "چرخه قدیمی");
        await using (var db = _store.Open())
            Assert.Equal(0, await db.EvaluationCycleSnapshots.CountAsync());

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            EvaluationCycleId = cycle.Id,
            JobProfileId = seeded.ProfileId
        });

        Assert.Equal(0, snapshot.Metrics.MatchSuggestions);
        Assert.Equal(1, snapshot.Metrics.KeyTalentRetentionRisk);
        Assert.Equal(2, snapshot.Metrics.PriorityCompetencyGaps);
        Assert.Equal(1, snapshot.Metrics.SuccessionOpportunities);

        var match = Assert.Single(snapshot.Matches);
        Assert.Equal(seeded.EmployeeId, match.EmployeeId);
        Assert.Equal(50.0, match.MatchScore);
        Assert.False(match.MeetsAllMandatory);
        Assert.Equal(new[] { "رهبری" }, match.GapCompetencies);

        var row = Assert.Single(snapshot.TalentRecommendations);
        Assert.Equal(seeded.EmployeeId, row.EmployeeId);
        Assert.Equal(RecommendationUiLabels.RetentionKind, row.Kind);
        Assert.Equal("نگهداری · خانه ۹ (ستاره) · بحرانیت بالا · ریسک ماندگاری · شکاف شایستگی نقش فعلی · نقش کلیدی", row.Summary);
        Assert.Equal("۹ · ستاره", row.NineBoxLabel);
        Assert.Equal("بحرانیت ۱۰۰٪", row.CriticalityLabel);
        Assert.Equal("نبض ماندگاری ۴۲٪", row.RetentionLabel);
        Assert.True(row.IsKeyTalent);
        Assert.True(row.HasRetentionRisk);
        Assert.True(row.HasSuccessionOpportunity);
        Assert.Equal(new[] { "رهبری", "گزینه‌های نگهداشت و رشد را با بازبین انسانی مطرح کنید. خانه ۹ ارتقای خودکار نیست." }, row.IdpFocusAreas);
        Assert.Equal(RecommendationUiLabels.TalentBreakdownEmpty, row.BreakdownEmptyLabel);
        var breakdown = Assert.Single(row.Breakdowns);
        Assert.Equal("leadership", breakdown.CompetencyCode);
        Assert.Equal("رهبری", breakdown.CompetencyTitle);
        Assert.Equal(100.0, breakdown.RequiredScore);
        Assert.Equal(50.0, breakdown.ActualScore);
        Assert.Equal(50.0, breakdown.Gap);
        Assert.True(breakdown.IsMandatory);
        Assert.False(breakdown.IsMet);
        Assert.Equal(
            new[]
            {
                "جایگاه نه‌خانه‌ای فقط پشتیبان تصمیم است. خانه ۹ به‌معنای ارتقای خودکار نیست و خانه ۱ به‌معنای خاتمه همکاری خودکار نیست. هر اقدام استعدادی باید توسط انسان تأیید شود.",
                RecommendationUiLabels.AdvisoryDisclaimer,
                "گزینه‌های نگهداشت و رشد را با بازبین انسانی مطرح کنید. خانه ۹ ارتقای خودکار نیست.",
                "ریسک ماندگاری را با گفتگوی نگهداشت و بررسی نقش کلیدی پیگیری کنید؛ نبض ماندگاری ابزار تنبیه یا رتبه‌بندی منفی نیست.",
                "برای نقش با بحرانیت بالا، گزینه‌های جانشین‌پروری و انتقال دانش را با بازبین انسانی مطرح کنید.",
                "تمرکز پیشنهادی برنامه توسعه: رهبری."
            },
            row.NextSteps);
        Assert.DoesNotContain(RecommendationUiLabels.MissingCycleJobProfile, row.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(RecommendationUiLabels.OutsideCycleSnapshot, row.Summary, StringComparison.Ordinal);

        var detail = await _workspace.LoadTalentDetailAsync(seeded.EmployeeId, new RecommendationsWorkspaceFilter
        {
            EvaluationCycleId = cycle.Id
        });
        Assert.NotNull(detail);
        Assert.Equal(row.Summary, detail!.Summary);
        Assert.Equal(row.Kind, detail.Kind);
        Assert.Equal(row.NextSteps, detail.NextSteps);
    }

    [Fact]
    public async Task NoCycleSelected_UsesLiveGapsEvenWhenSnapshotExists()
    {
        var seeded = await SeedStarAsync();
        var cycle = await CreatePlannedCycleAsync("CY-LIVE", "چرخه زنده");
        await _cycleWorkspace.ActivateAsync(cycle.Id);
        await ChangeLiveRequirementAsync(seeded, requiredLevel: 2, isCritical: false, title: "نقش عوض‌شده");

        var live = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { JobProfileId = seeded.ProfileId });
        var row = Assert.Single(live.TalentRecommendations, item => item.EmployeeId == seeded.EmployeeId);
        Assert.Contains("نقش عوض‌شده", row.Summary, StringComparison.Ordinal);
        var breakdown = Assert.Single(row.Breakdowns);
        Assert.Equal(40.0, breakdown.RequiredScore);
        Assert.False(breakdown.IsMandatory);
        Assert.True(breakdown.IsMet);
        Assert.DoesNotContain(RecommendationUiLabels.OutsideCycleSnapshot, row.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(RecommendationUiLabels.MissingCycleJobProfile, row.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SnapshotGapsAndTitle_SurviveLiveProfileAndAssignmentChanges()
    {
        var seeded = await SeedStarAsync();
        var cycle = await CreatePlannedCycleAsync("CY-SNAP", "چرخه تصویر");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        await ChangeLiveRequirementAsync(seeded, requiredLevel: 2, isCritical: false, title: "عنوان زنده");
        await _profiles.SetActiveAsync(seeded.ProfileId, false);
        var other = await _profiles.CreateJobProfileAsync(SampleProfile("JP-NEW", "شغل تازه", seeded.DepartmentId));
        await CloseOpenAssignmentsAsync(seeded.EmployeeId);
        await _profiles.AssignEmployeeJobProfileAsync(seeded.EmployeeId, other.Id, DateTime.UtcNow, true);

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            EvaluationCycleId = cycle.Id,
            JobProfileId = other.Id
        });
        var row = Assert.Single(snapshot.TalentRecommendations, item => item.EmployeeId == seeded.EmployeeId);
        Assert.Contains("نقش کلیدی", row.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("عنوان زنده", row.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("شغل تازه", row.Summary, StringComparison.Ordinal);
        var breakdown = Assert.Single(row.Breakdowns);
        Assert.Equal("leadership", breakdown.CompetencyCode);
        Assert.Equal(100.0, breakdown.RequiredScore);
        Assert.Equal(50.0, breakdown.ActualScore);
        Assert.True(breakdown.IsMandatory);
        Assert.False(breakdown.IsMet);
        Assert.DoesNotContain(RecommendationUiLabels.MissingCycleJobProfile, row.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(RecommendationUiLabels.OutsideCycleSnapshot, row.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InSnapshotWithoutProfile_KeepsRowWithoutGapsOrGenericTarget()
    {
        var deptId = await SeedDepartmentAsync("بدون‌شغل");
        var employeeId = await SeedEmployeeAsync("بی", "نقش", deptId);
        var leadership = await SeedCompetencyAsync("lead-none", "رهبری خالی");
        await SeedCompetencyScoreAsync(employeeId, leadership, 50);
        await SeedReadyAxesAsync(employeeId, 70, 70);
        var (retentionId, qRetention) = await SeedRetentionAssessmentAsync();
        await SeedAttemptAsync(retentionId, employeeId, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), 88, (qRetention, 88));

        var quiet = await SeedEmployeeAsync("آرام", "بی‌سیگنال", deptId);
        var quietCompetency = await SeedCompetencyAsync("lead-quiet", "رهبری آرام");
        await SeedCompetencyScoreAsync(quiet, quietCompetency, 85);
        await SeedReadyAxesAsync(quiet, 70, 70);
        var (quietRetentionId, quietRetentionQuestion) = await SeedRetentionAssessmentAsync();
        await SeedAttemptAsync(quietRetentionId, quiet, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), 88, (quietRetentionQuestion, 88));

        var cycle = await CreatePlannedCycleAsync("CY-NONE", "بدون شناسنامه");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        var liveProfile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-NOW", "شغل فعلی", deptId));
        await _profiles.SetCompetencyRequirementsAsync(liveProfile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(employeeId, liveProfile.Id, DateTime.UtcNow, true);

        var unfiltered = await _workspace.LoadWorkspaceAsync();
        var liveRow = Assert.Single(unfiltered.TalentRecommendations, item => item.EmployeeId == employeeId);
        Assert.Contains(liveRow.Breakdowns, item => item.CompetencyCode == "lead-none" && item.IsMandatory && !item.IsMet);
        Assert.True(unfiltered.Metrics.PriorityCompetencyGaps >= 1);

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        var row = Assert.Single(snapshot.TalentRecommendations, item => item.EmployeeId == employeeId);
        Assert.Contains(RecommendationUiLabels.MissingCycleJobProfile, row.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("شغل فعلی", row.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("شکاف شایستگی نقش فعلی", row.Summary, StringComparison.Ordinal);
        Assert.Empty(row.Breakdowns);
        Assert.Equal(RecommendationUiLabels.MissingCycleJobProfile, row.BreakdownEmptyLabel);
        Assert.Contains(row.NextSteps, step => step == RecommendationUiLabels.MissingCycleJobProfile);
        Assert.DoesNotContain(row.NextSteps, step => step.Contains("تمرکز پیشنهادی برنامه توسعه", StringComparison.Ordinal));
        Assert.DoesNotContain(row.NextSteps, step => step.Contains("پوشش", StringComparison.Ordinal) || step.Contains("الزامات", StringComparison.Ordinal));
        Assert.Equal(0, snapshot.TalentRecommendations.SelectMany(item => item.Breakdowns).Count(item => item.IsMandatory && !item.IsMet));

        var unfilteredQuiet = await _workspace.LoadWorkspaceAsync();
        Assert.DoesNotContain(unfilteredQuiet.TalentRecommendations, item => item.EmployeeId == quiet);
        var keptLoad = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        var keptRow = Assert.Single(keptLoad.TalentRecommendations, item => item.EmployeeId == quiet);
        Assert.Contains(RecommendationUiLabels.MissingCycleJobProfile, keptRow.Summary, StringComparison.Ordinal);
        Assert.Empty(keptRow.Breakdowns);
        Assert.Equal(RecommendationUiLabels.MissingCycleJobProfile, keptRow.BreakdownEmptyLabel);
        Assert.Equal(0, keptLoad.TalentRecommendations.SelectMany(item => item.Breakdowns).Count(item => item.IsMandatory && !item.IsMet));
    }

    [Fact]
    public async Task MissingCycleProfile_DoesNotInventGenericGapsFocusOrNextSteps()
    {
        var deptId = await SeedDepartmentAsync("هدف");
        var employeeId = await SeedEmployeeAsync("بی", "هدف", deptId);
        var leadership = await SeedCompetencyAsync("lead-generic", "رهبری عمومی");
        await SeedCompetencyScoreAsync(employeeId, leadership, 50);
        await SeedReadyAxesAsync(employeeId, 70, 70);
        var (retentionId, qRetention) = await SeedRetentionAssessmentAsync();
        await SeedAttemptAsync(retentionId, employeeId, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), 88, (qRetention, 88));
        var cycle = await CreatePlannedCycleAsync("CY-GENERIC", "بدون هدف عمومی");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        var live = await _workspace.LoadWorkspaceAsync();
        var liveRow = Assert.Single(live.TalentRecommendations, item => item.EmployeeId == employeeId);
        Assert.Contains(liveRow.Breakdowns, item =>
            item.CompetencyCode == "lead-generic"
            && item.RequiredScore == RecommendationUiLabels.StrongMatchScoreInclusiveLowerBound
            && !item.IsMet);
        Assert.Contains("رهبری عمومی", liveRow.IdpFocusAreas);
        Assert.Contains(liveRow.NextSteps, step => step.Contains("تمرکز پیشنهادی برنامه توسعه", StringComparison.Ordinal));

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        var row = Assert.Single(snapshot.TalentRecommendations, item => item.EmployeeId == employeeId);
        Assert.Empty(row.Breakdowns);
        Assert.DoesNotContain("رهبری عمومی", row.IdpFocusAreas);
        Assert.DoesNotContain(row.NextSteps, step => step.Contains("تمرکز پیشنهادی برنامه توسعه", StringComparison.Ordinal));
        Assert.DoesNotContain(row.NextSteps, step => step.Contains("رهبری عمومی", StringComparison.Ordinal));
        Assert.Contains(RecommendationUiLabels.MissingCycleJobProfile, row.Summary, StringComparison.Ordinal);
        Assert.True(row.MissingCycleJobProfileOnly);
    }

    [Fact]
    public async Task MissingCycleProfileOnlyRows_SortAfterGapOnlyPeople()
    {
        var deptId = await SeedDepartmentAsync("ترتیب");
        var missing = await SeedEmployeeAsync("آوا", "بی‌نقش", deptId);
        var gap = await SeedEmployeeAsync("بهرام", "شکاف", deptId);
        var leadership = await SeedCompetencyAsync("lead-order", "رهبری ترتیب");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-ORDER", "نقش ترتیب", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(gap, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await SeedCompetencyScoreAsync(missing, leadership, 85);
        await SeedCompetencyScoreAsync(gap, leadership, 40);
        await SeedReadyAxesAsync(missing, 70, 70);
        await SeedReadyAxesAsync(gap, 70, 70);
        var (retentionId, qRetention) = await SeedRetentionAssessmentAsync();
        await SeedAttemptAsync(retentionId, missing, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), 88, (qRetention, 88));
        await SeedAttemptAsync(retentionId, gap, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), 88, (qRetention, 88));

        var cycle = await CreatePlannedCycleAsync("CY-ORDER", "ترتیب تصویر");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        var unfiltered = await _workspace.LoadWorkspaceAsync();
        Assert.Equal(gap, Assert.Single(unfiltered.TalentRecommendations).EmployeeId);

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        Assert.Equal(new[] { gap, missing }, snapshot.TalentRecommendations.Select(item => item.EmployeeId).ToArray());
        Assert.False(snapshot.TalentRecommendations[0].MissingCycleJobProfileOnly);
        Assert.True(snapshot.TalentRecommendations[1].MissingCycleJobProfileOnly);
        Assert.True(string.Compare(snapshot.TalentRecommendations[1].EmployeeName, snapshot.TalentRecommendations[0].EmployeeName, StringComparison.OrdinalIgnoreCase) < 0);

        var planned = await CreatePlannedCycleAsync("CY-ORDER-OLD", "ترتیب بدون تصویر");
        var noSnapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = planned.Id });
        Assert.Equal(gap, Assert.Single(noSnapshot.TalentRecommendations).EmployeeId);
    }

    [Fact]
    public async Task MissingCycleProfile_WithAnotherTalentSignal_KeepsNameOrder()
    {
        var deptId = await SeedDepartmentAsync("سیگنال");
        var missing = await SeedEmployeeAsync("آوا", "کلیدی", deptId);
        var other = await SeedEmployeeAsync("بهرام", "کلیدی", deptId);
        var leadership = await SeedCompetencyAsync("lead-signal", "رهبری سیگنال");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-SIGNAL", "نقش سیگنال", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(other, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await SeedCompetencyScoreAsync(missing, leadership, 85);
        await SeedCompetencyScoreAsync(other, leadership, 40);
        await SeedReadyAxesAsync(missing, 90, 90);
        await SeedReadyAxesAsync(other, 90, 90);

        var cycle = await CreatePlannedCycleAsync("CY-SIGNAL", "سیگنال تصویر");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        Assert.Equal(new[] { missing, other }, snapshot.TalentRecommendations.Select(item => item.EmployeeId).ToArray());
        Assert.True(snapshot.TalentRecommendations[0].IsKeyTalent);
        Assert.True(snapshot.TalentRecommendations[1].IsKeyTalent);
        Assert.False(snapshot.TalentRecommendations[0].MissingCycleJobProfileOnly);
        Assert.Contains(RecommendationUiLabels.MissingCycleJobProfile, snapshot.TalentRecommendations[0].Summary, StringComparison.Ordinal);
        Assert.Empty(snapshot.TalentRecommendations[0].Breakdowns);
    }

    [Fact]
    public async Task LateJoiner_KeepsLiveGapsAndAddsOutsideSnapshotLabel()
    {
        var deptId = await SeedDepartmentAsync("دیر");
        var early = await SeedEmployeeAsync("زود", "آمده", deptId);
        await SeedReadyAxesAsync(early, 90, 90);
        var cycle = await CreatePlannedCycleAsync("CY-LATE", "پیوستن دیر");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        var late = await SeedEmployeeAsync("دیر", "پیوسته", deptId);
        var leadership = await SeedCompetencyAsync("lead-late", "رهبری دیر");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-LATE", "نقش دیر", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 4, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(late, profile.Id, DateTime.UtcNow, true);
        await SeedCompetencyScoreAsync(late, leadership, 50);
        await SeedReadyAxesAsync(late, 90, 90);

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        var row = Assert.Single(snapshot.TalentRecommendations, item => item.EmployeeId == late);
        Assert.Contains(RecommendationUiLabels.OutsideCycleSnapshot, row.Summary, StringComparison.Ordinal);
        Assert.Contains("نقش دیر", row.Summary, StringComparison.Ordinal);
        var breakdown = Assert.Single(row.Breakdowns);
        Assert.Equal("lead-late", breakdown.CompetencyCode);
        Assert.Equal(80.0, breakdown.RequiredScore);
        Assert.Equal(50.0, breakdown.ActualScore);
        Assert.True(breakdown.IsMandatory);
        Assert.False(breakdown.IsMet);
        Assert.DoesNotContain(RecommendationUiLabels.MissingCycleJobProfile, row.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SnapshotVersionWithZeroRequirements_UsesGenericTargetLikeLiveProfile()
    {
        var deptId = await SeedDepartmentAsync("صفر");
        var employeeId = await SeedEmployeeAsync("صفر", "الزام", deptId);
        var leadership = await SeedCompetencyAsync("lead-zero", "رهبری صفر");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-ZERO", "بدون الزام", deptId));
        await _profiles.AssignEmployeeJobProfileAsync(employeeId, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await SeedCompetencyScoreAsync(employeeId, leadership, 50);
        await SeedReadyAxesAsync(employeeId, 80, 80);

        var cycle = await CreatePlannedCycleAsync("CY-ZERO", "صفر الزام");
        await _cycleWorkspace.ActivateAsync(cycle.Id);
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });

        var live = await _workspace.LoadWorkspaceAsync();
        var liveRow = Assert.Single(live.TalentRecommendations, item => item.EmployeeId == employeeId);
        Assert.Contains(liveRow.Breakdowns, item => item.RequiredScore == 100.0 && item.IsMandatory);

        var snapshot = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        var row = Assert.Single(snapshot.TalentRecommendations, item => item.EmployeeId == employeeId);
        Assert.Contains("بدون الزام", row.Summary, StringComparison.Ordinal);
        var breakdown = Assert.Single(row.Breakdowns);
        Assert.Equal("lead-zero", breakdown.CompetencyCode);
        Assert.Equal(RecommendationUiLabels.StrongMatchScoreInclusiveLowerBound, breakdown.RequiredScore);
        Assert.Equal(50.0, breakdown.ActualScore);
        Assert.False(breakdown.IsMandatory);
        Assert.False(breakdown.IsMet);
        Assert.Equal(0, snapshot.TalentRecommendations.SelectMany(item => item.Breakdowns).Count(item => item.IsMandatory && !item.IsMet));
    }

    [Fact]
    public async Task OtherCycleSnapshot_IsNotUsed()
    {
        var seeded = await SeedStarAsync();
        var first = await CreatePlannedCycleAsync("CY-A", "چرخه یک");
        await _cycleWorkspace.ActivateAsync(first.Id);
        await ChangeLiveRequirementAsync(seeded, requiredLevel: 2, isCritical: false, title: "نقش دوم");
        var second = await CreatePlannedCycleAsync("CY-B", "چرخه دو");
        await _cycleWorkspace.ActivateAsync(second.Id);

        var firstLoad = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = first.Id });
        var firstRow = Assert.Single(firstLoad.TalentRecommendations, item => item.EmployeeId == seeded.EmployeeId);
        Assert.Contains("نقش کلیدی", firstRow.Summary, StringComparison.Ordinal);
        Assert.Equal(100.0, Assert.Single(firstRow.Breakdowns).RequiredScore);
        Assert.True(Assert.Single(firstRow.Breakdowns).IsMandatory);

        var secondLoad = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = second.Id });
        var secondRow = Assert.Single(secondLoad.TalentRecommendations, item => item.EmployeeId == seeded.EmployeeId);
        Assert.Contains("نقش دوم", secondRow.Summary, StringComparison.Ordinal);
        Assert.Equal(40.0, Assert.Single(secondRow.Breakdowns).RequiredScore);
        Assert.False(Assert.Single(secondRow.Breakdowns).IsMandatory);
    }

    [Fact]
    public async Task MatchingAndDevelopmentGaps_StayLiveWhenSnapshotCycleIsSelected()
    {
        var seeded = await SeedStarAsync();
        var cycle = await CreatePlannedCycleAsync("CY-MATCH", "چرخه تطبیق");
        await _cycleWorkspace.ActivateAsync(cycle.Id);
        await ChangeLiveRequirementAsync(seeded, requiredLevel: 2, isCritical: false, title: "نقش زنده");

        var before = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { JobProfileId = seeded.ProfileId });
        var after = await _workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            EvaluationCycleId = cycle.Id,
            JobProfileId = seeded.ProfileId
        });

        Assert.Equal(before.Matches.Select(item => item.EmployeeId), after.Matches.Select(item => item.EmployeeId));
        Assert.Equal(before.Matches.Select(item => item.MatchScore), after.Matches.Select(item => item.MatchScore));
        Assert.Equal(
            before.Matches.SelectMany(item => item.Breakdowns).Select(item => (item.CompetencyCode, item.RequiredScore, item.IsMandatory, item.IsMet)),
            after.Matches.SelectMany(item => item.Breakdowns).Select(item => (item.CompetencyCode, item.RequiredScore, item.IsMandatory, item.IsMet)));
        Assert.Equal(40.0, Assert.Single(after.Matches).Breakdowns.Single(item => item.CompetencyCode == "leadership").RequiredScore);

        var gaps = await _workspace.LoadEmployeeCompetencyGapsAsync(seeded.EmployeeId);
        Assert.Empty(gaps);
        var talent = Assert.Single(after.TalentRecommendations, item => item.EmployeeId == seeded.EmployeeId);
        Assert.Equal(100.0, Assert.Single(talent.Breakdowns).RequiredScore);
        Assert.Contains("نقش کلیدی", talent.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UserWithoutTalentPermission_GetsAccessMessageAndNoSnapshotQuery()
    {
        var seeded = await SeedStarAsync();
        var cycle = await CreatePlannedCycleAsync("CY-DENY", "بدون مجوز");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        var recorder = new ParameterRecordingInterceptor();
        var workspace = new RecommendationsWorkspaceService(_store.Factory(recorder));
        SignIn(AppRoles.Viewer);
        recorder.Clear();
        var snapshot = await workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter
        {
            EvaluationCycleId = cycle.Id,
            JobProfileId = seeded.ProfileId
        });

        Assert.False(snapshot.CanViewTalent);
        Assert.Equal(RecommendationsWorkspaceService.TalentAccessMessage, snapshot.TalentAccessMessage);
        Assert.Empty(snapshot.TalentRecommendations);
        Assert.DoesNotContain(recorder.CommandTexts, text =>
            text.Contains("EvaluationCycleSnapshot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task UserWithoutDirectoryAccess_NeverReachesTheSnapshotReader()
    {
        var deptId = await SeedDepartmentAsync("محدود");
        var visible = await SeedEmployeeAsync("خود", "خوانا", deptId);
        var hidden = await SeedEmployeeAsync("دیگر", "پنهان", deptId);
        var leadership = await SeedCompetencyAsync("lead-scope", "رهبری محدوده");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-SCOPE", "نقش محدوده", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(visible, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await _profiles.AssignEmployeeJobProfileAsync(hidden, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await SeedCompetencyScoreAsync(visible, leadership, 40);
        await SeedCompetencyScoreAsync(hidden, leadership, 30);
        await SeedReadyAxesAsync(visible, 90, 90);
        await SeedReadyAxesAsync(hidden, 90, 90);
        var cycle = await CreatePlannedCycleAsync("CY-SCOPE", "محدوده خواندن");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        var recorder = new ParameterRecordingInterceptor();
        var workspace = new RecommendationsWorkspaceService(_store.Factory(recorder));
        SignInCustom(visible, PermissionKeys.CareerDevelopmentWrite, PermissionKeys.RecommendationsWrite);
        recorder.Clear();
        var denied = await workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        Assert.Equal(RecommendationsWorkspaceService.DirectoryAccessMessage, denied.TalentAccessMessage);
        Assert.Empty(denied.TalentRecommendations);
        Assert.DoesNotContain(denied.TalentRecommendations, item => item.EmployeeId == hidden);
        Assert.Equal(0, denied.Metrics.KeyTalentRetentionRisk);
        Assert.Equal(0, denied.Metrics.SuccessionOpportunities);
        Assert.DoesNotContain(recorder.CommandTexts, text =>
            text.Contains("EvaluationCycleSnapshot", StringComparison.OrdinalIgnoreCase));
        Assert.All(recorder.Commands, command => Assert.DoesNotContain(hidden, command.Guids));
    }

    [Fact]
    public async Task DirectoryAccessRemovedAfterCompetencyProfiles_RefusesSnapshotRead()
    {
        var deptId = await SeedDepartmentAsync("تازه");
        var self = await SeedEmployeeAsync("خود", "نشست", deptId);
        var other = await SeedEmployeeAsync("دیگر", "نشست", deptId);
        var leadership = await SeedCompetencyAsync("lead-refresh", "رهبری نشست");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-REFRESH", "نقش نشست", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(self, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await _profiles.AssignEmployeeJobProfileAsync(other, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await SeedCompetencyScoreAsync(self, leadership, 40);
        await SeedCompetencyScoreAsync(other, leadership, 35);
        await SeedReadyAxesAsync(self, 90, 90);
        await SeedReadyAxesAsync(other, 90, 90);
        var cycle = await CreatePlannedCycleAsync("CY-REFRESH", "تازه سازی نشست");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        var userId = await SeedHrAccountAsync("talent-refresh", self);
        await using (var schemaDb = _store.Open())
            await PermissionSchema.EnsureAsync(schemaDb);

        var recorder = new ParameterRecordingInterceptor();
        var deny = new DenyDirectoryAfterTalentCompetencyInterceptor(_store, userId);
        var workspace = new RecommendationsWorkspaceService(_store.Factory(recorder, deny));
        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "talent-refresh",
            DisplayName = "منابع انسانی نشست",
            EmployeeId = self,
            Roles = new[] { AppRoles.Hr }
        });

        recorder.Clear();
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id }));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
        Assert.True(deny.Denied);
        Assert.DoesNotContain(recorder.CommandTexts, text =>
            text.Contains("EvaluationCycleEmployeeSnapshot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SoftDeletedEmployeeInSnapshot_IsNotPassedToTheReaderOrShown()
    {
        var deptId = await SeedDepartmentAsync("حذف");
        var kept = await SeedEmployeeAsync("مانده", "فعال", deptId);
        var deleted = await SeedEmployeeAsync("حذف", "شده", deptId);
        var leadership = await SeedCompetencyAsync("lead-del", "رهبری حذف");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-DEL", "نقش حذف", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(kept, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await _profiles.AssignEmployeeJobProfileAsync(deleted, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await SeedCompetencyScoreAsync(kept, leadership, 40);
        await SeedCompetencyScoreAsync(deleted, leadership, 20);
        await SeedReadyAxesAsync(kept, 90, 90);
        await SeedReadyAxesAsync(deleted, 90, 90);
        var cycle = await CreatePlannedCycleAsync("CY-DEL", "حذف نرم");
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        await using (var db = _store.Open())
        {
            Assert.Contains(await db.EvaluationCycleEmployeeSnapshots.Select(item => item.EmployeeId).ToListAsync(), id => id == deleted);
            var employee = await db.Employees.SingleAsync(item => item.EmployeeId == deleted);
            employee.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var recorder = new ParameterRecordingInterceptor();
        var workspace = new RecommendationsWorkspaceService(_store.Factory(recorder));
        recorder.Clear();
        var snapshot = await workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        Assert.Contains(snapshot.TalentRecommendations, item => item.EmployeeId == kept);
        Assert.DoesNotContain(snapshot.TalentRecommendations, item => item.EmployeeId == deleted);
        Assert.DoesNotContain(snapshot.Matches, item => item.EmployeeId == deleted);
        Assert.DoesNotContain(snapshot.TalentRecommendations.Select(item => item.EmployeeName), name => name.Contains("حذف", StringComparison.Ordinal));
        var snapshotCommands = recorder.Commands
            .Where(item => item.Text.Contains("EvaluationCycleEmployeeSnapshot", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(snapshotCommands);
        Assert.All(snapshotCommands, command => Assert.DoesNotContain(deleted, command.Guids));
        Assert.Contains(kept, snapshotCommands.SelectMany(item => item.Guids));
        Assert.Equal(1, snapshot.Metrics.SuccessionOpportunities);
        Assert.DoesNotContain(
            snapshot.TalentRecommendations.SelectMany(item => item.Breakdowns),
            item => item.ActualScore == 20.0);
    }

    [Fact]
    public async Task QueryCount_StaysFixed_ForTwoAndFiftyEmployeesOnSnapshotPath()
    {
        var two = await CountCycleLoadAsync(2, activate: true);
        var fifty = await CountCycleLoadAsync(50, activate: true);
        Assert.Equal(two.Total, fifty.Total);
        Assert.Equal(two.SnapshotQueries, fifty.SnapshotQueries);
        Assert.Equal(4, two.SnapshotQueries);
        Assert.Equal(two.UnfilteredAssignmentQueries - 1, two.TalentAssignmentQueries);
        Assert.Equal(fifty.UnfilteredAssignmentQueries - 1, fifty.TalentAssignmentQueries);
        Assert.Equal(two.UnfilteredTotal + 3, two.Total);
        Assert.Equal(fifty.UnfilteredTotal + 3, fifty.Total);

        var noneTwo = await CountCycleLoadAsync(2, activate: false);
        var noneFifty = await CountCycleLoadAsync(50, activate: false);
        Assert.Equal(noneTwo.Total, noneFifty.Total);
        Assert.Equal(1, noneTwo.SnapshotQueries);
        Assert.Equal(1, noneFifty.SnapshotQueries);
        Assert.Equal(noneTwo.UnfilteredAssignmentQueries, noneTwo.TalentAssignmentQueries);
        Assert.Equal(two.UnfilteredTotal + 1, noneTwo.Total);
        Assert.Equal(fifty.UnfilteredTotal + 1, noneFifty.Total);
    }

    private async Task<(int Total, int UnfilteredTotal, int SnapshotQueries, int TalentAssignmentQueries, int UnfilteredAssignmentQueries)> CountCycleLoadAsync(
        int count,
        bool activate)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var recorder = new ParameterRecordingInterceptor();
        var factory = store.Factory(recorder);
        var workspace = new RecommendationsWorkspaceService(factory);
        var profiles = new JobProfileService(factory);
        var cycles = new EvaluationCycleService(factory);
        var cycleWorkspace = new EvaluationCyclesWorkspaceService(factory);
        SignInHr();

        var deptId = await SeedDepartmentOnAsync(store, "بار");
        var leadership = await SeedCompetencyOnAsync(store, "lead-q" + count + activate, "رهبری");
        var profile = await profiles.CreateJobProfileAsync(SampleProfile("JP-Q" + count + (activate ? "A" : "P"), "نقش", deptId));
        await profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 4, IsCritical = true }
        });
        for (var i = 0; i < count; i++)
        {
            var employee = await SeedEmployeeOnAsync(store, "نفر", i.ToString(), deptId);
            await profiles.AssignEmployeeJobProfileAsync(employee, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
            await SeedReadyAxesOnAsync(store, employee, 80, 80);
        }

        var cycle = await cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CY-Q" + count + (activate ? "A" : "P"),
            Title = "چرخه شمارش",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        if (activate)
            await cycleWorkspace.ActivateAsync(cycle.Id);

        recorder.Clear();
        await workspace.LoadWorkspaceAsync(new RecommendationsWorkspaceFilter { EvaluationCycleId = cycle.Id });
        var total = recorder.CommandTexts.Count;
        var snapshotQueries = recorder.CommandTexts.Count(text =>
            text.Contains("EvaluationCycleSnapshot", StringComparison.OrdinalIgnoreCase)
            || text.Contains("JobProfileVersion", StringComparison.OrdinalIgnoreCase));
        var assignmentQueries = recorder.CommandTexts.Count(IsLiveAssignmentQuery);
        recorder.Clear();
        await workspace.LoadWorkspaceAsync();
        var unfilteredAssignments = recorder.CommandTexts.Count(IsLiveAssignmentQuery);
        return (total, recorder.CommandTexts.Count, snapshotQueries, assignmentQueries, unfilteredAssignments);
    }

    private static bool IsLiveAssignmentQuery(string text)
        => text.Contains("FROM \"EmployeeJobAssignment\"", StringComparison.OrdinalIgnoreCase)
           || text.Contains("FROM [EmployeeJobAssignment]", StringComparison.OrdinalIgnoreCase);

    private async Task<StarSeed> SeedStarAsync()
    {
        var deptId = await SeedDepartmentAsync("استعداد");
        var employeeId = await SeedEmployeeAsync("ستاره", "کلیدی", deptId);
        var leadership = await SeedCompetencyAsync("leadership", "رهبری");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-STAR", "نقش کلیدی", deptId));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = leadership, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.AssignEmployeeJobProfileAsync(employeeId, profile.Id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), true);
        await SeedReadyAxesAsync(employeeId, 90, 90);
        await _talent.RecordCriticalityAsync(new CriticalityAssessmentDraft
        {
            EmployeeId = employeeId,
            RoleCriticalityLevel = 5,
            KnowledgeScarcityLevel = 5,
            ReplacementRiskLevel = 5,
            Notes = "نقش کلیدی"
        });
        var (retentionId, qRetention) = await SeedRetentionAssessmentAsync();
        await SeedAttemptAsync(retentionId, employeeId, new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), 42, (qRetention, 42));
        await SeedCompetencyScoreAsync(employeeId, leadership, 50);
        return new StarSeed(employeeId, profile.Id, leadership, deptId);
    }

    private async Task ChangeLiveRequirementAsync(StarSeed seeded, int requiredLevel, bool isCritical, string title)
    {
        await _profiles.UpdateJobProfileAsync(new JobProfileRecord
        {
            Id = seeded.ProfileId,
            Code = "JP-STAR",
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            Purpose = "هدف",
            DepartmentId = seeded.DepartmentId,
            IsActive = true
        });
        await _profiles.SetCompetencyRequirementsAsync(seeded.ProfileId, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = seeded.CompetencyId, RequiredLevel = requiredLevel, IsCritical = isCritical }
        });
    }

    private async Task CloseOpenAssignmentsAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var open = await db.EmployeeJobAssignments
            .Where(item => item.EmployeeId == employeeId && item.EffectiveTo == null)
            .ToListAsync();
        foreach (var assignment in open)
            assignment.EffectiveTo = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
    }

    private async Task<EvaluationCycleRecord> CreatePlannedCycleAsync(string code, string title)
        => await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });

    private static JobProfileRecord SampleProfile(string code, string title, short? departmentId)
        => new()
        {
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            Purpose = "هدف",
            DepartmentId = departmentId,
            IsActive = true
        };

    private async Task<short> SeedDepartmentAsync(string title) => await SeedDepartmentOnAsync(_store, title);

    private static async Task<short> SeedDepartmentOnAsync(SqlitePersonnelStore store, string title)
    {
        await using var db = store.Open();
        var dept = new Department { Title = $"{title}-{Guid.NewGuid():N}"[..20], IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short? departmentId)
        => await SeedEmployeeOnAsync(_store, firstName, lastName, departmentId);

    private async Task<Guid> SeedEmployeeOnAsync(SqlitePersonnelStore store, string firstName, string lastName, short? departmentId)
    {
        await using var db = store.Open();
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
        var emp = SqlitePersonnelStore.NewEmployee($"440000{seq:D4}", $"snap-{seq}@example.com");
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
                PersonnelCode = $"S-{seq:D5}",
                DepartmentId = departmentId
            });
        }

        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title) => await SeedCompetencyOnAsync(_store, code, title);

    private static async Task<Guid> SeedCompetencyOnAsync(SqlitePersonnelStore store, string code, string title)
    {
        await using var db = store.Open();
        var existing = await db.Competencies.FirstOrDefaultAsync(item => item.Code == code);
        if (existing != null)
            return existing.Id;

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

    private async Task SeedCompetencyScoreAsync(Guid employeeId, Guid competencyId, double score)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var questionId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "fit-" + suffix,
            Title = "fit-" + suffix,
            Category = "تخصصی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = new List<AssessmentDimension>
            {
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = competencyId, Key = "c1", Title = "یک", Weight = 1 }
            },
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = questionId, AssessmentId = assessmentId, Code = "Q1", SortOrder = 1, QuestionType = "slider", Text = "یک", CountsTowardTotal = true, Weight = 1, DimensionKey = "c1" }
            }
        });
        await db.SaveChangesAsync();
        await SeedAttemptAsync(assessmentId, employeeId, new DateTime(2026, 4, 1, 9, 0, 0, DateTimeKind.Utc), score, (questionId, score));
    }

    private async Task<(Guid AssessmentId, Guid QuestionId)> SeedRetentionAssessmentAsync()
    {
        await using var db = _store.Open();
        var existing = await db.Assessments.FirstOrDefaultAsync(item => item.Code == RecommendationUiLabels.RetentionAssessmentCode);
        if (existing != null)
        {
            var questionId = await db.AssessmentQuestions.Where(item => item.AssessmentId == existing.AssessmentId).Select(item => item.QuestionId).FirstAsync();
            return (existing.AssessmentId, questionId);
        }

        var assessmentId = Guid.NewGuid();
        var createdQuestion = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = RecommendationUiLabels.RetentionAssessmentCode,
            Title = "نبض ماندگاری",
            Category = "ماندگاری",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            EvaluationAxis = EvaluationAxes.Criticality,
            CreatedAt = DateTime.UtcNow,
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = createdQuestion, AssessmentId = assessmentId, Code = "R1", SortOrder = 1, QuestionType = "slider", Text = "ماندگاری", CountsTowardTotal = true, Weight = 1 }
            }
        });
        await db.SaveChangesAsync();
        return (assessmentId, createdQuestion);
    }

    private async Task SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        DateTime submittedAt,
        double totalScore,
        params (Guid QuestionId, double Score)[] answers)
        => await SeedAttemptOnAsync(_store, assessmentId, employeeId, submittedAt, totalScore, answers);

    private static async Task SeedAttemptOnAsync(
        SqlitePersonnelStore store,
        Guid assessmentId,
        Guid employeeId,
        DateTime submittedAt,
        double totalScore,
        params (Guid QuestionId, double Score)[] answers)
    {
        await using var db = store.Open();
        var attemptId = Guid.NewGuid();
        var attempt = new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-15),
            SubmittedAt = submittedAt,
            TotalScore = totalScore
        };
        foreach (var (questionId, score) in answers)
        {
            attempt.Answers.Add(new AssessmentAnswer
            {
                AnswerId = Guid.NewGuid(),
                AttemptId = attemptId,
                QuestionId = questionId,
                Score = score
            });
        }

        db.AssessmentAttempts.Add(attempt);
        await db.SaveChangesAsync();
    }

    private async Task SeedReadyAxesAsync(Guid employeeId, double performanceScore, double potentialScore)
        => await SeedReadyAxesOnAsync(_store, employeeId, performanceScore, potentialScore);

    private async Task SeedReadyAxesOnAsync(SqlitePersonnelStore store, Guid employeeId, double performanceScore, double potentialScore)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var performanceId = await SeedAxisAssessmentOnAsync(store, "perf-" + suffix, EvaluationAxes.Performance);
        var potentialId = await SeedAxisAssessmentOnAsync(store, "pot-" + suffix, EvaluationAxes.Potential);
        await SeedAttemptOnAsync(store, performanceId, employeeId, new DateTime(2026, 2, 1, 10, 0, 0, DateTimeKind.Utc), performanceScore);
        await SeedAttemptOnAsync(store, performanceId, employeeId, new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc), performanceScore);
        await SeedAttemptOnAsync(store, potentialId, employeeId, new DateTime(2026, 4, 1, 10, 0, 0, DateTimeKind.Utc), potentialScore);
    }

    private static async Task<Guid> SeedAxisAssessmentOnAsync(SqlitePersonnelStore store, string code, string axis)
    {
        await using var db = store.Open();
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

    private async Task<Guid> SeedHrAccountAsync(string username, Guid employeeId)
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
            DisplayName = username,
            EmployeeId = employeeId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
    }

    private static void SignInCustom(Guid employeeId, params string[] permissions)
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "custom-talent",
            DisplayName = "حساب سفارشی",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(userId, permissions, lastAdminSafety: false);
    }

    private sealed record StarSeed(Guid EmployeeId, Guid ProfileId, Guid CompetencyId, short DepartmentId);

    private sealed class DenyDirectoryAfterTalentCompetencyInterceptor : DbCommandInterceptor
    {
        private readonly SqlitePersonnelStore _store;
        private readonly Guid _userId;
        private bool _nineBoxSeen;
        private bool _talentCompetencySeen;

        public DenyDirectoryAfterTalentCompetencyInterceptor(SqlitePersonnelStore store, Guid userId)
        {
            _store = store;
            _userId = userId;
        }

        public bool Denied { get; private set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            MaybeDeny(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            MaybeDeny(command);
            return ValueTask.FromResult(result);
        }

        private void MaybeDeny(DbCommand command)
        {
            var text = command.CommandText;
            if (text.Contains("EmployeeCriticalityAssessment", StringComparison.OrdinalIgnoreCase))
                _nineBoxSeen = true;
            if (_nineBoxSeen && text.Contains("AssessmentAnswer", StringComparison.OrdinalIgnoreCase))
                _talentCompetencySeen = true;
            if (Denied || !_talentCompetencySeen || !text.Contains("\"AppUser\"", StringComparison.OrdinalIgnoreCase))
                return;

            using var db = _store.Open();
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                Id = Guid.NewGuid(),
                AppUserId = _userId,
                PermissionKey = PermissionKeys.EmployeesRead,
                Effect = PermissionOverrideEffects.Deny,
                UpdatedAt = DateTime.UtcNow
            });
            db.SaveChanges();
            Denied = true;
        }
    }

    private sealed class ParameterRecordingInterceptor : DbCommandInterceptor
    {
        public List<string> CommandTexts { get; } = new();
        public List<RecordedCommand> Commands { get; } = new();

        public void Clear()
        {
            CommandTexts.Clear();
            Commands.Clear();
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        private void Record(DbCommand command)
        {
            CommandTexts.Add(command.CommandText);
            var guids = new List<Guid>();
            foreach (DbParameter parameter in command.Parameters)
            {
                if (TryReadGuid(parameter.Value, out var guid))
                    guids.Add(guid);
            }

            Commands.Add(new RecordedCommand(command.CommandText, guids));
        }

        private static bool TryReadGuid(object? value, out Guid guid)
        {
            switch (value)
            {
                case Guid typed:
                    guid = typed;
                    return true;
                case string text when Guid.TryParse(text, out guid):
                    return true;
                case byte[] bytes when bytes.Length == 16:
                    guid = new Guid(bytes);
                    return true;
                default:
                    guid = Guid.Empty;
                    return false;
            }
        }
    }

    private sealed record RecordedCommand(string Text, IReadOnlyList<Guid> Guids);
}
