using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// هشدار پوشش و اختلاف منابع ارزیابی. فقط خواندنی است و هیچ نمره یا نتیجه‌ای را تغییر نمی‌دهد.
    /// </summary>
    public sealed class AssessmentQualityService
    {
        public const string CycleRoleDeniedMessage =
            "مشاهده هشدار پوشش و اختلاف منابع چرخه فقط برای نقش منابع انسانی یا مدیر مجاز است.";
        public const string EmployeeRoleDeniedMessage =
            "مشاهده هشدار پوشش و اختلاف منابع این کارمند مجاز نیست.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public AssessmentQualityService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanOpenCycleScreen
            => EvaluationAggregationWorkspaceService.CanOpenScreen
                || AppRoles.CanManagePeople(AuthSession.Current?.Roles);

        public static bool CanReadEmployee(Guid employeeId)
            => AppRoles.CanManagePeople(AuthSession.Current?.Roles)
                || AuthSession.Current?.EmployeeId == employeeId;

        /// <summary>
        /// همان منطق پوشش ماشین‌حساب تجمیع: اگر انتظار صفر باشد پوشش ۱۰۰ یا ۰ است، وگرنه نسبت تا سقف ۱۰۰.
        /// </summary>
        public static decimal CoveragePercent(int validCount, int expected)
        {
            if (expected <= 0)
                return validCount > 0 ? 100m : 0m;
            var raw = validCount * 100m / expected;
            return raw > 100m ? 100m : raw;
        }

        public static decimal OverallCoveragePercent(int totalValid, int totalExpected)
        {
            if (totalExpected > 0)
                return decimal.Round(100m * totalValid / totalExpected, 2, MidpointRounding.AwayFromZero);
            return totalValid > 0 ? 100m : 0m;
        }

        public async Task<CycleQualitySummary> EvaluateCycleAsync(
            Guid evaluationCycleId,
            CancellationToken ct = default)
        {
            await EnsureCycleAccessAsync(ct);
            if (evaluationCycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == evaluationCycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);

            if (cycle.AggregationPolicyVersionId == null)
                return EmptyCycle(cycle);

            var aggregates = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id
                    && (item.Status == EvaluationAggregateStatuses.Draft
                        || item.Status == EvaluationAggregateStatuses.Published))
                .ToListAsync(ct);
            if (aggregates.Count == 0)
                return EmptyCycle(cycle);

            var selected = SelectLatestAggregates(aggregates, publishedOnly: false);
            if (selected.Count == 0)
                return EmptyCycle(cycle);

            var employeeIds = selected.Select(item => item.EmployeeId).Distinct().ToList();
            var policyIds = selected.Select(item => item.PolicyVersionId)
                .Append(cycle.AggregationPolicyVersionId.Value)
                .Distinct()
                .ToList();

            var sourceResults = await db.EvaluationSourceResults.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id && employeeIds.Contains(item.EmployeeId))
                .ToListAsync(ct);
            var policies = await db.AggregationPolicyVersions.AsNoTracking()
                .Where(item => policyIds.Contains(item.Id))
                .ToListAsync(ct);
            var weights = await db.AggregationPolicySourceWeights.AsNoTracking()
                .Where(item => policyIds.Contains(item.PolicyVersionId))
                .ToListAsync(ct);
            var employees = await LoadEmployeeNamesAsync(db, employeeIds, ct);

            var policyById = policies.ToDictionary(item => item.Id);
            var weightsByPolicy = weights
                .GroupBy(item => item.PolicyVersionId)
                .ToDictionary(group => group.Key, group => group.ToList());
            var sourcesByEmployee = sourceResults
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var assessments = new List<EmployeeQualityAssessment>(selected.Count);
            foreach (var aggregate in selected
                .OrderBy(item => employees.TryGetValue(item.EmployeeId, out var name) ? name.LastName : string.Empty)
                .ThenBy(item => employees.TryGetValue(item.EmployeeId, out var name) ? name.FirstName : string.Empty)
                .ThenBy(item => item.EmployeeId))
            {
                if (!policyById.TryGetValue(aggregate.PolicyVersionId, out var policy)
                    && !policyById.TryGetValue(cycle.AggregationPolicyVersionId.Value, out policy))
                {
                    continue;
                }

                employees.TryGetValue(aggregate.EmployeeId, out var employee);
                sourcesByEmployee.TryGetValue(aggregate.EmployeeId, out var employeeSources);
                weightsByPolicy.TryGetValue(policy.Id, out var policyWeights);
                assessments.Add(Evaluate(BuildInput(
                    cycle.Id,
                    aggregate,
                    policy,
                    policyWeights,
                    employeeSources,
                    employee,
                    redactLowPeerScore: false)));
            }

            return BuildCycleSummary(cycle, assessments);
        }

        public async Task<EmployeeQualityAssessment?> EvaluateEmployeeAsync(
            Guid evaluationCycleId,
            Guid employeeId,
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
                .Select(item => new EmployeeNameRow
                {
                    EmployeeId = item.EmployeeId,
                    FirstName = item.FirstName,
                    LastName = item.LastName,
                    NationalCode = item.NationalCode,
                    PersonnelCode = item.Supplement != null ? item.Supplement.PersonnelCode : null
                })
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);

            var hr = AppRoles.CanManagePeople(AuthSession.Current?.Roles);
            var publishedOnly = !hr;
            var aggregates = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id
                    && item.EmployeeId == employeeId
                    && (item.Status == EvaluationAggregateStatuses.Draft
                        || item.Status == EvaluationAggregateStatuses.Published))
                .ToListAsync(ct);
            var selected = SelectLatestAggregates(aggregates, publishedOnly).FirstOrDefault();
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

            var weights = await db.AggregationPolicySourceWeights.AsNoTracking()
                .Where(item => item.PolicyVersionId == policy.Id)
                .ToListAsync(ct);
            var sourceResults = await db.EvaluationSourceResults.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id && item.EmployeeId == employeeId)
                .ToListAsync(ct);

            return WithCycleId(
                Evaluate(BuildInput(
                    cycle.Id,
                    selected,
                    policy,
                    weights,
                    sourceResults,
                    employee,
                    redactLowPeerScore: !hr)),
                cycle.Id);
        }

        public static EmployeeQualityAssessment Evaluate(EmployeeQualityInput input)
        {
            ArgumentNullException.ThrowIfNull(input);

            var sources = NormalizeSources(input);
            var assessed = new List<SourceQualityAssessment>(sources.Count);
            var warningLabels = new List<string>();
            string? lowPeerNotice = null;

            foreach (var source in sources)
            {
                var coverage = source.CoveragePercent ?? CoveragePercent(source.ValidResponseCount, source.ExpectedResponseCount);
                var sourceWarnings = new List<string>();
                if (source.ValidResponseCount == 0)
                    sourceWarnings.Add(AssessmentQualityLabels.ZeroValidResponsesNotice);
                if (source.ExpectedResponseCount > 0 && source.ValidResponseCount < source.ExpectedResponseCount)
                    sourceWarnings.Add(AssessmentQualityLabels.IncompleteResponsesNotice);
                if (coverage < input.MinCoveragePercent)
                    sourceWarnings.Add(AssessmentQualityLabels.BelowMinCoverageNotice);
                if (source.EvaluationType == EvaluationTypes.Peer && source.ValidResponseCount < input.MinPeerCount)
                    sourceWarnings.Add(AssessmentQualityLabels.BelowMinPeerNotice);
                if (source.MissingFlag)
                    sourceWarnings.Add(AssessmentQualityLabels.MissingSourceNotice);

                var redactPeer = input.RedactLowPeerScore
                    && source.EvaluationType == EvaluationTypes.Peer
                    && source.ValidResponseCount < input.MinPeerCount;
                if (redactPeer)
                    lowPeerNotice = AssessmentQualityLabels.LowPeerCoverageNotice;

                var score = redactPeer ? null : source.Score;
                var sourceHasCoverageWarning = sourceWarnings.Count > 0;
                var coverageLabel = AssessmentQualityLabels.CoverageRatio(
                    source.ValidResponseCount,
                    source.ExpectedResponseCount,
                    coverage);
                var detail = AssessmentQualityLabels.SourceCoverage(
                    source.EvaluationType,
                    source.ValidResponseCount,
                    source.ExpectedResponseCount,
                    coverage);
                if (sourceHasCoverageWarning)
                    detail += " · " + string.Join(" ", sourceWarnings);
                if (redactPeer)
                    detail += " · " + AssessmentQualityLabels.LowPeerCoverageNotice;

                assessed.Add(new SourceQualityAssessment
                {
                    EvaluationType = source.EvaluationType,
                    EvaluationTypeLabel = AssessmentNonResponseUi.EvaluationTypeLabel(source.EvaluationType),
                    Score = score,
                    ScoreLabel = AssessmentQualityLabels.Score(score),
                    ValidResponseCount = source.ValidResponseCount,
                    ExpectedResponseCount = source.ExpectedResponseCount,
                    CoveragePercent = coverage,
                    CoverageLabel = coverageLabel,
                    MissingFlag = source.MissingFlag,
                    ScoreRedacted = redactPeer,
                    HasCoverageWarning = sourceHasCoverageWarning,
                    WarningLabels = sourceWarnings,
                    DetailLabel = detail
                });
            }

            var totalValid = assessed.Sum(item => item.ValidResponseCount);
            var totalExpected = assessed.Sum(item => item.ExpectedResponseCount);
            var overall = OverallCoveragePercent(totalValid, totalExpected);
            var present = assessed.Count(item => item.ValidResponseCount > 0);
            var hasCoverageWarning = overall < input.MinCoveragePercent
                || assessed.Any(item => item.HasCoverageWarning);

            if (hasCoverageWarning)
            {
                warningLabels.Add(
                    "پوشش کلی "
                    + AssessmentQualityLabels.CoverageRatio(totalValid, totalExpected, overall)
                    + ".");
                foreach (var source in assessed.Where(item => item.HasCoverageWarning))
                    warningLabels.Add(source.DetailLabel);
            }

            if (!string.IsNullOrWhiteSpace(lowPeerNotice) && !warningLabels.Contains(lowPeerNotice))
                warningLabels.Add(lowPeerNotice);

            var scored = assessed
                .Where(item => !item.MissingFlag && !item.ScoreRedacted && item.Score != null)
                .Select(item => (item.EvaluationType, Score: item.Score!.Value))
                .ToList();

            var pairs = new List<SourceDisagreementPair>();
            var hasDisagreement = false;
            decimal? spread = null;
            string? highestType = null;
            decimal? highestScore = null;
            string? lowestType = null;
            decimal? lowestScore = null;

            if (input.DisagreementThreshold is decimal threshold && scored.Count >= 2)
            {
                var ordered = scored
                    .OrderBy(item => AssessmentQualitySourceTypes.Order(item.EvaluationType))
                    .ThenBy(item => item.EvaluationType, StringComparer.Ordinal)
                    .ToList();
                highestScore = ordered.Max(item => item.Score);
                lowestScore = ordered.Min(item => item.Score);
                spread = highestScore.Value - lowestScore.Value;
                highestType = ordered.First(item => item.Score == highestScore.Value).EvaluationType;
                lowestType = ordered.First(item => item.Score == lowestScore.Value).EvaluationType;
                hasDisagreement = spread.Value > threshold;

                if (hasDisagreement)
                {
                    warningLabels.Add(AssessmentQualityLabels.DisagreementSpread(
                        highestType,
                        highestScore.Value,
                        lowestType,
                        lowestScore.Value,
                        spread.Value,
                        threshold));

                    for (var i = 0; i < ordered.Count; i++)
                    {
                        for (var j = i + 1; j < ordered.Count; j++)
                        {
                            var pairSpread = Math.Abs(ordered[i].Score - ordered[j].Score);
                            if (pairSpread <= threshold)
                                continue;

                            var label = AssessmentQualityLabels.DisagreementPair(
                                ordered[i].EvaluationType,
                                ordered[i].Score,
                                ordered[j].EvaluationType,
                                ordered[j].Score,
                                pairSpread,
                                threshold);
                            pairs.Add(new SourceDisagreementPair
                            {
                                SourceA = ordered[i].EvaluationType,
                                SourceALabel = AssessmentNonResponseUi.EvaluationTypeLabel(ordered[i].EvaluationType),
                                ScoreA = ordered[i].Score,
                                SourceB = ordered[j].EvaluationType,
                                SourceBLabel = AssessmentNonResponseUi.EvaluationTypeLabel(ordered[j].EvaluationType),
                                ScoreB = ordered[j].Score,
                                Spread = pairSpread,
                                Threshold = threshold,
                                Label = label
                            });
                            warningLabels.Add(label);
                        }
                    }
                }
            }

            var badges = new List<string>();
            if (hasCoverageWarning)
                badges.Add(AssessmentQualityLabels.CoverageWarningBadge);
            if (hasDisagreement)
                badges.Add(AssessmentQualityLabels.DisagreementWarningBadge);

            return new EmployeeQualityAssessment
            {
                CycleId = Guid.Empty,
                EmployeeId = input.EmployeeId,
                EmployeeName = string.IsNullOrWhiteSpace(input.EmployeeName)
                    ? AssessmentQualityLabels.Unassigned
                    : input.EmployeeName.Trim(),
                EmployeeCode = string.IsNullOrWhiteSpace(input.EmployeeCode)
                    ? AssessmentQualityLabels.Unassigned
                    : input.EmployeeCode.Trim(),
                AggregateId = input.AggregateId,
                AggregateStatus = input.AggregateStatus,
                TotalValidResponses = totalValid,
                TotalExpectedResponses = totalExpected,
                OverallCoveragePercent = overall,
                OverallCoverageLabel = AssessmentQualityLabels.CoverageRatio(totalValid, totalExpected, overall),
                PresentSourceCount = present,
                TotalSourceCount = assessed.Count,
                HasCoverageWarning = hasCoverageWarning,
                HasDisagreementWarning = hasDisagreement,
                DisagreementSpread = spread,
                DisagreementThreshold = input.DisagreementThreshold,
                HighestSourceType = highestType,
                HighestSourceScore = highestScore,
                LowestSourceType = lowestType,
                LowestSourceScore = lowestScore,
                LowPeerCoverageNotice = lowPeerNotice,
                BadgeLabel = badges.Count == 0 ? AssessmentQualityLabels.Unassigned : string.Join(" · ", badges),
                DetailLabel = warningLabels.Count == 0
                    ? AssessmentQualityLabels.CoverageRatio(totalValid, totalExpected, overall)
                    : string.Join(" ", warningLabels),
                Sources = assessed,
                DisagreementPairs = pairs,
                WarningLabels = warningLabels
            };
        }

        private async Task EnsureCycleAccessAsync(CancellationToken ct)
        {
            AccessGuard.RequireAuthenticated();
            RequireCycleRole();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireCycleRole();
        }

        private async Task EnsureEmployeeAccessAsync(Guid employeeId, CancellationToken ct)
        {
            AccessGuard.RequireAuthenticated();
            RequireEmployeeRole(employeeId);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireEmployeeRole(employeeId);
        }

        private static void RequireCycleRole()
        {
            if (CanOpenCycleScreen)
                return;

            var denied = new UnauthorizedAccessException(CycleRoleDeniedMessage);
            EncryptedAudit.AccessDenied("AssessmentQualityService.RequireCycleRole", denied);
            throw denied;
        }

        private static void RequireEmployeeRole(Guid employeeId)
        {
            if (CanReadEmployee(employeeId))
                return;

            var denied = new UnauthorizedAccessException(EmployeeRoleDeniedMessage);
            EncryptedAudit.AccessDenied("AssessmentQualityService.RequireEmployeeRole", denied);
            throw denied;
        }

        private static CycleQualitySummary EmptyCycle(EvaluationCycle cycle)
            => new()
            {
                CycleId = cycle.Id,
                CycleTitle = cycle.Title,
                PolicyVersionId = cycle.AggregationPolicyVersionId,
                HasPolicy = cycle.AggregationPolicyVersionId != null,
                HasAggregates = false,
                EmployeeCount = 0,
                EmployeesWithCoverageWarningCount = 0,
                EmployeesWithDisagreementWarningCount = 0,
                AverageOverallCoveragePercent = 0m,
                SummaryLabel = AssessmentQualityLabels.EmptyCycleSummary,
                Employees = Array.Empty<EmployeeQualityAssessment>()
            };

        private static CycleQualitySummary BuildCycleSummary(
            EvaluationCycle cycle,
            IReadOnlyList<EmployeeQualityAssessment> employees)
        {
            if (employees.Count == 0)
                return EmptyCycle(cycle);

            var coverage = employees.Count(item => item.HasCoverageWarning);
            var disagreement = employees.Count(item => item.HasDisagreementWarning);
            var average = decimal.Round(
                employees.Average(item => item.OverallCoveragePercent),
                2,
                MidpointRounding.AwayFromZero);
            return new CycleQualitySummary
            {
                CycleId = cycle.Id,
                CycleTitle = cycle.Title,
                PolicyVersionId = cycle.AggregationPolicyVersionId,
                HasPolicy = cycle.AggregationPolicyVersionId != null,
                HasAggregates = true,
                EmployeeCount = employees.Count,
                EmployeesWithCoverageWarningCount = coverage,
                EmployeesWithDisagreementWarningCount = disagreement,
                AverageOverallCoveragePercent = average,
                SummaryLabel = AssessmentQualityLabels.CycleSummary(coverage, disagreement, average),
                Employees = employees
                    .Select(item => WithCycleId(item, cycle.Id))
                    .ToList()
            };
        }

        private static EmployeeQualityAssessment WithCycleId(EmployeeQualityAssessment item, Guid cycleId)
            => new()
            {
                CycleId = cycleId,
                EmployeeId = item.EmployeeId,
                EmployeeName = item.EmployeeName,
                EmployeeCode = item.EmployeeCode,
                AggregateId = item.AggregateId,
                AggregateStatus = item.AggregateStatus,
                TotalValidResponses = item.TotalValidResponses,
                TotalExpectedResponses = item.TotalExpectedResponses,
                OverallCoveragePercent = item.OverallCoveragePercent,
                OverallCoverageLabel = item.OverallCoverageLabel,
                PresentSourceCount = item.PresentSourceCount,
                TotalSourceCount = item.TotalSourceCount,
                HasCoverageWarning = item.HasCoverageWarning,
                HasDisagreementWarning = item.HasDisagreementWarning,
                DisagreementSpread = item.DisagreementSpread,
                DisagreementThreshold = item.DisagreementThreshold,
                HighestSourceType = item.HighestSourceType,
                HighestSourceScore = item.HighestSourceScore,
                LowestSourceType = item.LowestSourceType,
                LowestSourceScore = item.LowestSourceScore,
                LowPeerCoverageNotice = item.LowPeerCoverageNotice,
                BadgeLabel = item.BadgeLabel,
                DetailLabel = item.DetailLabel,
                Sources = item.Sources,
                DisagreementPairs = item.DisagreementPairs,
                WarningLabels = item.WarningLabels
            };

        private static List<EvaluationAggregate> SelectLatestAggregates(
            IReadOnlyList<EvaluationAggregate> aggregates,
            bool publishedOnly)
        {
            var selected = new List<EvaluationAggregate>();
            foreach (var group in aggregates.GroupBy(item => item.EmployeeId))
            {
                var published = Latest(group, EvaluationAggregateStatuses.Published);
                if (published != null)
                {
                    selected.Add(published);
                    continue;
                }

                if (publishedOnly)
                    continue;

                var draft = Latest(group, EvaluationAggregateStatuses.Draft);
                if (draft != null)
                    selected.Add(draft);
            }

            return selected;
        }

        private static EvaluationAggregate? Latest(IEnumerable<EvaluationAggregate> rows, string status)
            => rows
                .Where(item => item.Status == status)
                .OrderByDescending(item => item.ComputedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefault();

        private static EmployeeQualityInput BuildInput(
            Guid cycleId,
            EvaluationAggregate aggregate,
            AggregationPolicyVersion policy,
            IReadOnlyList<AggregationPolicySourceWeight>? weights,
            IReadOnlyList<EvaluationSourceResult>? sourceResults,
            EmployeeNameRow? employee,
            bool redactLowPeerScore)
        {
            _ = cycleId;
            var expectedTypes = (weights ?? Array.Empty<AggregationPolicySourceWeight>())
                .Select(item => item.EvaluationType)
                .Where(AssessmentQualitySourceTypes.IsQualitySource)
                .Select(item =>
                {
                    AggregationPolicyRules.TryCanonicalSourceType(item, out var canonical);
                    return canonical;
                })
                .Distinct(StringComparer.Ordinal)
                .OrderBy(AssessmentQualitySourceTypes.Order)
                .ToList();

            var matched = MatchSourceResults(sourceResults, aggregate);
            if (expectedTypes.Count == 0)
            {
                expectedTypes = matched
                    .Select(item => item.EvaluationType)
                    .Where(AssessmentQualitySourceTypes.IsQualitySource)
                    .Select(item =>
                    {
                        AggregationPolicyRules.TryCanonicalSourceType(item, out var canonical);
                        return canonical;
                    })
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(AssessmentQualitySourceTypes.Order)
                    .ToList();
            }

            var name = employee == null
                ? AssessmentQualityLabels.Unassigned
                : (employee.FirstName + " " + employee.LastName).Trim();
            var code = FirstNonEmpty(employee?.PersonnelCode, employee?.NationalCode)
                ?? AssessmentQualityLabels.Unassigned;

            return new EmployeeQualityInput
            {
                EmployeeId = aggregate.EmployeeId,
                EmployeeName = string.IsNullOrWhiteSpace(name) ? AssessmentQualityLabels.Unassigned : name,
                EmployeeCode = code,
                AggregateId = aggregate.Id,
                AggregateStatus = aggregate.Status,
                MinPeerCount = policy.MinPeerCount,
                MinCoveragePercent = policy.MinCoveragePercent,
                DisagreementThreshold = policy.DisagreementThreshold,
                RedactLowPeerScore = redactLowPeerScore,
                ExpectedSourceTypes = expectedTypes,
                Sources = matched.Select(item => new EmployeeQualitySourceInput
                {
                    EvaluationType = item.EvaluationType,
                    Score = item.Score is double score ? (decimal)score : null,
                    ValidResponseCount = item.ValidResponseCount,
                    ExpectedResponseCount = item.ExpectedResponseCount,
                    CoveragePercent = item.CoveragePercent,
                    MissingFlag = item.MissingFlag
                }).ToList()
            };
        }

        private static List<EvaluationSourceResult> MatchSourceResults(
            IReadOnlyList<EvaluationSourceResult>? sourceResults,
            EvaluationAggregate aggregate)
        {
            var rows = (sourceResults ?? Array.Empty<EvaluationSourceResult>())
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
                .GroupBy(item =>
                {
                    AggregationPolicyRules.TryCanonicalSourceType(item.EvaluationType, out var canonical);
                    return string.IsNullOrEmpty(canonical) ? item.EvaluationType : canonical;
                }, StringComparer.Ordinal)
                .Select(group => group
                    .OrderByDescending(item => item.ComputedAt)
                    .ThenByDescending(item => item.Id)
                    .First())
                .ToList();
        }

        private static List<EmployeeQualitySourceInput> NormalizeSources(EmployeeQualityInput input)
        {
            var byType = new Dictionary<string, EmployeeQualitySourceInput>(StringComparer.Ordinal);
            foreach (var source in input.Sources ?? Array.Empty<EmployeeQualitySourceInput>())
            {
                if (source == null)
                    continue;
                if (!AggregationPolicyRules.TryCanonicalSourceType(source.EvaluationType, out var canonical))
                    continue;
                if (!AssessmentQualitySourceTypes.IsQualitySource(canonical))
                    continue;
                byType[canonical] = new EmployeeQualitySourceInput
                {
                    EvaluationType = canonical,
                    Score = source.Score,
                    ValidResponseCount = source.ValidResponseCount,
                    ExpectedResponseCount = source.ExpectedResponseCount,
                    CoveragePercent = source.CoveragePercent,
                    MissingFlag = source.MissingFlag
                };
            }

            var expected = (input.ExpectedSourceTypes ?? Array.Empty<string>())
                .Where(AssessmentQualitySourceTypes.IsQualitySource)
                .Select(item =>
                {
                    AggregationPolicyRules.TryCanonicalSourceType(item, out var canonical);
                    return canonical;
                })
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (expected.Count == 0)
                expected = byType.Keys.ToList();

            foreach (var type in expected)
            {
                if (byType.ContainsKey(type))
                    continue;
                byType[type] = new EmployeeQualitySourceInput
                {
                    EvaluationType = type,
                    Score = null,
                    ValidResponseCount = 0,
                    ExpectedResponseCount = 0,
                    CoveragePercent = 0m,
                    MissingFlag = true
                };
            }

            return byType.Values
                .OrderBy(item => AssessmentQualitySourceTypes.Order(item.EvaluationType))
                .ThenBy(item => item.EvaluationType, StringComparer.Ordinal)
                .ToList();
        }

        private static async Task<Dictionary<Guid, EmployeeNameRow>> LoadEmployeeNamesAsync(
            PersonnelDbContext db,
            IReadOnlyList<Guid> employeeIds,
            CancellationToken ct)
        {
            if (employeeIds.Count == 0)
                return new Dictionary<Guid, EmployeeNameRow>();

            var rows = await db.Employees.AsNoTracking()
                .Where(item => employeeIds.Contains(item.EmployeeId))
                .Select(item => new EmployeeNameRow
                {
                    EmployeeId = item.EmployeeId,
                    FirstName = item.FirstName,
                    LastName = item.LastName,
                    NationalCode = item.NationalCode,
                    PersonnelCode = item.Supplement != null ? item.Supplement.PersonnelCode : null
                })
                .ToListAsync(ct);
            return rows.ToDictionary(item => item.EmployeeId);
        }

        private static string? FirstNonEmpty(params string?[] values)
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }

            return null;
        }

        private sealed class EmployeeNameRow
        {
            public Guid EmployeeId { get; init; }
            public string FirstName { get; init; } = string.Empty;
            public string LastName { get; init; } = string.Empty;
            public string NationalCode { get; init; } = string.Empty;
            public string? PersonnelCode { get; init; }
        }
    }
}
