using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Read-only coverage and source-disagreement warnings. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentQualityServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentQualityService _quality = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _quality = new AssessmentQualityService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Evaluate_FlagsLowCoverageIncompleteResponsesPeerMinimumAndMissingSource()
    {
        var lowCoverage = AssessmentQualityService.Evaluate(Input(
            minCoverage: 80m,
            minPeer: 3,
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 90, 1, 2, 50m),
                Source(EvaluationTypes.Peer, 70, 3, 3, 100m)
            ]));
        Assert.True(lowCoverage.HasCoverageWarning);
        Assert.Contains(lowCoverage.Sources, item => item.EvaluationType == EvaluationTypes.Manager && item.HasCoverageWarning);
        Assert.Contains("پاسخ معتبر", lowCoverage.Sources.Single(item => item.EvaluationType == EvaluationTypes.Manager).CoverageLabel);

        var incomplete = AssessmentQualityService.Evaluate(Input(
            minCoverage: 0m,
            minPeer: 1,
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Peer, 70, 1, 3, 33.3333m)
            ]));
        Assert.True(incomplete.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer).HasCoverageWarning);
        Assert.True(incomplete.HasCoverageWarning);

        var belowPeer = AssessmentQualityService.Evaluate(Input(
            minCoverage: 0m,
            minPeer: 3,
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Peer, 70, 2, 2, 100m)
            ]));
        Assert.True(belowPeer.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer).HasCoverageWarning);

        var missing = AssessmentQualityService.Evaluate(Input(
            minCoverage: 0m,
            minPeer: 0,
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Manager, null, 0, 1, 0m, missing: true)
            ]));
        Assert.True(missing.Sources.Single(item => item.EvaluationType == EvaluationTypes.Manager).HasCoverageWarning);
        Assert.Equal(1, missing.PresentSourceCount);
        Assert.Equal(2, missing.TotalSourceCount);
        Assert.Equal(1, missing.TotalValidResponses);
        Assert.Equal(2, missing.TotalExpectedResponses);
        Assert.Equal(50m, missing.OverallCoveragePercent);
    }

    [Fact]
    public void Evaluate_DisagreementSpreadPairsThresholdAndInsufficientScores()
    {
        var above = AssessmentQualityService.Evaluate(Input(
            minCoverage: 0m,
            minPeer: 0,
            threshold: 10m,
            sources:
            [
                Source(EvaluationTypes.Self, 70, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 90, 1, 1, 100m),
                Source(EvaluationTypes.Peer, 72, 3, 3, 100m)
            ]));
        Assert.True(above.HasDisagreementWarning);
        Assert.Equal(20m, above.DisagreementSpread);
        Assert.Equal(EvaluationTypes.Manager, above.HighestSourceType);
        Assert.Equal(EvaluationTypes.Self, above.LowestSourceType);
        Assert.Contains(above.DisagreementPairs, item =>
            item.SourceA == EvaluationTypes.Self && item.SourceB == EvaluationTypes.Manager && item.Spread == 20m);
        Assert.Contains(above.DisagreementPairs, item =>
            item.SourceA == EvaluationTypes.Manager && item.SourceB == EvaluationTypes.Peer && item.Spread == 18m);
        Assert.DoesNotContain(above.DisagreementPairs, item =>
            item.SourceA == EvaluationTypes.Self && item.SourceB == EvaluationTypes.Peer);
        Assert.Contains("آستانه", above.DisagreementPairs[0].Label);

        var atThreshold = AssessmentQualityService.Evaluate(Input(
            minCoverage: 0m,
            minPeer: 0,
            threshold: 10m,
            sources:
            [
                Source(EvaluationTypes.Self, 70, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 80, 1, 1, 100m)
            ]));
        Assert.False(atThreshold.HasDisagreementWarning);
        Assert.Empty(atThreshold.DisagreementPairs);

        var noThreshold = AssessmentQualityService.Evaluate(Input(
            minCoverage: 0m,
            minPeer: 0,
            threshold: null,
            sources:
            [
                Source(EvaluationTypes.Self, 10, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 90, 1, 1, 100m)
            ]));
        Assert.False(noThreshold.HasDisagreementWarning);

        var oneScore = AssessmentQualityService.Evaluate(Input(
            minCoverage: 0m,
            minPeer: 0,
            threshold: 5m,
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Manager, null, 0, 1, 0m, missing: true)
            ]));
        Assert.False(oneScore.HasDisagreementWarning);
    }

    [Fact]
    public void Evaluate_SelfScopedPeerPrivacy_RedactsScoreAndExcludesDisagreementPairs()
    {
        var result = AssessmentQualityService.Evaluate(Input(
            minCoverage: 0m,
            minPeer: 3,
            threshold: 10m,
            redactPeer: true,
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 95, 1, 1, 100m),
                Source(EvaluationTypes.Peer, 40, 1, 3, 33.3333m)
            ]));

        var peer = result.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer);
        Assert.True(peer.ScoreRedacted);
        Assert.Null(peer.Score);
        Assert.Equal(AssessmentQualityLabels.LowPeerCoverageNotice, result.LowPeerCoverageNotice);
        Assert.DoesNotContain(result.DisagreementPairs, item =>
            item.SourceA == EvaluationTypes.Peer || item.SourceB == EvaluationTypes.Peer);
        Assert.DoesNotContain("40", string.Join(" ", result.WarningLabels));
        Assert.True(result.HasDisagreementWarning);
        Assert.Equal(15m, result.DisagreementSpread);
    }

    [Fact]
    public async Task EvaluateCycle_EmptyCycleOrNoPolicy_ReturnsZeroWarnings()
    {
        var cycleId = await SeedCycleAsync(attachPolicy: false);
        var empty = await _quality.EvaluateCycleAsync(cycleId);
        Assert.Empty(empty.Employees);
        Assert.Equal(0, empty.EmployeesWithCoverageWarningCount);
        Assert.Equal(0, empty.EmployeesWithDisagreementWarningCount);
        Assert.Equal(0m, empty.AverageOverallCoveragePercent);
        Assert.Equal(AssessmentQualityLabels.EmptyCycleSummary, empty.SummaryLabel);

        var withPolicy = await SeedWorldAsync();
        var noAggregates = await _quality.EvaluateCycleAsync(withPolicy.CycleId);
        Assert.Empty(noAggregates.Employees);
        Assert.Equal(AssessmentQualityLabels.EmptyCycleSummary, noAggregates.SummaryLabel);
    }

    [Fact]
    public async Task EvaluateCycle_PrefersPublishedOverDraftForHr()
    {
        var world = await SeedWorldAsync();
        var publishedAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        var draftAt = new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc);
        await AddAggregateAsync(world, EvaluationAggregateStatuses.Published, publishedAt, 80);
        await AddSourcesAsync(world, publishedAt, self: 80, manager: 82, peer: 81, peerValid: 3, peerExpected: 3);
        await AddAggregateAsync(world, EvaluationAggregateStatuses.Draft, draftAt, 40);
        await AddSourcesAsync(world, draftAt, self: 10, manager: 90, peer: 20, peerValid: 3, peerExpected: 3);

        var summary = await _quality.EvaluateCycleAsync(world.CycleId);
        var row = Assert.Single(summary.Employees);
        Assert.Equal(EvaluationAggregateStatuses.Published, row.AggregateStatus);
        Assert.False(row.HasDisagreementWarning);
        Assert.Equal(80m, row.Sources.Single(item => item.EvaluationType == EvaluationTypes.Self).Score);
    }

    [Fact]
    public async Task EvaluateEmployee_SelfScopedReadsOnlyPublishedAndCannotReadOthersOrCycle()
    {
        var world = await SeedWorldAsync();
        var otherId = await SeedEmployeeAsync("دیگر", "کارمند");
        await AddAggregateAsync(world, EvaluationAggregateStatuses.Draft, DateTime.UtcNow, 70);
        await AddSourcesAsync(world, DateTime.UtcNow, self: 70, manager: 72, peer: 71, peerValid: 3, peerExpected: 3);

        SignIn(AppRoles.Employee, world.EmployeeId);
        Assert.Null(await _quality.EvaluateEmployeeAsync(world.CycleId, world.EmployeeId));

        var publishedAt = DateTime.UtcNow.AddMinutes(1);
        SignIn(AppRoles.Hr);
        await AddAggregateAsync(world, EvaluationAggregateStatuses.Published, publishedAt, 81);
        await AddSourcesAsync(world, publishedAt, self: 80, manager: 82, peer: 81, peerValid: 3, peerExpected: 3);

        SignIn(AppRoles.Employee, world.EmployeeId);
        var own = await _quality.EvaluateEmployeeAsync(world.CycleId, world.EmployeeId);
        Assert.NotNull(own);
        Assert.Equal(EvaluationAggregateStatuses.Published, own!.AggregateStatus);

        var deniedOther = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _quality.EvaluateEmployeeAsync(world.CycleId, otherId));
        Assert.Equal(AssessmentQualityService.EmployeeRoleDeniedMessage, deniedOther.Message);

        var deniedCycle = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _quality.EvaluateCycleAsync(world.CycleId));
        Assert.Equal(AssessmentQualityService.CycleRoleDeniedMessage, deniedCycle.Message);
    }

    [Fact]
    public async Task EvaluateEmployee_SelfScopedPeerPrivacy_HidesRawPeerScore()
    {
        var world = await SeedWorldAsync(minPeer: 3, threshold: 10m);
        var computedAt = DateTime.UtcNow;
        await AddAggregateAsync(world, EvaluationAggregateStatuses.Published, computedAt, 75);
        await AddSourcesAsync(world, computedAt, self: 80, manager: 95, peer: 40, peerValid: 1, peerExpected: 3);

        SignIn(AppRoles.Hr);
        var hr = await _quality.EvaluateEmployeeAsync(world.CycleId, world.EmployeeId);
        Assert.Equal(40m, hr!.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer).Score);

        SignIn(AppRoles.Employee, world.EmployeeId);
        var self = await _quality.EvaluateEmployeeAsync(world.CycleId, world.EmployeeId);
        var peer = self!.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer);
        Assert.Null(peer.Score);
        Assert.True(peer.ScoreRedacted);
        Assert.Equal(AssessmentQualityLabels.LowPeerCoverageNotice, self.LowPeerCoverageNotice);
        Assert.DoesNotContain(self.DisagreementPairs, item =>
            item.SourceA == EvaluationTypes.Peer || item.SourceB == EvaluationTypes.Peer);
        Assert.DoesNotContain(self.Sources, item => item.Score == 40m);
    }

    [Fact]
    public async Task Evaluate_DoesNotMutateAggregatesSourceResultsOrAttempts()
    {
        var world = await SeedWorldAsync();
        var computedAt = DateTime.UtcNow;
        await AddAggregateAsync(world, EvaluationAggregateStatuses.Published, computedAt, 80);
        await AddSourcesAsync(world, computedAt, self: 80, manager: 90, peer: 70, peerValid: 3, peerExpected: 3);
        await AddAttemptAsync(world);

        var before = await CaptureMutableRowsAsync();
        await _quality.EvaluateCycleAsync(world.CycleId);
        await _quality.EvaluateEmployeeAsync(world.CycleId, world.EmployeeId);
        SignIn(AppRoles.Employee, world.EmployeeId);
        await _quality.EvaluateEmployeeAsync(world.CycleId, world.EmployeeId);
        var after = await CaptureMutableRowsAsync();

        Assert.Equal(before.Aggregates, after.Aggregates);
        Assert.Equal(before.Sources, after.Sources);
        Assert.Equal(before.Attempts, after.Attempts);
    }

    [Theory]
    [InlineData(AppRoles.Employee)]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Viewer)]
    public async Task NonHrAdmin_CannotEvaluateCycle(string role)
    {
        SignIn(role);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _quality.EvaluateCycleAsync(Guid.NewGuid()));
        Assert.Equal(AssessmentQualityService.CycleRoleDeniedMessage, denied.Message);
    }

    private static EmployeeQualityInput Input(
        decimal minCoverage,
        int minPeer,
        decimal? threshold = 10m,
        bool redactPeer = false,
        EmployeeQualitySourceInput[]? sources = null)
        => new()
        {
            EmployeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            EmployeeName = "آوا آزمون",
            MinCoveragePercent = minCoverage,
            MinPeerCount = minPeer,
            DisagreementThreshold = threshold,
            RedactLowPeerScore = redactPeer,
            ExpectedSourceTypes = (sources ?? Array.Empty<EmployeeQualitySourceInput>())
                .Select(item => item.EvaluationType)
                .ToArray(),
            Sources = sources ?? Array.Empty<EmployeeQualitySourceInput>()
        };

    private static EmployeeQualitySourceInput Source(
        string type,
        decimal? score,
        int valid,
        int expected,
        decimal coverage,
        bool missing = false)
        => new()
        {
            EvaluationType = type,
            Score = score,
            ValidResponseCount = valid,
            ExpectedResponseCount = expected,
            CoveragePercent = coverage,
            MissingFlag = missing
        };

    private async Task<World> SeedWorldAsync(int minPeer = 3, decimal minCoverage = 0m, decimal? threshold = 10m)
    {
        SignIn(AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync("آوا", "کیفیت");
        var cycleId = await SeedCycleAsync(attachPolicy: false);
        await using var db = _store.Open();
        var policy = new AggregationPolicy
        {
            Id = Guid.NewGuid(),
            Code = "AQ-" + (++_seq),
            Title = "سیاست کیفیت",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "test"
        };
        var version = new AggregationPolicyVersion
        {
            Id = Guid.NewGuid(),
            PolicyId = policy.Id,
            VersionNumber = 1,
            EvaluationTypeScope = "All",
            MinPeerCount = minPeer,
            MinCoveragePercent = minCoverage,
            MissingSourcePolicy = AggregationMissingSourcePolicies.Fail,
            LateResponsePolicy = AggregationLateResponsePolicies.Reject,
            DisagreementThreshold = threshold,
            PublishedAt = DateTime.UtcNow,
            PublishedBy = "test",
            IsImmutable = true
        };
        db.AggregationPolicies.Add(policy);
        db.AggregationPolicyVersions.Add(version);
        db.AggregationPolicySourceWeights.AddRange(
            Weight(version.Id, EvaluationTypes.Self, 20m),
            Weight(version.Id, EvaluationTypes.Manager, 50m),
            Weight(version.Id, EvaluationTypes.Peer, 30m));
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == cycleId);
        cycle.AggregationPolicyVersionId = version.Id;
        await db.SaveChangesAsync();
        return new World(cycleId, employeeId, version.Id);
    }

    private static AggregationPolicySourceWeight Weight(Guid versionId, string type, decimal weight)
        => new()
        {
            Id = Guid.NewGuid(),
            PolicyVersionId = versionId,
            EvaluationType = type,
            WeightPercent = weight
        };

    private async Task<Guid> SeedCycleAsync(bool attachPolicy)
    {
        _ = attachPolicy;
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = "CY-AQ-" + (++_seq),
            Title = "چرخه کیفیت",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "test"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task AddAggregateAsync(World world, string status, DateTime computedAt, double score)
    {
        await using var db = _store.Open();
        db.EvaluationAggregates.Add(new EvaluationAggregate
        {
            Id = Guid.NewGuid(),
            EmployeeId = world.EmployeeId,
            EvaluationCycleId = world.CycleId,
            PolicyVersionId = world.PolicyVersionId,
            Score = score,
            Status = status,
            ComputedAt = computedAt,
            ComputedBy = "test"
        });
        await db.SaveChangesAsync();
    }

    private async Task AddSourcesAsync(
        World world,
        DateTime computedAt,
        decimal self,
        decimal manager,
        decimal peer,
        int peerValid,
        int peerExpected)
    {
        await using var db = _store.Open();
        db.EvaluationSourceResults.AddRange(
            SourceRow(world, EvaluationTypes.Self, self, 1, 1, 100m, computedAt),
            SourceRow(world, EvaluationTypes.Manager, manager, 1, 1, 100m, computedAt),
            SourceRow(world, EvaluationTypes.Peer, peer, peerValid, peerExpected,
                AssessmentQualityService.CoveragePercent(peerValid, peerExpected), computedAt,
                missing: peerValid < 3));
        await db.SaveChangesAsync();
    }

    private static EvaluationSourceResult SourceRow(
        World world,
        string type,
        decimal score,
        int valid,
        int expected,
        decimal coverage,
        DateTime computedAt,
        bool missing = false)
        => new()
        {
            Id = Guid.NewGuid(),
            EmployeeId = world.EmployeeId,
            EvaluationCycleId = world.CycleId,
            PolicyVersionId = world.PolicyVersionId,
            EvaluationType = type,
            Score = (double)score,
            ValidResponseCount = valid,
            ExpectedResponseCount = expected,
            CoveragePercent = coverage,
            MissingFlag = missing,
            ComputedAt = computedAt
        };

    private async Task AddAttemptAsync(World world)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "aq-attempt-" + (++_seq),
            Title = "آزمون کیفیت",
            Category = "عملکرد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            EvaluationAxis = EvaluationAxes.Performance,
            IsActive = true,
            Version = 1,
            Status = AssessmentStatuses.Published
        });
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = world.EmployeeId,
            Status = "Completed",
            StartedAt = new DateTime(2026, 6, 1),
            SubmittedAt = new DateTime(2026, 6, 15),
            TotalScore = 80,
            EvaluationType = EvaluationTypes.Self,
            EvaluationCycleId = world.CycleId,
            EvaluatorEmployeeId = world.EmployeeId
        });
        await db.SaveChangesAsync();
    }

    private async Task<MutableSnapshot> CaptureMutableRowsAsync()
    {
        await using var db = _store.Open();
        var aggregates = await db.EvaluationAggregates.AsNoTracking()
            .OrderBy(item => item.Id)
            .Select(item => item.Id + "|" + item.Status + "|" + item.Score + "|" + item.ComputedAt.Ticks + "|" + item.BreakdownJson)
            .ToListAsync();
        var sources = await db.EvaluationSourceResults.AsNoTracking()
            .OrderBy(item => item.Id)
            .Select(item => item.Id + "|" + item.Score + "|" + item.ValidResponseCount + "|" + item.ExpectedResponseCount
                + "|" + item.CoveragePercent + "|" + item.MissingFlag + "|" + item.ComputedAt.Ticks)
            .ToListAsync();
        var attempts = await db.AssessmentAttempts.AsNoTracking()
            .OrderBy(item => item.AttemptId)
            .Select(item => item.AttemptId + "|" + item.TotalScore + "|" + item.Status + "|" + item.SubmittedAt)
            .ToListAsync();
        return new MutableSnapshot(aggregates, sources, attempts);
    }

    private async Task<Guid> SeedEmployeeAsync(string first, string last)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (3600000000 + n).ToString("0000000000"),
            "quality-m02-" + n + "@example.com");
        employee.FirstName = first;
        employee.LastName = last;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static void SignIn(string role, Guid? employeeId = null)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });

    private sealed record World(Guid CycleId, Guid EmployeeId, Guid PolicyVersionId);

    private sealed record MutableSnapshot(
        IReadOnlyList<string> Aggregates,
        IReadOnlyList<string> Sources,
        IReadOnlyList<string> Attempts);
}
