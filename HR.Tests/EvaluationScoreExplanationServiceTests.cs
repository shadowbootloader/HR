using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Read-only score explanation. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationScoreExplanationServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private EvaluationScoreExplanationService _explanation = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _explanation = new EvaluationScoreExplanationService(_store.Factory());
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
    public void Build_ExplainsPolicyWeightsContributionCoverageDisagreementAndPersianLines()
    {
        var result = EvaluationScoreExplanationService.Build(Input(
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 82, 1, 1, 100m),
                Source(EvaluationTypes.Peer, 81, 3, 3, 100m)
            ],
            threshold: 10m,
            total: 81.3m));

        Assert.Equal("AGG-M06", result.Policy.PolicyCode);
        Assert.Equal(1, result.Policy.VersionNumber);
        Assert.False(result.Policy.WeightsRenormalized);
        var manager = result.Sources.Single(item => item.EvaluationType == EvaluationTypes.Manager);
        Assert.Equal(50m, manager.ConfiguredWeightPercent);
        Assert.Equal(50m, manager.EffectiveWeightPercent);
        Assert.Equal(82m, manager.RawScore);
        Assert.Equal(41m, manager.WeightedContribution);
        Assert.Equal(81.3m, result.TotalScore);
        Assert.Contains(result.ExplanationLines, line => line.Contains("سیاست AGG-M06", StringComparison.Ordinal));
        Assert.Contains(result.ExplanationLines, line => line.Contains("نمره کل نهایی", StringComparison.Ordinal));
        Assert.Contains(result.ExplanationLines, line => line.Contains("× وزن مؤثر", StringComparison.Ordinal));
        Assert.False(result.Quality.HasDisagreementWarning);
        Assert.Equal(100m, result.OverallCoveragePercent);
    }

    [Fact]
    public void Build_RenormalizesEffectiveWeightsWhenASourceIsMissing()
    {
        var result = EvaluationScoreExplanationService.Build(Input(
            missingPolicy: AggregationMissingSourcePolicies.Redistribute,
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 90, 1, 1, 100m),
                Source(EvaluationTypes.Peer, null, 0, 3, 0m, missing: true)
            ],
            effective: new Dictionary<string, decimal>(StringComparer.Ordinal)
            {
                [EvaluationTypes.Self] = 28.5714m,
                [EvaluationTypes.Manager] = 71.4286m
            },
            total: 87.14m));

        Assert.True(result.Policy.WeightsRenormalized);
        var peer = result.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer);
        Assert.True(peer.Missing);
        Assert.Null(peer.RawScore);
        Assert.Null(peer.WeightedContribution);
        Assert.Equal(0m, peer.EffectiveWeightPercent);
        var self = result.Sources.Single(item => item.EvaluationType == EvaluationTypes.Self);
        Assert.Equal(20m, self.ConfiguredWeightPercent);
        Assert.Equal(28.5714m, self.EffectiveWeightPercent);
        Assert.Equal(Math.Round(80m * 28.5714m / 100m, 2, MidpointRounding.AwayFromZero), self.WeightedContribution);
        Assert.Contains(result.ExplanationLines, line => line.Contains("دوباره توزیع", StringComparison.Ordinal));
        Assert.True(result.Quality.HasCoverageWarning);
    }

    [Fact]
    public void Build_WalksAppealAndCalibrationProvenanceAndStopsOnCycles()
    {
        var publishedId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var appealId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var calibrationId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var loopId = Guid.Parse("44444444-4444-4444-4444-444444444444");

        var published = Aggregate(publishedId, EvaluationAggregateStatuses.Superseded, 80m, previous: null);
        var appeal = Aggregate(
            appealId,
            EvaluationAggregateStatuses.Superseded,
            86m,
            previous: publishedId,
            kind: AppealResultVersioning.AppealKind,
            appeal: 17,
            previousScore: 80m,
            adjusted: 86m,
            reason: "اعتراض پذیرفته شد",
            approvedBy: "کمیته اعتراض",
            correctionBy: "hr");
        var calibration = Aggregate(
            calibrationId,
            EvaluationAggregateStatuses.Published,
            88m,
            previous: appealId,
            kind: AppealResultVersioning.CalibrationKind,
            previousScore: 86m,
            adjusted: 88m,
            reason: "کالیبراسیون کمیته",
            approvedBy: "کمیته کالیبراسیون",
            correctionBy: "admin",
            publishedBy: "admin");
        var loop = Aggregate(loopId, EvaluationAggregateStatuses.Superseded, 70m, previous: loopId);

        var result = EvaluationScoreExplanationService.Build(Input(
            head: calibration,
            aggregates: [published, appeal, calibration, loop],
            total: 88m,
            viewerIsHr: true));

        Assert.Equal(3, result.VersionChain.Count);
        Assert.Equal(calibrationId, result.VersionChain[0].AggregateId);
        Assert.Equal(AppealResultVersioning.CalibrationKind, result.VersionChain[0].CorrectionKind);
        Assert.Equal("کمیته کالیبراسیون", result.VersionChain[0].CorrectionApprovedBy);
        Assert.Equal("admin", result.VersionChain[0].CorrectionBy);
        Assert.Equal(appealId, result.VersionChain[1].AggregateId);
        Assert.Equal(17, result.VersionChain[1].CorrectionAppealId);
        Assert.Equal("کمیته اعتراض", result.VersionChain[1].CorrectionApprovedBy);
        Assert.Equal("hr", result.VersionChain[1].CorrectionBy);
        Assert.Equal(publishedId, result.VersionChain[2].AggregateId);
        Assert.Contains(result.ExplanationLines, line => line.Contains("کالیبراسیون", StringComparison.Ordinal));
        Assert.Contains(result.ExplanationLines, line => line.Contains("۸۶", StringComparison.Ordinal) || line.Contains("86", StringComparison.Ordinal));

        var looped = EvaluationScoreExplanationService.Build(Input(
            head: loop,
            aggregates: [loop],
            total: 70m));
        Assert.Single(looped.VersionChain);
        Assert.Equal(loopId, looped.VersionChain[0].AggregateId);
    }

    [Fact]
    public void Build_SelfScopedRedactsPeerAndHidesUsernamesAndAttemptIds()
    {
        var attemptId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var head = Aggregate(
            Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            EvaluationAggregateStatuses.Published,
            75m,
            publishedBy: "hr-user");
        var result = EvaluationScoreExplanationService.Build(Input(
            head: head,
            viewerIsHr: false,
            minPeer: 3,
            threshold: 10m,
            sources:
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 95, 1, 1, 100m),
                Source(EvaluationTypes.Peer, 40, 1, 3, 33.3333m)
            ],
            components:
            [
                new EvaluationScoreExplanationComponentInput
                {
                    AttemptId = attemptId,
                    EvaluationType = EvaluationTypes.Peer,
                    Score = 40m,
                    Included = false,
                    ReasonCode = EvaluationAggregationCalculator.LateRejectedCode
                },
                new EvaluationScoreExplanationComponentInput
                {
                    AttemptId = Guid.NewGuid(),
                    EvaluationType = EvaluationTypes.Peer,
                    Score = 41m,
                    Included = false,
                    ReasonCode = EvaluationAggregationCalculator.LateRejectedCode
                }
            ],
            total: 75m));

        Assert.Null(result.PublishedBy);
        var peer = result.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer);
        Assert.True(peer.IsRedactedForConfidentiality);
        Assert.Null(peer.RawScore);
        Assert.Null(peer.WeightedContribution);
        Assert.Equal(AssessmentQualityLabels.LowPeerCoverageNotice, result.LowPeerNotice);
        Assert.DoesNotContain(result.DisagreementPairs, item =>
            item.SourceA == EvaluationTypes.Peer || item.SourceB == EvaluationTypes.Peer);
        Assert.All(result.ExcludedAttempts, item => Assert.Null(item.AttemptId));
        Assert.All(result.ExcludedAttempts, item => Assert.Null(item.Score));
        var grouped = Assert.Single(result.ExcludedAttempts);
        Assert.Equal(2, grouped.Count);
        Assert.DoesNotContain(attemptId.ToString(), string.Join(" ", result.ExplanationLines), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hr-user", string.Join(" ", result.VersionChain.Select(item => item.TimelineLabel + item.PublishedBy)));
        Assert.All(result.VersionChain, item =>
        {
            Assert.Null(item.PublishedBy);
            Assert.Null(item.CorrectionBy);
            Assert.Null(item.CorrectionApprovedBy);
        });
    }

    [Fact]
    public async Task Explain_HrSeesDraftPublishedSupersededUsernamesAndAttemptIds()
    {
        var world = await SeedWorldAsync();
        var publishedAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        var draftAt = new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc);
        var supersededAt = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);
        var excludedAttempt = Guid.NewGuid();
        var supersededId = await AddAggregateAsync(
            world,
            EvaluationAggregateStatuses.Superseded,
            supersededAt,
            70,
            publishedBy: "publisher-old");
        var publishedId = await AddAggregateAsync(
            world,
            EvaluationAggregateStatuses.Published,
            publishedAt,
            82,
            publishedBy: "publisher-hr",
            previous: supersededId,
            excludedAttempt: excludedAttempt);
        await AddSourcesAsync(world, publishedAt, self: 80, manager: 84, peer: 81, peerValid: 3, peerExpected: 3);
        var draftId = await AddAggregateAsync(
            world,
            EvaluationAggregateStatuses.Draft,
            draftAt,
            60,
            publishedBy: null);

        var published = await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId);
        Assert.NotNull(published);
        Assert.Equal(publishedId, published!.AggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Published, published.Status);
        Assert.Equal("publisher-hr", published.PublishedBy);
        Assert.Contains(published.ExcludedAttempts, item => item.AttemptId == excludedAttempt);

        var draft = await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId, draftId);
        Assert.NotNull(draft);
        Assert.Equal(draftId, draft!.AggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Draft, draft.Status);

        var superseded = await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId, supersededId);
        Assert.NotNull(superseded);
        Assert.Equal(supersededId, superseded!.AggregateId);
        Assert.Equal("publisher-old", superseded.PublishedBy);

        var cycles = await _explanation.ListExplainableCyclesAsync(world.EmployeeId);
        Assert.Contains(cycles, item => item.CycleId == world.CycleId && item.AggregateId == publishedId);
        Assert.True(EvaluationScoreExplanationService.CanOpenScreen);
    }

    [Fact]
    public async Task Explain_SelfScopedSeesOnlyPublishedAndRedactsPeer()
    {
        var world = await SeedWorldAsync(minPeer: 3, threshold: 10m);
        var draftAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        var publishedAt = new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc);
        var excludedAttempt = Guid.NewGuid();
        var draftId = await AddAggregateAsync(world, EvaluationAggregateStatuses.Draft, draftAt, 60);
        await AddSourcesAsync(world, draftAt, self: 10, manager: 90, peer: 20, peerValid: 3, peerExpected: 3);

        SignIn(AppRoles.Employee, world.EmployeeId);
        Assert.True(EvaluationScoreExplanationService.CanOpenScreen);
        Assert.Null(await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId));
        Assert.Null(await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId, draftId));
        Assert.Empty(await _explanation.ListExplainableCyclesAsync(world.EmployeeId));

        SignIn(AppRoles.Hr);
        var publishedId = await AddAggregateAsync(
            world,
            EvaluationAggregateStatuses.Published,
            publishedAt,
            75,
            publishedBy: "secret-hr",
            excludedAttempt: excludedAttempt,
            correctionBy: "secret-hr",
            approvedBy: "committee",
            self: 80,
            manager: 95,
            peer: 40,
            peerValid: 1,
            peerExpected: 3);
        await AddSourcesAsync(world, publishedAt, self: 80, manager: 95, peer: 40, peerValid: 1, peerExpected: 3);

        SignIn(AppRoles.Employee, world.EmployeeId);
        var own = await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId);
        Assert.NotNull(own);
        Assert.Equal(publishedId, own!.AggregateId);
        Assert.Null(own.PublishedBy);
        Assert.Null(await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId, draftId));
        var peer = own.Sources.Single(item => item.EvaluationType == EvaluationTypes.Peer);
        Assert.Null(peer.RawScore);
        Assert.Null(peer.WeightedContribution);
        Assert.True(peer.IsRedactedForConfidentiality);
        Assert.DoesNotContain(own.DisagreementPairs, item =>
            item.SourceA == EvaluationTypes.Peer || item.SourceB == EvaluationTypes.Peer);
        Assert.All(own.ExcludedAttempts, item => Assert.Null(item.AttemptId));
        Assert.DoesNotContain(own.ExcludedAttempts, item => item.AttemptId == excludedAttempt);
        Assert.All(own.VersionChain, item =>
        {
            Assert.Null(item.PublishedBy);
            Assert.Null(item.CorrectionBy);
            Assert.Null(item.CorrectionApprovedBy);
            Assert.NotEqual(EvaluationAggregateStatuses.Draft, item.Status);
        });

        var cycles = await _explanation.ListExplainableCyclesAsync(world.EmployeeId);
        var option = Assert.Single(cycles);
        Assert.Equal(publishedId, option.AggregateId);
        Assert.Equal(EvaluationAggregateStatuses.Published, option.AggregateStatus);
    }

    [Fact]
    public async Task Explain_UnauthorizedCrossEmployeeAccess_ThrowsAndAuditsBothMethods()
    {
        var world = await SeedWorldAsync();
        var otherId = await SeedEmployeeAsync("دیگر", "کارمند");
        await AddAggregateAsync(world, EvaluationAggregateStatuses.Published, DateTime.UtcNow, 80);
        var logger = new CapturingAuditLogger();
        EncryptedAudit.Current = logger;

        SignIn(AppRoles.Employee, otherId);
        var deniedExplain = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId));
        Assert.Equal(EvaluationScoreExplanationService.RoleDeniedMessage, deniedExplain.Message);
        var deniedList = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _explanation.ListExplainableCyclesAsync(world.EmployeeId));
        Assert.Equal(EvaluationScoreExplanationService.RoleDeniedMessage, deniedList.Message);
        Assert.Contains(logger.Writes, item =>
            item.Outcome == "denied"
            && item.Operation == "EvaluationScoreExplanationService.RequireEmployeeRole");
        Assert.Equal(2, logger.Writes.Count(item => item.Outcome == "denied"));
    }

    [Fact]
    public async Task Explain_DoesNotMutateAggregatesSourceResultsOrAttempts()
    {
        var world = await SeedWorldAsync();
        var computedAt = DateTime.UtcNow;
        await AddAggregateAsync(world, EvaluationAggregateStatuses.Published, computedAt, 80);
        await AddSourcesAsync(world, computedAt, self: 80, manager: 90, peer: 70, peerValid: 3, peerExpected: 3);
        await AddAttemptAsync(world);

        var before = await CaptureMutableRowsAsync();
        await _explanation.ListExplainableCyclesAsync(world.EmployeeId);
        await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId);
        SignIn(AppRoles.Employee, world.EmployeeId);
        await _explanation.ListExplainableCyclesAsync(world.EmployeeId);
        await _explanation.ExplainEmployeeCycleAsync(world.CycleId, world.EmployeeId);
        var after = await CaptureMutableRowsAsync();

        Assert.Equal(before.Aggregates, after.Aggregates);
        Assert.Equal(before.Sources, after.Sources);
        Assert.Equal(before.Attempts, after.Attempts);
    }

    [Fact]
    public void PageAndNavigation_AreWiredWithoutRestrictedFileEdits()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationScoreExplanationPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationScoreExplanationPage.xaml.cs"));
        var main = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var mainXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var centerXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml"));
        var centerCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));
        var aggregationXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationAggregationPage.xaml"));
        var aggregationCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationAggregationPage.xaml.cs"));
        var service = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "EvaluationScoreExplanationService.cs"));
        var careerXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CareerDevelopmentPage.xaml"));
        var careerCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CareerDevelopmentPage.xaml.cs"));

        Assert.Contains("توضیح نمره ارزیابی", xaml);
        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("_loadSeq", code);
        Assert.Contains("++_loadSeq", code);
        Assert.Contains("Guid? initialCycleId = null", code);
        Assert.Contains("Guid? initialAggregateId = null", code);
        Assert.Contains("EvaluationScoreExplanationPage => EvaluationScoreExplanationService.CanOpenScreen", main);
        Assert.Contains("EvaluationScoreExplanationPage => \"توضیح نمره ارزیابی\"", main);
        Assert.DoesNotContain("EvaluationScoreExplanationPage", mainXaml);
        Assert.Contains("توضیح نمره نهایی", centerXaml);
        Assert.Contains("new EvaluationScoreExplanationPage(_dbContextFactory, employeeId)", centerCode);
        Assert.Contains("مشاهده توضیح نمره", aggregationXaml);
        Assert.Contains("new EvaluationScoreExplanationPage(", aggregationCode);
        Assert.Contains("_displayedAggregateId", aggregationCode);
        Assert.Contains("AsNoTracking()", service);
        Assert.DoesNotContain("SaveChanges", service);
        Assert.DoesNotContain("EvaluationScoreExplanationPage", careerXaml);
        Assert.DoesNotContain("EvaluationScoreExplanationPage", careerCode);
    }

    private static EvaluationScoreExplanationInput Input(
        EvaluationScoreExplanationSourceInput[]? sources = null,
        EvaluationScoreExplanationComponentInput[]? components = null,
        Dictionary<string, decimal>? effective = null,
        EvaluationScoreExplanationAggregateInput? head = null,
        EvaluationScoreExplanationAggregateInput[]? aggregates = null,
        decimal? threshold = 10m,
        int minPeer = 3,
        string missingPolicy = AggregationMissingSourcePolicies.Fail,
        decimal total = 81.3m,
        bool viewerIsHr = true)
    {
        var selected = head ?? Aggregate(
            Guid.Parse("99999999-9999-9999-9999-999999999999"),
            EvaluationAggregateStatuses.Published,
            total,
            publishedBy: "hr");
        return new EvaluationScoreExplanationInput
        {
            CycleId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"),
            CycleName = "چرخه توضیح",
            EmployeeId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
            EmployeeName = "آوا توضیح",
            ViewerIsHr = viewerIsHr,
            Head = selected,
            Aggregates = aggregates ?? [selected],
            Policy = new EvaluationScoreExplanationPolicyInput
            {
                PolicyVersionId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"),
                PolicyCode = "AGG-M06",
                VersionNumber = 1,
                MinPeerCount = minPeer,
                MinCoveragePercent = 0m,
                MissingSourcePolicy = missingPolicy,
                LateResponsePolicy = AggregationLateResponsePolicies.Reject,
                DisagreementThreshold = threshold
            },
            Weights =
            [
                new() { EvaluationType = EvaluationTypes.Self, WeightPercent = 20m },
                new() { EvaluationType = EvaluationTypes.Manager, WeightPercent = 50m },
                new() { EvaluationType = EvaluationTypes.Peer, WeightPercent = 30m }
            ],
            Sources = sources ??
            [
                Source(EvaluationTypes.Self, 80, 1, 1, 100m),
                Source(EvaluationTypes.Manager, 82, 1, 1, 100m),
                Source(EvaluationTypes.Peer, 81, 3, 3, 100m)
            ],
            Components = components ?? Array.Empty<EvaluationScoreExplanationComponentInput>(),
            EffectiveWeights = effective ?? new Dictionary<string, decimal>(StringComparer.Ordinal)
            {
                [EvaluationTypes.Self] = 20m,
                [EvaluationTypes.Manager] = 50m,
                [EvaluationTypes.Peer] = 30m
            }
        };
    }

    private static EvaluationScoreExplanationSourceInput Source(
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
            Missing = missing
        };

    private static EvaluationScoreExplanationAggregateInput Aggregate(
        Guid id,
        string status,
        decimal score,
        Guid? previous = null,
        string? kind = null,
        int? appeal = null,
        decimal? previousScore = null,
        decimal? adjusted = null,
        string? reason = null,
        string? approvedBy = null,
        string? correctionBy = null,
        string? publishedBy = null)
        => new()
        {
            Id = id,
            Status = status,
            Score = score,
            ComputedAtUtc = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc),
            PreviousAggregateId = previous,
            PublishedBy = publishedBy,
            PublishedAtUtc = status == EvaluationAggregateStatuses.Draft ? null : new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc),
            CorrectionKind = kind,
            CorrectionAppealId = appeal,
            PreviousScore = previousScore,
            AdjustedScore = adjusted,
            CorrectionReason = reason,
            CorrectionApprovedBy = approvedBy,
            CorrectionBy = correctionBy,
            CorrectionAtUtc = kind == null ? null : new DateTime(2026, 6, 3, 8, 0, 0, DateTimeKind.Utc)
        };

    private async Task<World> SeedWorldAsync(int minPeer = 3, decimal minCoverage = 0m, decimal? threshold = 10m)
    {
        SignIn(AppRoles.Hr);
        var employeeId = await SeedEmployeeAsync("آوا", "توضیح");
        var cycleId = await SeedCycleAsync();
        await using var db = _store.Open();
        var policy = new AggregationPolicy
        {
            Id = Guid.NewGuid(),
            Code = "M06-" + (++_seq),
            Title = "سیاست توضیح",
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

    private async Task<Guid> SeedCycleAsync()
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = "CY-M06-" + (++_seq),
            Title = "چرخه توضیح نمره",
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

    private async Task<Guid> AddAggregateAsync(
        World world,
        string status,
        DateTime computedAt,
        double score,
        string? publishedBy = "publisher",
        Guid? previous = null,
        Guid? excludedAttempt = null,
        string? correctionBy = null,
        string? approvedBy = null,
        decimal self = 80,
        decimal manager = 90,
        decimal peer = 70,
        int peerValid = 3,
        int peerExpected = 3)
    {
        var id = Guid.NewGuid();
        var document = new EvaluationAggregationBreakdownDocument
        {
            Version = EvaluationAggregationBreakdown.CurrentVersion,
            PolicyVersionId = world.PolicyVersionId,
            Policy = new EvaluationAggregationBreakdownPolicy
            {
                Code = "M06",
                VersionNumber = 1,
                MinPeerCount = 3,
                MinCoveragePercent = 0m,
                MissingSourcePolicy = AggregationMissingSourcePolicies.Fail,
                LateResponsePolicy = AggregationLateResponsePolicies.Reject,
                DisagreementThreshold = 10m,
                Sources =
                [
                    new() { EvaluationType = EvaluationTypes.Self, WeightPercent = 20m },
                    new() { EvaluationType = EvaluationTypes.Manager, WeightPercent = 50m },
                    new() { EvaluationType = EvaluationTypes.Peer, WeightPercent = 30m }
                ]
            },
            EffectiveWeights = new Dictionary<string, decimal>(StringComparer.Ordinal)
            {
                [EvaluationTypes.Self] = 20m,
                [EvaluationTypes.Manager] = 50m,
                [EvaluationTypes.Peer] = 30m
            },
            Sources =
            [
                BreakdownSource(EvaluationTypes.Self, self, 1, 1, 100m, false),
                BreakdownSource(EvaluationTypes.Manager, manager, 1, 1, 100m, false),
                BreakdownSource(
                    EvaluationTypes.Peer,
                    peer,
                    peerValid,
                    peerExpected,
                    AssessmentQualityService.CoveragePercent(peerValid, peerExpected),
                    peerValid < 3)
            ],
            Components = excludedAttempt is Guid attempt
                ?
                [
                    new EvaluationAggregationBreakdownComponent
                    {
                        AttemptId = attempt,
                        EvaluationType = EvaluationTypes.Peer,
                        Score = 40m,
                        Included = false,
                        ReasonCode = EvaluationAggregationCalculator.LateRejectedCode
                    }
                ]
                : [],
            TotalScore = (decimal)score,
            PublishedBy = publishedBy,
            PublishedAt = status == EvaluationAggregateStatuses.Draft ? null : computedAt,
            PreviousAggregateId = previous,
            CorrectionBy = correctionBy,
            CorrectionApprovedBy = approvedBy,
            CorrectionKind = correctionBy == null ? null : AppealResultVersioning.CalibrationKind,
            PreviousScore = correctionBy == null ? null : 70m,
            AdjustedScore = correctionBy == null ? null : (decimal)score,
            CorrectionReason = correctionBy == null ? null : "اصلاح",
            CorrectionAtUtc = correctionBy == null ? null : computedAt
        };

        await using var db = _store.Open();
        db.EvaluationAggregates.Add(new EvaluationAggregate
        {
            Id = id,
            EmployeeId = world.EmployeeId,
            EvaluationCycleId = world.CycleId,
            PolicyVersionId = world.PolicyVersionId,
            Score = score,
            Status = status,
            ComputedAt = computedAt,
            ComputedBy = "test",
            PreviousAggregateId = previous,
            BreakdownJson = EvaluationAggregationBreakdown.Write(document)
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static EvaluationAggregationBreakdownSource BreakdownSource(
        string type,
        decimal score,
        int valid,
        int expected,
        decimal coverage,
        bool missing)
        => new()
        {
            EvaluationType = type,
            Score = score,
            ValidResponseCount = valid,
            ExpectedResponseCount = expected,
            CoveragePercent = coverage,
            Missing = missing
        };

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
            Code = "m06-attempt-" + (++_seq),
            Title = "آزمون توضیح",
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
            (3700000000 + n).ToString("0000000000"),
            "explain-m06-" + n + "@example.com");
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

    private sealed record World(Guid CycleId, Guid EmployeeId, Guid PolicyVersionId);

    private sealed record MutableSnapshot(
        IReadOnlyList<string> Aggregates,
        IReadOnlyList<string> Sources,
        IReadOnlyList<string> Attempts);

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Writes { get; } = new();

        public EncryptedLoggingStatus GetStatus() => new();

        public void Write(EncryptedAuditWrite entry) => Writes.Add(entry);

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void ReloadSettings()
        {
        }

        public void Dispose()
        {
        }
    }
}
