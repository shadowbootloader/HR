using System.Reflection;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Three independent talent views and 9-box placement. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class NineBoxTalentServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private NineBoxTalentService _talent = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _talent = new NineBoxTalentService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task GetEmployeeThreeViewsAsync_KeepsPerformancePotentialAndCriticalityStrictlySeparate()
    {
        var empId = await SeedEmployeeAsync("نیما", "کاظمی");
        var performanceId = await SeedAssessmentAsync("perf-sep", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-sep", EvaluationAxes.Potential);
        var generalId = await SeedAssessmentAsync("gen-sep", EvaluationAxes.General);

        await SeedSubmittedAttemptAsync(performanceId, empId, 91, CycleAt(1));
        await SeedSubmittedAttemptAsync(performanceId, empId, 89, CycleAt(2));
        await SeedSubmittedAttemptAsync(potentialId, empId, 42, CycleAt(3));
        await SeedSubmittedAttemptAsync(generalId, empId, 10, CycleAt(4));

        await _talent.RecordCriticalityAsync(new CriticalityAssessmentDraft
        {
            EmployeeId = empId,
            RoleCriticalityLevel = 5,
            KnowledgeScarcityLevel = 5,
            ReplacementRiskLevel = 5,
            Notes = "نقش کلیدی"
        });

        var views = await _talent.GetEmployeeThreeViewsAsync(empId);

        Assert.Equal(empId, views.EmployeeId);
        Assert.Equal(90, views.PerformanceView.Score);
        Assert.Equal(2, views.PerformanceView.ValidCycleCount);
        Assert.Equal(TalentBand.High, views.PerformanceView.Band);
        Assert.Equal(42, views.PotentialView.Score);
        Assert.Equal(TalentBand.Low, views.PotentialView.Band);
        Assert.Equal(100m, views.CriticalityView.SummaryScore);
        Assert.True(views.CriticalityView.HasEvidence);

        Assert.NotEqual(views.PerformanceView.Score, views.PotentialView.Score);
        Assert.NotEqual(views.PerformanceView.Score, (double)views.CriticalityView.SummaryScore!.Value);
        Assert.NotEqual(views.PotentialView.Score, (double)views.CriticalityView.SummaryScore!.Value);

        var names = typeof(EmployeeThreeViewsResult)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(item => item.Name)
            .ToArray();
        Assert.Contains(nameof(EmployeeThreeViewsResult.PerformanceView), names);
        Assert.Contains(nameof(EmployeeThreeViewsResult.PotentialView), names);
        Assert.Contains(nameof(EmployeeThreeViewsResult.CriticalityView), names);
        Assert.DoesNotContain(names, name => name.Contains("Composite", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, name => name.Contains("Overall", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, name => name.Contains("Blended", StringComparison.OrdinalIgnoreCase));
        Assert.Null(typeof(EmployeeThreeViewsResult).GetProperty("Score"));
        Assert.Null(typeof(EmployeeThreeViewsResult).GetProperty("CompositeScore"));
    }

    [Fact]
    public async Task EvaluateNineBoxAsync_RequiresTwoPerformanceCycles()
    {
        var empId = await SeedEmployeeAsync("سارا", "محمدی");
        var performanceId = await SeedAssessmentAsync("perf-one", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-one", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, empId, 85, CycleAt(1));
        await SeedSubmittedAttemptAsync(potentialId, empId, 85, CycleAt(2));

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.InsufficientData, placement.PlacementStatus);
        Assert.Null(placement.BoxNumber);
        Assert.Contains(NineBoxTalentService.InsufficientPerformanceReason, placement.InsufficientReason);
        Assert.Equal(1, placement.PerformanceView.ValidCycleCount);
        Assert.False(placement.AutomaticPromotion);
        Assert.False(placement.AutomaticTermination);
    }

    [Fact]
    public async Task EvaluateNineBoxAsync_MissingPotentialEvidence_IsInsufficientData()
    {
        var empId = await SeedEmployeeAsync("رضا", "نوری");
        var performanceId = await SeedAssessmentAsync("perf-two", EvaluationAxes.Performance);
        await SeedSubmittedAttemptAsync(performanceId, empId, 70, CycleAt(1));
        await SeedSubmittedAttemptAsync(performanceId, empId, 72, CycleAt(2));

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.InsufficientData, placement.PlacementStatus);
        Assert.Null(placement.BoxNumber);
        Assert.Contains(NineBoxTalentService.InsufficientPotentialReason, placement.InsufficientReason);
        Assert.Equal(2, placement.PerformanceView.ValidCycleCount);
        Assert.Null(placement.PotentialView.Score);
    }

    [Theory]
    [InlineData(59.99, TalentBand.Low)]
    [InlineData(60.0, TalentBand.Medium)]
    [InlineData(79.99, TalentBand.Medium)]
    [InlineData(80.0, TalentBand.High)]
    public async Task EvaluateNineBoxAsync_PerformanceBoundaries(double score, TalentBand expected)
    {
        var empId = await SeedEmployeeAsync("مرز", "عملکرد");
        await SeedReadyAxesAsync(empId, performanceScore: score, potentialScore: 70);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(expected, placement.PerformanceBand);
        Assert.Equal(score, placement.PerformanceScore);
        Assert.Equal(TalentBand.Medium, placement.PotentialBand);
    }

    [Theory]
    [InlineData(59.99, TalentBand.Low)]
    [InlineData(60.0, TalentBand.Medium)]
    [InlineData(79.99, TalentBand.Medium)]
    [InlineData(80.0, TalentBand.High)]
    public async Task EvaluateNineBoxAsync_PotentialBoundaries(double score, TalentBand expected)
    {
        var empId = await SeedEmployeeAsync("مرز", "استعداد");
        await SeedReadyAxesAsync(empId, performanceScore: 70, potentialScore: score);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(expected, placement.PotentialBand);
        Assert.Equal(score, placement.PotentialScore);
        Assert.Equal(TalentBand.Medium, placement.PerformanceBand);
    }

    [Theory]
    [InlineData(40, 40, 1, "Underperformer", "نیازمند بهبود فوری")]
    [InlineData(70, 40, 2, "Effective Contributor", "عملکرد مؤثر")]
    [InlineData(90, 40, 3, "Trusted Professional", "متخصص قابل اتکا")]
    [InlineData(40, 70, 4, "Inconsistent Player", "عملکرد ناپایدار")]
    [InlineData(70, 70, 5, "Core Player", "بازیکن اصلی")]
    [InlineData(90, 70, 6, "High Performer", "عملکرد بالا")]
    [InlineData(40, 90, 7, "Rough Diamond", "استعداد خام")]
    [InlineData(70, 90, 8, "High Potential", "استعداد بالا")]
    [InlineData(90, 90, 9, "Star", "ستاره")]
    public async Task EvaluateNineBoxAsync_MapsBoxesOneThroughNine_WithBilingualLabelsAndGovernance(
        double performance,
        double potential,
        int box,
        string labelEn,
        string labelFa)
    {
        var empId = await SeedEmployeeAsync("جعبه", box.ToString());
        await SeedReadyAxesAsync(empId, performance, potential);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(box, placement.BoxNumber);
        Assert.Equal(labelEn, placement.BoxLabelEn);
        Assert.Equal(labelFa, placement.BoxLabelFa);
        Assert.False(string.IsNullOrWhiteSpace(placement.DevelopmentGuidanceEn));
        Assert.False(string.IsNullOrWhiteSpace(placement.DevelopmentGuidanceFa));
        Assert.False(placement.AutomaticPromotion);
        Assert.False(placement.AutomaticTermination);
        Assert.Contains("Box 9 is not automatic promotion", placement.GovernanceDisclaimerEn, StringComparison.Ordinal);
        Assert.Contains("Box 1 is not automatic termination", placement.GovernanceDisclaimerEn, StringComparison.Ordinal);
        Assert.Contains("خانه ۹", placement.GovernanceDisclaimerFa, StringComparison.Ordinal);
        Assert.Contains("خانه ۱", placement.GovernanceDisclaimerFa, StringComparison.Ordinal);
        Assert.Contains("human reviewer", placement.GovernanceDisclaimerEn, StringComparison.OrdinalIgnoreCase);

        if (box == 9)
        {
            Assert.Contains("not automatic promotion", placement.DevelopmentGuidanceEn, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ارتقای خودکار نیست", placement.DevelopmentGuidanceFa, StringComparison.Ordinal);
        }

        if (box == 1)
        {
            Assert.Contains("automatic termination", placement.DevelopmentGuidanceEn, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("خاتمه همکاری خودکار نیست", placement.DevelopmentGuidanceFa, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task EvaluateNineBoxAsync_LastPerformanceAttemptInCycle_FeedsTheScore()
    {
        // WP-L01 is expected to rewrite these tests deliberately.
        var empId = await SeedEmployeeAsync("آخر", "چرخه");
        var cycleA = await SeedEvaluationCycleAsync("CYC-LAST-A", "دوره آخر الف");
        var cycleB = await SeedEvaluationCycleAsync("CYC-LAST-B", "دوره آخر ب");
        var performanceId = await SeedAssessmentAsync("perf-last", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-last", EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, empId, 20, CycleAt(1), cycleA);
        await SeedSubmittedAttemptAsync(performanceId, empId, 80, CycleAt(2), cycleA);
        await SeedSubmittedAttemptAsync(performanceId, empId, 95, CycleAt(3), cycleA);
        await SeedSubmittedAttemptAsync(performanceId, empId, 85, CycleAt(4), cycleB);
        await SeedSubmittedAttemptAsync(potentialId, empId, 90, CycleAt(5), cycleB);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(90, placement.PerformanceScore);
        Assert.Equal(2, placement.PerformanceView.ValidCycleCount);
        Assert.Equal(4, placement.PerformanceView.ValidAttemptCount);
        Assert.NotEqual(70, placement.PerformanceScore);
        Assert.NotEqual(52.5, placement.PerformanceScore);
        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
    }

    [Fact]
    public async Task EvaluateNineBoxAsync_EqualSubmittedAt_KeepsHigherAttemptId()
    {
        // WP-L01 is expected to rewrite these tests deliberately.
        var empId = await SeedEmployeeAsync("گره", "شناسه");
        var cycleA = await SeedEvaluationCycleAsync("CYC-TIE-A", "دوره گره الف");
        var cycleB = await SeedEvaluationCycleAsync("CYC-TIE-B", "دوره گره ب");
        var performanceId = await SeedAssessmentAsync("perf-tie", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-tie", EvaluationAxes.Potential);
        var submittedAt = CycleAt(1);
        var lowerId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var higherId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        Assert.True(lowerId.CompareTo(higherId) < 0);
        await SeedSubmittedAttemptAsync(performanceId, empId, 20, submittedAt, cycleA, lowerId);
        await SeedSubmittedAttemptAsync(performanceId, empId, 90, submittedAt, cycleA, higherId);
        await SeedSubmittedAttemptAsync(performanceId, empId, 80, CycleAt(2), cycleB);
        await SeedSubmittedAttemptAsync(potentialId, empId, 90, CycleAt(3), cycleB);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(85, placement.PerformanceScore);
        Assert.Equal(2, placement.PerformanceView.ValidCycleCount);
        Assert.NotEqual(50, placement.PerformanceScore);
        Assert.NotEqual(63.33, placement.PerformanceScore);
        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
    }

    [Fact]
    public async Task EvaluateNineBoxAsync_UsesCompetencyLinkedScoresAsPotentialEvidence()
    {
        var empId = await SeedEmployeeAsync("شایسته", "پیوند");
        var performanceId = await SeedAssessmentAsync("perf-comp", EvaluationAxes.Performance);
        await SeedSubmittedAttemptAsync(performanceId, empId, 81, CycleAt(1));
        await SeedSubmittedAttemptAsync(performanceId, empId, 83, CycleAt(2));

        var competencyId = await SeedCompetencyAsync("learning-agility", "چابکی یادگیری");
        var generalId = await SeedAssessmentAsync("gen-comp", EvaluationAxes.General, competencyId, "learn");
        var attemptId = await SeedSubmittedAttemptAsync(generalId, empId, 50, CycleAt(3));
        await SeedDimensionScoreAsync(attemptId, competencyId, "learn", 88);

        var placement = await _talent.EvaluateNineBoxAsync(empId);

        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(1, placement.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(0, placement.PotentialView.SubmittedAssessmentCount);
        Assert.Equal(88, placement.PotentialScore);
        Assert.Equal(TalentBand.High, placement.PotentialBand);
        Assert.Equal(TalentBand.High, placement.PerformanceBand);
        Assert.Equal(9, placement.BoxNumber);
        Assert.NotEqual(50, placement.PotentialScore);
    }

    [Fact]
    public async Task GetOrganizationNineBoxAsync_ReturnsOrganizationWideAndDepartmentFilteredRows()
    {
        var deptA = await SeedDepartmentAsync("الف");
        var deptB = await SeedDepartmentAsync("ب");
        var empA = await SeedEmployeeAsync("آوا", "الف", deptA);
        var empB = await SeedEmployeeAsync("بابک", "ب", deptB);
        var empC = await SeedEmployeeAsync("سیما", "ناکافی", deptA);

        await SeedReadyAxesAsync(empA, 90, 90);
        await SeedReadyAxesAsync(empB, 40, 40);
        var performanceId = await SeedAssessmentAsync("perf-org", EvaluationAxes.Performance);
        await SeedSubmittedAttemptAsync(performanceId, empC, 70, CycleAt(1));

        var all = await _talent.GetOrganizationNineBoxAsync();
        Assert.Equal(3, all.EmployeeCount);
        Assert.Equal(2, all.PlacedCount);
        Assert.Equal(1, all.InsufficientDataCount);
        Assert.Equal(1, all.BoxCounts[9]);
        Assert.Equal(1, all.BoxCounts[1]);
        Assert.Contains(all.Placements, item => item.EmployeeId == empA && item.BoxNumber == 9);
        Assert.Contains(all.Placements, item => item.EmployeeId == empB && item.BoxNumber == 1);
        Assert.Contains(all.Placements, item => item.EmployeeId == empC && item.PlacementStatus == PlacementStatus.InsufficientData);
        Assert.Contains("Box 9 is not automatic promotion", all.GovernanceDisclaimerEn, StringComparison.Ordinal);

        var filtered = await _talent.GetOrganizationNineBoxAsync(deptA);
        Assert.Equal(deptA, filtered.DepartmentId);
        Assert.Equal(2, filtered.EmployeeCount);
        Assert.DoesNotContain(filtered.Placements, item => item.EmployeeId == empB);
        Assert.Contains(filtered.Placements, item => item.EmployeeId == empA && item.BoxNumber == 9);
        Assert.Contains(filtered.Placements, item => item.EmployeeId == empC && item.PlacementStatus == PlacementStatus.InsufficientData);
    }

    [Fact]
    public async Task RecordCriticalityAsync_ValidatesRangeComputesSummaryAndReturnsLatest()
    {
        var empId = await SeedEmployeeAsync("کیان", "بحران");
        var deletedId = await SeedEmployeeAsync("حذف", "شده", isDeleted: true);

        var low = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _talent.RecordCriticalityAsync(Draft(empId, 0, 3, 3)));
        Assert.Equal(NineBoxTalentService.InvalidLevelMessage, low.Message);

        var high = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _talent.RecordCriticalityAsync(Draft(empId, 3, 6, 3)));
        Assert.Equal(NineBoxTalentService.InvalidLevelMessage, high.Message);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _talent.RecordCriticalityAsync(Draft(deletedId, 3, 3, 3)));

        Assert.Equal(20.00m, NineBoxTalentService.ComputeSummaryScore(1, 1, 1));
        Assert.Equal(60.00m, NineBoxTalentService.ComputeSummaryScore(3, 3, 3));
        Assert.Equal(100.00m, NineBoxTalentService.ComputeSummaryScore(5, 5, 5));
        Assert.Equal(60.00m, NineBoxTalentService.ComputeSummaryScore(1, 3, 5));

        var first = await _talent.RecordCriticalityAsync(Draft(empId, 1, 1, 1, "اول"));
        Assert.Equal(20.00m, first.SummaryScore);
        Assert.Equal("اول", first.Notes);
        Assert.False(string.IsNullOrWhiteSpace(first.AssessedBy));
        Assert.Equal(DateTimeKind.Utc, first.AssessedAt.Kind);

        await Task.Delay(15);
        var second = await _talent.RecordCriticalityAsync(Draft(empId, 5, 4, 3, "دوم"));
        Assert.Equal(NineBoxTalentService.ComputeSummaryScore(5, 4, 3), second.SummaryScore);

        var latest = await _talent.GetLatestCriticalityAsync(empId);
        Assert.NotNull(latest);
        Assert.Equal(second.Id, latest!.Id);
        Assert.Equal(5, latest.RoleCriticalityLevel);
        Assert.Equal(4, latest.KnowledgeScarcityLevel);
        Assert.Equal(3, latest.ReplacementRiskLevel);
        Assert.Equal(second.SummaryScore, latest.SummaryScore);

        var views = await _talent.GetEmployeeThreeViewsAsync(empId);
        Assert.Equal(second.SummaryScore, views.CriticalityView.SummaryScore);
        Assert.Null(views.PerformanceView.Score);
        Assert.Null(views.PotentialView.Score);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task AllPublicMethods_RequirePeopleManagement(string? role)
    {
        var empId = await SeedEmployeeAsync("محرمانه", "دسترسی");
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var expected = role == null ? SignInRequired : PeopleDenied;

        var record = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _talent.RecordCriticalityAsync(Draft(empId, 3, 3, 3)));
        Assert.Equal(expected, record.Message);

        var latest = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _talent.GetLatestCriticalityAsync(empId));
        Assert.Equal(expected, latest.Message);

        var views = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _talent.GetEmployeeThreeViewsAsync(empId));
        Assert.Equal(expected, views.Message);

        var nine = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _talent.EvaluateNineBoxAsync(empId));
        Assert.Equal(expected, nine.Message);

        var org = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _talent.GetOrganizationNineBoxAsync());
        Assert.Equal(expected, org.Message);

        await using var fresh = _store.Open();
        Assert.Equal(0, await fresh.EmployeeCriticalityAssessments.CountAsync());
    }

    [Fact]
    public void Constructor_RejectsNullFactory()
        => Assert.Throws<ArgumentNullException>(() => new NineBoxTalentService(null!));

    [Fact]
    public void DbScript_ContainsIdempotentEvaluationAxisAndCriticalitySchema()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        Assert.Contains("IF COL_LENGTH(N'dbo.Assessment', N'EvaluationAxis') IS NULL", script, StringComparison.Ordinal);
        Assert.Contains("DF_Assessment_EvaluationAxis", script, StringComparison.Ordinal);
        Assert.Contains("DEFAULT (N'General')", script, StringComparison.Ordinal);
        Assert.Contains("CK_Assessment_EvaluationAxis", script, StringComparison.Ordinal);
        Assert.Contains("IF OBJECT_ID(N'dbo.EmployeeCriticalityAssessment', N'U') IS NULL", script, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE [dbo].[EmployeeCriticalityAssessment]", script, StringComparison.Ordinal);
        Assert.Contains("CK_EmployeeCriticalityAssessment_RoleCriticalityLevel", script, StringComparison.Ordinal);
        Assert.Contains("CK_EmployeeCriticalityAssessment_SummaryScore", script, StringComparison.Ordinal);
        Assert.Contains("FK_EmployeeCriticalityAssessment_Employee_EmployeeId", script, StringComparison.Ordinal);
        Assert.Contains("IX_EmployeeCriticalityAssessment_EmployeeId", script, StringComparison.Ordinal);

        var axisGuard = script.IndexOf("IF COL_LENGTH(N'dbo.Assessment', N'EvaluationAxis') IS NULL", StringComparison.Ordinal);
        var axisAdd = script.IndexOf("ADD [EvaluationAxis]", StringComparison.Ordinal);
        Assert.True(axisGuard >= 0 && axisAdd > axisGuard);

        var tableGuard = script.IndexOf("IF OBJECT_ID(N'dbo.EmployeeCriticalityAssessment', N'U') IS NULL", StringComparison.Ordinal);
        var tableCreate = script.IndexOf("CREATE TABLE [dbo].[EmployeeCriticalityAssessment]", StringComparison.Ordinal);
        Assert.True(tableGuard >= 0 && tableCreate > tableGuard);

        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        foreach (var batch in SqlFixtureSafety.SplitSqlBatches(script))
        {
            if (SqlFixtureSafety.ShouldSkipSchemaBatch(batch))
                continue;
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, owned, SqlFixtureSafety.LegacyDatabasePrefix);
        }
    }

    [Fact]
    public async Task NewAssessment_DefaultsEvaluationAxisToGeneral()
    {
        await using var db = _store.Open();
        var assessment = new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = "axis-default",
            Title = "پیش‌فرض محور",
            Category = "عمومی",
            ScoringMode = "weightedSum",
            CreatedAt = DateTime.UtcNow
        };
        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();

        await using var fresh = _store.Open();
        var stored = await fresh.Assessments.SingleAsync(item => item.Code == "axis-default");
        Assert.Equal(EvaluationAxes.General, stored.EvaluationAxis);
    }

    private async Task SeedReadyAxesAsync(Guid employeeId, double performanceScore, double potentialScore)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var performanceId = await SeedAssessmentAsync("perf-" + suffix, EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-" + suffix, EvaluationAxes.Potential);
        await SeedSubmittedAttemptAsync(performanceId, employeeId, performanceScore, CycleAt(1));
        await SeedSubmittedAttemptAsync(performanceId, employeeId, performanceScore, CycleAt(2));
        await SeedSubmittedAttemptAsync(potentialId, employeeId, potentialScore, CycleAt(3));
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

    private async Task<Guid> SeedEmployeeAsync(
        string firstName,
        string lastName,
        short? departmentId = null,
        bool isDeleted = false)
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
        var emp = SqlitePersonnelStore.NewEmployee($"310000{seq:D4}", $"ninebox-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        emp.IsDeleted = isDeleted;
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
                PersonnelCode = $"N-{seq:D5}",
                DepartmentId = departmentId
            });
        }

        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync(
        string code,
        string axis,
        Guid? competencyId = null,
        string? dimensionKey = null)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var assessment = new Assessment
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
        };

        if (competencyId.HasValue && !string.IsNullOrWhiteSpace(dimensionKey))
        {
            assessment.Dimensions.Add(new AssessmentDimension
            {
                DimensionId = Guid.NewGuid(),
                AssessmentId = assessmentId,
                CompetencyId = competencyId,
                Key = dimensionKey,
                Title = dimensionKey,
                Weight = 1
            });
        }

        db.Assessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task<Guid> SeedSubmittedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        double totalScore,
        DateTime submittedAt,
        Guid? cycleId = null,
        Guid? attemptId = null)
    {
        await using var db = _store.Open();
        var id = attemptId ?? Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = id,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = totalScore,
            EvaluationCycleId = cycleId,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
        return id;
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
            CreatedBy = "ninebox-test"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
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

    private static CriticalityAssessmentDraft Draft(
        Guid employeeId,
        int role,
        int scarcity,
        int risk,
        string? notes = null) => new()
    {
        EmployeeId = employeeId,
        RoleCriticalityLevel = role,
        KnowledgeScarcityLevel = scarcity,
        ReplacementRiskLevel = risk,
        Notes = notes
    };

    private static DateTime CycleAt(int month)
        => new(2026, month, 1, 10, 0, 0, DateTimeKind.Utc);

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "ninebox-" + role,
            DisplayName = "نه خانه",
            Roles = new[] { role }
        });
    }
}
