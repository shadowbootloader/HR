using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// توضیح فقط‌خواندنی نمره تجمیع. هیچ ردیف تجمیع، نتیجه منبع یا تلاش ارزیابی را تغییر نمی‌دهد.
    /// </summary>
    public sealed class EvaluationScoreExplanationService
    {
        public const string RoleDeniedMessage = EvaluationScoreExplanationLabels.RoleDeniedMessage;
        public const string MissingCycleMessage = EvaluationScoreExplanationLabels.MissingCycleMessage;
        public const string MissingEmployeeMessage = EvaluationScoreExplanationLabels.MissingEmployeeMessage;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public EvaluationScoreExplanationService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanOpenScreen
            => AppRoles.CanManagePeople(AuthSession.Current?.Roles)
                || (AuthSession.Current?.EmployeeId is Guid id && id != Guid.Empty);

        public static bool CanReadEmployee(Guid employeeId)
            => AppRoles.CanManagePeople(AuthSession.Current?.Roles)
                || (AuthSession.Current?.EmployeeId == employeeId
                    && employeeId != Guid.Empty
                    && EmployeeReadAccess.CanReadEmployee(employeeId));

        public async Task<EvaluationScoreExplanation?> ExplainEmployeeCycleAsync(
            Guid evaluationCycleId,
            Guid employeeId,
            Guid? aggregateId = null,
            CancellationToken ct = default)
        {
            await EnsureEmployeeAccessAsync(employeeId, ct);
            if (evaluationCycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == evaluationCycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);

            var employee = await db.Employees.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && !item.IsDeleted)
                .Select(item => new { item.FirstName, item.LastName })
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);

            var hr = AppRoles.CanManagePeople(AuthSession.Current?.Roles);
            var aggregates = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id && item.EmployeeId == employeeId)
                .ToListAsync(ct);
            var selected = SelectAggregate(aggregates, aggregateId, hr);
            if (selected == null)
                return null;

            var policyId = selected.PolicyVersionId;
            var policy = await db.AggregationPolicyVersions.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == policyId, ct);
            if (policy == null && cycle.AggregationPolicyVersionId is Guid cyclePolicyId)
            {
                policy = await db.AggregationPolicyVersions.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == cyclePolicyId, ct);
            }

            if (policy == null)
                return null;

            var policyHeader = await db.AggregationPolicies.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == policy.PolicyId, ct);
            var weights = await db.AggregationPolicySourceWeights.AsNoTracking()
                .Where(item => item.PolicyVersionId == policy.Id)
                .ToListAsync(ct);
            var sourceResults = await db.EvaluationSourceResults.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id && item.EmployeeId == employeeId)
                .ToListAsync(ct);

            var document = EvaluationAggregationBreakdown.Read(selected.BreakdownJson);
            var matchedSources = MatchSourceResults(sourceResults, selected);
            var sourceInputs = BuildSourceInputs(document, matchedSources, weights);
            var componentInputs = BuildComponentInputs(document);
            var employeeName = (employee.FirstName + " " + employee.LastName).Trim();

            return Build(new EvaluationScoreExplanationInput
            {
                CycleId = cycle.Id,
                CycleName = cycle.Title,
                EmployeeId = employeeId,
                EmployeeName = string.IsNullOrWhiteSpace(employeeName)
                    ? EvaluationScoreExplanationLabels.Unassigned
                    : employeeName,
                ViewerIsHr = hr,
                Head = ToAggregateInput(selected),
                Aggregates = aggregates.Select(ToAggregateInput).ToList(),
                Policy = new EvaluationScoreExplanationPolicyInput
                {
                    PolicyVersionId = policy.Id,
                    PolicyCode = policyHeader?.Code ?? document?.Policy?.Code ?? string.Empty,
                    VersionNumber = policy.VersionNumber,
                    MinPeerCount = policy.MinPeerCount,
                    MinCoveragePercent = policy.MinCoveragePercent,
                    MissingSourcePolicy = policy.MissingSourcePolicy,
                    LateResponsePolicy = policy.LateResponsePolicy,
                    DisagreementThreshold = policy.DisagreementThreshold
                },
                Weights = weights.Select(item => new EvaluationScoreExplanationWeightInput
                {
                    EvaluationType = CanonicalType(item.EvaluationType),
                    WeightPercent = item.WeightPercent
                }).ToList(),
                Sources = sourceInputs,
                Components = componentInputs,
                EffectiveWeights = document?.EffectiveWeights
                    ?? new Dictionary<string, decimal>(StringComparer.Ordinal)
            });
        }

        public async Task<IReadOnlyList<EvaluationScoreExplanationCycleOption>> ListExplainableCyclesAsync(
            Guid employeeId,
            CancellationToken ct = default)
        {
            await EnsureEmployeeAccessAsync(employeeId, ct);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var employeeExists = await db.Employees.AsNoTracking()
                .AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct);
            if (!employeeExists)
                throw new InvalidOperationException(MissingEmployeeMessage);

            var hr = AppRoles.CanManagePeople(AuthSession.Current?.Roles);
            var aggregates = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId)
                .ToListAsync(ct);
            if (aggregates.Count == 0)
                return Array.Empty<EvaluationScoreExplanationCycleOption>();

            var cycleIds = aggregates.Select(item => item.EvaluationCycleId).Distinct().ToList();
            var cycles = await db.EvaluationCycles.AsNoTracking()
                .Where(item => cycleIds.Contains(item.Id))
                .ToListAsync(ct);
            var cycleById = cycles.ToDictionary(item => item.Id);

            var options = new List<EvaluationScoreExplanationCycleOption>();
            foreach (var group in aggregates.GroupBy(item => item.EvaluationCycleId))
            {
                if (!cycleById.TryGetValue(group.Key, out var cycle))
                    continue;

                var selected = SelectAggregate(group.ToList(), aggregateId: null, hr);
                if (selected == null)
                    continue;

                var score = ToDecimal(selected.Score)
                    ?? EvaluationAggregationBreakdown.Read(selected.BreakdownJson)?.TotalScore;
                options.Add(new EvaluationScoreExplanationCycleOption
                {
                    CycleId = cycle.Id,
                    CycleName = cycle.Title,
                    CycleStatus = cycle.Status,
                    CycleStatusLabel = EvaluationAggregationUiLabels.CycleStatus(cycle.Status),
                    AggregateId = selected.Id,
                    AggregateStatus = selected.Status,
                    AggregateStatusLabel = EvaluationAggregationUiLabels.AggregateStatus(selected.Status),
                    TotalScore = score,
                    TotalScoreLabel = EvaluationAggregationUiLabels.Score(score),
                    DisplayLabel = cycle.Title
                        + " · "
                        + EvaluationAggregationUiLabels.AggregateStatus(selected.Status)
                        + " · "
                        + EvaluationAggregationUiLabels.Score(score)
                });
            }

            return options
                .OrderByDescending(item => cycleById[item.CycleId].StartDate)
                .ThenBy(item => item.CycleName, StringComparer.Ordinal)
                .ThenBy(item => item.CycleId)
                .ToList();
        }

        public static EvaluationScoreExplanation Build(EvaluationScoreExplanationInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(input.Head);
            ArgumentNullException.ThrowIfNull(input.Policy);

            var hr = input.ViewerIsHr;
            var document = EvaluationAggregationBreakdown.Read(input.Head.BreakdownJson);
            var weights = NormalizeWeights(input.Weights);
            var sources = NormalizeSources(input.Sources, weights);
            var effective = ResolveEffectiveWeights(input.EffectiveWeights, document, weights, sources, input.Policy.MissingSourcePolicy);
            var renormalized = WeightsWereRenormalized(weights, effective, sources);
            var redactPeer = !hr && ShouldRedactPeer(sources, input.Policy.MinPeerCount);

            var quality = AssessmentQualityService.Evaluate(new EmployeeQualityInput
            {
                EmployeeId = input.EmployeeId,
                EmployeeName = input.EmployeeName,
                AggregateId = input.Head.Id,
                AggregateStatus = input.Head.Status,
                MinPeerCount = input.Policy.MinPeerCount,
                MinCoveragePercent = input.Policy.MinCoveragePercent,
                DisagreementThreshold = input.Policy.DisagreementThreshold,
                RedactLowPeerScore = !hr,
                ExpectedSourceTypes = weights.Keys
                    .Where(AssessmentQualitySourceTypes.IsQualitySource)
                    .ToList(),
                Sources = sources
                    .Where(item => AssessmentQualitySourceTypes.IsQualitySource(item.EvaluationType))
                    .Select(item => new EmployeeQualitySourceInput
                    {
                        EvaluationType = item.EvaluationType,
                        Score = item.Score,
                        ValidResponseCount = item.ValidResponseCount,
                        ExpectedResponseCount = item.ExpectedResponseCount,
                        CoveragePercent = item.CoveragePercent,
                        MissingFlag = item.Missing
                    })
                    .ToList()
            });

            var contributions = new List<SourceContributionExplanation>();
            foreach (var source in sources)
            {
                weights.TryGetValue(source.EvaluationType, out var configured);
                effective.TryGetValue(source.EvaluationType, out var effectiveWeight);
                var redacted = redactPeer && source.EvaluationType == EvaluationTypes.Peer;
                var raw = redacted || source.Missing ? null : source.Score;
                decimal? contribution = null;
                if (!redacted && raw is decimal rawScore && effectiveWeight > 0m)
                {
                    contribution = Math.Round(
                        rawScore * effectiveWeight / 100m,
                        2,
                        MidpointRounding.AwayFromZero);
                }

                var sourceRenormalized = renormalized
                    && !source.Missing
                    && configured != effectiveWeight;
                contributions.Add(new SourceContributionExplanation
                {
                    EvaluationType = source.EvaluationType,
                    EvaluationTypeLabel = AssessmentNonResponseUi.EvaluationTypeLabel(source.EvaluationType),
                    ConfiguredWeightPercent = configured,
                    EffectiveWeightPercent = source.Missing ? 0m : effectiveWeight,
                    RawScore = raw,
                    RawScoreLabel = EvaluationAggregationUiLabels.Score(raw),
                    WeightedContribution = contribution,
                    WeightedContributionLabel = EvaluationAggregationUiLabels.Score(contribution),
                    ValidResponseCount = source.ValidResponseCount,
                    ExpectedResponseCount = source.ExpectedResponseCount,
                    CoveragePercent = source.CoveragePercent
                        ?? AssessmentQualityService.CoveragePercent(source.ValidResponseCount, source.ExpectedResponseCount),
                    Missing = source.Missing,
                    IsRedactedForConfidentiality = redacted,
                    StatusLabel = EvaluationScoreExplanationLabels.SourceStatus(
                        source.Missing,
                        redacted,
                        sourceRenormalized)
                });
            }

            var excluded = BuildExcluded(input.Components, document, hr);
            var chain = BuildVersionChain(input.Head, input.Aggregates, hr);
            var publishedAt = input.Head.PublishedAtUtc ?? document?.PublishedAt;
            var publishedBy = hr ? FirstNonEmpty(input.Head.PublishedBy, document?.PublishedBy) : null;
            var total = input.Head.Score ?? document?.TotalScore;
            var policyWeights = weights
                .OrderBy(item => SourceOrder(item.Key))
                .ThenBy(item => item.Key, StringComparer.Ordinal)
                .Select(item =>
                {
                    effective.TryGetValue(item.Key, out var effectiveWeight);
                    var missing = sources.Any(source => source.EvaluationType == item.Key && source.Missing);
                    return new PolicyWeightExplanation
                    {
                        EvaluationType = item.Key,
                        EvaluationTypeLabel = AssessmentNonResponseUi.EvaluationTypeLabel(item.Key),
                        ConfiguredWeightPercent = item.Value,
                        EffectiveWeightPercent = missing ? 0m : effectiveWeight
                    };
                })
                .ToList();

            var explanation = new EvaluationScoreExplanation
            {
                CycleId = input.CycleId,
                CycleName = input.CycleName,
                EmployeeId = input.EmployeeId,
                EmployeeName = input.EmployeeName,
                AggregateId = input.Head.Id,
                Status = input.Head.Status,
                StatusLabel = EvaluationAggregationUiLabels.AggregateStatus(input.Head.Status),
                TotalScore = total,
                TotalScoreLabel = EvaluationAggregationUiLabels.Score(total),
                ComputedAtUtc = input.Head.ComputedAtUtc,
                PublishedAtUtc = publishedAt,
                PublishedBy = publishedBy,
                Policy = new PolicyExplanation
                {
                    PolicyVersionId = input.Policy.PolicyVersionId,
                    PolicyCode = input.Policy.PolicyCode,
                    VersionNumber = input.Policy.VersionNumber,
                    MinPeerCount = input.Policy.MinPeerCount,
                    MinCoveragePercent = input.Policy.MinCoveragePercent,
                    MissingSourcePolicy = input.Policy.MissingSourcePolicy,
                    MissingSourcePolicyLabel = EvaluationAggregationUiLabels.MissingSourcePolicy(input.Policy.MissingSourcePolicy),
                    LateResponsePolicy = input.Policy.LateResponsePolicy,
                    LateResponsePolicyLabel = EvaluationAggregationUiLabels.LateResponsePolicy(input.Policy.LateResponsePolicy),
                    DisagreementThreshold = input.Policy.DisagreementThreshold,
                    WeightsRenormalized = renormalized,
                    Weights = policyWeights
                },
                Sources = contributions,
                ExcludedAttempts = excluded,
                Quality = quality,
                OverallCoveragePercent = quality.OverallCoveragePercent,
                LowPeerNotice = quality.LowPeerCoverageNotice,
                DisagreementPairs = quality.DisagreementPairs,
                VersionChain = chain
            };

            return WithLines(explanation, BuildExplanationLines(explanation));
        }

        private async Task EnsureEmployeeAccessAsync(Guid employeeId, CancellationToken ct)
        {
            AccessGuard.RequireAuthenticated();
            RequireEmployeeRole(employeeId);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireEmployeeRole(employeeId);
        }

        private static void RequireEmployeeRole(Guid employeeId)
        {
            if (CanReadEmployee(employeeId))
                return;

            var denied = new UnauthorizedAccessException(RoleDeniedMessage);
            EncryptedAudit.AccessDenied("EvaluationScoreExplanationService.RequireEmployeeRole", denied);
            throw denied;
        }

        private static EvaluationAggregate? SelectAggregate(
            IReadOnlyList<EvaluationAggregate> aggregates,
            Guid? aggregateId,
            bool hr)
        {
            if (aggregateId is Guid requested && requested != Guid.Empty)
            {
                var match = aggregates.FirstOrDefault(item => item.Id == requested);
                if (match == null)
                    return null;
                if (!hr && match.Status != EvaluationAggregateStatuses.Published)
                    return null;
                return match;
            }

            var published = Latest(aggregates, EvaluationAggregateStatuses.Published);
            if (published != null)
                return published;
            if (!hr)
                return null;
            return Latest(aggregates, EvaluationAggregateStatuses.Draft);
        }

        private static EvaluationAggregate? Latest(IEnumerable<EvaluationAggregate> rows, string status)
            => rows
                .Where(item => item.Status == status)
                .OrderByDescending(item => item.ComputedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefault();

        private static EvaluationScoreExplanationAggregateInput ToAggregateInput(EvaluationAggregate aggregate)
        {
            var document = EvaluationAggregationBreakdown.Read(aggregate.BreakdownJson);
            return new EvaluationScoreExplanationAggregateInput
            {
                Id = aggregate.Id,
                Status = aggregate.Status,
                Score = ToDecimal(aggregate.Score) ?? document?.TotalScore,
                ComputedAtUtc = aggregate.ComputedAt,
                PreviousAggregateId = aggregate.PreviousAggregateId ?? document?.PreviousAggregateId,
                BreakdownJson = aggregate.BreakdownJson,
                PublishedBy = document?.PublishedBy,
                PublishedAtUtc = document?.PublishedAt,
                CorrectionKind = document?.CorrectionKind,
                CorrectionAppealId = document?.CorrectionAppealId,
                PreviousScore = document?.PreviousScore,
                AdjustedScore = document?.AdjustedScore,
                CorrectionReason = document?.CorrectionReason,
                CorrectionApprovedBy = document?.CorrectionApprovedBy,
                CorrectionBy = document?.CorrectionBy,
                CorrectionAtUtc = document?.CorrectionAtUtc
            };
        }

        private static List<EvaluationScoreExplanationSourceInput> BuildSourceInputs(
            EvaluationAggregationBreakdownDocument? document,
            IReadOnlyList<EvaluationSourceResult> matched,
            IReadOnlyList<AggregationPolicySourceWeight> weights)
        {
            if (document?.Sources is { Count: > 0 } documented)
            {
                return documented.Select(item => new EvaluationScoreExplanationSourceInput
                {
                    EvaluationType = CanonicalType(item.EvaluationType),
                    Score = item.Score,
                    ValidResponseCount = item.ValidResponseCount,
                    ExpectedResponseCount = item.ExpectedResponseCount,
                    CoveragePercent = item.CoveragePercent,
                    Missing = item.Missing
                }).ToList();
            }

            if (matched.Count > 0)
            {
                return matched.Select(item => new EvaluationScoreExplanationSourceInput
                {
                    EvaluationType = CanonicalType(item.EvaluationType),
                    Score = item.Score is double score ? (decimal)score : null,
                    ValidResponseCount = item.ValidResponseCount,
                    ExpectedResponseCount = item.ExpectedResponseCount,
                    CoveragePercent = item.CoveragePercent,
                    Missing = item.MissingFlag
                }).ToList();
            }

            return weights.Select(item => new EvaluationScoreExplanationSourceInput
            {
                EvaluationType = CanonicalType(item.EvaluationType),
                Missing = true
            }).ToList();
        }

        private static List<EvaluationScoreExplanationComponentInput> BuildComponentInputs(
            EvaluationAggregationBreakdownDocument? document)
            => (document?.Components ?? new List<EvaluationAggregationBreakdownComponent>())
                .Select(item => new EvaluationScoreExplanationComponentInput
                {
                    AttemptId = item.AttemptId,
                    EvaluationType = CanonicalType(item.EvaluationType),
                    Score = item.Score,
                    Included = item.Included,
                    ReasonCode = item.ReasonCode
                })
                .ToList();

        private static List<EvaluationSourceResult> MatchSourceResults(
            IReadOnlyList<EvaluationSourceResult> sourceResults,
            EvaluationAggregate aggregate)
        {
            var rows = sourceResults
                .Where(item => item.EmployeeId == aggregate.EmployeeId
                    && item.EvaluationCycleId == aggregate.EvaluationCycleId
                    && item.PolicyVersionId == aggregate.PolicyVersionId)
                .ToList();
            if (rows.Count == 0)
                return rows;

            var exact = rows.Where(item => item.ComputedAt == aggregate.ComputedAt).ToList();
            var pool = exact.Count > 0
                ? exact
                : rows
                    .GroupBy(item => item.ComputedAt)
                    .OrderByDescending(group => group.Key)
                    .First()
                    .ToList();

            return pool
                .GroupBy(item => CanonicalType(item.EvaluationType), StringComparer.Ordinal)
                .Select(group => group
                    .OrderByDescending(item => item.ComputedAt)
                    .ThenByDescending(item => item.Id)
                    .First())
                .ToList();
        }

        private static Dictionary<string, decimal> NormalizeWeights(
            IReadOnlyList<EvaluationScoreExplanationWeightInput>? weights)
        {
            var map = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var weight in weights ?? Array.Empty<EvaluationScoreExplanationWeightInput>())
            {
                var type = CanonicalType(weight.EvaluationType);
                if (string.IsNullOrEmpty(type))
                    continue;
                map[type] = weight.WeightPercent;
            }

            return map;
        }

        private static List<NormalizedSource> NormalizeSources(
            IReadOnlyList<EvaluationScoreExplanationSourceInput>? sources,
            IReadOnlyDictionary<string, decimal> weights)
        {
            var byType = new Dictionary<string, NormalizedSource>(StringComparer.Ordinal);
            foreach (var source in sources ?? Array.Empty<EvaluationScoreExplanationSourceInput>())
            {
                var type = CanonicalType(source.EvaluationType);
                if (string.IsNullOrEmpty(type))
                    continue;
                byType[type] = new NormalizedSource(
                    type,
                    source.Score,
                    source.ValidResponseCount,
                    source.ExpectedResponseCount,
                    source.CoveragePercent,
                    source.Missing);
            }

            foreach (var type in weights.Keys)
            {
                if (byType.ContainsKey(type))
                    continue;
                byType[type] = new NormalizedSource(type, null, 0, 0, 0m, true);
            }

            return byType.Values
                .OrderBy(item => SourceOrder(item.EvaluationType))
                .ThenBy(item => item.EvaluationType, StringComparer.Ordinal)
                .ToList();
        }

        private static Dictionary<string, decimal> ResolveEffectiveWeights(
            IReadOnlyDictionary<string, decimal>? stored,
            EvaluationAggregationBreakdownDocument? document,
            IReadOnlyDictionary<string, decimal> configured,
            IReadOnlyList<NormalizedSource> sources,
            string missingSourcePolicy)
        {
            var fromDocument = document?.EffectiveWeights;
            var source = stored is { Count: > 0 } ? stored : fromDocument;
            if (source is { Count: > 0 })
            {
                var map = new Dictionary<string, decimal>(StringComparer.Ordinal);
                foreach (var item in source)
                {
                    var type = CanonicalType(item.Key);
                    if (!string.IsNullOrEmpty(type))
                        map[type] = item.Value;
                }

                return map;
            }

            var present = sources.Where(item => !item.Missing).Select(item => item.EvaluationType)
                .ToHashSet(StringComparer.Ordinal);
            var remaining = configured.Where(item => present.Contains(item.Key)).Sum(item => item.Value);
            var computed = new Dictionary<string, decimal>(StringComparer.Ordinal);
            var redistribute = string.Equals(
                    missingSourcePolicy,
                    AggregationMissingSourcePolicies.Redistribute,
                    StringComparison.Ordinal)
                || string.Equals(
                    missingSourcePolicy,
                    AggregationMissingSourcePolicies.Skip,
                    StringComparison.Ordinal);
            foreach (var item in configured)
            {
                if (!present.Contains(item.Key))
                    continue;
                computed[item.Key] = !redistribute || remaining == 100m || remaining <= 0m
                    ? item.Value
                    : item.Value * 100m / remaining;
            }

            return computed;
        }

        private static bool WeightsWereRenormalized(
            IReadOnlyDictionary<string, decimal> configured,
            IReadOnlyDictionary<string, decimal> effective,
            IReadOnlyList<NormalizedSource> sources)
        {
            if (sources.Any(item => item.Missing && configured.ContainsKey(item.EvaluationType)))
            {
                foreach (var source in sources.Where(item => !item.Missing))
                {
                    configured.TryGetValue(source.EvaluationType, out var configuredWeight);
                    effective.TryGetValue(source.EvaluationType, out var effectiveWeight);
                    if (configuredWeight != effectiveWeight)
                        return true;
                }
            }

            foreach (var item in configured)
            {
                if (!effective.TryGetValue(item.Key, out var effectiveWeight))
                    continue;
                if (item.Value != effectiveWeight)
                    return true;
            }

            return false;
        }

        private static bool ShouldRedactPeer(IReadOnlyList<NormalizedSource> sources, int minPeerCount)
        {
            var peer = sources.FirstOrDefault(item => item.EvaluationType == EvaluationTypes.Peer);
            return peer != null && peer.ValidResponseCount < minPeerCount;
        }

        private static IReadOnlyList<ExcludedAttemptExplanation> BuildExcluded(
            IReadOnlyList<EvaluationScoreExplanationComponentInput>? components,
            EvaluationAggregationBreakdownDocument? document,
            bool hr)
        {
            var rows = (components ?? Array.Empty<EvaluationScoreExplanationComponentInput>())
                .Where(item => !item.Included)
                .ToList();
            if (rows.Count == 0 && document?.Components != null)
            {
                rows = document.Components
                    .Where(item => !item.Included)
                    .Select(item => new EvaluationScoreExplanationComponentInput
                    {
                        AttemptId = item.AttemptId,
                        EvaluationType = CanonicalType(item.EvaluationType),
                        Score = item.Score,
                        Included = item.Included,
                        ReasonCode = item.ReasonCode
                    })
                    .ToList();
            }

            if (hr)
            {
                return rows
                    .OrderBy(item => SourceOrder(item.EvaluationType))
                    .ThenBy(item => item.AttemptId)
                    .Select(item =>
                    {
                        var typeLabel = AssessmentNonResponseUi.EvaluationTypeLabel(item.EvaluationType);
                        var reasonLabel = EvaluationAggregationLabels.LabelFor(item.ReasonCode);
                        return new ExcludedAttemptExplanation
                        {
                            AttemptId = item.AttemptId,
                            EvaluationType = item.EvaluationType,
                            EvaluationTypeLabel = typeLabel,
                            ReasonCode = item.ReasonCode ?? string.Empty,
                            ReasonLabel = reasonLabel,
                            Count = 1,
                            Score = item.Score,
                            SummaryLabel = typeLabel + " · " + reasonLabel
                        };
                    })
                    .ToList();
            }

            return rows
                .GroupBy(item => (
                    Type: CanonicalType(item.EvaluationType),
                    Reason: item.ReasonCode ?? string.Empty))
                .OrderBy(group => SourceOrder(group.Key.Type))
                .ThenBy(group => group.Key.Reason, StringComparer.Ordinal)
                .Select(group =>
                {
                    var typeLabel = AssessmentNonResponseUi.EvaluationTypeLabel(group.Key.Type);
                    var reasonLabel = EvaluationAggregationLabels.LabelFor(group.Key.Reason);
                    var count = group.Count();
                    return new ExcludedAttemptExplanation
                    {
                        AttemptId = null,
                        EvaluationType = group.Key.Type,
                        EvaluationTypeLabel = typeLabel,
                        ReasonCode = group.Key.Reason,
                        ReasonLabel = reasonLabel,
                        Count = count,
                        Score = null,
                        SummaryLabel = EvaluationScoreExplanationLabels.ExcludedSummary(typeLabel, reasonLabel, count)
                    };
                })
                .ToList();
        }

        private static IReadOnlyList<AggregateVersionHistoryEntry> BuildVersionChain(
            EvaluationScoreExplanationAggregateInput head,
            IReadOnlyList<EvaluationScoreExplanationAggregateInput>? aggregates,
            bool hr)
        {
            var byId = (aggregates ?? Array.Empty<EvaluationScoreExplanationAggregateInput>())
                .GroupBy(item => item.Id)
                .ToDictionary(group => group.Key, group => group.First());
            if (!byId.ContainsKey(head.Id))
                byId[head.Id] = head;

            var chain = new List<AggregateVersionHistoryEntry>();
            var visited = new HashSet<Guid>();
            var current = head;
            while (current != null && visited.Add(current.Id))
            {
                if (!hr && current.Status == EvaluationAggregateStatuses.Draft)
                    break;

                chain.Add(ToHistoryEntry(current, hr));
                var previousId = current.PreviousAggregateId
                    ?? EvaluationAggregationBreakdown.Read(current.BreakdownJson)?.PreviousAggregateId;
                if (previousId is not Guid id || !byId.TryGetValue(id, out current))
                    break;
            }

            return chain;
        }

        private static AggregateVersionHistoryEntry ToHistoryEntry(
            EvaluationScoreExplanationAggregateInput row,
            bool hr)
        {
            var document = EvaluationAggregationBreakdown.Read(row.BreakdownJson);
            var kind = FirstNonEmpty(row.CorrectionKind, document?.CorrectionKind);
            var previousScore = row.PreviousScore ?? document?.PreviousScore;
            var adjusted = row.AdjustedScore ?? document?.AdjustedScore ?? row.Score;
            var reason = FirstNonEmpty(row.CorrectionReason, document?.CorrectionReason);
            var at = row.CorrectionAtUtc ?? document?.CorrectionAtUtc;
            var timeline = EvaluationAggregationUiLabels.AggregateStatus(row.Status)
                + " · "
                + EvaluationAggregationUiLabels.Score(row.Score ?? document?.TotalScore);
            if (!string.IsNullOrWhiteSpace(kind))
            {
                timeline += " · "
                    + EvaluationScoreExplanationLabels.CorrectionKind(kind)
                    + " از "
                    + EvaluationAggregationUiLabels.Score(previousScore)
                    + " به "
                    + EvaluationAggregationUiLabels.Score(adjusted);
                if (!string.IsNullOrWhiteSpace(reason))
                    timeline += " · " + reason;
            }

            return new AggregateVersionHistoryEntry
            {
                AggregateId = row.Id,
                Status = row.Status,
                StatusLabel = EvaluationAggregationUiLabels.AggregateStatus(row.Status),
                TotalScore = row.Score ?? document?.TotalScore,
                TotalScoreLabel = EvaluationAggregationUiLabels.Score(row.Score ?? document?.TotalScore),
                ComputedAtUtc = row.ComputedAtUtc,
                PreviousAggregateId = row.PreviousAggregateId ?? document?.PreviousAggregateId,
                CorrectionKind = kind,
                CorrectionKindLabel = EvaluationScoreExplanationLabels.CorrectionKind(kind),
                CorrectionAppealId = row.CorrectionAppealId ?? document?.CorrectionAppealId,
                PreviousScore = previousScore,
                AdjustedScore = string.IsNullOrWhiteSpace(kind) ? null : adjusted,
                CorrectionReason = reason,
                CorrectionAtUtc = at,
                CorrectionApprovedBy = hr ? FirstNonEmpty(row.CorrectionApprovedBy, document?.CorrectionApprovedBy) : null,
                CorrectionBy = hr ? FirstNonEmpty(row.CorrectionBy, document?.CorrectionBy) : null,
                PublishedBy = hr ? FirstNonEmpty(row.PublishedBy, document?.PublishedBy) : null,
                TimelineLabel = timeline
            };
        }

        private static IReadOnlyList<string> BuildExplanationLines(EvaluationScoreExplanation explanation)
        {
            var lines = new List<string>();
            var weightText = string.Join(
                "، ",
                explanation.Policy.Weights.Select(item =>
                    item.EvaluationTypeLabel
                    + " "
                    + EvaluationAggregationUiLabels.Score(item.ConfiguredWeightPercent)
                    + "٪"));
            lines.Add(
                "سیاست "
                + explanation.Policy.PolicyCode
                + " نسخه "
                + EvaluationCycleUiLabels.ToPersianDigits(explanation.Policy.VersionNumber)
                + " با وزن‌های "
                + (string.IsNullOrWhiteSpace(weightText) ? EvaluationScoreExplanationLabels.Unassigned : weightText)
                + " اعمال شده است.");

            if (explanation.Policy.WeightsRenormalized)
            {
                lines.Add(
                    "به‌خاطر ناقص بودن برخی منابع، وزن مؤثر منابع باقی‌مانده دوباره توزیع شده است ("
                    + explanation.Policy.MissingSourcePolicyLabel
                    + ").");
            }

            foreach (var source in explanation.Sources)
            {
                if (source.IsRedactedForConfidentiality)
                {
                    lines.Add(source.EvaluationTypeLabel + ": " + AssessmentQualityLabels.LowPeerCoverageNotice);
                    continue;
                }

                if (source.Missing)
                {
                    lines.Add(
                        source.EvaluationTypeLabel
                        + " ناقص است و وزن پیکربندی‌شده "
                        + EvaluationAggregationUiLabels.Score(source.ConfiguredWeightPercent)
                        + "٪ در جمع لحاظ نشده است.");
                    continue;
                }

                lines.Add(
                    source.EvaluationTypeLabel
                    + ": نمره "
                    + source.RawScoreLabel
                    + " × وزن مؤثر "
                    + EvaluationAggregationUiLabels.Score(source.EffectiveWeightPercent)
                    + "٪ = سهم "
                    + source.WeightedContributionLabel
                    + ".");
            }

            if (explanation.Quality.HasCoverageWarning)
            {
                lines.Add(
                    "پوشش کلی "
                    + explanation.Quality.OverallCoverageLabel
                    + " است و هشدار پوشش ثبت شده است.");
            }

            if (!string.IsNullOrWhiteSpace(explanation.LowPeerNotice)
                && !lines.Contains(explanation.LowPeerNotice))
            {
                lines.Add(explanation.LowPeerNotice);
            }

            if (explanation.Quality.HasDisagreementWarning)
            {
                foreach (var pair in explanation.DisagreementPairs)
                    lines.Add(pair.Label);
            }

            var correction = explanation.VersionChain.FirstOrDefault(item =>
                !string.IsNullOrWhiteSpace(item.CorrectionKind));
            if (correction != null)
            {
                lines.Add(
                    "پس از "
                    + correction.CorrectionKindLabel
                    + " نمره از "
                    + EvaluationAggregationUiLabels.Score(correction.PreviousScore)
                    + " به "
                    + EvaluationAggregationUiLabels.Score(correction.AdjustedScore ?? correction.TotalScore)
                    + " اصلاح شد"
                    + (string.IsNullOrWhiteSpace(correction.CorrectionReason)
                        ? "."
                        : " (" + correction.CorrectionReason + ")."));
            }
            else if (explanation.VersionChain.Count > 1)
            {
                var previous = explanation.VersionChain[1];
                lines.Add(
                    "نسخه قبلی با وضعیت "
                    + previous.StatusLabel
                    + " نمره "
                    + previous.TotalScoreLabel
                    + " داشته است.");
            }

            lines.Add("نمره کل نهایی: " + explanation.TotalScoreLabel + ".");
            return lines;
        }

        private static EvaluationScoreExplanation WithLines(
            EvaluationScoreExplanation explanation,
            IReadOnlyList<string> lines)
            => new()
            {
                CycleId = explanation.CycleId,
                CycleName = explanation.CycleName,
                EmployeeId = explanation.EmployeeId,
                EmployeeName = explanation.EmployeeName,
                AggregateId = explanation.AggregateId,
                Status = explanation.Status,
                StatusLabel = explanation.StatusLabel,
                TotalScore = explanation.TotalScore,
                TotalScoreLabel = explanation.TotalScoreLabel,
                ComputedAtUtc = explanation.ComputedAtUtc,
                PublishedAtUtc = explanation.PublishedAtUtc,
                PublishedBy = explanation.PublishedBy,
                Policy = explanation.Policy,
                Sources = explanation.Sources,
                ExcludedAttempts = explanation.ExcludedAttempts,
                Quality = explanation.Quality,
                OverallCoveragePercent = explanation.OverallCoveragePercent,
                LowPeerNotice = explanation.LowPeerNotice,
                DisagreementPairs = explanation.DisagreementPairs,
                VersionChain = explanation.VersionChain,
                ExplanationLines = lines
            };

        private static string CanonicalType(string? evaluationType)
        {
            if (AggregationPolicyRules.TryCanonicalSourceType(evaluationType, out var canonical))
                return canonical;
            return evaluationType?.Trim() ?? string.Empty;
        }

        private static int SourceOrder(string? evaluationType)
        {
            if (string.IsNullOrEmpty(evaluationType))
                return EvaluationTypes.All.Length + 1;
            for (var i = 0; i < EvaluationTypes.All.Length; i++)
            {
                if (string.Equals(EvaluationTypes.All[i], evaluationType, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return EvaluationTypes.All.Length;
        }

        private static decimal? ToDecimal(double? value)
            => value is double score ? (decimal)score : null;

        private static string? FirstNonEmpty(params string?[] values)
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }

            return null;
        }

        private sealed record NormalizedSource(
            string EvaluationType,
            decimal? Score,
            int ValidResponseCount,
            int ExpectedResponseCount,
            decimal? CoveragePercent,
            bool Missing);
    }
}
