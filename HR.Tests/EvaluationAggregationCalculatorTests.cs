using System.Text.Json;
using HR.Data.Entities;
using HR.Services.Assessments;

namespace HR.Tests;

/// <summary>
/// Pure aggregation calculator: exclusions, weighting, coverage, missing sources, and order independence.
/// Expected numbers are written by hand.
/// </summary>
public class EvaluationAggregationCalculatorTests
{
    private static readonly Guid[] OwnAccounts = Array.Empty<Guid>();
    private static readonly Guid EmployeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid PeerA = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid PeerB = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid ManagerId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid AssessmentSelf = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid AssessmentManager = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid AssessmentPeer = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid AssessmentPeerB = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid AssessmentPeerC = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid PeerC = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private static readonly Guid PeerD = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
    private static readonly DateTime CycleEnd = new(2026, 6, 30);
    private static readonly DateTime OnTime = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void StartingPolicy_SelfManagerTwoPeers_HandComputedTotal()
    {
        var result = EvaluationAggregationCalculator.Compute(
            StartingPolicy(),
            CycleEnd,
            new[]
            {
                Attempt("10000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId),
                Attempt("10000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 90, ManagerId),
                Attempt("10000000-0000-0000-0000-000000000003", AssessmentPeer, EvaluationTypes.Peer, 70, PeerA),
                Attempt("10000000-0000-0000-0000-000000000004", AssessmentPeer, EvaluationTypes.Peer, 60, PeerB)
            },
            new[]
            {
                Assignment(AssessmentSelf, EvaluationTypes.Self, EmployeeId),
                Assignment(AssessmentManager, EvaluationTypes.Manager, ManagerId),
                Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerA),
                Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerB)
            }, OwnAccounts);

        // Peer = (70 + 60) / 2 = 65
        // Total = 0.20*80 + 0.50*90 + 0.30*65 = 16 + 45 + 19.5 = 80.5
        Assert.Equal(80.5m, result.TotalScore);
        Assert.True(result.IsPublishable);
        Assert.False(result.HasDisagreement);
        Assert.Equal(2, result.DistinctValidPeerAssessorCount);
        Assert.Equal(80m, Source(result, EvaluationTypes.Self).Score);
        Assert.Equal(90m, Source(result, EvaluationTypes.Manager).Score);
        Assert.Equal(65m, Source(result, EvaluationTypes.Peer).Score);
        Assert.Equal(100m, Source(result, EvaluationTypes.Peer).CoveragePercent);
        Assert.All(result.Components, item => Assert.True(item.Included));
        Assert.Equal(20m, Component(result, "10000000-0000-0000-0000-000000000001").WeightApplied);
        Assert.Equal(50m, Component(result, "10000000-0000-0000-0000-000000000002").WeightApplied);
        Assert.Equal(15m, Component(result, "10000000-0000-0000-0000-000000000003").WeightApplied);
        Assert.Equal(15m, Component(result, "10000000-0000-0000-0000-000000000004").WeightApplied);
        Assert.Equal(100m, result.Components.Sum(item => item.WeightApplied ?? 0m));
        AssertNoAssessorLeak(result);
    }

    [Fact]
    public void PeerWithTwoForms_AveragesAssessorFirst_DoesNotCountTwice()
    {
        var result = EvaluationAggregationCalculator.Compute(
            StartingPolicy(),
            CycleEnd,
            new[]
            {
                Attempt("20000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId),
                Attempt("20000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 90, ManagerId),
                Attempt("20000000-0000-0000-0000-000000000003", AssessmentPeer, EvaluationTypes.Peer, 70, PeerA),
                Attempt("20000000-0000-0000-0000-000000000004", AssessmentPeerB, EvaluationTypes.Peer, 90, PeerA),
                Attempt("20000000-0000-0000-0000-000000000005", AssessmentPeer, EvaluationTypes.Peer, 60, PeerB)
            },
            new[]
            {
                Assignment(AssessmentSelf, EvaluationTypes.Self, EmployeeId),
                Assignment(AssessmentManager, EvaluationTypes.Manager, ManagerId),
                Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerA),
                Assignment(AssessmentPeerB, EvaluationTypes.Peer, PeerA),
                Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerB)
            }, OwnAccounts);

        // Peer A forms 70 and 90 -> 80; Peer B 60; source = (80 + 60) / 2 = 70
        // Flat average would be (70+90+60)/3 = 73.333...
        // Total = 16 + 45 + 0.30*70 = 82
        Assert.Equal(70m, Source(result, EvaluationTypes.Peer).Score);
        Assert.Equal(82m, result.TotalScore);
        Assert.Equal(2, result.DistinctValidPeerAssessorCount);
        Assert.Equal(7.5m, Component(result, "20000000-0000-0000-0000-000000000003").WeightApplied);
        Assert.Equal(7.5m, Component(result, "20000000-0000-0000-0000-000000000004").WeightApplied);
        Assert.Equal(15m, Component(result, "20000000-0000-0000-0000-000000000005").WeightApplied);
    }

