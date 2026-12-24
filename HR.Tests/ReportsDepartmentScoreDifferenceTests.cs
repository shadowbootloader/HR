using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-M08: advisory department difference of manager-assessment averages, with a minimum group size.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ReportsDepartmentScoreDifferenceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private ReportsAnalyticsWorkspaceService _reports = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        _reports = new ReportsAnalyticsWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Compare_ExactlyTwenty_WarnsInBothDirections()
    {
        var highFirst = CompareTwoDepartments(80, 60, 8, 8);
        var lowFirst = CompareTwoDepartments(60, 80, 8, 8);

        var highWarning = Assert.Single(highFirst.Warnings, item => item.DepartmentAverage == 80);
        Assert.Equal(60, highWarning.OthersAverage);
        Assert.Equal(20, highWarning.Difference);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, highWarning.Line);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreAverageLabel, highWarning.Line);

        var lowWarning = Assert.Single(lowFirst.Warnings, item => item.DepartmentAverage == 60);
        Assert.Equal(80, lowWarning.OthersAverage);
        Assert.Equal(20, lowWarning.Difference);
        Assert.Empty(highFirst.InsufficientNotice);
        Assert.Empty(highFirst.NeutralNotice);
    }

    [Fact]
    public void Compare_JustUnderTwenty_DoesNotWarnInEitherDirection()
    {
        var highFirst = CompareTwoDepartments(80, 60.01, 8, 8);
        var lowFirst = CompareTwoDepartments(60.01, 80, 8, 8);

        Assert.Empty(highFirst.Warnings);
        Assert.Empty(lowFirst.Warnings);
        Assert.Equal(ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral, highFirst.NeutralNotice);
        Assert.Equal(ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral, lowFirst.NeutralNotice);
        Assert.DoesNotContain("سوگیری", highFirst.NeutralNotice);
        Assert.DoesNotContain("bias", highFirst.NeutralNotice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Compare_UsesDisplayedAverages_SoShownTwentyAlwaysWarns()
    {
        var departments = TwoDepartments();
        var people = People(departments[0].DepartmentId, 8, 80.004)
            .Concat(People(departments[1].DepartmentId, 8, 60.004))
            .ToList();

        var result = DepartmentManagerScoreDifferenceRules.Compare(departments, people);

        Assert.Equal(2, result.Warnings.Count);
        Assert.All(result.Warnings, item => Assert.Equal(20, item.Difference));
        Assert.Contains(result.Warnings, item => item.DepartmentAverageLabel == "۸۰" && item.OthersAverageLabel == "۶۰");
        Assert.Contains(result.Warnings, item => item.DepartmentAverageLabel == "۶۰" && item.OthersAverageLabel == "۸۰");
    }

    [Fact]
    public void Compare_EightAndEight_Warns()
    {
        var result = CompareTwoDepartments(90, 50, 8, 8);
        Assert.Equal(2, result.Warnings.Count);
        Assert.All(result.Warnings, item => Assert.Equal(8, item.DepartmentCount));
        Assert.All(result.Warnings, item => Assert.Equal(8, item.OthersCount));
    }

    [Theory]
    [InlineData(7, 8)]
    [InlineData(8, 7)]
    public void Compare_SevenOnEitherSide_NoWarningAndNoAverages(int firstCount, int secondCount)
    {
        var result = CompareTwoDepartments(90, 50, firstCount, secondCount);

        Assert.Empty(result.Warnings);
        Assert.StartsWith(ReportsAnalyticsUiLabels.ManagerScoreCompareInsufficientPrefix, result.InsufficientNotice);
        Assert.DoesNotContain("۹۰", result.InsufficientNotice);
        Assert.DoesNotContain("۵۰", result.InsufficientNotice);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ToPersianDigits(firstCount), result.InsufficientNotice);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ToPersianDigits(secondCount), result.InsufficientNotice);
        Assert.Empty(result.NeutralNotice);
    }

    [Fact]
    public void Compare_PeopleWithoutDepartment_CountOnlyOnTheOtherSide()
    {
        var departments = TwoDepartments();
        var people = People(departments[0].DepartmentId, 8, 90)
            .Concat(People(departments[1].DepartmentId, 7, 50))
            .Concat(People(null, 1, 50))
            .ToList();

        var result = DepartmentManagerScoreDifferenceRules.Compare(departments, people);

        var warning = Assert.Single(result.Warnings, item => item.DepartmentId == departments[0].DepartmentId);
        Assert.Equal(8, warning.OthersCount);
        Assert.Contains(departments[1].DepartmentName, result.InsufficientNotice);
        Assert.DoesNotContain("بدون دپارتمان", result.InsufficientNotice);
    }

    [Fact]
    public async Task SelectedCycle_ManagerDifferenceOfTwenty_WarnsAndKeepsExistingFigures()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50, selfScoreA: 10, selfScoreB: 10);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Equal(ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers, snapshot.ManagerScoreCompareNotice);
        Assert.Equal(2, snapshot.ManagerScoreWarnings.Count);
        Assert.Contains(snapshot.ManagerScoreWarnings, item => item.DepartmentAverage == 90 && item.OthersAverage == 50 && item.Difference == 40);
        Assert.Contains(snapshot.ManagerScoreWarnings, item => item.DepartmentAverage == 50 && item.OthersAverage == 90 && item.Difference == 40);
        Assert.All(snapshot.ManagerScoreWarnings, item => Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, item.Line));
        Assert.Equal(16, snapshot.Headcount);
        Assert.Equal(16, snapshot.EvaluatedCount);
        Assert.Equal(10, snapshot.AverageCompetencyScore);
        Assert.All(snapshot.Coverage, item => Assert.Equal(10, item.AverageScore));
        Assert.NotEqual(90, snapshot.Coverage.Single(item => item.DepartmentId == seeded.DepartmentA).AverageScore);
        Assert.Equal("۱۰", snapshot.Kpis.Single(item => item.Title == "میانگین نمره شایستگی").ValueLabel);

        var csv = _reports.BuildCsv(snapshot);
        var text = _reports.BuildTextSummary(snapshot);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers, csv);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, csv);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreAverageLabel, csv);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers, text);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, text);
        Assert.Contains("پوشش,دپارتمان,سرشمار,ارزیابی‌شده,پوشش,میانگین,پروژه فعال,پیشرفت پروژه", csv);
        Assert.Equal(snapshot.TextSummary, text);
    }

    [Fact]
    public async Task SelectedCycle_DifferenceJustUnderTwenty_DoesNotWarn()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 80, managerScoreB: 60.01);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Empty(snapshot.ManagerScoreWarnings);
        Assert.Equal(ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral, snapshot.ManagerScoreNeutralNotice);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, snapshot.TextSummary);
        Assert.DoesNotContain("سوگیری", snapshot.TextSummary);
    }

    [Theory]
    [InlineData(7, 8)]
    [InlineData(8, 7)]
    public async Task SelectedCycle_SevenOnEitherSide_ShowsInsufficientWithoutAverages(int countA, int countB)
    {
        var seeded = await SeedTwoDepartmentsAsync(countA, countB, managerScoreA: 90, managerScoreB: 50);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Empty(snapshot.ManagerScoreWarnings);
        Assert.StartsWith(ReportsAnalyticsUiLabels.ManagerScoreCompareInsufficientPrefix, snapshot.ManagerScoreInsufficientNotice);
        Assert.DoesNotContain("۹۰", snapshot.ManagerScoreInsufficientNotice);
        Assert.DoesNotContain("۵۰", snapshot.ManagerScoreInsufficientNotice);
        Assert.Contains(snapshot.ManagerScoreInsufficientNotice, snapshot.TextSummary);
        Assert.Contains(snapshot.ManagerScoreInsufficientNotice, _reports.BuildCsv(snapshot));
    }

    [Theory]
    [InlineData(EvaluationTypes.Self)]
    [InlineData(EvaluationTypes.Peer)]
    [InlineData(EvaluationTypes.ThreeSixty)]
    [InlineData(EvaluationTypes.TechnicalExam)]
    public async Task OtherAssessorTypes_DoNotChangeTheWarning(string evaluationType)
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50);
        await AddAttemptsForDepartmentAsync(seeded, seeded.DepartmentA, evaluationType, 10, laterThanManagers: true);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Contains(snapshot.ManagerScoreWarnings, item => item.DepartmentAverage == 90 && item.OthersAverage == 50);
        Assert.DoesNotContain(snapshot.ManagerScoreWarnings, item => item.DepartmentAverage == 10);
    }

    [Fact]
    public async Task LaterSelfAttempt_DoesNotHideEarlierManagerScore()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50);
        await AddAttemptsForDepartmentAsync(seeded, seeded.DepartmentA, EvaluationTypes.Self, 10, laterThanManagers: true);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Contains(snapshot.ManagerScoreWarnings, item => item.DepartmentId == seeded.DepartmentA && item.DepartmentAverage == 90);
    }

    [Fact]
    public async Task ManagerAttemptsInAnotherCycle_DoNotCount()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50);
        var otherCycle = await SeedCycleAsync("دیگر");
        await AddAttemptsForDepartmentAsync(
            seeded,
            seeded.DepartmentA,
            EvaluationTypes.Manager,
            10,
            laterThanManagers: true,
            cycleId: otherCycle);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Contains(snapshot.ManagerScoreWarnings, item => item.DepartmentId == seeded.DepartmentA && item.DepartmentAverage == 90);
        Assert.DoesNotContain(snapshot.ManagerScoreWarnings, item => item.DepartmentAverage == 10);
    }

    [Fact]
    public async Task NonResponses_DoNotCount()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50);
        await AddNonResponseManagersAsync(seeded, seeded.DepartmentA);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Contains(snapshot.ManagerScoreWarnings, item => item.DepartmentId == seeded.DepartmentA && item.DepartmentCount == 8 && item.DepartmentAverage == 90);
    }

    [Fact]
    public async Task OnePersonWithManyCompetencies_CountsOnce()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50, secondCompetency: true);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.All(snapshot.ManagerScoreWarnings, item => Assert.Equal(8, item.DepartmentCount));
        Assert.Contains(snapshot.ManagerScoreWarnings, item => item.DepartmentAverage == 90);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LatestManagerAttempt_IsUsed_RegardlessOfInsertOrder(bool olderFirst)
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 40, managerScoreB: 50, skipDepartmentAManagers: true);
        await AddLatestManagerAttemptsAsync(seeded, seeded.DepartmentA, olderScore: 40, newerScore: 90, olderFirst);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Contains(snapshot.ManagerScoreWarnings, item => item.DepartmentId == seeded.DepartmentA && item.DepartmentAverage == 90);
        Assert.DoesNotContain(snapshot.ManagerScoreWarnings, item => item.DepartmentAverage == 40);
    }

    [Fact]
    public async Task OneDepartmentInScope_ShowsNothingFromTheComparison()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 0, managerScoreA: 90, managerScoreB: 50);

        var snapshot = await LoadCycleAsync(seeded);

        AssertNoComparison(snapshot);
    }

    [Fact]
    public async Task ActiveDepartmentFilter_ShowsNothingFromTheComparison()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50);

        var snapshot = await _reports.LoadSnapshotAsync(new ReportsAnalyticsFilter
        {
            EvaluationCycleId = seeded.CycleId,
            DepartmentId = seeded.DepartmentA
        });

        Assert.Equal(seeded.DepartmentA, snapshot.SelectedDepartmentId);
        AssertNoComparison(snapshot);
    }

    [Fact]
    public async Task NoSelectedCycle_AsksToSelectACycleAndDoesNotCompare()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50);

        var snapshot = await _reports.LoadSnapshotAsync();

        Assert.Null(snapshot.SelectedCycleId);
        Assert.Equal(ReportsAnalyticsUiLabels.ManagerScoreCompareSelectCycle, snapshot.ManagerScoreCompareNotice);
        Assert.Empty(snapshot.ManagerScoreWarnings);
        Assert.Empty(snapshot.ManagerScoreInsufficientNotice);
        Assert.Empty(snapshot.ManagerScoreNeutralNotice);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareSelectCycle, snapshot.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, snapshot.TextSummary);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareSelectCycle, _reports.BuildCsv(snapshot));
        Assert.Equal(seeded.CycleId, snapshot.Cycles.First(item => item.Id == seeded.CycleId).Id);
    }

    [Fact]
    public async Task EmployeesLeftOut_ShowsNothingFromTheComparison()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 90, managerScoreB: 50);
        SignInCustom(seeded.EmployeeIdsA[0], PermissionKeys.ReportsRead, PermissionKeys.CareerDevelopmentWrite, PermissionKeys.ReportsExport);

        var snapshot = await LoadCycleAsync(seeded);

        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        AssertNoComparison(snapshot);
        Assert.DoesNotContain("۹۰", snapshot.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, _reports.BuildCsv(snapshot));
    }

    [Fact]
    public async Task UnassignedPeople_CountOnTheOtherSideOnly()
    {
        var seeded = await SeedTwoDepartmentsAsync(8, 7, managerScoreA: 90, managerScoreB: 50);
        await SeedUnassignedManagerAsync(seeded, 50);

        var snapshot = await LoadCycleAsync(seeded);

        var warning = Assert.Single(snapshot.ManagerScoreWarnings);
        Assert.Equal(seeded.DepartmentA, warning.DepartmentId);
        Assert.Equal(8, warning.OthersCount);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareInsufficientPrefix, snapshot.ManagerScoreInsufficientNotice);
    }

    [Fact]
    public async Task CsvAndText_StayUnchangedWhenComparisonIsHidden_ApartFromListedLines()
    {
        var oneDepartment = await SeedTwoDepartmentsAsync(8, 0, managerScoreA: 90, managerScoreB: 50);
        var hidden = await LoadCycleAsync(oneDepartment);
        AssertNoComparison(hidden);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers, hidden.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareSelectCycle, hidden.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareInsufficientPrefix, hidden.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral, hidden.TextSummary);
        var hiddenCsv = _reports.BuildCsv(hidden);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers, hiddenCsv);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareSelectCycle, hiddenCsv);

        await ResetStoreAsync();
        var twoDepartments = await SeedTwoDepartmentsAsync(8, 8, managerScoreA: 80, managerScoreB: 70);
        var compared = await LoadCycleAsync(twoDepartments);
        Assert.Empty(compared.ManagerScoreWarnings);
        Assert.Equal(ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers, compared.ManagerScoreCompareNotice);
        Assert.Equal(ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral, compared.ManagerScoreNeutralNotice);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers, compared.TextSummary);
        Assert.Contains(ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral, compared.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, compared.TextSummary);
    }

    [Fact]
    public void NamedConstants_StayInNonWpfCode()
    {
        Assert.Equal(20, DepartmentManagerScoreDifferenceRules.MinimumDisplayedDifference);
        Assert.Equal(8, DepartmentManagerScoreDifferenceRules.MinimumGroupSize);
        var root = FindRepoRoot();
        var rules = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "DepartmentManagerScoreDifference.cs"));
        var page = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ReportsAnalyticsPage.xaml.cs"));
        Assert.Contains("MinimumDisplayedDifference = 20", rules);
        Assert.Contains("MinimumGroupSize = 8", rules);
        Assert.DoesNotContain("MinimumDisplayedDifference", page);
        Assert.DoesNotContain("MinimumGroupSize", page);
    }

    private static DepartmentManagerScoreDifferenceResult CompareTwoDepartments(
        double firstScore,
        double secondScore,
        int firstCount,
        int secondCount)
    {
        var departments = TwoDepartments();
        var people = People(departments[0].DepartmentId, firstCount, firstScore)
            .Concat(People(departments[1].DepartmentId, secondCount, secondScore))
            .ToList();
        return DepartmentManagerScoreDifferenceRules.Compare(departments, people);
    }

    private static List<DepartmentManagerScoreDepartment> TwoDepartments()
        =>
        [
            new(1, "فناوری"),
            new(2, "مالی")
        ];

    private static List<DepartmentManagerScorePerson> People(short? departmentId, int count, double score)
        => Enumerable.Range(0, count)
            .Select(_ => new DepartmentManagerScorePerson(Guid.NewGuid(), departmentId, score))
            .ToList();

    private static void AssertNoComparison(ReportsAnalyticsSnapshot snapshot)
    {
        Assert.Empty(snapshot.ManagerScoreCompareNotice);
        Assert.Empty(snapshot.ManagerScoreWarnings);
        Assert.Empty(snapshot.ManagerScoreInsufficientNotice);
        Assert.Empty(snapshot.ManagerScoreNeutralNotice);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers, snapshot.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareSelectCycle, snapshot.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareReviewHint, snapshot.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareInsufficientPrefix, snapshot.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.ManagerScoreCompareNeutral, snapshot.TextSummary);
    }

    private Task<ReportsAnalyticsSnapshot> LoadCycleAsync(SeededGraph seeded)
        => _reports.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });

    private async Task ResetStoreAsync()
    {
        await _store.DisposeAsync();
        _store = await SqlitePersonnelStore.CreateAsync();
        _reports = new ReportsAnalyticsWorkspaceService(_store.Factory());
        SignInHr();
    }

    private async Task<SeededGraph> SeedTwoDepartmentsAsync(
        int countA,
        int countB,
        double managerScoreA,
        double managerScoreB,
        double? selfScoreA = null,
        double? selfScoreB = null,
        bool secondCompetency = false,
        bool skipDepartmentAManagers = false)
    {
        var departmentA = await SeedDepartmentAsync("فناوری");
        short departmentB = 0;
        if (countB > 0)
            departmentB = await SeedDepartmentAsync("مالی");

        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        Guid comm = Guid.Empty;
        if (secondCompetency)
            comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm, secondCompetency);
        var cycleId = await SeedCycleAsync("مقایسه");

        var employeesA = new List<Guid>();
        for (var i = 0; i < countA; i++)
        {
            var employeeId = await SeedEmployeeAsync("الف", "نفر" + i, departmentA);
            employeesA.Add(employeeId);
            if (!skipDepartmentAManagers)
            {
                await SeedAttemptAsync(
                    assessment,
                    employeeId,
                    cycleId,
                    EvaluationTypes.Manager,
                    new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
                    managerScoreA,
                    lead,
                    comm,
                    secondCompetency);
            }

            if (selfScoreA is double selfA)
            {
                await SeedAttemptAsync(
                    assessment,
                    employeeId,
                    cycleId,
                    EvaluationTypes.Self,
                    new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc),
                    selfA,
                    lead,
                    comm,
                    secondCompetency);
            }
        }

        var employeesB = new List<Guid>();
        for (var i = 0; i < countB; i++)
        {
            var employeeId = await SeedEmployeeAsync("ب", "نفر" + i, departmentB);
            employeesB.Add(employeeId);
            await SeedAttemptAsync(
                assessment,
                employeeId,
                cycleId,
                EvaluationTypes.Manager,
                new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
                managerScoreB,
                lead,
                comm,
                secondCompetency);
            if (selfScoreB is double selfB)
            {
                await SeedAttemptAsync(
                    assessment,
                    employeeId,
                    cycleId,
                    EvaluationTypes.Self,
                    new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc),
                    selfB,
                    lead,
                    comm,
                    secondCompetency);
            }
        }

        return new SeededGraph(cycleId, departmentA, departmentB, assessment, lead, comm, secondCompetency, employeesA, employeesB);
    }

    private async Task AddAttemptsForDepartmentAsync(
        SeededGraph seeded,
        short departmentId,
        string evaluationType,
        double score,
        bool laterThanManagers,
        Guid? cycleId = null)
    {
        var employees = departmentId == seeded.DepartmentA ? seeded.EmployeeIdsA : seeded.EmployeeIdsB;
        var submittedAt = laterThanManagers
            ? new DateTime(2026, 2, 20, 0, 0, 0, DateTimeKind.Utc)
            : new DateTime(2026, 1, 20, 0, 0, 0, DateTimeKind.Utc);
        foreach (var employeeId in employees)
        {
            await SeedAttemptAsync(
                seeded.Assessment,
                employeeId,
                cycleId ?? seeded.CycleId,
                evaluationType,
                submittedAt,
                score,
                seeded.LeadId,
                seeded.CommId,
                seeded.SecondCompetency);
        }
    }

    private async Task AddLatestManagerAttemptsAsync(
        SeededGraph seeded,
        short departmentId,
        double olderScore,
        double newerScore,
        bool olderFirst)
    {
        var employees = departmentId == seeded.DepartmentA ? seeded.EmployeeIdsA : seeded.EmployeeIdsB;
        var olderAt = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var newerAt = new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc);
        foreach (var employeeId in employees)
        {
            if (olderFirst)
            {
                await SeedAttemptAsync(seeded.Assessment, employeeId, seeded.CycleId, EvaluationTypes.Manager, olderAt, olderScore, seeded.LeadId, seeded.CommId, seeded.SecondCompetency);
                await SeedAttemptAsync(seeded.Assessment, employeeId, seeded.CycleId, EvaluationTypes.Manager, newerAt, newerScore, seeded.LeadId, seeded.CommId, seeded.SecondCompetency);
            }
            else
            {
                await SeedAttemptAsync(seeded.Assessment, employeeId, seeded.CycleId, EvaluationTypes.Manager, newerAt, newerScore, seeded.LeadId, seeded.CommId, seeded.SecondCompetency);
                await SeedAttemptAsync(seeded.Assessment, employeeId, seeded.CycleId, EvaluationTypes.Manager, olderAt, olderScore, seeded.LeadId, seeded.CommId, seeded.SecondCompetency);
            }
        }
    }

    private async Task AddNonResponseManagersAsync(SeededGraph seeded, short departmentId)
    {
        var employees = departmentId == seeded.DepartmentA ? seeded.EmployeeIdsA : seeded.EmployeeIdsB;
        await using var db = _store.Open();
        foreach (var employeeId in employees)
        {
            db.AssessmentAttempts.Add(new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                AssessmentId = seeded.Assessment.AssessmentId,
                EmployeeId = employeeId,
                Status = AssessmentResponseDispositions.NonResponseAttemptStatus,
                StartedAt = new DateTime(2026, 2, 25, 0, 0, 0, DateTimeKind.Utc),
                AssessmentVersion = 1,
                AssessmentTitleSnapshot = "ارزیابی گزارش",
                AssessmentCategorySnapshot = "تحلیلی",
                EvaluationType = EvaluationTypes.Manager,
                EvaluationCycleId = seeded.CycleId,
                AttemptNumber = 2,
                ResponseDisposition = AssessmentResponseDispositions.NoResponse
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task SeedUnassignedManagerAsync(SeededGraph seeded, double score)
    {
        var employeeId = await SeedEmployeeAsync("بی", "دپارتمان", departmentId: null);
        await SeedAttemptAsync(
            seeded.Assessment,
            employeeId,
            seeded.CycleId,
            EvaluationTypes.Manager,
            new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
            score,
            seeded.LeadId,
            seeded.CommId,
            seeded.SecondCompetency);
    }

    private async Task<Guid> SeedCycleAsync(string title)
    {
        var cycles = new EvaluationCycleService(_store.Factory());
        var cycle = await cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-D-" + (++_seq),
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        return cycle.Id;
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short? departmentId)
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
        var emp = SqlitePersonnelStore.NewEmployee($"350000{seq:D4}", $"diff-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        if (departmentId is short dept)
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
                PersonnelCode = $"D-{seq:D5}",
                DepartmentId = dept
            });
        }

        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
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

    private async Task<AssessmentSeed> SeedAssessmentAsync(Guid leadId, Guid commId, bool secondCompetency)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var qLead = Guid.NewGuid();
        var qComm = Guid.NewGuid();
        var dimensions = new List<AssessmentDimension>
        {
            new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = leadId, Key = "lead", Title = "رهبری", Weight = 1 }
        };
        var questions = new List<AssessmentQuestion>
        {
            new() { QuestionId = qLead, AssessmentId = assessmentId, Code = "Q1", SortOrder = 1, QuestionType = "slider", Text = "رهبری", CountsTowardTotal = true, Weight = 1, DimensionKey = "lead" }
        };
        if (secondCompetency)
        {
            dimensions.Add(new AssessmentDimension
            {
                DimensionId = Guid.NewGuid(),
                AssessmentId = assessmentId,
                CompetencyId = commId,
                Key = "comm",
                Title = "ارتباطات",
                Weight = 1
            });
            questions.Add(new AssessmentQuestion
            {
                QuestionId = qComm,
                AssessmentId = assessmentId,
                Code = "Q2",
                SortOrder = 2,
                QuestionType = "slider",
                Text = "ارتباطات",
                CountsTowardTotal = true,
                Weight = 1,
                DimensionKey = "comm"
            });
        }

        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "reports-diff-eval-" + (++_seq),
            Title = "ارزیابی گزارش",
            Category = "تحلیلی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = dimensions,
            Questions = questions
        });
        await db.SaveChangesAsync();
        return new AssessmentSeed(assessmentId, qLead, qComm);
    }

    private async Task SeedAttemptAsync(
        AssessmentSeed assessment,
        Guid employeeId,
        Guid cycleId,
        string evaluationType,
        DateTime submittedAt,
        double score,
        Guid leadId,
        Guid commId,
        bool secondCompetency)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        var answers = new List<AssessmentAnswer>
        {
            new() { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = assessment.QLead, Score = score }
        };
        if (secondCompetency)
        {
            answers.Add(new AssessmentAnswer
            {
                AnswerId = Guid.NewGuid(),
                AttemptId = attemptId,
                QuestionId = assessment.QComm,
                Score = score
            });
        }

        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessment.AssessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = score,
            EvaluationCycleId = cycleId,
            EvaluationType = evaluationType,
            AttemptNumber = 1,
            Answers = answers
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "lead",
            CompetencyId = leadId,
            RawScore = score,
            MaxScore = 100,
            NormalizedScore = score
        });
        if (secondCompetency)
        {
            db.AttemptDimensionScores.Add(new AttemptDimensionScore
            {
                Id = Guid.NewGuid(),
                AttemptId = attemptId,
                DimensionKey = "comm",
                CompetencyId = commId,
                RawScore = score,
                MaxScore = 100,
                NormalizedScore = score
            });
        }

        await db.SaveChangesAsync();
    }

    private static void SignInHr()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInCustom(Guid? employeeId, params string[] permissions)
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "custom-diff-reports",
            DisplayName = "حساب سفارشی",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(userId, permissions, lastAdminSafety: false);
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

    private sealed record AssessmentSeed(Guid AssessmentId, Guid QLead, Guid QComm);

    private sealed record SeededGraph(
        Guid CycleId,
        short DepartmentA,
        short DepartmentB,
        AssessmentSeed Assessment,
        Guid LeadId,
        Guid CommId,
        bool SecondCompetency,
        IReadOnlyList<Guid> EmployeeIdsA,
        IReadOnlyList<Guid> EmployeeIdsB);
}
