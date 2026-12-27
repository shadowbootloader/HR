using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// منطق صفحه تجمیع نتایج ارزیابی. انتشار سیاست، اتصال به چرخه و محاسبه/انتشار را
    /// به سرویس‌های موجود L01 می‌سپارد و قواعد آن‌ها را تکرار نمی‌کند.
    /// </summary>
    public sealed class EvaluationAggregationWorkspaceService
    {
        public const string RoleDeniedMessage =
            "مشاهده و مدیریت تجمیع نتایج ارزیابی فقط برای نقش منابع انسانی یا مدیر مجاز است.";
        public const string MissingCycleMessage = EvaluationAggregationService.MissingCycleMessage;
        public const string MissingEmployeeMessage = EvaluationAggregationService.MissingEmployeeMessage;
        public const string NoPolicyMessage = EvaluationAggregationService.NoPolicyMessage;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly AggregationPolicyService _policies;
        private readonly EvaluationCycleAggregationPolicyService _attach;
        private readonly EvaluationAggregationService _aggregation;
        private readonly AssessmentQualityService _quality;
        private readonly EvaluationScoreExplanationService _explanation;

        public EvaluationAggregationWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _policies = new AggregationPolicyService(_factory);
            _attach = new EvaluationCycleAggregationPolicyService(_factory);
            _aggregation = new EvaluationAggregationService(_factory);
            _quality = new AssessmentQualityService(_factory);
            _explanation = new EvaluationScoreExplanationService(_factory);
        }

        public static bool CanOpenScreen
            => AppRoles.CanManagePeople(AuthSession.Current?.Roles);

        public static bool CanManagePolicies
            => CanOpenScreen && PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite);

        public static bool CanComputeAndPublish
            => CanOpenScreen && PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite);

        public static AggregationPolicyDraft CreateStartingDraft(string code, string title)
            => AggregationPolicyDraft.CreateStartingDraft(code, title);

        public async Task<EvaluationAggregationWorkspaceSnapshot> LoadWorkspaceAsync(CancellationToken ct = default)
        {
            await EnsureScreenAccessAsync(ct);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var policies = await LoadPublishedPoliciesAsync(db, ct);
            var cycles = await LoadCyclesAsync(db, ct);

            return new EvaluationAggregationWorkspaceSnapshot
            {
                CanManagePolicies = CanManagePolicies,
                CanComputeAndPublish = CanComputeAndPublish,
                StartingDraft = CreateStartingDraft(string.Empty, string.Empty),
                Policies = policies,
                Cycles = cycles,
                MissingSourcePolicies =
                [
                    new() { Value = AggregationMissingSourcePolicies.Fail, Label = EvaluationAggregationUiLabels.FailPolicy },
                    new() { Value = AggregationMissingSourcePolicies.Redistribute, Label = EvaluationAggregationUiLabels.RedistributePolicy }
                ],
                LateResponsePolicies =
                [
                    new() { Value = AggregationLateResponsePolicies.Reject, Label = EvaluationAggregationUiLabels.RejectLate },
                    new() { Value = AggregationLateResponsePolicies.AcceptUntilClose, Label = EvaluationAggregationUiLabels.AcceptLate }
                ]
            };
        }

        public async Task<EvaluationAggregationReadinessSnapshot> LoadCycleReadinessAsync(
            Guid cycleId,
            CancellationToken ct = default)
        {
            await EnsureScreenAccessAsync(ct);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);

            var policy = await LoadAttachedPolicyAsync(db, cycle.AggregationPolicyVersionId, ct);
            var publishedLock = await HasPublishedAggregateAsync(db, cycle.Id, ct);
            var employees = await LoadCycleEmployeesAsync(db, cycle.Id, ct);
            var aggregates = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id
                    && (item.Status == EvaluationAggregateStatuses.Draft
                        || item.Status == EvaluationAggregateStatuses.Published))
                .Select(item => new AggregateScoreRow
                {
                    Id = item.Id,
                    EmployeeId = item.EmployeeId,
                    Status = item.Status,
                    Score = item.Score,
                    ComputedAt = item.ComputedAt,
                    BreakdownJson = item.BreakdownJson
                })
                .ToListAsync(ct);

            EvaluationAggregationReadiness? readiness = null;
            string? readinessNotice = null;
            if (cycle.AggregationPolicyVersionId == null)
            {
                readinessNotice = NoPolicyMessage;
            }
            else if (CanComputeAndPublish)
            {
                readiness = await _aggregation.GetReadinessAsync(cycle.Id, ct);
            }
            else
            {
                readinessNotice = EvaluationAggregationService.ReadinessRoleDeniedMessage;
            }

            var quality = await _quality.EvaluateCycleAsync(cycle.Id, ct);
            var qualityByEmployee = quality.Employees.ToDictionary(item => item.EmployeeId);
            var readinessByEmployee = (readiness?.Employees ?? Array.Empty<EvaluationAggregationReadinessRow>())
                .ToDictionary(item => item.EmployeeId);
            var rows = new List<EvaluationAggregationEmployeeRow>();
            foreach (var employee in employees)
            {
                var draft = Latest(aggregates, employee.EmployeeId, EvaluationAggregateStatuses.Draft);
                var published = Latest(aggregates, employee.EmployeeId, EvaluationAggregateStatuses.Published);
                readinessByEmployee.TryGetValue(employee.EmployeeId, out var ready);
                qualityByEmployee.TryGetValue(employee.EmployeeId, out var employeeQuality);
                var missing = ready != null && (ready.ReasonCodes.Count > 0 || !ready.TotalPossible);
                var openAppeal = HasOpenAppeal(draft?.BreakdownJson) || HasOpenAppeal(published?.BreakdownJson);
                var sourceChanged = false;
                if (published != null && CanComputeAndPublish)
                    sourceChanged = await SourceChangedAsync(cycle.Id, employee.EmployeeId, ct);

                var warnings = new List<string>();
                if (ready != null)
                    warnings.AddRange(ready.ReasonLabels);
                if (openAppeal && !warnings.Contains(EvaluationAggregationLabels.OpenAppealLabel))
                    warnings.Add(EvaluationAggregationLabels.OpenAppealLabel);
                if (sourceChanged)
                    warnings.Add("ورودی‌ها پس از انتشار نتیجه تغییر کرده‌اند.");
                if (employeeQuality != null)
                {
                    foreach (var label in employeeQuality.WarningLabels)
                    {
                        if (!warnings.Contains(label))
                            warnings.Add(label);
                    }
                }

                var canCompute = CanComputeAndPublish
                    && cycle.AggregationPolicyVersionId != null
                    && !string.Equals(cycle.Status, EvaluationCycleStatuses.Planned, StringComparison.Ordinal);
                rows.Add(new EvaluationAggregationEmployeeRow
                {
                    EmployeeId = employee.EmployeeId,
                    EmployeeName = employee.Name,
                    StatusLabel = EmployeeStatusLabel(draft, published, sourceChanged, missing, openAppeal),
                    DraftAggregateId = draft?.Id,
                    PublishedAggregateId = published?.Id,
                    DraftScore = ToDecimal(draft?.Score),
                    PublishedScore = ToDecimal(published?.Score),
                    DraftScoreLabel = EvaluationAggregationUiLabels.Score(ToDecimal(draft?.Score)),
                    PublishedScoreLabel = EvaluationAggregationUiLabels.Score(ToDecimal(published?.Score)),
                    SourceChanged = sourceChanged,
                    HasOpenAppeal = openAppeal,
                    MissingSources = missing,
                    HasPublishedResult = published != null,
                    CanCompute = canCompute,
                    CanPublish = canCompute && draft != null,
                    WarningLabels = warnings,
                    IndicatorsLabel = IndicatorLabel(sourceChanged, openAppeal, missing),
                    HasCoverageWarning = employeeQuality?.HasCoverageWarning == true,
                    HasDisagreementWarning = employeeQuality?.HasDisagreementWarning == true,
                    QualityBadgeLabel = employeeQuality?.BadgeLabel ?? EvaluationAggregationUiLabels.Unassigned,
                    QualityCoverageLabel = employeeQuality?.OverallCoverageLabel ?? EvaluationAggregationUiLabels.Unassigned
                });
            }

            var attach = AttachState(cycle.Status, publishedLock, CanManagePolicies);
            var compute = ComputeState(cycle.Status, cycle.AggregationPolicyVersionId, CanComputeAndPublish);
            return new EvaluationAggregationReadinessSnapshot
            {
                CycleId = cycle.Id,
                CycleTitle = cycle.Title,
                CycleStatus = cycle.Status,
                CycleStatusLabel = EvaluationAggregationUiLabels.CycleStatus(cycle.Status),
                AggregationPolicyVersionId = cycle.AggregationPolicyVersionId,
                PolicyLabel = policy == null
                    ? EvaluationAggregationUiLabels.NoPolicy
                    : EvaluationAggregationUiLabels.PolicyVersion(policy.Code, policy.Title, policy.VersionNumber),
                HasPublishedAggregate = publishedLock,
                PolicyLocked = publishedLock,
                CanAttachPolicy = attach.Allowed,
                AttachBlockedReason = attach.Reason,
                CanCompute = compute.Allowed,
                ComputeBlockedReason = compute.Reason,
                ReadinessNotice = readinessNotice,
                QualitySummary = quality,
                Employees = rows
            };
        }

        public async Task<EvaluationAggregationHrBreakdown> LoadHrBreakdownAsync(
            Guid cycleId,
            Guid employeeId,
            CancellationToken ct = default)
        {
            await EnsureScreenAccessAsync(ct);
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            var cycleExists = await db.EvaluationCycles.AsNoTracking().AnyAsync(item => item.Id == cycleId, ct);
            if (!cycleExists)
                throw new InvalidOperationException(MissingCycleMessage);

            var employee = await db.Employees.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && !item.IsDeleted)
                .Select(item => new { item.FirstName, item.LastName })
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);
            var employeeName = (employee.FirstName + " " + employee.LastName).Trim();

            var draft = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId
                    && item.EmployeeId == employeeId
                    && item.Status == EvaluationAggregateStatuses.Draft)
                .OrderByDescending(item => item.ComputedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);
            var published = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId
                    && item.EmployeeId == employeeId
                    && item.Status == EvaluationAggregateStatuses.Published)
                .OrderByDescending(item => item.ComputedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);

            var quality = await _quality.EvaluateEmployeeAsync(cycleId, employeeId, ct);
            var selected = draft ?? published;
            if (selected == null)
            {
                return await AttachQualityAsync(new EvaluationAggregationHrBreakdown
                {
                    CycleId = cycleId,
                    EmployeeId = employeeId,
                    EmployeeName = employeeName
                }, quality, cycleId, employeeId, ct);
            }

            var sourceChanged = false;
            if (published != null && CanComputeAndPublish && AuthSession.Current?.EmployeeId != employeeId)
            {
                var view = await _aggregation.GetPublishedAsync(cycleId, employeeId, ct);
                if (view is EvaluationAggregateHrView hr)
                    sourceChanged = hr.SourceChangedSincePublish;
            }

            var breakdown = ToBreakdown(cycleId, employeeId, employeeName, selected, sourceChanged);
            if (draft != null && published != null)
            {
                return await AttachQualityAsync(new EvaluationAggregationHrBreakdown
                {
                    CycleId = breakdown.CycleId,
                    EmployeeId = breakdown.EmployeeId,
                    EmployeeName = breakdown.EmployeeName,
                    AggregateId = published.Id,
                    Status = published.Status,
                    StatusLabel = EvaluationAggregationUiLabels.AggregateStatus(published.Status),
                    TotalScore = ToDecimal(published.Score) ?? EvaluationAggregationBreakdown.Read(published.BreakdownJson)?.TotalScore,
                    TotalScoreLabel = EvaluationAggregationUiLabels.Score(
                        ToDecimal(published.Score) ?? EvaluationAggregationBreakdown.Read(published.BreakdownJson)?.TotalScore),
                    SourceChangedSincePublish = sourceChanged,
                    HasOpenAppeal = HasOpenAppeal(published.BreakdownJson) || HasOpenAppeal(draft.BreakdownJson),
                    OpenAppealNotice = HasOpenAppeal(published.BreakdownJson) || HasOpenAppeal(draft.BreakdownJson)
                        ? EvaluationAggregationLabels.OpenAppealLabel
                        : null,
                    WarningLabels = MergeWarnings(published.BreakdownJson, draft.BreakdownJson, sourceChanged),
                    Sources = ToBreakdown(cycleId, employeeId, employeeName, published, sourceChanged).Sources,
                    EffectiveWeights = ToBreakdown(cycleId, employeeId, employeeName, published, sourceChanged).EffectiveWeights,
                    ExcludedAttempts = ToBreakdown(cycleId, employeeId, employeeName, published, sourceChanged).ExcludedAttempts,
                    CurrentDraft = ToBreakdown(cycleId, employeeId, employeeName, draft, sourceChanged: false)
                }, quality, cycleId, employeeId, ct);
            }

            return await AttachQualityAsync(breakdown, quality, cycleId, employeeId, ct);
        }

        private async Task<EvaluationAggregationHrBreakdown> AttachQualityAsync(
            EvaluationAggregationHrBreakdown breakdown,
            EmployeeQualityAssessment? quality,
            Guid cycleId,
            Guid employeeId,
            CancellationToken ct)
        {
            IReadOnlyList<string> lines = Array.Empty<string>();
            if (breakdown.AggregateId is Guid aggregateId)
            {
                var explanation = await _explanation.ExplainEmployeeCycleAsync(
                    cycleId,
                    employeeId,
                    aggregateId,
                    ct);
                lines = explanation?.ExplanationLines ?? Array.Empty<string>();
            }

            return new EvaluationAggregationHrBreakdown
            {
                CycleId = breakdown.CycleId,
                EmployeeId = breakdown.EmployeeId,
                EmployeeName = breakdown.EmployeeName,
                AggregateId = breakdown.AggregateId,
                Status = breakdown.Status,
                StatusLabel = breakdown.StatusLabel,
                TotalScore = breakdown.TotalScore,
                TotalScoreLabel = breakdown.TotalScoreLabel,
                SourceChangedSincePublish = breakdown.SourceChangedSincePublish,
                HasOpenAppeal = breakdown.HasOpenAppeal,
                OpenAppealNotice = breakdown.OpenAppealNotice,
                WarningLabels = breakdown.WarningLabels,
                Sources = breakdown.Sources,
                EffectiveWeights = breakdown.EffectiveWeights,
                ExcludedAttempts = breakdown.ExcludedAttempts,
                CurrentDraft = breakdown.CurrentDraft,
                EmptyNotice = breakdown.EmptyNotice,
                Quality = quality,
                QualitySources = quality?.Sources ?? Array.Empty<SourceQualityAssessment>(),
                QualityDisagreementPairs = quality?.DisagreementPairs ?? Array.Empty<SourceDisagreementPair>(),
                QualityDetailLabel = quality?.DetailLabel ?? string.Empty,
                ExplanationLines = lines
            };
        }

        public async Task<AggregationPolicyVersionRecord> PublishPolicyVersionAsync(
            AggregationPolicyDraft draft,
            CancellationToken ct = default)
        {
            await EnsureScreenAccessAsync(ct);
            return await _policies.PublishVersionAsync(draft, ct);
        }

        public async Task AttachPolicyToCycleAsync(
            Guid cycleId,
            Guid? policyVersionId,
            CancellationToken ct = default)
        {
            await EnsureScreenAccessAsync(ct);
            await _attach.SetAsync(cycleId, policyVersionId, ct);
        }

        public async Task<EvaluationAggregateHrView> ComputeAggregateAsync(
            Guid cycleId,
            Guid employeeId,
            CancellationToken ct = default)
        {
            await EnsureScreenAccessAsync(ct);
            return await _aggregation.ComputeAsync(cycleId, employeeId, ct);
        }

        public async Task<EvaluationAggregatePublishResult> PublishAggregateAsync(
            Guid aggregateId,
            CancellationToken ct = default)
        {
            await EnsureScreenAccessAsync(ct);
            return await _aggregation.PublishAsync(aggregateId, ct);
        }

        private async Task EnsureScreenAccessAsync(CancellationToken ct)
        {
            AccessGuard.RequireAuthenticated();
            RequireHrAdminRole();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireHrAdminRole();
        }

        private static void RequireHrAdminRole()
        {
            if (AppRoles.CanManagePeople(AuthSession.Current?.Roles))
                return;

            var denied = new UnauthorizedAccessException(RoleDeniedMessage);
            EncryptedAudit.AccessDenied("EvaluationAggregationWorkspaceService.RequireHrAdminRole", denied);
            throw denied;
        }

        private static async Task<IReadOnlyList<EvaluationAggregationPolicyRow>> LoadPublishedPoliciesAsync(
            PersonnelDbContext db,
            CancellationToken ct)
        {
            var policies = await db.AggregationPolicies.AsNoTracking().ToListAsync(ct);
            var versions = await db.AggregationPolicyVersions.AsNoTracking()
                .Where(item => item.PublishedAt != null)
                .ToListAsync(ct);
            var versionIds = versions.Select(item => item.Id).ToList();
            var weights = versionIds.Count == 0
                ? new List<AggregationPolicySourceWeight>()
                : await db.AggregationPolicySourceWeights.AsNoTracking()
                    .Where(item => versionIds.Contains(item.PolicyVersionId))
                    .ToListAsync(ct);

            var policyById = policies.ToDictionary(item => item.Id);
            return versions
                .Where(item => policyById.ContainsKey(item.PolicyId))
                .Select(version =>
                {
                    var policy = policyById[version.PolicyId];
                    var sourceRows = weights
                        .Where(item => item.PolicyVersionId == version.Id)
                        .OrderBy(item => SourceOrder(item.EvaluationType))
                        .ThenBy(item => item.EvaluationType, StringComparer.Ordinal)
                        .Select(item => new AggregationPolicySourceWeightRecord
                        {
                            Id = item.Id,
                            EvaluationType = item.EvaluationType,
                            WeightPercent = item.WeightPercent
                        })
                        .ToList();
                    return new EvaluationAggregationPolicyRow
                    {
                        PolicyId = policy.Id,
                        VersionId = version.Id,
                        Code = policy.Code,
                        Title = policy.Title,
                        VersionNumber = version.VersionNumber,
                        VersionLabel = EvaluationAggregationUiLabels.PolicyVersion(policy.Code, policy.Title, version.VersionNumber),
                        MinPeerCount = version.MinPeerCount,
                        MinCoveragePercent = version.MinCoveragePercent,
                        MissingSourcePolicy = version.MissingSourcePolicy,
                        MissingSourcePolicyLabel = EvaluationAggregationUiLabels.MissingSourcePolicy(version.MissingSourcePolicy),
                        LateResponsePolicy = version.LateResponsePolicy,
                        LateResponsePolicyLabel = EvaluationAggregationUiLabels.LateResponsePolicy(version.LateResponsePolicy),
                        DisagreementThreshold = version.DisagreementThreshold,
                        DisagreementThresholdLabel = EvaluationAggregationUiLabels.Score(version.DisagreementThreshold),
                        WeightsLabel = string.Join("، ", sourceRows.Select(item =>
                            AssessmentNonResponseUi.EvaluationTypeLabel(item.EvaluationType)
                            + " "
                            + EvaluationAggregationUiLabels.Score(item.WeightPercent))),
                        PublishedBy = string.IsNullOrWhiteSpace(version.PublishedBy)
                            ? EvaluationAggregationUiLabels.Unassigned
                            : version.PublishedBy,
                        Sources = sourceRows
                    };
                })
                .OrderBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(item => item.VersionNumber)
                .ToList();
        }

        private async Task<IReadOnlyList<EvaluationAggregationCycleRow>> LoadCyclesAsync(
            PersonnelDbContext db,
            CancellationToken ct)
        {
            var cycles = await db.EvaluationCycles.AsNoTracking()
                .Where(item => item.Status == EvaluationCycleStatuses.Planned
                    || item.Status == EvaluationCycleStatuses.Active
                    || item.Status == EvaluationCycleStatuses.Closed)
                .ToListAsync(ct);
            var versionIds = cycles
                .Where(item => item.AggregationPolicyVersionId != null)
                .Select(item => item.AggregationPolicyVersionId!.Value)
                .Distinct()
                .ToList();
            var versions = versionIds.Count == 0
                ? new List<AggregationPolicyVersion>()
                : await db.AggregationPolicyVersions.AsNoTracking()
                    .Where(item => versionIds.Contains(item.Id))
                    .ToListAsync(ct);
            var policyIds = versions.Select(item => item.PolicyId).Distinct().ToList();
            var policies = policyIds.Count == 0
                ? new List<AggregationPolicy>()
                : await db.AggregationPolicies.AsNoTracking()
                    .Where(item => policyIds.Contains(item.Id))
                    .ToListAsync(ct);
            var cycleIds = cycles.Select(item => item.Id).ToList();
            var aggregates = cycleIds.Count == 0
                ? new List<AggregateLockRow>()
                : await db.EvaluationAggregates.AsNoTracking()
                    .Where(item => cycleIds.Contains(item.EvaluationCycleId))
                    .Select(item => new AggregateLockRow
                    {
                        CycleId = item.EvaluationCycleId,
                        Status = item.Status,
                        BreakdownJson = item.BreakdownJson
                    })
                    .ToListAsync(ct);

            var versionById = versions.ToDictionary(item => item.Id);
            var policyById = policies.ToDictionary(item => item.Id);
            var locked = new HashSet<Guid>();
            foreach (var row in aggregates)
            {
                if (row.Status == EvaluationAggregateStatuses.Published
                    || EvaluationAggregationBreakdown.HasPublishTime(row.BreakdownJson))
                {
                    locked.Add(row.CycleId);
                }
            }

            return cycles
                .OrderBy(item => StatusRank(item.Status))
                .ThenByDescending(item => item.StartDate)
                .ThenBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
                .Select(cycle =>
                {
                    AggregationPolicyVersion? version = null;
                    AggregationPolicy? policy = null;
                    if (cycle.AggregationPolicyVersionId is Guid versionId
                        && versionById.TryGetValue(versionId, out var foundVersion)
                        && policyById.TryGetValue(foundVersion.PolicyId, out var foundPolicy))
                    {
                        version = foundVersion;
                        policy = foundPolicy;
                    }

                    var published = locked.Contains(cycle.Id);
                    var attach = AttachState(cycle.Status, published, CanManagePolicies);
                    var compute = ComputeState(cycle.Status, cycle.AggregationPolicyVersionId, CanComputeAndPublish);
                    var policyLabel = policy == null || version == null
                        ? EvaluationAggregationUiLabels.NoPolicy
                        : EvaluationAggregationUiLabels.PolicyVersion(policy.Code, policy.Title, version.VersionNumber);
                    return new EvaluationAggregationCycleRow
                    {
                        Id = cycle.Id,
                        Code = cycle.Code,
                        Title = cycle.Title,
                        Status = cycle.Status,
                        StatusLabel = EvaluationAggregationUiLabels.CycleStatus(cycle.Status),
                        AggregationPolicyVersionId = cycle.AggregationPolicyVersionId,
                        PolicyLabel = policyLabel,
                        HasPublishedAggregate = published,
                        PolicyLocked = published,
                        LockLabel = published ? EvaluationAggregationUiLabels.PolicyLocked : string.Empty,
                        CanAttachPolicy = attach.Allowed,
                        AttachBlockedReason = attach.Reason,
                        CanCompute = compute.Allowed,
                        ComputeBlockedReason = compute.Reason,
                        DisplayLabel = cycle.Title + " · " + EvaluationAggregationUiLabels.CycleStatus(cycle.Status)
                            + " · " + policyLabel
                            + (published ? " · " + EvaluationAggregationUiLabels.PolicyLocked : string.Empty)
                    };
                })
                .ToList();
        }

        private static async Task<PolicyLabel?> LoadAttachedPolicyAsync(
            PersonnelDbContext db,
            Guid? versionId,
            CancellationToken ct)
        {
            if (versionId == null)
                return null;

            var version = await db.AggregationPolicyVersions.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == versionId.Value, ct);
            if (version == null)
                return null;
            var policy = await db.AggregationPolicies.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == version.PolicyId, ct);
            if (policy == null)
                return null;
            return new PolicyLabel(policy.Code, policy.Title, version.VersionNumber);
        }

        private static async Task<bool> HasPublishedAggregateAsync(
            PersonnelDbContext db,
            Guid cycleId,
            CancellationToken ct)
        {
            var rows = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId)
                .Select(item => new { item.Status, item.BreakdownJson })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                if (row.Status == EvaluationAggregateStatuses.Published)
                    return true;
                if (EvaluationAggregationBreakdown.HasPublishTime(row.BreakdownJson))
                    return true;
            }

            return false;
        }

        private static async Task<List<(Guid EmployeeId, string Name)>> LoadCycleEmployeesAsync(
            PersonnelDbContext db,
            Guid cycleId,
            CancellationToken ct)
        {
            var fromAttempts = db.AssessmentAttempts.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId)
                .Select(item => item.EmployeeId);
            var fromAssignments = db.AssessmentAssignments.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId)
                .Select(item => item.EmployeeId);
            var fromSnapshots =
                from snapshot in db.EvaluationCycleSnapshots.AsNoTracking()
                join row in db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
                    on snapshot.Id equals row.CycleSnapshotId
                where snapshot.EvaluationCycleId == cycleId
                select row.EmployeeId;
            var ids = fromAttempts.Union(fromAssignments).Union(fromSnapshots);
            var employees = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted && ids.Contains(item.EmployeeId))
                .Select(item => new { item.EmployeeId, item.FirstName, item.LastName })
                .ToListAsync(ct);
            return employees
                .OrderBy(item => item.LastName)
                .ThenBy(item => item.FirstName)
                .ThenBy(item => item.EmployeeId)
                .Select(item => (item.EmployeeId, (item.FirstName + " " + item.LastName).Trim()))
                .ToList();
        }

        private async Task<bool> SourceChangedAsync(Guid cycleId, Guid employeeId, CancellationToken ct)
        {
            if (AuthSession.Current?.EmployeeId == employeeId)
                return false;

            var view = await _aggregation.GetPublishedAsync(cycleId, employeeId, ct);
            return view is EvaluationAggregateHrView hr && hr.SourceChangedSincePublish;
        }

        private static EvaluationAggregationHrBreakdown ToBreakdown(
            Guid cycleId,
            Guid employeeId,
            string employeeName,
            EvaluationAggregate aggregate,
            bool sourceChanged)
        {
            var document = EvaluationAggregationBreakdown.Read(aggregate.BreakdownJson);
            var warnings = document?.WarningCodes.ToList() ?? new List<string>();
            if (document?.HasDisagreement == true && !warnings.Contains(EvaluationAggregationLabels.DisagreementCode))
                warnings.Add(EvaluationAggregationLabels.DisagreementCode);
            if ((document?.OpenAppealAttemptIds?.Count ?? 0) > 0
                && !warnings.Contains(EvaluationAggregationLabels.OpenAppealCode))
            {
                warnings.Add(EvaluationAggregationLabels.OpenAppealCode);
            }

            if (sourceChanged)
                warnings.Add("SourceChanged");

            var labels = EvaluationAggregationLabels.LabelsFor(
                warnings.Where(item => item != "SourceChanged")).ToList();
            if (sourceChanged)
                labels.Add("ورودی‌ها پس از انتشار نتیجه تغییر کرده‌اند.");

            var weights = document?.EffectiveWeights ?? new Dictionary<string, decimal>(StringComparer.Ordinal);
            var sources = (document?.Sources ?? new List<EvaluationAggregationBreakdownSource>())
                .Select(item =>
                {
                    weights.TryGetValue(item.EvaluationType, out var weight);
                    return new EvaluationAggregationHrSourceRow
                    {
                        EvaluationType = item.EvaluationType,
                        EvaluationTypeLabel = AssessmentNonResponseUi.EvaluationTypeLabel(item.EvaluationType),
                        Score = item.Score,
                        ScoreLabel = EvaluationAggregationUiLabels.Score(item.Score),
                        EffectiveWeight = weight,
                        EffectiveWeightLabel = EvaluationAggregationUiLabels.Score(weight),
                        Missing = item.Missing,
                        MissingLabel = item.Missing ? EvaluationAggregationUiLabels.MissingSource : string.Empty,
                        MissingReasonLabels = EvaluationAggregationLabels.LabelsFor(item.MissingReasonCodes)
                    };
                })
                .ToList();

            var excluded = (document?.Components ?? new List<EvaluationAggregationBreakdownComponent>())
                .Where(item => !item.Included)
                .Select(item => new EvaluationAggregationHrExcludedAttempt
                {
                    AttemptId = item.AttemptId,
                    EvaluationType = item.EvaluationType,
                    EvaluationTypeLabel = AssessmentNonResponseUi.EvaluationTypeLabel(item.EvaluationType),
                    ReasonCode = item.ReasonCode ?? string.Empty,
                    ReasonLabel = EvaluationAggregationLabels.LabelFor(item.ReasonCode),
                    Score = item.Score,
                    ScoreLabel = EvaluationAggregationUiLabels.Score(item.Score)
                })
                .ToList();

            var total = aggregate.Score is double score ? (decimal)score : document?.TotalScore;
            var openAppeal = (document?.OpenAppealAttemptIds?.Count ?? 0) > 0;
            return new EvaluationAggregationHrBreakdown
            {
                CycleId = cycleId,
                EmployeeId = employeeId,
                EmployeeName = employeeName,
                AggregateId = aggregate.Id,
                Status = aggregate.Status,
                StatusLabel = EvaluationAggregationUiLabels.AggregateStatus(aggregate.Status),
                TotalScore = total,
                TotalScoreLabel = EvaluationAggregationUiLabels.Score(total),
                SourceChangedSincePublish = sourceChanged,
                HasOpenAppeal = openAppeal,
                OpenAppealNotice = openAppeal ? EvaluationAggregationLabels.OpenAppealLabel : null,
                WarningLabels = labels,
                Sources = sources,
                EffectiveWeights = weights
                    .OrderBy(item => SourceOrder(item.Key))
                    .ThenBy(item => item.Key, StringComparer.Ordinal)
                    .Select(item => new EvaluationAggregationHrWeightRow
                    {
                        EvaluationType = item.Key,
                        EvaluationTypeLabel = AssessmentNonResponseUi.EvaluationTypeLabel(item.Key),
                        WeightPercent = item.Value,
                        WeightLabel = EvaluationAggregationUiLabels.Score(item.Value)
                    })
                    .ToList(),
                ExcludedAttempts = excluded
            };
        }

        private static IReadOnlyList<string> MergeWarnings(string? publishedJson, string? draftJson, bool sourceChanged)
        {
            var labels = new List<string>();
            foreach (var json in new[] { publishedJson, draftJson })
            {
                var document = EvaluationAggregationBreakdown.Read(json);
                foreach (var label in EvaluationAggregationLabels.LabelsFor(document?.WarningCodes))
                {
                    if (!labels.Contains(label))
                        labels.Add(label);
                }

                if ((document?.OpenAppealAttemptIds?.Count ?? 0) > 0
                    && !labels.Contains(EvaluationAggregationLabels.OpenAppealLabel))
                {
                    labels.Add(EvaluationAggregationLabels.OpenAppealLabel);
                }
            }

            if (sourceChanged)
                labels.Add("ورودی‌ها پس از انتشار نتیجه تغییر کرده‌اند.");
            return labels;
        }

        private static AggregateScoreRow? Latest(
            IReadOnlyList<AggregateScoreRow> rows,
            Guid employeeId,
            string status)
            => rows
                .Where(item => item.EmployeeId == employeeId && item.Status == status)
                .OrderByDescending(item => item.ComputedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefault();

        private static bool HasOpenAppeal(string? json)
            => (EvaluationAggregationBreakdown.Read(json)?.OpenAppealAttemptIds?.Count ?? 0) > 0;

        private static string EmployeeStatusLabel(
            AggregateScoreRow? draft,
            AggregateScoreRow? published,
            bool sourceChanged,
            bool missing,
            bool openAppeal)
        {
            var parts = new List<string>();
            if (published != null)
                parts.Add(EvaluationAggregationUiLabels.PublishedStatus);
            else if (draft != null)
                parts.Add(EvaluationAggregationUiLabels.DraftStatus);
            else
                parts.Add(EvaluationAggregationUiLabels.NoAggregate);
            if (draft != null && published != null)
                parts.Add(EvaluationAggregationUiLabels.DraftStatus);
            if (sourceChanged)
                parts.Add(EvaluationAggregationUiLabels.StaleStatus);
            if (missing)
                parts.Add(EvaluationAggregationUiLabels.MissingSource);
            if (openAppeal)
                parts.Add(EvaluationAggregationUiLabels.OpenAppeal);
            return string.Join(" · ", parts);
        }

        private static string IndicatorLabel(bool sourceChanged, bool openAppeal, bool missing)
        {
            var parts = new List<string>();
            if (sourceChanged)
                parts.Add(EvaluationAggregationUiLabels.StaleStatus);
            if (openAppeal)
                parts.Add(EvaluationAggregationUiLabels.OpenAppeal);
            if (missing)
                parts.Add(EvaluationAggregationUiLabels.MissingSource);
            return parts.Count == 0 ? EvaluationAggregationUiLabels.Unassigned : string.Join(" · ", parts);
        }

        private static (bool Allowed, string Reason) AttachState(string status, bool locked, bool canManage)
        {
            if (!canManage)
                return (false, AggregationPolicyService.RoleDeniedMessage);
            if (EvaluationCycleStatuses.IsClosed(status))
                return (false, EvaluationCycleAggregationPolicyService.ClosedCycleMessage);
            if (locked && string.Equals(status, EvaluationCycleStatuses.Active, StringComparison.Ordinal))
                return (false, EvaluationCycleAggregationPolicyService.PublishedResultsMessage);
            return (true, string.Empty);
        }

        private static (bool Allowed, string Reason) ComputeState(string status, Guid? policyVersionId, bool canCompute)
        {
            if (!canCompute)
                return (false, EvaluationAggregationService.RoleDeniedMessage);
            if (string.Equals(status, EvaluationCycleStatuses.Planned, StringComparison.Ordinal))
                return (false, EvaluationAggregationService.PlannedComputeMessage);
            if (policyVersionId == null)
                return (false, EvaluationAggregationService.NoPolicyMessage);
            return (true, string.Empty);
        }

        private static decimal? ToDecimal(double? value)
            => value is double score ? (decimal)score : null;

        private static int StatusRank(string status) => status switch
        {
            EvaluationCycleStatuses.Active => 0,
            EvaluationCycleStatuses.Planned => 1,
            EvaluationCycleStatuses.Closed => 2,
            _ => 3
        };

        private static int SourceOrder(string evaluationType)
        {
            for (var i = 0; i < EvaluationTypes.All.Length; i++)
            {
                if (string.Equals(EvaluationTypes.All[i], evaluationType, StringComparison.Ordinal))
                    return i;
            }

            return EvaluationTypes.All.Length;
        }

        private sealed class AggregateScoreRow
        {
            public Guid Id { get; init; }
            public Guid EmployeeId { get; init; }
            public string Status { get; init; } = string.Empty;
            public double? Score { get; init; }
            public DateTime ComputedAt { get; init; }
            public string? BreakdownJson { get; init; }
        }

        private sealed class AggregateLockRow
        {
            public Guid CycleId { get; init; }
            public string Status { get; init; } = string.Empty;
            public string? BreakdownJson { get; init; }
        }

        private sealed record PolicyLabel(string Code, string Title, int VersionNumber);
    }
}