    [Fact]
    public void PeerMinimum_OneAssessor_MarksPeerMissing()
    {
        var result = EvaluationAggregationCalculator.Compute(
            StartingPolicy(),
            CycleEnd,
            new[]
            {
                Attempt("30000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId),
                Attempt("30000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 90, ManagerId),
                Attempt("30000000-0000-0000-0000-000000000003", AssessmentPeer, EvaluationTypes.Peer, 70, PeerA)
            },
            new[]
            {
                Assignment(AssessmentSelf, EvaluationTypes.Self, EmployeeId),
                Assignment(AssessmentManager, EvaluationTypes.Manager, ManagerId),
                Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerA)
            }, OwnAccounts);

        var peer = Source(result, EvaluationTypes.Peer);
        Assert.True(peer.Missing);
        Assert.Null(peer.Score);
        Assert.Contains(EvaluationAggregationCalculator.MissingPeerMinimumCode, peer.MissingReasonCodes);
        Assert.Equal(1, result.DistinctValidPeerAssessorCount);
        Assert.Null(result.TotalScore);
        Assert.False(result.IsPublishable);
        Assert.False(Component(result, "30000000-0000-0000-0000-000000000003").Included);
        Assert.Equal(EvaluationAggregationCalculator.SourceMissingCode,
            Component(result, "30000000-0000-0000-0000-000000000003").ExcludeReasonCode);
        Assert.All(result.Components, item => Assert.Null(item.WeightApplied));
    }

    [Fact]
    public void Coverage_AtLimit_IsNotMissing()
    {
        var result = ComputePeerCoverage(minCoverage: 50m, expectedAssignments: 2, validResults: 1);
        var peer = Source(result, EvaluationTypes.Peer);
        Assert.Equal(50m, peer.CoveragePercent);
        Assert.False(peer.Missing);
        Assert.Equal(80m, result.TotalScore);
    }

    [Fact]
    public void Coverage_BelowLimit_MarksSourceMissing()
    {
        var result = ComputePeerCoverage(minCoverage: 50m, expectedAssignments: 3, validResults: 1);
        var peer = Source(result, EvaluationTypes.Peer);
        // 1 / 3 * 100 = 33.333... which is below 50
        Assert.Equal(100m / 3m, peer.CoveragePercent);
        Assert.True(peer.Missing);
        Assert.Contains(EvaluationAggregationCalculator.MissingCoverageCode, peer.MissingReasonCodes);
        Assert.Null(peer.Score);
        Assert.Null(result.TotalScore);
    }

    [Fact]
    public void Coverage_AboveLimit_IsNotMissing()
    {
        var result = ComputePeerCoverage(minCoverage: 50m, expectedAssignments: 1, validResults: 1);
        var peer = Source(result, EvaluationTypes.Peer);
        Assert.Equal(100m, peer.CoveragePercent);
        Assert.False(peer.Missing);
        Assert.Equal(80m, result.TotalScore);
    }

    [Fact]
    public void Coverage_NoAssignments_WithValidResult_Is100()
    {
        var policy = StartingPolicy();
        policy.MinCoveragePercent = 100m;
        var result = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("50000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId),
                Attempt("50000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 90, ManagerId),
                Attempt("50000000-0000-0000-0000-000000000003", AssessmentPeer, EvaluationTypes.Peer, 70, PeerA),
                Attempt("50000000-0000-0000-0000-000000000004", AssessmentPeer, EvaluationTypes.Peer, 60, PeerB)
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);

        Assert.Equal(100m, Source(result, EvaluationTypes.Self).CoveragePercent);
        Assert.Equal(0, Source(result, EvaluationTypes.Self).ExpectedResponseCount);
        Assert.Equal(80.5m, result.TotalScore);
    }

    [Fact]
    public void MissingSource_FailSkipRedistributeAndAllMissing()
    {
        var attempts = new[]
        {
            Attempt("60000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId),
            Attempt("60000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 90, ManagerId)
        };
        var assignments = new[]
        {
            Assignment(AssessmentSelf, EvaluationTypes.Self, EmployeeId),
            Assignment(AssessmentManager, EvaluationTypes.Manager, ManagerId),
            Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerA),
            Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerB)
        };

        var fail = StartingPolicy();
        var failResult = EvaluationAggregationCalculator.Compute(fail, CycleEnd, attempts, assignments, OwnAccounts);
        Assert.Null(failResult.TotalScore);
        Assert.False(failResult.IsPublishable);
        Assert.True(Source(failResult, EvaluationTypes.Peer).Missing);
        Assert.Contains(EvaluationAggregationCalculator.MissingNoValidResultCode,
            Source(failResult, EvaluationTypes.Peer).MissingReasonCodes);

        // Remaining Self 20 + Manager 50 = 70; rescale to 100.
        // Total = (20/70)*80 + (50/70)*90 = 1600/70 + 4500/70 = 6100/70 = 87.142... -> 87.14
        var skip = StartingPolicy();
        skip.MissingSourcePolicy = AggregationMissingSourcePolicies.Skip;
        var skipResult = EvaluationAggregationCalculator.Compute(skip, CycleEnd, attempts, assignments, OwnAccounts);
        Assert.Equal(87.14m, skipResult.TotalScore);
        Assert.True(skipResult.IsPublishable);

        var redistribute = StartingPolicy();
        redistribute.MissingSourcePolicy = AggregationMissingSourcePolicies.Redistribute;
        var redistributeResult = EvaluationAggregationCalculator.Compute(redistribute, CycleEnd, attempts, assignments, OwnAccounts);
        Assert.Equal(87.14m, redistributeResult.TotalScore);
        Assert.Equal(skipResult.TotalScore, redistributeResult.TotalScore);

        var allMissing = EvaluationAggregationCalculator.Compute(
            skip,
            CycleEnd,
            Array.Empty<AggregationAttemptInput>(),
            assignments, OwnAccounts);
        Assert.Null(allMissing.TotalScore);
        Assert.False(allMissing.IsPublishable);
    }

    [Fact]
    public void Disagreement_ExactlyAtThresholdDoesNotFlag_JustAboveDoes()
    {
        var policy = StartingPolicy();
        policy.DisagreementThreshold = 10m;
        policy.MinPeerCount = 1;
        policy.Sources = new[]
        {
            Weight(EvaluationTypes.Self, 50m),
            Weight(EvaluationTypes.Manager, 50m)
        };
        policy.MinPeerCount = 0;

        var at = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("70000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 70, EmployeeId),
                Attempt("70000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 80, ManagerId)
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.False(at.HasDisagreement);
        Assert.Equal(75m, at.TotalScore);

        var above = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("70000000-0000-0000-0000-000000000003", AssessmentSelf, EvaluationTypes.Self, 70, EmployeeId),
                Attempt("70000000-0000-0000-0000-000000000004", AssessmentManager, EvaluationTypes.Manager, 80.0001, ManagerId)
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.True(above.HasDisagreement);
        Assert.True(above.IsPublishable);
    }

    [Fact]
    public void Rounding_MidpointAwayFromZero()
    {
        var policy = StartingPolicy();
        policy.MinPeerCount = 0;
        policy.Sources = new[]
        {
            Weight(EvaluationTypes.Self, 50m),
            Weight(EvaluationTypes.Manager, 50m)
        };
        var result = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("80000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 100, EmployeeId),
                Attempt("80000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 80.25, ManagerId)
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);

        // 0.5*100 + 0.5*80.25 = 90.125 -> 90.13 away from zero
        Assert.Equal(90.13m, result.TotalScore);
    }

    [Fact]
    public void Rounding_DivisionResidueMustNotFlipMidpoint()
    {
        var policy = StartingPolicy();
        policy.MinPeerCount = 3;
        policy.Sources = new[]
        {
            Weight(EvaluationTypes.Self, 70m),
            Weight(EvaluationTypes.Peer, 30m)
        };
        var result = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("81000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 0, EmployeeId),
                Attempt("81000000-0000-0000-0000-000000000002", AssessmentPeer, EvaluationTypes.Peer, 66.68, PeerA),
                Attempt("81000000-0000-0000-0000-000000000003", AssessmentPeer, EvaluationTypes.Peer, 66.68, PeerB),
                Attempt("81000000-0000-0000-0000-000000000004", AssessmentPeer, EvaluationTypes.Peer, 66.69, ManagerId)
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);

        // Peer = (66.68 + 66.68 + 66.69) / 3 = 200.05 / 3
        // Total = 0.70*0 + 0.30*(200.05/3) = 20.005 -> 20.01
        Assert.Equal(20.01m, result.TotalScore);

        var residue = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("81000000-0000-0000-0000-000000000005", AssessmentSelf, EvaluationTypes.Self, 0, EmployeeId),
                Attempt("81000000-0000-0000-0000-000000000006", AssessmentPeer, EvaluationTypes.Peer, 7.98, PeerA),
                Attempt("81000000-0000-0000-0000-000000000007", AssessmentPeer, EvaluationTypes.Peer, 7.98, PeerB),
                Attempt("81000000-0000-0000-0000-000000000008", AssessmentPeer, EvaluationTypes.Peer, 7.99, ManagerId)
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);

        // Peer = (7.98 + 7.98 + 7.99) / 3 = 23.95 / 3
        // Total = 0.30 * (23.95 / 3) = 2.395 -> 2.40
        Assert.Equal(2.40m, residue.TotalScore);
    }

    [Theory]
    [InlineData(AggregationMissingSourcePolicies.Skip)]
    [InlineData(AggregationMissingSourcePolicies.Redistribute)]
    public void Rounding_RescaledSkipOrRedistribute_Midpoint(string missingPolicy)
    {
        var policy = StartingPolicy();
        policy.MissingSourcePolicy = missingPolicy;
        policy.MinPeerCount = 2;
        policy.Sources = new[]
        {
            Weight(EvaluationTypes.Self, 5m),
            Weight(EvaluationTypes.Manager, 85m),
            Weight(EvaluationTypes.Peer, 10m)
        };
        var result = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("82000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 0, EmployeeId),
                Attempt("82000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 1.89, ManagerId)
            },
            new[]
            {
                Assignment(AssessmentSelf, EvaluationTypes.Self, EmployeeId),
                Assignment(AssessmentManager, EvaluationTypes.Manager, ManagerId),
                Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerA),
                Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerB)
            }, OwnAccounts);

        // Peer missing. Remaining Self 5 + Manager 85 = 90.
        // Total = (85/90)*1.89 = 160.65/90 = 1.785 -> 1.79
        Assert.True(Source(result, EvaluationTypes.Peer).Missing);
        Assert.Equal(1.79m, result.TotalScore);
    }

    [Fact]
    public void ExclusionReasons_EachFirstMatch()
    {
        var policy = StartingPolicy();
        var attempts = new[]
        {
            Attempt("90000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId,
                disposition: AssessmentResponseDispositions.NoResponse),
            Attempt("90000000-0000-0000-0000-000000000002", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId,
                submitted: false),
            Attempt("90000000-0000-0000-0000-000000000003", AssessmentSelf, EvaluationTypes.Self, null, EmployeeId),
            Attempt("90000000-0000-0000-0000-000000000004", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId,
                axis: EvaluationAxes.Potential),
            Attempt("90000000-0000-0000-0000-000000000005", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId,
                normalize: false),
            Attempt("90000000-0000-0000-0000-000000000006", AssessmentSelf, EvaluationTypes.Self, double.NaN, EmployeeId),
            Attempt("90000000-0000-0000-0000-000000000007", AssessmentSelf, EvaluationTypes.Self, 101, EmployeeId),
            Attempt("90000000-0000-0000-0000-000000000008", AssessmentSelf, "  ", 80, EmployeeId),
            Attempt("90000000-0000-0000-0000-000000000009", AssessmentSelf, "Boss", 80, EmployeeId),
            Attempt("90000000-0000-0000-0000-00000000000a", AssessmentSelf, EvaluationTypes.TechnicalExam, 80, EmployeeId),
            Attempt("90000000-0000-0000-0000-00000000000b", AssessmentManager, EvaluationTypes.Manager, 80, EmployeeId),
            Attempt("90000000-0000-0000-0000-00000000000c", AssessmentPeer, EvaluationTypes.Peer, 80, null),
            Attempt("90000000-0000-0000-0000-00000000000d", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId,
                submittedAt: CycleEnd.AddDays(1)),
            Attempt("90000000-0000-0000-0000-00000000000e", AssessmentSelf, EvaluationTypes.Self, 70, EmployeeId,
                submittedAt: OnTime),
            Attempt("90000000-0000-0000-0000-00000000000f", AssessmentSelf, EvaluationTypes.Self, 90, EmployeeId,
                submittedAt: OnTime.AddHours(1))
        };

        var result = EvaluationAggregationCalculator.Compute(
            policy, CycleEnd, attempts, Array.Empty<AggregationAssignmentInput>(), OwnAccounts);

        Assert.Equal(EvaluationAggregationCalculator.NotCompletedCode, Reason(result, "90000000-0000-0000-0000-000000000001"));
        Assert.Equal(EvaluationAggregationCalculator.NotSubmittedCode, Reason(result, "90000000-0000-0000-0000-000000000002"));
        Assert.Equal(EvaluationAggregationCalculator.NoScoreCode, Reason(result, "90000000-0000-0000-0000-000000000003"));
        Assert.Equal(EvaluationAggregationCalculator.AxisNotPerformanceCode, Reason(result, "90000000-0000-0000-0000-000000000004"));
        Assert.Equal(EvaluationAggregationCalculator.NotNormalizedCode, Reason(result, "90000000-0000-0000-0000-000000000005"));
        Assert.Equal(EvaluationAggregationCalculator.ScoreInvalidCode, Reason(result, "90000000-0000-0000-0000-000000000006"));
        Assert.Equal(EvaluationAggregationCalculator.ScoreInvalidCode, Reason(result, "90000000-0000-0000-0000-000000000007"));
        Assert.Equal(EvaluationAggregationCalculator.BlankTypeCode, Reason(result, "90000000-0000-0000-0000-000000000008"));
        Assert.Equal(EvaluationAggregationCalculator.UnknownTypeCode, Reason(result, "90000000-0000-0000-0000-000000000009"));
        Assert.Equal(EvaluationAggregationCalculator.TypeNotInPolicyCode, Reason(result, "90000000-0000-0000-0000-00000000000a"));
        Assert.Equal(EvaluationAggregationCalculator.AssessorIsSubjectCode, Reason(result, "90000000-0000-0000-0000-00000000000b"));
        Assert.Equal(EvaluationAggregationCalculator.PeerAssessorUnknownCode, Reason(result, "90000000-0000-0000-0000-00000000000c"));
        Assert.Equal(EvaluationAggregationCalculator.LateRejectedCode, Reason(result, "90000000-0000-0000-0000-00000000000d"));
        Assert.Equal(EvaluationAggregationCalculator.ReplacedByNewerCode, Reason(result, "90000000-0000-0000-0000-00000000000e"));
        Assert.True(Component(result, "90000000-0000-0000-0000-00000000000f").Included);
        Assert.Equal(90m, Source(result, EvaluationTypes.Self).Score);
        Assert.All(result.Components, item =>
        {
            if (item.ExcludeReasonCode != null)
            {
                Assert.True(item.ExcludeReasonCode.Length < 200);
                Assert.False(string.IsNullOrWhiteSpace(item.ExcludeReasonLabel));
            }
        });
    }

    [Fact]
    public void ExclusionOrder_LateRetake_InvalidRetake_BlankType()
    {
        var policy = StartingPolicy();
        policy.MinPeerCount = 0;
        policy.Sources = new[] { Weight(EvaluationTypes.Self, 100m) };

        var lateRetake = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("a0000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 70, EmployeeId,
                    submittedAt: OnTime),
                Attempt("a0000000-0000-0000-0000-000000000002", AssessmentSelf, EvaluationTypes.Self, 95, EmployeeId,
                    submittedAt: CycleEnd.AddDays(1))
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.Equal(EvaluationAggregationCalculator.LateRejectedCode, Reason(lateRetake, "a0000000-0000-0000-0000-000000000002"));
        Assert.True(Component(lateRetake, "a0000000-0000-0000-0000-000000000001").Included);
        Assert.Equal(70m, lateRetake.TotalScore);

        var invalidRetake = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("a0000000-0000-0000-0000-000000000003", AssessmentSelf, EvaluationTypes.Self, 70, EmployeeId,
                    submittedAt: OnTime),
                Attempt("a0000000-0000-0000-0000-000000000004", AssessmentSelf, EvaluationTypes.Self, 95, EmployeeId,
                    submittedAt: OnTime.AddDays(1), axis: EvaluationAxes.General)
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.Equal(EvaluationAggregationCalculator.AxisNotPerformanceCode, Reason(invalidRetake, "a0000000-0000-0000-0000-000000000004"));
        Assert.True(Component(invalidRetake, "a0000000-0000-0000-0000-000000000003").Included);
        Assert.Equal(70m, invalidRetake.TotalScore);

        var blank = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("a0000000-0000-0000-0000-000000000005", AssessmentSelf, "", 88, EmployeeId)
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.Equal(EvaluationAggregationCalculator.BlankTypeCode, Reason(blank, "a0000000-0000-0000-0000-000000000005"));
        Assert.Null(blank.TotalScore);
    }

    [Fact]
    public void AcceptUntilClose_KeepsLateResult_AndEndDateIsNotLate()
    {
        var policy = StartingPolicy();
        policy.LateResponsePolicy = AggregationLateResponsePolicies.AcceptUntilClose;
        policy.MinPeerCount = 0;
        policy.Sources = new[] { Weight(EvaluationTypes.Self, 100m) };

        var lateKept = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("b0000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 77, EmployeeId,
                    submittedAt: CycleEnd.AddDays(1))
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.Equal(77m, lateKept.TotalScore);

        policy.LateResponsePolicy = AggregationLateResponsePolicies.Reject;
        var onEndDate = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("b0000000-0000-0000-0000-000000000002", AssessmentSelf, EvaluationTypes.Self, 77, EmployeeId,
                    submittedAt: CycleEnd.AddHours(23))
            },
            Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.Equal(77m, onEndDate.TotalScore);
        Assert.False(EvaluationAggregationCalculator.IsLate(CycleEnd, CycleEnd));
        Assert.True(EvaluationAggregationCalculator.IsLate(CycleEnd.AddDays(1), CycleEnd));
    }

    [Fact]
    public void ValidUntil_DoesNotChangeResult()
    {
        var policy = StartingPolicy();
        policy.MinPeerCount = 0;
        policy.Sources = new[] { Weight(EvaluationTypes.Self, 100m) };
        var expired = Attempt("c0000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 66, EmployeeId);
        expired.ValidUntil = OnTime.AddDays(-30);
        var result = EvaluationAggregationCalculator.Compute(
            policy, CycleEnd, new[] { expired }, Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.Equal(66m, result.TotalScore);
        Assert.True(Component(result, "c0000000-0000-0000-0000-000000000001").Included);
    }

    [Fact]
    public void CancelledAssignment_DoesNotCountTowardExpected()
    {
        var policy = StartingPolicy();
        policy.MinPeerCount = 1;
        policy.MinCoveragePercent = 100m;
        policy.Sources = new[] { Weight(EvaluationTypes.Peer, 100m) };
        var cancelled = Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerB);
        cancelled.Status = AssignmentStatuses.Cancelled;
        var result = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("d0000000-0000-0000-0000-000000000001", AssessmentPeer, EvaluationTypes.Peer, 50, PeerA)
            },
            new[]
            {
                Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerA),
                cancelled
            }, OwnAccounts);
        Assert.Equal(1, Source(result, EvaluationTypes.Peer).ExpectedResponseCount);
        Assert.Equal(100m, Source(result, EvaluationTypes.Peer).CoveragePercent);
        Assert.Equal(50m, result.TotalScore);
    }

    [Fact]
    public void InvalidPolicy_Throws()
    {
        var policy = StartingPolicy();
        policy.Sources = Array.Empty<AggregationPolicySourceWeightRecord>();
        var error = Assert.Throws<InvalidOperationException>(() =>
            EvaluationAggregationCalculator.Compute(
                policy, CycleEnd, Array.Empty<AggregationAttemptInput>(), Array.Empty<AggregationAssignmentInput>(), OwnAccounts));
        Assert.Equal(AggregationPolicyRules.MissingSourcesMessage, error.Message);
    }

    [Fact]
    public void Shuffle_ManyFixedSeeds_SameEntireOutput()
    {
        var policy = StartingPolicy();
        var attempts = new[]
        {
            Attempt("e0000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId),
            Attempt("e0000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 90, ManagerId),
            Attempt("e0000000-0000-0000-0000-000000000003", AssessmentPeer, EvaluationTypes.Peer, 70, PeerA),
            Attempt("e0000000-0000-0000-0000-000000000004", AssessmentPeerB, EvaluationTypes.Peer, 90, PeerA),
            Attempt("e0000000-0000-0000-0000-000000000005", AssessmentPeer, EvaluationTypes.Peer, 60, PeerB),
            Attempt("e0000000-0000-0000-0000-000000000006", AssessmentSelf, EvaluationTypes.Self, 10, EmployeeId,
                submittedAt: OnTime.AddDays(-2)),
            Attempt("e0000000-0000-0000-0000-000000000007", AssessmentPeer, EvaluationTypes.Peer, 40, null)
        };
        var assignments = new[]
        {
            Assignment(AssessmentSelf, EvaluationTypes.Self, EmployeeId),
            Assignment(AssessmentManager, EvaluationTypes.Manager, ManagerId),
            Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerA),
            Assignment(AssessmentPeerB, EvaluationTypes.Peer, PeerA),
            Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerB)
        };

        var baseline = Snapshot(EvaluationAggregationCalculator.Compute(policy, CycleEnd, attempts, assignments, OwnAccounts));
        foreach (var seed in new[] { 1, 2, 3, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53, 97, 101, 997, 2026 })
        {
            var shuffledAttempts = Shuffle(attempts, seed);
            var shuffledAssignments = Shuffle(assignments, seed * 17 + 3);
            var again = Snapshot(EvaluationAggregationCalculator.Compute(
                policy, CycleEnd, shuffledAttempts, shuffledAssignments, OwnAccounts));
            Assert.Equal(baseline, again);
        }
    }

    [Fact]
    public void Shuffle_FourPeersWithRepeatingAverages_SameEntireOutput()
    {
        var policy = StartingPolicy();
        policy.MinPeerCount = 4;
        policy.Sources = new[] { Weight(EvaluationTypes.Peer, 100m) };
        var attempts = new[]
        {
            Attempt("e1000000-0000-0000-0000-000000000001", AssessmentPeer, EvaluationTypes.Peer, 10, PeerA),
            Attempt("e1000000-0000-0000-0000-000000000002", AssessmentPeerB, EvaluationTypes.Peer, 10, PeerA),
            Attempt("e1000000-0000-0000-0000-000000000003", AssessmentPeerC, EvaluationTypes.Peer, 11, PeerA),
            Attempt("e1000000-0000-0000-0000-000000000004", AssessmentPeer, EvaluationTypes.Peer, 20, PeerB),
            Attempt("e1000000-0000-0000-0000-000000000005", AssessmentPeerB, EvaluationTypes.Peer, 20, PeerB),
            Attempt("e1000000-0000-0000-0000-000000000006", AssessmentPeerC, EvaluationTypes.Peer, 21, PeerB),
            Attempt("e1000000-0000-0000-0000-000000000007", AssessmentPeer, EvaluationTypes.Peer, 30, PeerC),
            Attempt("e1000000-0000-0000-0000-000000000008", AssessmentPeerB, EvaluationTypes.Peer, 30, PeerC),
            Attempt("e1000000-0000-0000-0000-000000000009", AssessmentPeerC, EvaluationTypes.Peer, 31, PeerC),
            Attempt("e1000000-0000-0000-0000-00000000000a", AssessmentPeer, EvaluationTypes.Peer, 40, PeerD),
            Attempt("e1000000-0000-0000-0000-00000000000b", AssessmentPeerB, EvaluationTypes.Peer, 40, PeerD),
            Attempt("e1000000-0000-0000-0000-00000000000c", AssessmentPeerC, EvaluationTypes.Peer, 41, PeerD)
        };
        var assignments = new[]
        {
            Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerA),
            Assignment(AssessmentPeerB, EvaluationTypes.Peer, PeerA),
            Assignment(AssessmentPeerC, EvaluationTypes.Peer, PeerA),
            Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerB),
            Assignment(AssessmentPeerB, EvaluationTypes.Peer, PeerB),
            Assignment(AssessmentPeerC, EvaluationTypes.Peer, PeerB),
            Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerC),
            Assignment(AssessmentPeerB, EvaluationTypes.Peer, PeerC),
            Assignment(AssessmentPeerC, EvaluationTypes.Peer, PeerC),
            Assignment(AssessmentPeer, EvaluationTypes.Peer, PeerD),
            Assignment(AssessmentPeerB, EvaluationTypes.Peer, PeerD),
            Assignment(AssessmentPeerC, EvaluationTypes.Peer, PeerD)
        };

        // Peer averages: 31/3, 61/3, 91/3, 121/3. Source = (304/3)/4 = 76/3 = 25.333... -> 25.33
        var baselineResult = EvaluationAggregationCalculator.Compute(policy, CycleEnd, attempts, assignments, OwnAccounts);
        Assert.Equal(25.33m, baselineResult.TotalScore);
        var baseline = Snapshot(baselineResult);

        foreach (var seed in new[] { 1, 2, 3, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47 })
        {
            var again = Snapshot(EvaluationAggregationCalculator.Compute(
                policy,
                CycleEnd,
                Shuffle(attempts, seed),
                Shuffle(assignments, seed * 17 + 3), OwnAccounts));
            Assert.Equal(baseline, again);
        }
    }

    [Fact]
    public void NonResponse_IsNeverTreatedAsZero()
    {
        var policy = StartingPolicy();
        policy.MinPeerCount = 0;
        policy.Sources = new[] { Weight(EvaluationTypes.Self, 100m) };
        var result = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[]
            {
                Attempt("f0000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 0, EmployeeId,
                    disposition: AssessmentResponseDispositions.Declined)
            },
            new[] { Assignment(AssessmentSelf, EvaluationTypes.Self, EmployeeId) }, OwnAccounts);
        Assert.Null(result.TotalScore);
        Assert.Equal(EvaluationAggregationCalculator.NotCompletedCode, Reason(result, "f0000000-0000-0000-0000-000000000001"));
        Assert.Null(Source(result, EvaluationTypes.Self).Score);
    }

    [Fact]
    public void GenuineSelf_RequiresOwnAssessorOrOwnRecorder()
    {
        var own = Guid.Parse("12121212-1212-1212-1212-121212121212");
        var policy = StartingPolicy();
        policy.MinPeerCount = 0;
        policy.Sources = new[] { Weight(EvaluationTypes.Self, 100m) };

        var genuine = Attempt("aa000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, EmployeeId);
        var byOwnAccount = Attempt("aa000000-0000-0000-0000-000000000002", AssessmentSelf, EvaluationTypes.Self, 70, null);
        byOwnAccount.RecordedByUserId = own;
        var byHr = Attempt("aa000000-0000-0000-0000-000000000003", AssessmentSelf, EvaluationTypes.Self, 90, ManagerId);
        var oldBlank = Attempt("aa000000-0000-0000-0000-000000000004", AssessmentSelf, EvaluationTypes.Self, 60, null);

        var counted = EvaluationAggregationCalculator.Compute(
            policy, CycleEnd, new[] { byOwnAccount }, Array.Empty<AggregationAssignmentInput>(), new[] { own });
        Assert.Equal(70m, counted.TotalScore);

        var rejectedHr = EvaluationAggregationCalculator.Compute(
            policy, CycleEnd, new[] { byHr }, Array.Empty<AggregationAssignmentInput>(), new[] { own });
        Assert.Equal(EvaluationAggregationCalculator.SelfEnteredBySomeoneElseCode,
            Reason(rejectedHr, "aa000000-0000-0000-0000-000000000003"));
        Assert.Null(rejectedHr.TotalScore);
        Assert.Contains(EvaluationAggregationCalculator.SelfEnteredBySomeoneElseCode,
            Source(rejectedHr, EvaluationTypes.Self).MissingReasonCodes);

        var rejectedOld = EvaluationAggregationCalculator.Compute(
            policy, CycleEnd, new[] { oldBlank }, Array.Empty<AggregationAssignmentInput>(), new[] { own });
        Assert.Equal(EvaluationAggregationCalculator.SelfNoRecordedAssessorCode,
            Reason(rejectedOld, "aa000000-0000-0000-0000-000000000004"));
        Assert.Contains(EvaluationAggregationCalculator.SelfNoRecordedAssessorLabel,
            Source(rejectedOld, EvaluationTypes.Self).MissingReasonLabels);

        var newerBad = Attempt("aa000000-0000-0000-0000-000000000005", AssessmentSelf, EvaluationTypes.Self, 99, ManagerId,
            submittedAt: OnTime.AddHours(2));
        var kept = EvaluationAggregationCalculator.Compute(
            policy, CycleEnd, new[] { genuine, newerBad }, Array.Empty<AggregationAssignmentInput>(), new[] { own });
        Assert.True(Component(kept, "aa000000-0000-0000-0000-000000000001").Included);
        Assert.Equal(EvaluationAggregationCalculator.SelfEnteredBySomeoneElseCode,
            Reason(kept, "aa000000-0000-0000-0000-000000000005"));
        Assert.Equal(80m, kept.TotalScore);
        Assert.DoesNotContain(EvaluationAggregationCalculator.SelfEnteredBySomeoneElseCode, kept.WarningCodes);
    }

    [Fact]
    public void SelfNoRecordedAssessor_WarnsWhenRedistributeStillHasATotal()
    {
        var policy = StartingPolicy();
        policy.MinPeerCount = 0;
        policy.MissingSourcePolicy = AggregationMissingSourcePolicies.Redistribute;
        policy.Sources = new[]
        {
            Weight(EvaluationTypes.Self, 50m),
            Weight(EvaluationTypes.Manager, 50m)
        };
        var oldSelf = Attempt("ab000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 80, null);
        var manager = Attempt("ab000000-0000-0000-0000-000000000002", AssessmentManager, EvaluationTypes.Manager, 90, ManagerId);
        var result = EvaluationAggregationCalculator.Compute(
            policy, CycleEnd, new[] { oldSelf, manager }, Array.Empty<AggregationAssignmentInput>(), OwnAccounts);
        Assert.Equal(90m, result.TotalScore);
        Assert.Contains(EvaluationAggregationCalculator.SelfNoRecordedAssessorCode, result.WarningCodes);
        Assert.Contains(EvaluationAggregationCalculator.SelfNoRecordedAssessorLabel, result.WarningLabels);
    }

    [Fact]
    public void Calculator_StillAcceptsStoredSkip()
    {
        var policy = StartingPolicy();
        policy.MissingSourcePolicy = AggregationMissingSourcePolicies.Skip;
        policy.MinPeerCount = 0;
        policy.Sources = new[] { Weight(EvaluationTypes.Self, 100m) };
        var result = EvaluationAggregationCalculator.Compute(
            policy,
            CycleEnd,
            new[] { Attempt("ac000000-0000-0000-0000-000000000001", AssessmentSelf, EvaluationTypes.Self, 55, EmployeeId) },
            Array.Empty<AggregationAssignmentInput>(),
            OwnAccounts);
        Assert.Equal(55m, result.TotalScore);
    }

    private static EvaluationAggregationResult ComputePeerCoverage(
        decimal minCoverage,
        int expectedAssignments,
        int validResults)
    {
        var policy = StartingPolicy();
        policy.MinCoveragePercent = minCoverage;
        policy.MinPeerCount = 1;
        policy.Sources = new[] { Weight(EvaluationTypes.Peer, 100m) };

        var attempts = new List<AggregationAttemptInput>();
        var assignments = new List<AggregationAssignmentInput>();
        var assessors = new[] { PeerA, PeerB, ManagerId };
        for (var i = 0; i < expectedAssignments; i++)
            assignments.Add(Assignment(AssessmentPeer, EvaluationTypes.Peer, assessors[i]));
        for (var i = 0; i < validResults; i++)
        {
            attempts.Add(Attempt(
                $"40000000-0000-0000-0000-00000000000{i + 1}",
                AssessmentPeer,
                EvaluationTypes.Peer,
                80,
                assessors[i]));
        }

        return EvaluationAggregationCalculator.Compute(policy, CycleEnd, attempts, assignments, OwnAccounts);
    }

    private static AggregationPolicyVersionRecord StartingPolicy()
    {
        var draft = AggregationPolicyDraft.CreateStartingDraft("AGG", "سیاست");
        return new AggregationPolicyVersionRecord
        {
            PolicyId = Guid.Parse("99999999-9999-9999-9999-999999999999"),
            VersionId = Guid.Parse("88888888-8888-8888-8888-888888888888"),
            Code = draft.Code,
            Title = draft.Title,
            IsActive = true,
            VersionNumber = 1,
            EvaluationTypeScope = draft.EvaluationTypeScope,
            MinPeerCount = 2,
            MinCoveragePercent = draft.MinCoveragePercent,
            MissingSourcePolicy = draft.MissingSourcePolicy,
            LateResponsePolicy = draft.LateResponsePolicy,
            DisagreementThreshold = draft.DisagreementThreshold,
            PublishedAt = OnTime,
            PublishedBy = "test",
            IsImmutable = true,
            Sources = draft.Sources.Select(item => new AggregationPolicySourceWeightRecord
            {
                Id = Guid.NewGuid(),
                EvaluationType = item.EvaluationType,
                WeightPercent = item.WeightPercent
            }).ToList()
        };
    }

    private static AggregationPolicySourceWeightRecord Weight(string type, decimal weight)
        => new() { Id = Guid.NewGuid(), EvaluationType = type, WeightPercent = weight };

    private static AggregationAttemptInput Attempt(
        string id,
        Guid assessmentId,
        string type,
        double? score,
        Guid? assessor,
        string? disposition = null,
        bool submitted = true,
        DateTime? submittedAt = null,
        string axis = EvaluationAxes.Performance,
        bool normalize = true)
        => new()
        {
            AttemptId = Guid.Parse(id),
            AssessmentId = assessmentId,
            EmployeeId = EmployeeId,
            EvaluationType = type,
            EvaluatorEmployeeId = assessor,
            SubmittedAt = submitted ? submittedAt ?? OnTime : null,
            TotalScore = score,
            ResponseDisposition = disposition,
            EvaluationAxis = axis,
            NormalizeTo100 = normalize
        };

    private static AggregationAssignmentInput Assignment(Guid assessmentId, string type, Guid? assessor)
        => new()
        {
            AssignmentId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = EmployeeId,
            EvaluationType = type,
            EvaluatorEmployeeId = assessor,
            Status = AssignmentStatuses.Assigned,
            EvaluationAxis = EvaluationAxes.Performance
        };

    private static EvaluationAggregationSourceResult Source(EvaluationAggregationResult result, string type)
        => result.Sources.Single(item => item.EvaluationType == type);

    private static EvaluationAggregationComponent Component(EvaluationAggregationResult result, string id)
        => result.Components.Single(item => item.AttemptId == Guid.Parse(id));

    private static string? Reason(EvaluationAggregationResult result, string id)
        => Component(result, id).ExcludeReasonCode;

    private static void AssertNoAssessorLeak(EvaluationAggregationResult result)
    {
        var json = JsonSerializer.Serialize(result);
        Assert.DoesNotContain(PeerA.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PeerB.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ManagerId.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(EmployeeId.ToString(), json, StringComparison.OrdinalIgnoreCase);
    }

    private static string Snapshot(EvaluationAggregationResult result)
        => JsonSerializer.Serialize(result);

    private static T[] Shuffle<T>(IReadOnlyList<T> items, int seed)
    {
        var copy = items.ToArray();
        var random = new Random(seed);
        for (var i = copy.Length - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }

        return copy;
    }
}
