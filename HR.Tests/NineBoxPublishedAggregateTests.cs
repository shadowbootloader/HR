using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Nine-Box Performance reads Published EvaluationAggregates when a cycle has one.
/// Potential, Criticality, expiry, and the two-cycle rule stay unchanged.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class NineBoxPublishedAggregateTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private NineBoxTalentService _talent = null!;
    private AggregationPolicyService _policies = null!;
    private EvaluationCycleAggregationPolicyService _attach = null!;
    private EvaluationAggregationService _aggregation = null!;
    private CareerDevelopmentWorkspaceService _career = null!;
    private ReportsAnalyticsWorkspaceService _reports = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _talent = new NineBoxTalentService(factory);
        _policies = new AggregationPolicyService(factory);
        _attach = new EvaluationCycleAggregationPolicyService(factory);
        _aggregation = new EvaluationAggregationService(factory);
        _career = new CareerDevelopmentWorkspaceService(factory);
        _reports = new ReportsAnalyticsWorkspaceService(factory);
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task NoPublishedAggregate_KeepsTodaysNumbers_AndIgnoresDraftAndSuperseded()
    {
        var employeeId = await SeedEmployeeAsync("بدون", "انتشار");
        var cycleA = await SeedActiveCycleAsync("CYC-NP-A", "دوره بدون الف");
        var cycleB = await SeedActiveCycleAsync("CYC-NP-B", "دوره بدون ب");
        var performanceId = await SeedAssessmentAsync("perf-nopub", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-nopub", EvaluationAxes.Potential);
        await SeedAttemptAsync(performanceId, employeeId, 40, CycleAt(1), cycleA, EvaluationTypes.Self, employeeId);
        var latestA = await SeedAttemptAsync(performanceId, employeeId, 90, CycleAt(2), cycleA, EvaluationTypes.Manager);
        await SeedAttemptAsync(performanceId, employeeId, 88, CycleAt(3), cycleB, EvaluationTypes.Manager);
        await SeedAttemptAsync(potentialId, employeeId, 91, CycleAt(4), cycleB, EvaluationTypes.Peer);

        var before = await CaptureAsync(employeeId);
        Assert.Equal(89, before.PerformanceScore);
        Assert.Equal(2, before.ValidCycleCount);
        Assert.Equal(3, before.ValidAttemptCount);
        Assert.Equal(PlacementStatus.Placed, before.PlacementStatus);
        Assert.Equal(9, before.BoxNumber);
        Assert.Empty(before.PerformancePublished);
        Assert.Empty(before.BasisPublished);
        Assert.True(before.HasUncountedAttempts);
        Assert.Contains("دوره بدون الف", before.UncountedNotice, StringComparison.Ordinal);
        Assert.All(before.CountedAttempts, item =>
        {
            Assert.Null(item.AggregateId);
            Assert.Null(item.PolicyVersionId);
        });
        Assert.Contains(before.CountedAttempts, item => item.AttemptId == latestA && item.Score == 90);

        var policyVersionId = await PublishPolicyAsync("AGG-NOPUB");
        await InsertAggregateAsync(employeeId, cycleA, policyVersionId, 12, EvaluationAggregateStatuses.Draft);
        await InsertAggregateAsync(employeeId, cycleA, policyVersionId, 18, EvaluationAggregateStatuses.Superseded);
        await InsertAggregateAsync(employeeId, cycleB, policyVersionId, 22, EvaluationAggregateStatuses.Draft);
        await InsertAggregateAsync(employeeId, cycleB, policyVersionId, 28, EvaluationAggregateStatuses.Superseded);
        await InsertAggregateAsync(employeeId, cycleA, policyVersionId, score: null, EvaluationAggregateStatuses.Published);

        var after = await CaptureAsync(employeeId);
        AssertSameTalentNumbers(before, after);
        Assert.Empty(after.PerformancePublished);
        Assert.Empty(after.BasisPublished);
        Assert.Equal(before.SummaryLabel, after.SummaryLabel);
        Assert.Equal(before.CardSummaryLabel, after.CardSummaryLabel);
        Assert.Equal(before.UncountedNotice, after.UncountedNotice);
        Assert.Equal(before.HasUncountedAttempts, after.HasUncountedAttempts);

        var organization = await _talent.GetOrganizationNineBoxAsync();
        var orgRow = Assert.Single(organization.Placements, item => item.EmployeeId == employeeId);
        Assert.Equal(before.PerformanceScore, orgRow.PerformanceScore);
        Assert.Equal(before.BoxNumber, orgRow.BoxNumber);
        Assert.Equal(before.ValidCycleCount, orgRow.PerformanceView.ValidCycleCount);
        Assert.Empty(orgRow.PerformanceView.PublishedAggregates);
        Assert.Empty(orgRow.Basis.PublishedAggregates);

        var basisWithoutOptionalArg = TalentResultBasis.BuildNineBoxBasis(
            employeeId,
            Array.Empty<TalentBasisAttempt>(),
            new Dictionary<Guid, string>(),
            new NineBoxOptions(),
            validCycleCount: 0,
            performanceScore: null,
            potentialScore: null,
            potentialEvidenceCount: 0);
        Assert.Empty(basisWithoutOptionalArg.PublishedAggregates);
        Assert.Empty(basisWithoutOptionalArg.CountedAttempts);
    }

    [Fact]
    public async Task TwoCycles_OnePublishedAggregate_AveragesPublishedAndLatestAttempt()
    {
        var world = await SeedAggregationWorldAsync("one-pub");
        var cycleB = await SeedActiveCycleAsync("CYC-ONE-B", "دوره بدون تجمیع");
        var cycleBAttempt = await SeedAttemptAsync(
            world.ManagerAssessmentId, world.EmployeeId, 70, CycleAt(8), cycleB, EvaluationTypes.Manager, world.ManagerId);
        await SeedPotentialAsync(world.EmployeeId, 90, cycleB);

        var draft = await _aggregation.ComputeAsync(world.CycleId, world.EmployeeId);
        Assert.Equal(80.5m, draft.TotalScore);
        var published = await _aggregation.PublishAsync(draft.AggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Published, published.Aggregate.Status);
        Assert.NotEqual(90, (double)published.Aggregate.TotalScore!.Value);

        var views = await _talent.GetEmployeeThreeViewsAsync(world.EmployeeId);
        var placement = await _talent.EvaluateNineBoxAsync(world.EmployeeId);

        Assert.Equal(75.25, views.PerformanceView.Score);
        Assert.Equal(TalentBand.Medium, views.PerformanceView.Band);
        Assert.Equal(2, views.PerformanceView.ValidCycleCount);
        Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
        Assert.Equal(8, placement.BoxNumber);
        Assert.Equal(75.25, placement.PerformanceScore);

        var performancePublished = Assert.Single(views.PerformanceView.PublishedAggregates);
        Assert.Equal(world.CycleId, performancePublished.EvaluationCycleId);
        Assert.Equal(published.Aggregate.AggregateId, performancePublished.AggregateId);
        Assert.Equal(world.PolicyVersionId, performancePublished.PolicyVersionId);
        Assert.Equal(80.5, performancePublished.Score);

        var basisPublished = Assert.Single(placement.Basis.PublishedAggregates);
        Assert.Equal(performancePublished.AggregateId, basisPublished.AggregateId);
        Assert.Equal(performancePublished.PolicyVersionId, basisPublished.PolicyVersionId);
        Assert.Equal(80.5, basisPublished.Score);

        var countedCycleA = Assert.Single(
            placement.Basis.CountedAttempts,
            item => item.EvaluationCycleId == world.CycleId && item.Axis == EvaluationAxes.Performance);
        Assert.Equal(80.5, countedCycleA.Score);
        Assert.Equal(published.Aggregate.AggregateId, countedCycleA.AggregateId);
        Assert.Equal(world.PolicyVersionId, countedCycleA.PolicyVersionId);

        var countedCycleB = Assert.Single(
            placement.Basis.CountedAttempts,
            item => item.AttemptId == cycleBAttempt);
        Assert.Equal(70, countedCycleB.Score);
        Assert.Null(countedCycleB.AggregateId);
        Assert.Null(countedCycleB.PolicyVersionId);

        Assert.DoesNotContain(
            placement.Basis.CountedAttempts,
            item => item.Axis == EvaluationAxes.Performance && item.AggregateId != null && item.EvaluationCycleId != world.CycleId);
        Assert.False(placement.Basis.HasUncountedAttempts);
        Assert.Null(placement.Basis.UncountedAttemptsNotice);
        Assert.Contains(TalentResultBasis.FormatScoreOrMissing(80.5), placement.Basis.SummaryLabel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoCycles_BothPublished_UseBothAggregateScoresAndIds()
    {
        var first = await SeedAggregationWorldAsync("both-a");
        var second = await SeedSecondCycleForEmployeeAsync(first, "both-b", managerScore: 70, peerScores: new[] { 50d, 55d, 60d });
        await SeedPotentialAsync(first.EmployeeId, 90, second.CycleId);

        var firstPublished = await ComputeAndPublishAsync(first.CycleId, first.EmployeeId);
        var secondPublished = await ComputeAndPublishAsync(second.CycleId, first.EmployeeId);
        Assert.NotEqual(90, firstPublished.Score);
        Assert.NotEqual(70, secondPublished.Score);

        var views = await _talent.GetEmployeeThreeViewsAsync(first.EmployeeId);
        var placement = await _talent.EvaluateNineBoxAsync(first.EmployeeId);
        var expected = Math.Round((firstPublished.Score + secondPublished.Score) / 2, 2, MidpointRounding.AwayFromZero);

        Assert.Equal(expected, views.PerformanceView.Score);
        Assert.Equal(2, views.PerformanceView.PublishedAggregates.Count);
        Assert.Equal(2, placement.Basis.PublishedAggregates.Count);
        Assert.Contains(views.PerformanceView.PublishedAggregates, item =>
            item.EvaluationCycleId == first.CycleId
            && item.AggregateId == firstPublished.AggregateId
            && item.PolicyVersionId == first.PolicyVersionId
            && item.Score == firstPublished.Score);
        Assert.Contains(views.PerformanceView.PublishedAggregates, item =>
            item.EvaluationCycleId == second.CycleId
            && item.AggregateId == secondPublished.AggregateId
            && item.PolicyVersionId == second.PolicyVersionId
            && item.Score == secondPublished.Score);

        var countedPerformance = placement.Basis.CountedAttempts
            .Where(item => item.Axis == EvaluationAxes.Performance)
            .ToList();
        Assert.Equal(2, countedPerformance.Count);
        Assert.All(countedPerformance, item =>
        {
            Assert.NotNull(item.AggregateId);
            Assert.NotNull(item.PolicyVersionId);
        });
        Assert.Contains(countedPerformance, item =>
            item.EvaluationCycleId == first.CycleId
            && item.Score == firstPublished.Score
            && item.AggregateId == firstPublished.AggregateId);
        Assert.Contains(countedPerformance, item =>
            item.EvaluationCycleId == second.CycleId
            && item.Score == secondPublished.Score
            && item.AggregateId == secondPublished.AggregateId);
        Assert.Equal(
            placement.Basis.PublishedAggregates.Select(item => item.EvaluationCycleId).ToArray(),
            views.PerformanceView.PublishedAggregates.Select(item => item.EvaluationCycleId).ToArray());
    }

    [Fact]
    public async Task OrganizationNineBox_SwitchesOnlyTheEmployeeWithAPublishedAggregate()
    {
        var employeeA = await SeedAggregationWorldAsync("iso-a");
        var employeeBId = await SeedEmployeeAsync("بی", "انزوا");
        var cycleB = await SeedActiveCycleAsync("CYC-ISO-B", "دوره انزوا ب");
        await SeedAttemptAsync(employeeA.ManagerAssessmentId, employeeBId, 90, CycleAt(6), employeeA.CycleId, EvaluationTypes.Manager, employeeA.ManagerId);
        await SeedAttemptAsync(employeeA.ManagerAssessmentId, employeeA.EmployeeId, 70, CycleAt(8), cycleB, EvaluationTypes.Manager, employeeA.ManagerId);
        await SeedAttemptAsync(employeeA.ManagerAssessmentId, employeeBId, 70, CycleAt(8), cycleB, EvaluationTypes.Manager, employeeA.ManagerId);
        await SeedPotentialAsync(employeeA.EmployeeId, 90, cycleB);
        await SeedPotentialAsync(employeeBId, 90, cycleB);

        var published = await ComputeAndPublishAsync(employeeA.CycleId, employeeA.EmployeeId);

        var organization = await _talent.GetOrganizationNineBoxAsync();
        var rowA = Assert.Single(organization.Placements, item => item.EmployeeId == employeeA.EmployeeId);
        var rowB = Assert.Single(organization.Placements, item => item.EmployeeId == employeeBId);

        Assert.Equal(75.25, rowA.PerformanceScore);
        Assert.Equal(8, rowA.BoxNumber);
        var publishedA = Assert.Single(rowA.PerformanceView.PublishedAggregates);
        Assert.Equal(published.AggregateId, publishedA.AggregateId);
        Assert.Equal(employeeA.PolicyVersionId, publishedA.PolicyVersionId);

        Assert.Equal(80, rowB.PerformanceScore);
        Assert.Equal(9, rowB.BoxNumber);
        Assert.Empty(rowB.PerformanceView.PublishedAggregates);
        Assert.Empty(rowB.Basis.PublishedAggregates);
        Assert.All(
            rowB.Basis.CountedAttempts.Where(item => item.Axis == EvaluationAxes.Performance),
            item =>
            {
                Assert.Null(item.AggregateId);
                Assert.Null(item.PolicyVersionId);
            });
        Assert.Contains(rowB.Basis.CountedAttempts, item => item.EvaluationCycleId == employeeA.CycleId && item.Score == 90);
    }

    [Fact]
    public async Task ScoreEditAfterPublish_KeepsOldAggregateUntilRepublish()
    {
        var world = await SeedAggregationWorldAsync("repub");
        var cycleB = await SeedActiveCycleAsync("CYC-REPUB-B", "دوره بازنشر ب");
        await SeedAttemptAsync(world.ManagerAssessmentId, world.EmployeeId, 85, CycleAt(8), cycleB, EvaluationTypes.Manager, world.ManagerId);
        await SeedPotentialAsync(world.EmployeeId, 90, cycleB);

        var first = await ComputeAndPublishAsync(world.CycleId, world.EmployeeId);
        var beforeEdit = await _talent.EvaluateNineBoxAsync(world.EmployeeId);
        Assert.Equal(82.75, beforeEdit.PerformanceScore);
        Assert.Equal(first.AggregateId, Assert.Single(beforeEdit.Basis.PublishedAggregates).AggregateId);

        await using (var db = _store.Open())
        {
            var manager = await db.AssessmentAttempts.SingleAsync(item =>
                item.EmployeeId == world.EmployeeId
                && item.EvaluationCycleId == world.CycleId
                && item.EvaluationType == EvaluationTypes.Manager);
            manager.TotalScore = 100;
            await db.SaveChangesAsync();
        }

        var afterEdit = await _talent.EvaluateNineBoxAsync(world.EmployeeId);
        Assert.Equal(82.75, afterEdit.PerformanceScore);
        Assert.Equal(first.AggregateId, Assert.Single(afterEdit.PerformanceView.PublishedAggregates).AggregateId);
        Assert.Equal(first.PolicyVersionId, Assert.Single(afterEdit.Basis.PublishedAggregates).PolicyVersionId);
        Assert.Equal(80.5, Assert.Single(afterEdit.Basis.CountedAttempts, item => item.EvaluationCycleId == world.CycleId && item.Axis == EvaluationAxes.Performance).Score);

        var nextPolicy = await PublishPolicyAsync("AGG-REPUB-2");
        await using (var db = _store.Open())
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == world.CycleId);
            cycle.AggregationPolicyVersionId = nextPolicy;
            await db.SaveChangesAsync();
        }

        var republished = await ComputeAndPublishAsync(world.CycleId, world.EmployeeId);
        Assert.NotEqual(first.AggregateId, republished.AggregateId);
        Assert.Equal(nextPolicy, republished.PolicyVersionId);
        Assert.Equal(85.5, republished.Score);

        await using (var db = _store.Open())
        {
            Assert.Equal(EvaluationAggregateStatuses.Superseded,
                (await db.EvaluationAggregates.SingleAsync(item => item.Id == first.AggregateId)).Status);
            Assert.Equal(EvaluationAggregateStatuses.Published,
                (await db.EvaluationAggregates.SingleAsync(item => item.Id == republished.AggregateId)).Status);
        }

        var afterRepublish = await _talent.EvaluateNineBoxAsync(world.EmployeeId);
        Assert.Equal(85.25, afterRepublish.PerformanceScore);
        var used = Assert.Single(afterRepublish.Basis.PublishedAggregates);
        Assert.Equal(republished.AggregateId, used.AggregateId);
        Assert.Equal(nextPolicy, used.PolicyVersionId);
        Assert.Equal(85.5, used.Score);
        var counted = Assert.Single(
            afterRepublish.Basis.CountedAttempts,
            item => item.EvaluationCycleId == world.CycleId && item.Axis == EvaluationAxes.Performance);
        Assert.Equal(85.5, counted.Score);
        Assert.Equal(republished.AggregateId, counted.AggregateId);
        Assert.Equal(nextPolicy, counted.PolicyVersionId);
    }

    [Fact]
    public async Task PublishedAggregate_DoesNotCreateACycle_WhenPerformanceAttemptsAreExpiredOrMissing()
    {
        var world = await SeedAggregationWorldAsync("exp");
        var published = await ComputeAndPublishAsync(world.CycleId, world.EmployeeId);
        await SeedPotentialAsync(world.EmployeeId, 90, world.CycleId);

        await using (var db = _store.Open())
        {
            var attempts = await db.AssessmentAttempts
                .Where(item => item.EmployeeId == world.EmployeeId && item.EvaluationCycleId == world.CycleId)
                .ToListAsync();
            foreach (var attempt in attempts.Where(item => item.AssessmentId != world.PotentialAssessmentId))
                attempt.ValidUntil = DateTime.UtcNow.AddDays(-1);
            await db.SaveChangesAsync();
        }

        var expired = await _talent.EvaluateNineBoxAsync(world.EmployeeId);
        Assert.Equal(0, expired.PerformanceView.ValidCycleCount);
        Assert.Null(expired.PerformanceView.Score);
        Assert.Empty(expired.PerformanceView.PublishedAggregates);
        Assert.Empty(expired.Basis.PublishedAggregates);
        Assert.Equal(PlacementStatus.InsufficientData, expired.PlacementStatus);
        Assert.Contains(NineBoxTalentService.InsufficientPerformanceReason, expired.InsufficientReason);
        Assert.DoesNotContain(expired.PerformanceView.AttemptIds, id => expired.Basis.CountedAttempts.Any(item => item.AttemptId == id && item.Axis == EvaluationAxes.Performance));

        var onlyOne = await SeedAggregationWorldAsync("one-cycle");
        await ComputeAndPublishAsync(onlyOne.CycleId, onlyOne.EmployeeId);
        await SeedPotentialAsync(onlyOne.EmployeeId, 90, onlyOne.CycleId);
        var insufficient = await _talent.EvaluateNineBoxAsync(onlyOne.EmployeeId);
        Assert.Equal(1, insufficient.PerformanceView.ValidCycleCount);
        Assert.Equal(PlacementStatus.InsufficientData, insufficient.PlacementStatus);
        Assert.Null(insufficient.BoxNumber);
        Assert.Contains(NineBoxTalentService.InsufficientPerformanceReason, insufficient.InsufficientReason);
        Assert.Single(insufficient.PerformanceView.PublishedAggregates);
        Assert.Equal(published.AggregateId, published.AggregateId);
    }

    [Fact]
    public async Task PublishedAggregate_DoesNotChangePotentialOrCriticality()
    {
        var world = await SeedAggregationWorldAsync("axes");
        var cycleB = await SeedActiveCycleAsync("CYC-AX-B", "دوره محور ب");
        await SeedAttemptAsync(world.ManagerAssessmentId, world.EmployeeId, 85, CycleAt(8), cycleB, EvaluationTypes.Manager, world.ManagerId);

        var competencyId = await SeedCompetencyAsync("agg-learn", "چابکی تجمیع");
        var generalId = await SeedAssessmentAsync("gen-agg", EvaluationAxes.General, competencyId, "learn");
        var generalAttempt = await SeedAttemptAsync(generalId, world.EmployeeId, 50, CycleAt(9), cycleB, EvaluationTypes.Self, world.EmployeeId);
        await SeedDimensionScoreAsync(generalAttempt, competencyId, "learn", 88);

        await _talent.RecordCriticalityAsync(new CriticalityAssessmentDraft
        {
            EmployeeId = world.EmployeeId,
            RoleCriticalityLevel = 5,
            KnowledgeScarcityLevel = 4,
            ReplacementRiskLevel = 3,
            Notes = "بدون تغییر"
        });

        var before = await _talent.GetEmployeeThreeViewsAsync(world.EmployeeId);
        Assert.Equal(87.5, before.PerformanceView.Score);
        var potentialBefore = before.PotentialView;
        var criticalityBefore = before.CriticalityView;
        Assert.Equal(1, potentialBefore.CompetencyLinkedScoreCount);
        Assert.Equal(0, potentialBefore.SubmittedAssessmentCount);
        Assert.Equal(88, potentialBefore.Score);
        Assert.True(criticalityBefore.HasEvidence);

        await ComputeAndPublishAsync(world.CycleId, world.EmployeeId);

        var after = await _talent.GetEmployeeThreeViewsAsync(world.EmployeeId);
        Assert.Equal(82.75, after.PerformanceView.Score);
        Assert.Equal(potentialBefore.Score, after.PotentialView.Score);
        Assert.Equal(potentialBefore.Band, after.PotentialView.Band);
        Assert.Equal(potentialBefore.EvidenceCount, after.PotentialView.EvidenceCount);
        Assert.Equal(potentialBefore.SubmittedAssessmentCount, after.PotentialView.SubmittedAssessmentCount);
        Assert.Equal(potentialBefore.CompetencyLinkedScoreCount, after.PotentialView.CompetencyLinkedScoreCount);
        Assert.Equal(potentialBefore.LastAssessedAt, after.PotentialView.LastAssessedAt);
        Assert.Equal(criticalityBefore.SummaryScore, after.CriticalityView.SummaryScore);
        Assert.Equal(criticalityBefore.RoleCriticalityLevel, after.CriticalityView.RoleCriticalityLevel);
        Assert.Equal(criticalityBefore.KnowledgeScarcityLevel, after.CriticalityView.KnowledgeScarcityLevel);
        Assert.Equal(criticalityBefore.ReplacementRiskLevel, after.CriticalityView.ReplacementRiskLevel);
        Assert.Equal(criticalityBefore.AssessmentId, after.CriticalityView.AssessmentId);
        Assert.Equal(criticalityBefore.Notes, after.CriticalityView.Notes);
        Assert.Equal(criticalityBefore.HasEvidence, after.CriticalityView.HasEvidence);
    }

    [Fact]
    public async Task WorkspaceConsumers_ReflectPublishedAggregatePerformanceScore()
    {
        var world = await SeedAggregationWorldAsync("ws");
        var cycleB = await SeedActiveCycleAsync("CYC-WS-B", "دوره میزکار ب");
        await SeedAttemptAsync(world.ManagerAssessmentId, world.EmployeeId, 70, CycleAt(8), cycleB, EvaluationTypes.Manager, world.ManagerId);
        await SeedPotentialAsync(world.EmployeeId, 90, cycleB);

        var beforeCareer = await _career.GetThreeViewsAsync(world.EmployeeId);
        Assert.NotNull(beforeCareer.Views);
        Assert.NotNull(beforeCareer.Placement);
        Assert.Equal(80, beforeCareer.Views!.PerformanceView.Score);
        Assert.Equal(9, beforeCareer.Placement!.BoxNumber);

        var published = await ComputeAndPublishAsync(world.CycleId, world.EmployeeId);

        var career = await _career.GetThreeViewsAsync(world.EmployeeId);
        Assert.NotNull(career.Views);
        Assert.NotNull(career.Placement);
        Assert.Equal(75.25, career.Views!.PerformanceView.Score);
        Assert.Equal(8, career.Placement!.BoxNumber);
        Assert.Equal(published.AggregateId, Assert.Single(career.Views.PerformanceView.PublishedAggregates).AggregateId);
        Assert.Equal(world.PolicyVersionId, Assert.Single(career.Placement.Basis.PublishedAggregates).PolicyVersionId);
        Assert.Equal(CareerDevelopmentUiLabels.FormatScore(75.25), career.PerformanceScoreLabel);

        var grid = await _career.LoadNineBoxAsync();
        var card = grid.Boxes.SelectMany(item => item.Employees).Single(item => item.EmployeeId == world.EmployeeId);
        Assert.Equal(8, card.BoxNumber);
        Assert.Equal(75.25, card.PerformanceView.Score);

        var reports = await _reports.LoadSnapshotAsync();
        Assert.True(reports.CanViewNineBox);
        Assert.Equal(1, reports.NineBox.Single(item => item.BoxNumber == 8).Count);
        Assert.Equal(0, reports.NineBox.Single(item => item.BoxNumber == 9).Count);
    }

    [Fact]
    public async Task DuplicatePublishedRows_PickLatestComputedAtThenId()
    {
        var employeeId = await SeedEmployeeAsync("تکرار", "انتشار");
        var cycleA = await SeedActiveCycleAsync("CYC-DUP-A", "دوره تکرار الف");
        var cycleB = await SeedActiveCycleAsync("CYC-DUP-B", "دوره تکرار ب");
        var performanceId = await SeedAssessmentAsync("perf-dup", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-dup", EvaluationAxes.Potential);
        await SeedAttemptAsync(performanceId, employeeId, 90, CycleAt(1), cycleA, EvaluationTypes.Manager);
        await SeedAttemptAsync(performanceId, employeeId, 80, CycleAt(2), cycleB, EvaluationTypes.Manager);
        await SeedAttemptAsync(potentialId, employeeId, 90, CycleAt(3), cycleB, EvaluationTypes.Peer);

        var policyVersionId = await PublishPolicyAsync("AGG-DUP");
        var older = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var newer = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var computedAt = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        await InsertAggregateAsync(employeeId, cycleA, policyVersionId, 40, EvaluationAggregateStatuses.Published, older, computedAt);
        await InsertAggregateAsync(employeeId, cycleA, policyVersionId, 70, EvaluationAggregateStatuses.Published, newer, computedAt);

        var placement = await _talent.EvaluateNineBoxAsync(employeeId);
        Assert.Equal(75, placement.PerformanceScore);
        var used = Assert.Single(placement.Basis.PublishedAggregates);
        Assert.Equal(newer, used.AggregateId);
        Assert.Equal(70, used.Score);
    }

    private async Task<CapturedTalent> CaptureAsync(Guid employeeId)
    {
        var views = await _talent.GetEmployeeThreeViewsAsync(employeeId);
        var placement = await _talent.EvaluateNineBoxAsync(employeeId);
        return new CapturedTalent(
            views.PerformanceView.Score,
            views.PotentialView.Score,
            views.PerformanceView.Band,
            views.PotentialView.Band,
            views.PerformanceView.ValidCycleCount,
            views.PerformanceView.ValidAttemptCount,
            placement.PlacementStatus,
            placement.BoxNumber,
            views.PerformanceView.PublishedAggregates,
            placement.Basis.PublishedAggregates,
            placement.Basis.CountedAttempts,
            placement.Basis.SummaryLabel,
            placement.Basis.CardSummaryLabel,
            placement.Basis.HasUncountedAttempts,
            placement.Basis.UncountedAttemptsNotice,
            views.CriticalityView.SummaryScore);
    }

    private static void AssertSameTalentNumbers(CapturedTalent before, CapturedTalent after)
    {
        Assert.Equal(before.PerformanceScore, after.PerformanceScore);
        Assert.Equal(before.PotentialScore, after.PotentialScore);
        Assert.Equal(before.PerformanceBand, after.PerformanceBand);
        Assert.Equal(before.PotentialBand, after.PotentialBand);
        Assert.Equal(before.ValidCycleCount, after.ValidCycleCount);
        Assert.Equal(before.ValidAttemptCount, after.ValidAttemptCount);
        Assert.Equal(before.PlacementStatus, after.PlacementStatus);
        Assert.Equal(before.BoxNumber, after.BoxNumber);
        Assert.Equal(before.CriticalityScore, after.CriticalityScore);
        Assert.Equal(before.CountedAttempts.Count, after.CountedAttempts.Count);
        Assert.Equal(
            before.CountedAttempts.Select(item => (item.AttemptId, item.Score, item.CycleLabel, item.AssessorTypeLabel)).ToArray(),
            after.CountedAttempts.Select(item => (item.AttemptId, item.Score, item.CycleLabel, item.AssessorTypeLabel)).ToArray());
    }

    private async Task<PublishedRef> ComputeAndPublishAsync(Guid cycleId, Guid employeeId)
    {
        var draft = await _aggregation.ComputeAsync(cycleId, employeeId);
        var published = await _aggregation.PublishAsync(draft.AggregateId);
        await using var db = _store.Open();
        var row = await db.EvaluationAggregates.AsNoTracking().SingleAsync(item => item.Id == published.Aggregate.AggregateId);
        return new PublishedRef(row.Id, row.PolicyVersionId, row.Score!.Value);
    }

    private async Task<World> SeedAggregationWorldAsync(string suffix)
    {
        var employeeId = await SeedEmployeeAsync("آوا", "تجمیع" + suffix);
        var managerId = await SeedEmployeeAsync("مدیر", "مستقیم" + suffix);
        var peers = new List<Guid>
        {
            await SeedEmployeeAsync("همتا", "یک" + suffix),
            await SeedEmployeeAsync("همتا", "دو" + suffix),
            await SeedEmployeeAsync("همتا", "سه" + suffix)
        };
        var selfAssessment = await SeedAssessmentAsync("self-" + suffix + "-" + (++_seq), EvaluationAxes.Performance);
        var managerAssessment = await SeedAssessmentAsync("mgr-" + suffix + "-" + _seq, EvaluationAxes.Performance);
        var peerAssessment = await SeedAssessmentAsync("peer-" + suffix + "-" + _seq, EvaluationAxes.Performance);
        var potentialAssessment = await SeedAssessmentAsync("pot-" + suffix + "-" + _seq, EvaluationAxes.Potential);
        var cycleId = await SeedActiveCycleAsync("CY-" + suffix + "-" + _seq, "چرخه تجمیع " + suffix);
        var policyVersionId = await PublishPolicyAsync("AGG-" + suffix + "-" + _seq);
        await _attach.SetAsync(cycleId, policyVersionId);
        await SeedSnapshotAsync(cycleId, employeeId);

        var world = new World(
            cycleId,
            employeeId,
            managerId,
            peers,
            policyVersionId,
            selfAssessment,
            managerAssessment,
            peerAssessment,
            potentialAssessment);

        await SeedAttemptAsync(selfAssessment, employeeId, 80, CycleAt(5), cycleId, EvaluationTypes.Self, employeeId);
        await SeedAttemptAsync(managerAssessment, employeeId, 90, CycleAt(6), cycleId, EvaluationTypes.Manager, managerId);
        var peerScores = new[] { 70d, 60d, 65d };
        for (var i = 0; i < peers.Count; i++)
            await SeedAttemptAsync(peerAssessment, employeeId, peerScores[i], CycleAt(4).AddMinutes(i), cycleId, EvaluationTypes.Peer, peers[i]);

        return world;
    }

    private async Task<World> SeedSecondCycleForEmployeeAsync(
        World first,
        string suffix,
        double managerScore,
        double[] peerScores)
    {
        var cycleId = await SeedActiveCycleAsync("CY-" + suffix + "-" + (++_seq), "چرخه تجمیع " + suffix);
        var policyVersionId = await PublishPolicyAsync("AGG-" + suffix + "-" + _seq);
        await _attach.SetAsync(cycleId, policyVersionId);
        await SeedSnapshotAsync(cycleId, first.EmployeeId);
        await SeedAttemptAsync(first.SelfAssessmentId, first.EmployeeId, 60, CycleAt(7), cycleId, EvaluationTypes.Self, first.EmployeeId);
        await SeedAttemptAsync(first.ManagerAssessmentId, first.EmployeeId, managerScore, CycleAt(8), cycleId, EvaluationTypes.Manager, first.ManagerId);
        for (var i = 0; i < first.PeerIds.Count; i++)
            await SeedAttemptAsync(first.PeerAssessmentId, first.EmployeeId, peerScores[i], CycleAt(7).AddMinutes(i), cycleId, EvaluationTypes.Peer, first.PeerIds[i]);

        return first with { CycleId = cycleId, PolicyVersionId = policyVersionId };
    }

    private async Task SeedPotentialAsync(Guid employeeId, double score, Guid cycleId)
    {
        var assessmentId = await SeedAssessmentAsync("pot-run-" + (++_seq), EvaluationAxes.Potential);
        await SeedAttemptAsync(assessmentId, employeeId, score, CycleAt(10), cycleId, EvaluationTypes.Peer);
    }

    private async Task<Guid> PublishPolicyAsync(string code)
    {
        var draft = AggregationPolicyDraft.CreateStartingDraft(code, code);
        draft.MinPeerCount = 3;
        draft.ConfirmLowPeerCount = false;
        return (await _policies.PublishVersionAsync(draft)).VersionId;
    }

    private async Task InsertAggregateAsync(
        Guid employeeId,
        Guid cycleId,
        Guid policyVersionId,
        double? score,
        string status,
        Guid? id = null,
        DateTime? computedAt = null)
    {
        await using var db = _store.Open();
        db.EvaluationAggregates.Add(new EvaluationAggregate
        {
            Id = id ?? Guid.NewGuid(),
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            PolicyVersionId = policyVersionId,
            Score = score,
            Status = status,
            ComputedAt = computedAt ?? DateTime.UtcNow,
            ComputedBy = "ninebox-published-test"
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedSnapshotAsync(Guid cycleId, Guid employeeId)
    {
        await using var db = _store.Open();
        var profile = new JobProfileVersion
        {
            Id = Guid.NewGuid(),
            JobProfileId = Guid.NewGuid(),
            VersionNumber = 1,
            Code = "JP-" + (++_seq),
            Title = "شغل",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 1,
            PublishedAt = DateTime.UtcNow,
            PublishedBy = "test"
        };
        db.JobProfiles.Add(new JobProfile
        {
            Id = profile.JobProfileId,
            Code = profile.Code,
            Title = profile.Title,
            JobFamily = profile.JobFamily,
            CareerTrack = profile.CareerTrack,
            Level = profile.Level,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.JobProfileVersions.Add(profile);
        var snapshot = new EvaluationCycleSnapshot
        {
            Id = Guid.NewGuid(),
            EvaluationCycleId = cycleId,
            TakenAt = DateTime.UtcNow,
            TakenBy = "test"
        };
        db.EvaluationCycleSnapshots.Add(snapshot);
        db.EvaluationCycleEmployeeSnapshots.Add(new EvaluationCycleEmployeeSnapshot
        {
            Id = Guid.NewGuid(),
            CycleSnapshotId = snapshot.Id,
            EmployeeId = employeeId,
            JobProfileVersionId = profile.Id
        });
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
        var emp = SqlitePersonnelStore.NewEmployee($"320000{seq:D4}", $"ninebox-pub-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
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

    private async Task<Guid> SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        double totalScore,
        DateTime submittedAt,
        Guid? cycleId,
        string evaluationType,
        Guid? evaluatorEmployeeId = null,
        DateTime? validUntil = null)
    {
        await using var db = _store.Open();
        var id = Guid.NewGuid();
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
            EvaluationType = evaluationType,
            EvaluatorEmployeeId = evaluatorEmployeeId,
            ValidUntil = validUntil,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> SeedActiveCycleAsync(string code, string title)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "ninebox-published-test"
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

    private static DateTime CycleAt(int month)
        => new(2026, month, 1, 10, 0, 0, DateTimeKind.Utc);

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "ninebox-pub-" + role,
            DisplayName = "نه خانه انتشار",
            Roles = new[] { role }
        });
    }

    private sealed record World(
        Guid CycleId,
        Guid EmployeeId,
        Guid ManagerId,
        IReadOnlyList<Guid> PeerIds,
        Guid PolicyVersionId,
        Guid SelfAssessmentId,
        Guid ManagerAssessmentId,
        Guid PeerAssessmentId,
        Guid PotentialAssessmentId);

    private sealed record PublishedRef(Guid AggregateId, Guid PolicyVersionId, double Score);

    private sealed record CapturedTalent(
        double? PerformanceScore,
        double? PotentialScore,
        TalentBand? PerformanceBand,
        TalentBand? PotentialBand,
        int ValidCycleCount,
        int ValidAttemptCount,
        PlacementStatus PlacementStatus,
        int? BoxNumber,
        IReadOnlyList<TalentPublishedAggregateReference> PerformancePublished,
        IReadOnlyList<TalentPublishedAggregateReference> BasisPublished,
        IReadOnlyList<TalentCountedAttempt> CountedAttempts,
        string SummaryLabel,
        string CardSummaryLabel,
        bool HasUncountedAttempts,
        string? UncountedNotice,
        decimal? CriticalityScore);
}
