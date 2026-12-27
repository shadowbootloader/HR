using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// محاسبه، انتشار و خواندن نتیجه تجمیع. هیچ مسیری این کار را خودکار انجام نمی‌دهد.
    /// </summary>
    public sealed class EvaluationAggregationService : IEvaluationAggregationService
    {
        public const string RoleDeniedMessage =
            "محاسبه و انتشار نتیجه تجمیع فقط برای نقش منابع انسانی یا مدیر مجاز است.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string PlannedComputeMessage =
            "محاسبه نتیجه تجمیع فقط برای چرخه فعال یا بسته‌شده مجاز است.";
        public const string NoPolicyMessage =
            "برای این چرخه سیاست تجمیع وصل نشده است.";
        public const string MissingAggregateMessage = "نتیجه تجمیع یافت نشد.";
        public const string NotDraftMessage = "فقط پیش‌نویس نتیجه تجمیع قابل انتشار است.";
        public const string NoScoreMessage = "نتیجه بدون نمره کل قابل انتشار نیست.";
        public const string PlannedPublishMessage =
            "انتشار نتیجه تجمیع برای چرخه برنامه‌ریزی‌شده مجاز نیست.";
        public const string PolicyChangedMessage =
            "سیاست چرخه با سیاست این پیش‌نویس یکی نیست. دوباره محاسبه کنید.";
        public const string InputsChangedMessage =
            "ورودی‌ها از زمان محاسبه تغییر کرده‌اند. دوباره محاسبه کنید.";
        public const string SelfPublishDeniedMessage =
            "تا وقتی حساب دیگری می‌تواند نتیجه را منتشر کند، انتشار نتیجه خودتان مجاز نیست.";
        public const string SelfPublishNotice =
            "شما نتیجه خودتان را منتشر کردید چون حساب دیگری برای انتشار وجود ندارد.";
        public const string OpenAppealWarning =
            "روی یکی از تلاش‌های مشمول اعتراض باز وجود دارد.";
        public const string FewPeersNote =
            "جزئیات منبع نشان داده نمی‌شود چون تعداد ارزیاب همتا کم است.";
        public const string ReadDeniedMessage =
            "مشاهده نتیجه تجمیع این کارمند مجاز نیست.";
        public const string ReadinessRoleDeniedMessage =
            "مشاهده آمادگی تجمیع فقط برای نقش منابع انسانی یا مدیر مجاز است.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public EvaluationAggregationService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task<EvaluationAggregateHrView> ComputeAsync(
            Guid cycleId,
            Guid employeeId,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Aggregation",
                "Compute",
                "EvaluationAggregate",
                () => ComputeCoreAsync(cycleId, employeeId, ct),
                employeeId.ToString());

        public Task<EvaluationAggregatePublishResult> PublishAsync(
            Guid aggregateId,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Aggregation",
                "Publish",
                "EvaluationAggregate",
                () => PublishCoreAsync(aggregateId, ct),
                aggregateId.ToString());

        public async Task<EvaluationAggregateAudienceView?> GetPublishedAsync(
            Guid cycleId,
            Guid employeeId,
            CancellationToken ct = default)
        {
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            await RequireLiveEmployeeAsync(db, employeeId, ct);

            var published = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycleId
                    && item.EmployeeId == employeeId
                    && item.Status == EvaluationAggregateStatuses.Published)
                .OrderByDescending(item => item.ComputedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);

            var hrOrAdmin = AppRoles.CanManagePeople(AuthSession.Current?.Roles);
            var self = AuthSession.Current?.EmployeeId == employeeId;
            if (hrOrAdmin && !self)
                return await BuildHrPublishedViewAsync(db, cycle, employeeId, published, ct);

            if (published == null)
            {
                if (hrOrAdmin && self)
                    return null;
                if (!hrOrAdmin && !self && !IsDepartmentManagerAudience())
                    throw DeniedRead();
                return null;
            }

            if (self || (hrOrAdmin && self))
                return await BuildEmployeeViewAsync(db, published, ct);

            if (IsDepartmentManagerAudience())
                return await BuildManagerViewAsync(db, published, ct);

            if (!self)
                throw DeniedRead();

            return await BuildEmployeeViewAsync(db, published, ct);
        }

        public async Task<EvaluationAggregationReadiness> GetReadinessAsync(
            Guid cycleId,
            CancellationToken ct = default)
        {
            RequireComputeAccess();
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireComputeAccess();

            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            if (cycle.AggregationPolicyVersionId == null)
                throw new InvalidOperationException(NoPolicyMessage);

            var loaded = await LoadCycleInputsAsync(db, cycle, employeeId: null, ct);
            var cycleEmployeeIds = CycleEmployeeIds(db, cycle.Id);
            var employees = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted && cycleEmployeeIds.Contains(item.EmployeeId))
                .Select(item => new { item.EmployeeId, item.FirstName, item.LastName })
                .ToListAsync(ct);

            var rows = new List<EvaluationAggregationReadinessRow>();
            var callerId = AuthSession.Current?.EmployeeId;
            var omitted = false;
            foreach (var employee in employees.OrderBy(item => item.LastName).ThenBy(item => item.FirstName).ThenBy(item => item.EmployeeId))
            {
                if (callerId == employee.EmployeeId)
                {
                    omitted = true;
                    continue;
                }

                var calculation = CalculateFor(loaded, employee.EmployeeId, cycle.EndDate);
                var reasons = ReadinessReasons(calculation);
                if (reasons.Count == 0 && calculation.TotalScore != null)
                    continue;

                rows.Add(new EvaluationAggregationReadinessRow
                {
                    EmployeeId = employee.EmployeeId,
                    EmployeeName = (employee.FirstName + " " + employee.LastName).Trim(),
                    TotalPossible = calculation.TotalScore != null,
                    ReasonCodes = reasons.Select(item => item.Code).ToList(),
                    ReasonLabels = reasons.Select(item => item.Label).ToList()
                });
            }

            return new EvaluationAggregationReadiness
            {
                CycleId = cycleId,
                OwnRowOmitted = omitted,
                Employees = rows
            };
        }

        private async Task<EvaluationAggregateHrView> ComputeCoreAsync(
            Guid cycleId,
            Guid employeeId,
            CancellationToken ct)
        {
            RequireComputeAccess();
            if (cycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireComputeAccess();

            return await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, cycleId, async () =>
            {
                var cycle = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == cycleId, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                if (string.Equals(cycle.Status, EvaluationCycleStatuses.Planned, StringComparison.Ordinal))
                    throw new InvalidOperationException(PlannedComputeMessage);
                await RequireLiveEmployeeAsync(db, employeeId, ct);
                if (cycle.AggregationPolicyVersionId == null)
                    throw new InvalidOperationException(NoPolicyMessage);

                var loaded = await LoadCycleInputsAsync(db, cycle, employeeId, ct);
                var calculation = CalculateFor(loaded, employeeId, cycle.EndDate);
                var openAppeals = OpenAppealsFor(loaded, employeeId, calculation);
                var now = DateTime.UtcNow;
                var actor = Cut(AuthSession.ActorName, 100);

                var drafts = await db.EvaluationAggregates
                    .Where(item => item.EvaluationCycleId == cycleId
                        && item.EmployeeId == employeeId
                        && item.Status == EvaluationAggregateStatuses.Draft)
                    .ToListAsync(ct);
                foreach (var draft in drafts)
                    draft.Status = EvaluationAggregateStatuses.Superseded;

                var document = EvaluationAggregationBreakdown.FromCalculation(loaded.Policy, calculation, openAppeals);
                var aggregate = new EvaluationAggregate
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employeeId,
                    EvaluationCycleId = cycleId,
                    PolicyVersionId = loaded.Policy.VersionId,
                    JobProfileVersionId = loaded.JobProfiles.TryGetValue(employeeId, out var profile) ? profile : null,
                    Score = calculation.TotalScore is decimal score ? (double)score : null,
                    Status = EvaluationAggregateStatuses.Draft,
                    BreakdownJson = EvaluationAggregationBreakdown.Write(document),
                    ComputedAt = now,
                    ComputedBy = actor
                };
                db.EvaluationAggregates.Add(aggregate);
                AddComponents(db, aggregate.Id, calculation);
                AddSourceResults(db, aggregate, calculation, now);
                await db.SaveChangesAsync(ct);
                return ToHrView(aggregate, document, calculation, sourceChanged: false, currentDraft: null);
            });
        }

        private async Task<EvaluationAggregatePublishResult> PublishCoreAsync(Guid aggregateId, CancellationToken ct)
        {
            RequireComputeAccess();
            if (aggregateId == Guid.Empty)
                throw new InvalidOperationException(MissingAggregateMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireComputeAccess();

            var preview = await db.EvaluationAggregates.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == aggregateId, ct)
                ?? throw new InvalidOperationException(MissingAggregateMessage);

            var published = await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, preview.EvaluationCycleId, async () =>
            {
                var aggregate = await db.EvaluationAggregates.FirstOrDefaultAsync(item => item.Id == aggregateId, ct)
                    ?? throw new InvalidOperationException(MissingAggregateMessage);
                if (aggregate.Status != EvaluationAggregateStatuses.Draft)
                    throw new InvalidOperationException(NotDraftMessage);

                var cycle = await db.EvaluationCycles.FirstOrDefaultAsync(item => item.Id == aggregate.EvaluationCycleId, ct)
                    ?? throw new InvalidOperationException(MissingCycleMessage);
                if (string.Equals(cycle.Status, EvaluationCycleStatuses.Planned, StringComparison.Ordinal))
                    throw new InvalidOperationException(PlannedPublishMessage);
                if (cycle.AggregationPolicyVersionId != aggregate.PolicyVersionId)
                    throw new InvalidOperationException(PolicyChangedMessage);

                var loaded = await LoadCycleInputsAsync(db, cycle, aggregate.EmployeeId, ct);
                var calculation = CalculateFor(loaded, aggregate.EmployeeId, cycle.EndDate);
                var openAppeals = OpenAppealsFor(loaded, aggregate.EmployeeId, calculation);
                var stored = EvaluationAggregationBreakdown.Read(aggregate.BreakdownJson)
                    ?? throw new InvalidOperationException(InputsChangedMessage);
                if (!EvaluationAggregationBreakdown.SameResult(stored, calculation))
                    throw new InvalidOperationException(InputsChangedMessage);

                if (aggregate.Score == null || calculation.TotalScore == null)
                    throw new InvalidOperationException(PublishNoScoreMessage(calculation));

                var selfPublish = IsOwnResult(aggregate.EmployeeId, loaded.Accounts);
                string? notice = null;
                if (selfPublish && await HasOtherPublisherAsync(db, aggregate.EmployeeId))
                    throw new InvalidOperationException(SelfPublishDeniedMessage);
                if (selfPublish)
                    notice = SelfPublishNotice;

                var previous = await db.EvaluationAggregates
                    .Where(item => item.EvaluationCycleId == aggregate.EvaluationCycleId
                        && item.EmployeeId == aggregate.EmployeeId
                        && item.Status == EvaluationAggregateStatuses.Published)
                    .ToListAsync(ct);
                foreach (var row in previous)
                    row.Status = EvaluationAggregateStatuses.Superseded;

                var publishedAt = DateTime.UtcNow;
                var publisher = Cut(AuthSession.ActorName, 100);
                stored.PublishedAt = publishedAt;
                stored.PublishedBy = publisher;
                stored.OpenAppealAttemptIds = openAppeals.OrderBy(item => item).ToList();
                aggregate.Status = EvaluationAggregateStatuses.Published;
                aggregate.PreviousAggregateId = previous
                    .OrderByDescending(item => item.ComputedAt)
                    .ThenByDescending(item => item.Id)
                    .Select(item => (Guid?)item.Id)
                    .FirstOrDefault();
                aggregate.BreakdownJson = EvaluationAggregationBreakdown.Write(stored);
                await db.SaveChangesAsync(ct);

                var warnings = new List<string>();
                var labels = new List<string>();
                if (calculation.HasDisagreement)
                {
                    warnings.Add(EvaluationAggregationLabels.DisagreementCode);
                    labels.Add(EvaluationAggregationLabels.LabelFor(EvaluationAggregationLabels.DisagreementCode));
                }

                if (openAppeals.Count > 0)
                {
                    warnings.Add(EvaluationAggregationLabels.OpenAppealCode);
                    labels.Add(EvaluationAggregationLabels.LabelFor(EvaluationAggregationLabels.OpenAppealCode));
                }

                warnings.AddRange(calculation.WarningCodes);
                labels.AddRange(calculation.WarningLabels);

                return new EvaluationAggregatePublishResult
                {
                    Aggregate = ToHrView(aggregate, stored, calculation, sourceChanged: false, currentDraft: null),
                    WarningCodes = warnings,
                    WarningLabels = labels,
                    Notice = notice
                };
            });

            if (published.Notice == SelfPublishNotice)
            {
                EncryptedAudit.Write(new EncryptedAuditWrite
                {
                    Level = "Information",
                    Category = "Assessments.Aggregation",
                    Operation = "PublishOwnResult",
                    EntityType = "EvaluationAggregate",
                    EntityId = aggregateId.ToString(),
                    Outcome = "success",
                    Message = SelfPublishNotice
                });
            }

            if (published.WarningCodes.Contains(EvaluationAggregationLabels.OpenAppealCode))
            {
                EncryptedAudit.Write(new EncryptedAuditWrite
                {
                    Level = "Information",
                    Category = "Assessments.Aggregation",
                    Operation = "PublishOpenAppeal",
                    EntityType = "EvaluationAggregate",
                    EntityId = aggregateId.ToString(),
                    Outcome = "success",
                    Message = EvaluationAggregationLabels.OpenAppealLabel,
                    Context = new Dictionary<string, string>
                    {
                        ["openAppealAttemptIds"] = string.Join(",", published.Aggregate.OpenAppealAttemptIds)
                    }
                });
            }

            return published;
        }

        private static string PublishNoScoreMessage(EvaluationAggregationResult calculation)
        {
            var labels = new List<string>();
            foreach (var source in calculation.Sources.Where(item => item.Missing))
            {
                foreach (var label in source.MissingReasonLabels)
                {
                    if (!labels.Contains(label))
                        labels.Add(label);
                }
            }

            if (labels.Count == 0)
                return NoScoreMessage;
            return NoScoreMessage + " " + string.Join(" ", labels);
        }

        private async Task<EvaluationAggregateHrView?> BuildHrPublishedViewAsync(
            PersonnelDbContext db,
            EvaluationCycle cycle,
            Guid employeeId,
            EvaluationAggregate? published,
            CancellationToken ct)
        {
            var draft = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id
                    && item.EmployeeId == employeeId
                    && item.Status == EvaluationAggregateStatuses.Draft)
                .OrderByDescending(item => item.ComputedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);

            EvaluationAggregateHrView? draftView = null;
            if (draft != null)
            {
                var draftDoc = EvaluationAggregationBreakdown.Read(draft.BreakdownJson);
                draftView = ToHrView(draft, draftDoc, calculation: null, sourceChanged: false, currentDraft: null);
            }

            if (published == null)
                return draftView;

            var document = EvaluationAggregationBreakdown.Read(published.BreakdownJson);
            var changed = false;
            if (cycle.AggregationPolicyVersionId != null)
            {
                var loaded = await LoadCycleInputsAsync(db, cycle, employeeId, ct);
                var fresh = CalculateFor(loaded, employeeId, cycle.EndDate);
                var appeals = OpenAppealsFor(loaded, employeeId, fresh);
                changed = document == null
                    || !EvaluationAggregationBreakdown.SameResult(document, fresh)
                    || !EvaluationAggregationBreakdown.SameAppeals(document, appeals);
            }

            return ToHrView(published, document, calculation: null, changed, draftView);
        }

        private static async Task<EvaluationAggregateEmployeeView> BuildEmployeeViewAsync(
            PersonnelDbContext db,
            EvaluationAggregate published,
            CancellationToken ct)
        {
            var document = EvaluationAggregationBreakdown.Read(published.BreakdownJson);
            var listsPeer = document?.Policy?.Sources.Any(item => item.EvaluationType == EvaluationTypes.Peer) == true;
            var peers = document?.DistinctValidPeerAssessorCount ?? 0;
            var hideDetails = listsPeer && peers < 3;
            IReadOnlyList<EvaluationAggregateSourceValue>? sources = null;
            if (!hideDetails && document != null)
            {
                sources = (document.Sources ?? new List<EvaluationAggregationBreakdownSource>())
                    .Select(item => new EvaluationAggregateSourceValue
                    {
                        EvaluationType = item.EvaluationType,
                        Score = item.Score
                    })
                    .ToList();
            }

            await Task.CompletedTask;
            return new EvaluationAggregateEmployeeView
            {
                CycleId = published.EvaluationCycleId,
                EmployeeId = published.EmployeeId,
                TotalScore = published.Score is double score ? (decimal)score : document?.TotalScore,
                Sources = sources,
                DetailsHiddenNote = hideDetails ? FewPeersNote : null
            };
        }

        private static Task<EvaluationAggregateManagerView> BuildManagerViewAsync(
            PersonnelDbContext db,
            EvaluationAggregate published,
            CancellationToken ct)
        {
            var document = EvaluationAggregationBreakdown.Read(published.BreakdownJson);
            return Task.FromResult(new EvaluationAggregateManagerView
            {
                CycleId = published.EvaluationCycleId,
                EmployeeId = published.EmployeeId,
                TotalScore = published.Score is double score ? (decimal)score : document?.TotalScore,
                Sources = (document?.Sources ?? new List<EvaluationAggregationBreakdownSource>())
                    .Select(item => new EvaluationAggregateSourceValue
                    {
                        EvaluationType = item.EvaluationType,
                        Score = item.Score
                    })
                    .ToList()
            });
        }

        private static EvaluationAggregateHrView ToHrView(
            EvaluationAggregate aggregate,
            EvaluationAggregationBreakdownDocument? document,
            EvaluationAggregationResult? calculation,
            bool sourceChanged,
            EvaluationAggregateHrView? currentDraft)
        {
            var sources = calculation?.Sources.Select(item => new EvaluationAggregateHrSource
            {
                EvaluationType = item.EvaluationType,
                Score = item.Score,
                ValidResponseCount = item.ValidResponseCount,
                ExpectedResponseCount = item.ExpectedResponseCount,
                CoveragePercent = item.CoveragePercent,
                Missing = item.Missing,
                MissingReasonCodes = item.MissingReasonCodes,
                MissingReasonLabels = EvaluationAggregationLabels.LabelsFor(item.MissingReasonCodes)
            }).ToList()
            ?? (document?.Sources ?? new List<EvaluationAggregationBreakdownSource>()).Select(item => new EvaluationAggregateHrSource
            {
                EvaluationType = item.EvaluationType,
                Score = item.Score,
                ValidResponseCount = item.ValidResponseCount,
                ExpectedResponseCount = item.ExpectedResponseCount,
                CoveragePercent = item.CoveragePercent,
                Missing = item.Missing,
                MissingReasonCodes = item.MissingReasonCodes ?? new List<string>(),
                MissingReasonLabels = EvaluationAggregationLabels.LabelsFor(item.MissingReasonCodes)
            }).ToList()
            ?? new List<EvaluationAggregateHrSource>();

            var components = calculation?.Components.Select(item => new EvaluationAggregateHrComponent
            {
                AttemptId = item.AttemptId,
                EvaluationType = item.EvaluationType,
                Score = item.RawScore,
                WeightApplied = item.WeightApplied,
                Included = item.Included,
                ReasonCode = item.ExcludeReasonCode,
                ReasonLabel = item.ExcludeReasonCode == null ? null : EvaluationAggregationLabels.LabelFor(item.ExcludeReasonCode)
            }).ToList()
            ?? (document?.Components ?? new List<EvaluationAggregationBreakdownComponent>()).Select(item => new EvaluationAggregateHrComponent
            {
                AttemptId = item.AttemptId,
                EvaluationType = item.EvaluationType,
                Score = item.Score,
                WeightApplied = item.Weight,
                Included = item.Included,
                ReasonCode = item.ReasonCode,
                ReasonLabel = item.ReasonCode == null ? null : EvaluationAggregationLabels.LabelFor(item.ReasonCode)
            }).ToList()
            ?? new List<EvaluationAggregateHrComponent>();

            var warnings = calculation?.WarningCodes.ToList() ?? document?.WarningCodes?.ToList() ?? new List<string>();
            if (document?.HasDisagreement == true && !warnings.Contains(EvaluationAggregationLabels.DisagreementCode))
                warnings.Add(EvaluationAggregationLabels.DisagreementCode);

            if ((document?.OpenAppealAttemptIds?.Count ?? 0) > 0 && !warnings.Contains(EvaluationAggregationLabels.OpenAppealCode))
                warnings.Add(EvaluationAggregationLabels.OpenAppealCode);

            var labels = EvaluationAggregationLabels.LabelsFor(warnings).ToList();

            return new EvaluationAggregateHrView
            {
                CycleId = aggregate.EvaluationCycleId,
                EmployeeId = aggregate.EmployeeId,
                AggregateId = aggregate.Id,
                PolicyVersionId = aggregate.PolicyVersionId,
                JobProfileVersionId = aggregate.JobProfileVersionId,
                TotalScore = aggregate.Score is double score ? (decimal)score : document?.TotalScore,
                Status = aggregate.Status,
                ComputedAt = aggregate.ComputedAt,
                ComputedBy = aggregate.ComputedBy,
                PreviousAggregateId = aggregate.PreviousAggregateId,
                HasDisagreement = calculation?.HasDisagreement ?? document?.HasDisagreement ?? false,
                DistinctValidPeerAssessorCount = calculation?.DistinctValidPeerAssessorCount
                    ?? document?.DistinctValidPeerAssessorCount
                    ?? 0,
                SourceChangedSincePublish = sourceChanged,
                WarningCodes = warnings,
                WarningLabels = labels,
                Sources = sources,
                Components = components,
                EffectiveWeights = calculation?.EffectiveWeights
                    ?? document?.EffectiveWeights
                    ?? new Dictionary<string, decimal>(StringComparer.Ordinal),
                CurrentDraft = currentDraft,
                PublishedBy = document?.PublishedBy,
                PublishedAt = document?.PublishedAt,
                OpenAppealAttemptIds = document?.OpenAppealAttemptIds ?? new List<Guid>()
            };
        }

        private static void AddComponents(
            PersonnelDbContext db,
            Guid aggregateId,
            EvaluationAggregationResult calculation)
        {
            foreach (var component in calculation.Components)
            {
                if (!AggregationPolicyRules.TryCanonicalSourceType(component.EvaluationType, out var canonical))
                    continue;

                db.EvaluationAggregateComponents.Add(new EvaluationAggregateComponent
                {
                    Id = Guid.NewGuid(),
                    AggregateId = aggregateId,
                    AttemptId = component.AttemptId,
                    EvaluationType = canonical,
                    RawScore = component.RawScore is decimal score ? (double)score : null,
                    WeightApplied = RoundWeight(component.WeightApplied),
                    Included = component.Included,
                    ExcludeReason = Cut(component.ExcludeReasonCode, 200)
                });
            }
        }

        private static void AddSourceResults(
            PersonnelDbContext db,
            EvaluationAggregate aggregate,
            EvaluationAggregationResult calculation,
            DateTime computedAt)
        {
            foreach (var source in calculation.Sources)
            {
                db.EvaluationSourceResults.Add(new EvaluationSourceResult
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = aggregate.EmployeeId,
                    EvaluationCycleId = aggregate.EvaluationCycleId,
                    PolicyVersionId = aggregate.PolicyVersionId,
                    EvaluationType = source.EvaluationType,
                    Score = source.Score is decimal score ? (double)score : null,
                    ValidResponseCount = source.ValidResponseCount,
                    ExpectedResponseCount = source.ExpectedResponseCount,
                    CoveragePercent = RoundWeight(source.CoveragePercent),
                    MissingFlag = source.Missing,
                    ComputedAt = computedAt
                });
            }
        }

        private static decimal? RoundWeight(decimal? value)
            => value is decimal number
                ? decimal.Round(number, 4, MidpointRounding.AwayFromZero)
                : null;

        private static IQueryable<Guid> CycleEmployeeIds(PersonnelDbContext db, Guid cycleId)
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
            return fromAttempts.Union(fromAssignments).Union(fromSnapshots);
        }

        private static async Task<CycleAggregationInputs> LoadCycleInputsAsync(
            PersonnelDbContext db,
            EvaluationCycle cycle,
            Guid? employeeId,
            CancellationToken ct)
        {
            var policy = await LoadPolicyAsync(db, cycle.AggregationPolicyVersionId!.Value, ct);
            var attemptQuery =
                from attempt in db.AssessmentAttempts.AsNoTracking()
                join assessment in db.Assessments.AsNoTracking()
                    on attempt.AssessmentId equals assessment.AssessmentId
                where attempt.EvaluationCycleId == cycle.Id
                select new { attempt, assessment };
            if (employeeId is Guid scopedEmployee)
                attemptQuery = attemptQuery.Where(item => item.attempt.EmployeeId == scopedEmployee);

            var attempts = await attemptQuery
                .Select(item => new AggregationAttemptInput
                {
                    AttemptId = item.attempt.AttemptId,
                    AssessmentId = item.attempt.AssessmentId,
                    EmployeeId = item.attempt.EmployeeId,
                    EvaluationType = item.attempt.EvaluationType,
                    EvaluatorEmployeeId = item.attempt.EvaluatorEmployeeId,
                    RecordedByUserId = item.attempt.RecordedByUserId,
                    ProjectId = item.attempt.ProjectId,
                    SubmittedAt = item.attempt.SubmittedAt,
                    TotalScore = item.attempt.TotalScore,
                    ResponseDisposition = item.attempt.ResponseDisposition,
                    EvaluationAxis = item.assessment.EvaluationAxis,
                    NormalizeTo100 = item.assessment.NormalizeTo100,
                    ValidUntil = item.attempt.ValidUntil
                }).ToListAsync(ct);

            var assignmentQuery =
                from assignment in db.AssessmentAssignments.AsNoTracking()
                join assessment in db.Assessments.AsNoTracking()
                    on assignment.AssessmentId equals assessment.AssessmentId
                where assignment.EvaluationCycleId == cycle.Id
                select new { assignment, assessment };
            if (employeeId is Guid assignmentEmployee)
                assignmentQuery = assignmentQuery.Where(item => item.assignment.EmployeeId == assignmentEmployee);

            var assignments = await assignmentQuery
                .Select(item => new AggregationAssignmentInput
                {
                    AssignmentId = item.assignment.AssignmentId,
                    AssessmentId = item.assignment.AssessmentId,
                    EmployeeId = item.assignment.EmployeeId,
                    EvaluationType = item.assignment.EvaluationType,
                    EvaluatorEmployeeId = item.assignment.EvaluatorEmployeeId,
                    ProjectId = item.assignment.ProjectId,
                    Status = item.assignment.Status,
                    EvaluationAxis = item.assessment.EvaluationAxis
                }).ToListAsync(ct);

            var employeeIds = attempts.Select(item => item.EmployeeId)
                .Concat(assignments.Select(item => item.EmployeeId))
                .Distinct()
                .ToList();

            var snapshot = await db.EvaluationCycleSnapshots.AsNoTracking()
                .Where(item => item.EvaluationCycleId == cycle.Id)
                .OrderByDescending(item => item.TakenAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync(ct);
            var jobProfiles = new Dictionary<Guid, Guid?>();
            if (snapshot != null)
            {
                var snapshotRows = db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
                    .Where(item => item.CycleSnapshotId == snapshot.Id);
                if (employeeId is Guid snapshotEmployee)
                    snapshotRows = snapshotRows.Where(item => item.EmployeeId == snapshotEmployee);
                var rows = await snapshotRows
                    .Select(item => new { item.EmployeeId, item.JobProfileVersionId })
                    .ToListAsync(ct);
                foreach (var row in rows)
                {
                    jobProfiles[row.EmployeeId] = row.JobProfileVersionId;
                    if (!employeeIds.Contains(row.EmployeeId))
                        employeeIds.Add(row.EmployeeId);
                }
            }

            var cycleEmployeeIds = CycleEmployeeIds(db, cycle.Id);
            var accountQuery = db.AppUsers.AsNoTracking()
                .Where(item => item.EmployeeId != null && cycleEmployeeIds.Contains(item.EmployeeId.Value));
            if (employeeId is Guid accountEmployee)
                accountQuery = accountQuery.Where(item => item.EmployeeId == accountEmployee);
            var accounts = await accountQuery
                .Select(item => new { item.AppUserId, EmployeeId = item.EmployeeId!.Value })
                .ToListAsync(ct);
            var accountsByEmployee = accounts
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(group => group.Key, group => (IReadOnlyCollection<Guid>)group.Select(item => item.AppUserId).ToList());

            var appealQuery =
                from appeal in db.AssessmentAppeals.AsNoTracking()
                join attempt in db.AssessmentAttempts.AsNoTracking()
                    on appeal.AttemptId equals attempt.AttemptId
                where attempt.EvaluationCycleId == cycle.Id
                select appeal;
            if (employeeId is Guid appealEmployee)
                appealQuery = appealQuery.Where(item => item.EmployeeId == appealEmployee);
            var appeals = await appealQuery.ToListAsync(ct);

            return new CycleAggregationInputs
            {
                Policy = policy,
                Attempts = attempts,
                Assignments = assignments,
                EmployeeIds = employeeIds,
                JobProfiles = jobProfiles,
                Accounts = accountsByEmployee,
                Appeals = appeals
            };
        }

        private static async Task<AggregationPolicyVersionRecord> LoadPolicyAsync(
            PersonnelDbContext db,
            Guid versionId,
            CancellationToken ct)
        {
            var version = await db.AggregationPolicyVersions.AsNoTracking()
                .FirstAsync(item => item.Id == versionId, ct);
            var policy = await db.AggregationPolicies.AsNoTracking()
                .FirstAsync(item => item.Id == version.PolicyId, ct);
            var weights = await db.AggregationPolicySourceWeights.AsNoTracking()
                .Where(item => item.PolicyVersionId == versionId)
                .ToListAsync(ct);
            return new AggregationPolicyVersionRecord
            {
                PolicyId = policy.Id,
                VersionId = version.Id,
                Code = policy.Code,
                Title = policy.Title,
                IsActive = policy.IsActive,
                VersionNumber = version.VersionNumber,
                EvaluationTypeScope = version.EvaluationTypeScope,
                MinPeerCount = version.MinPeerCount,
                MinCoveragePercent = version.MinCoveragePercent,
                MissingSourcePolicy = version.MissingSourcePolicy,
                LateResponsePolicy = version.LateResponsePolicy,
                DisagreementThreshold = version.DisagreementThreshold,
                PublishedAt = version.PublishedAt,
                PublishedBy = version.PublishedBy,
                IsImmutable = version.IsImmutable,
                Sources = weights.Select(item => new AggregationPolicySourceWeightRecord
                {
                    Id = item.Id,
                    EvaluationType = item.EvaluationType,
                    WeightPercent = item.WeightPercent
                }).ToList()
            };
        }

        private static EvaluationAggregationResult CalculateFor(
            CycleAggregationInputs loaded,
            Guid employeeId,
            DateTime cycleEndDate)
        {
            var attempts = loaded.Attempts.Where(item => item.EmployeeId == employeeId).ToList();
            var assignments = loaded.Assignments.Where(item => item.EmployeeId == employeeId).ToList();
            var accounts = loaded.Accounts.TryGetValue(employeeId, out var ids)
                ? ids
                : Array.Empty<Guid>();
            return EvaluationAggregationCalculator.Compute(
                loaded.Policy, cycleEndDate, attempts, assignments, accounts);
        }

        private static List<Guid> OpenAppealsFor(
            CycleAggregationInputs loaded,
            Guid employeeId,
            EvaluationAggregationResult calculation)
        {
            var included = calculation.Components
                .Where(item => item.Included)
                .Select(item => item.AttemptId)
                .ToHashSet();
            return loaded.Appeals
                .Where(item => item.EmployeeId == employeeId
                    && included.Contains(item.AttemptId)
                    && !AppealStatuses.IsResolved(item.Status))
                .Select(item => item.AttemptId)
                .Distinct()
                .OrderBy(item => item)
                .ToList();
        }

        private static List<(string Code, string Label)> ReadinessReasons(EvaluationAggregationResult calculation)
        {
            var reasons = new List<(string Code, string Label)>();
            foreach (var source in calculation.Sources)
            {
                if (!source.Missing)
                    continue;
                for (var i = 0; i < source.MissingReasonCodes.Count; i++)
                {
                    var code = source.MissingReasonCodes[i];
                    var label = EvaluationAggregationLabels.LabelFor(code);
                    var sourceName = AssessmentNonResponseUi.EvaluationTypeLabel(source.EvaluationType);
                    if (reasons.All(item => item.Code != source.EvaluationType + ":" + code))
                        reasons.Add((source.EvaluationType + ":" + code, sourceName + " — " + label));
                }
            }

            foreach (var code in calculation.WarningCodes)
            {
                var index = calculation.WarningCodes.ToList().IndexOf(code);
                var label = EvaluationAggregationLabels.LabelFor(code);
                if (reasons.All(item => item.Code != code))
                    reasons.Add((code, label));
            }

            if (calculation.TotalScore == null && reasons.Count == 0)
                reasons.Add(("NoTotal", "نمره کل قابل محاسبه نیست."));
            return reasons;
        }

        private static bool IsOwnResult(Guid employeeId, Dictionary<Guid, IReadOnlyCollection<Guid>> accounts)
        {
            var current = AuthSession.Current;
            if (current == null)
                return false;
            if (current.EmployeeId == employeeId)
                return true;
            return accounts.TryGetValue(employeeId, out var ids) && ids.Contains(current.UserId);
        }

        private static async Task<bool> HasOtherPublisherAsync(PersonnelDbContext db, Guid employeeId)
        {
            var users = await db.AppUsers.AsNoTracking()
                .Include(item => item.Roles).ThenInclude(link => link.Role)
                .Where(item => item.IsActive)
                .ToListAsync();

            List<RolePermissionRule> rules;
            List<UserPermissionOverride> overrides;
            try
            {
                rules = await db.RolePermissionRules.AsNoTracking().ToListAsync();
                overrides = await db.UserPermissionOverrides.AsNoTracking().ToListAsync();
            }
            catch (Exception)
            {
                rules = new List<RolePermissionRule>();
                overrides = new List<UserPermissionOverride>();
            }

            var current = AuthSession.Current;
            foreach (var user in users)
            {
                if (IsCurrentAccount(user, current))
                    continue;
                if (user.EmployeeId == employeeId)
                    continue;

                var roles = user.Roles
                    .Select(link => link.Role.Name)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .ToArray();
                if (!HasPublishRole(roles))
                    continue;

                var userOverrides = overrides.Where(item => item.AppUserId == user.AppUserId).ToList();
                if (!PermissionService.ResolveOne(
                        PublishPermission, roles, rules, userOverrides, lastAdminSafety: false).Allowed)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        private static bool IsCurrentAccount(AppUser user, CurrentUser? current)
        {
            if (current == null)
                return false;
            if (current.UserId != Guid.Empty && user.AppUserId == current.UserId)
                return true;
            return string.Equals(user.Username, current.Username, StringComparison.Ordinal);
        }

        internal const string PublishPermission = PermissionKeys.CareerDevelopmentWrite;

        internal static bool HasPublishRole(IEnumerable<string>? roles)
            => AppRoles.CanManagePeople(roles);

        private static bool IsDepartmentManagerAudience()
        {
            var roles = AuthSession.Current?.Roles;
            if (AppRoles.CanManagePeople(roles))
                return false;
            if (roles?.Any(role => role == AppRoles.DepartmentManager) != true)
                return false;
            return PermissionRuntime.Has(PermissionKeys.EmployeesRead)
                && PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite);
        }

        private static async Task RequireLiveEmployeeAsync(PersonnelDbContext db, Guid employeeId, CancellationToken ct)
        {
            var exists = await db.Employees.AsNoTracking()
                .AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct);
            if (!exists)
                throw new InvalidOperationException(MissingEmployeeMessage);
        }

        private static void RequireComputeAccess()
        {
            AccessGuard.RequirePermission(PublishPermission);
            if (!HasPublishRole(AuthSession.Current?.Roles))
            {
                var denied = new UnauthorizedAccessException(RoleDeniedMessage);
                EncryptedAudit.AccessDenied("EvaluationAggregationService.RequireComputeAccess", denied);
                throw denied;
            }
        }

        private static UnauthorizedAccessException DeniedRead()
        {
            var denied = new UnauthorizedAccessException(ReadDeniedMessage);
            EncryptedAudit.AccessDenied("EvaluationAggregationService.GetPublishedAsync", denied);
            return denied;
        }

        private static string? Cut(string? value, int maxLength)
            => EvaluationCycleEventWriter.Cut(value, maxLength);

        private sealed class CycleAggregationInputs
        {
            public AggregationPolicyVersionRecord Policy { get; init; } = null!;
            public List<AggregationAttemptInput> Attempts { get; init; } = new();
            public List<AggregationAssignmentInput> Assignments { get; init; } = new();
            public List<Guid> EmployeeIds { get; init; } = new();
            public Dictionary<Guid, Guid?> JobProfiles { get; init; } = new();
            public Dictionary<Guid, IReadOnlyCollection<Guid>> Accounts { get; init; } = new();
            public List<AssessmentAppeal> Appeals { get; init; } = new();
        }
    }
}
