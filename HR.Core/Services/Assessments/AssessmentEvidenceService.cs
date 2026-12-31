using System.Collections.Concurrent;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// مخزن مدارک ارزیابی و ثبت عوامل مانع عملکرد، شامل تفکیک موانع فردی از موانع بیرونی/سیستمی.
    /// </summary>
    public sealed class AssessmentEvidenceService
    {
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string MissingAttemptMessage = "تلاش ارزیابی یافت نشد.";
        public const string AttemptEmployeeMismatchMessage = "تلاش ارزیابی به این کارمند تعلق ندارد.";
        public const string MissingProjectMessage = "پروژه یافت نشد.";
        public const string MissingCompetencyMessage = "شایستگی یافت نشد.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string MissingEvidenceMessage = "مدرک ارزیابی یافت نشد.";
        public const string MissingBarrierMessage = "عامل مانع عملکرد یافت نشد.";
        public const string MissingTitleMessage = "عنوان مدرک الزامی است.";
        public const string MissingDescriptionMessage = "شرح عامل مانع الزامی است.";
        public const string InvalidEvidenceTypeMessage = "نوع مدرک معتبر نیست.";
        public const string InvalidVerificationStatusMessage = "وضعیت راستی‌آزمایی معتبر نیست.";
        public const string InvalidReviewStatusMessage = "وضعیت بررسی باید تأیید یا رد باشد.";
        public const string InvalidValidUntilMessage = "تاریخ اعتبار نمی‌تواند قبل از زمان ثبت باشد.";
        public const string InvalidCategoryMessage = "دسته عامل مانع معتبر نیست.";
        public const string InvalidSeverityMessage = "شدت عامل مانع باید بین ۱ تا ۵ باشد.";
        public const string InvalidMinimumRequiredMessage = "حداقل تعداد مدارک لازم باید بزرگ‌تر یا مساوی صفر باشد.";
        public const string SubmitterCannotReviewMessage = "ثبت‌کننده مدرک نمی‌تواند همان مدرک را تأیید یا رد کند.";
        public const string MissingRejectReasonMessage = "برای رد مدرک، ذکر دلیل الزامی است.";
        public const string UnusedNoteMessage = "یادداشت ذخیره نشد؛ فقط برای رد یا بازبینی توسط ثبت‌کننده استفاده می‌شود.";
        public const string MissingSelfReviewNoteMessage = "برای بازبینی مدرک خود، ذکر یادداشت الزامی است.";
        public const string SelfReviewHintMessage = "بازبین دیگری وجود ندارد؛ برای تأیید یا رد، یادداشت الزامی است.";
        public const string SelfReviewAuditUnconfirmedMessage = "بازبینی ذخیره نشد؛ ثبت آن در گزارش رمزنگاری‌شده تأیید نشد.";
        public const string SelfReviewAuditLoggingDisabledMessage = "بازبینی ذخیره نشد؛ ثبت گزارش رمزنگاری‌شده خاموش است. مدیر سیستم باید ثبت گزارش را روشن کند.";
        public const string SelfReviewAuditMissingPublicKeyMessage = "بازبینی ذخیره نشد؛ کلید عمومی گزارش رمزنگاری‌شده تنظیم نشده است. مدیر سیستم باید کلید گزارش را تنظیم کند.";
        public const string UnlinkedCriterionTitle = "بدون معیار";
        public const string ConflictedVerifierMessage =
            "بازبین دارای تعارض نمی‌تواند مدرک کارمند مورد ارزیابی را تأیید یا رد کند.";
        public const string DuplicateCriterionLinkMessage =
            "این مدرک قبلاً به همین معیار در این چرخه پیوند خورده است. پیوند دوم فقط با اقدام صریح منابع انسانی برای معیار دیگر مجاز است.";
        public const string MissingCriterionCodeMessage = "کد معیار الزامی است.";
        public const string CriterionRequiresCycleMessage = "برای پیوند معیار، انتخاب چرخه ارزیابی الزامی است.";
        public const string CriterionTooLongMessage = EvidenceRequirementService.CriterionTooLongMessage;
        public const string EvidenceCycleMismatchMessage = "چرخه پیوند با چرخه ثبت‌شده مدرک یکی نیست.";
        public const string FinalizedCycleStatusChangeMessage =
            "پس از نهایی‌شدن چرخه، تغییر وضعیت مدرک مجاز نیست.";
        public const string RelatedCycleSetChangedMessage =
            "چرخه‌های مرتبط مدرک هم‌زمان تغییر کرد و ثبت انجام نشد.";
        internal const int RelatedCycleLockAttempts = 5;
        internal static Func<Task>? TestHookAfterRelatedCycleLoad;
        internal static Func<Task>? TestHookAfterEvidenceLocks;
        internal static Func<Task>? TestHookBeforeEvidenceSaveChanges;

        private static readonly ConcurrentDictionary<int, SemaphoreSlim> EvidenceGates = new();

        internal static void RemoveEvidenceGateForTests(int evidenceId)
            => EvidenceGates.TryRemove(evidenceId, out _);

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public bool NoteWasUsed { get; private set; }

        public AssessmentEvidenceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<AssessmentEvidence> RecordEvidenceAsync(
            Guid employeeId,
            string evidenceType,
            string title,
            Guid? attemptId = null,
            int? projectId = null,
            Guid? competencyId = null,
            string? description = null,
            string? referencePathOrUrl = null,
            DateTime? validUntil = null,
            Guid? evaluationCycleId = null,
            Guid? jobProfileVersionId = null,
            string? criterionCode = null,
            int? contentVersion = null)
        {
            RequireEvidenceRecord(employeeId);
            var type = NormalizeRequired(evidenceType, InvalidEvidenceTypeMessage);
            if (!EvidenceTypes.IsDefined(type))
                throw new InvalidOperationException(InvalidEvidenceTypeMessage);
            var normalizedTitle = NormalizeRequired(title, MissingTitleMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireEvidenceRecord(employeeId);

            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await EnsureEmployeeAsync(db, employeeId);
            await EnsureAttemptForEmployeeAsync(db, attemptId, employeeId);
            var evaluationType = await LoadAttemptEvaluationTypeAsync(db, attemptId);
            await EnsureProjectAsync(db, projectId);
            await EnsureCompetencyAsync(db, competencyId);
            await EnsureCycleAsync(db, evaluationCycleId);
            var normalizedCriterion = NormalizeCriterionCode(criterionCode);
            if (normalizedCriterion != null && evaluationCycleId is null)
                throw new InvalidOperationException(CriterionRequiresCycleMessage);
            var relatedCycles = await LoadRecordRelatedCycleIdsAsync(db, evaluationCycleId, attemptId);
            AssessmentEvidence? evidence = null;
            IReadOnlyList<PeerEvidenceNameAccount>? nameAccounts = null;
            await ExecuteEvidenceCycleScopeAsync(db, relatedCycles, async () =>
            {
                RequireEvidenceRecord(employeeId);
                await EnsureEvidenceCyclesOpenAsync(db, relatedCycles);
                var resolvedVersionId = jobProfileVersionId
                    ?? await ResolveSnapshotVersionAsync(db, evaluationCycleId, employeeId);
                if (resolvedVersionId is Guid versionId
                    && !await db.JobProfileVersions.AsNoTracking().AnyAsync(item => item.Id == versionId))
                {
                    throw new InvalidOperationException(EvidenceRequirementService.MissingVersionMessage);
                }

                nameAccounts = await AssessmentAssessorRules.LoadAccountsForEvidenceNamesIfNeededAsync(
                    db, employeeId, attemptId, evaluationType, AuthSession.ActorName, verifiedBy: null);

                var recordedAt = DateTime.UtcNow;
                var normalizedValidUntil = NormalizeUtc(validUntil);
                if (normalizedValidUntil is DateTime until && until < recordedAt)
                    throw new InvalidOperationException(InvalidValidUntilMessage);

                evidence = new AssessmentEvidence
                {
                    EmployeeId = employeeId,
                    AttemptId = attemptId,
                    ProjectId = projectId,
                    CompetencyId = competencyId,
                    EvidenceType = type,
                    Title = normalizedTitle,
                    Description = NormalizeOptional(description),
                    ReferencePathOrUrl = NormalizeOptional(referencePathOrUrl),
                    RecordedAt = recordedAt,
                    RecordedBy = AuthSession.ActorName,
                    VerificationStatus = EvidenceVerificationStatuses.Pending,
                    VerifiedBy = null,
                    VerifiedAt = null,
                    ValidUntil = normalizedValidUntil,
                    EvaluationCycleId = evaluationCycleId,
                    JobProfileVersionId = resolvedVersionId,
                    CriterionCode = normalizedCriterion,
                    ContentVersion = contentVersion is int version && version >= 1 ? version : 1
                };

                db.AssessmentEvidences.Add(evidence);
                await SaveEvidenceChangesAsync(db, evidence, relatedCycles);
                await LockEvidenceRowAsync(db, evidence.Id);
                if (TestHookAfterEvidenceLocks != null)
                    await TestHookAfterEvidenceLocks();
                if (normalizedCriterion != null && evaluationCycleId is Guid cycleId)
                {
                    await EnsureEvidenceCyclesOpenAsync(db, relatedCycles);
                    db.AssessmentEvidenceCriterionLinks.Add(new AssessmentEvidenceCriterionLink
                    {
                        Id = Guid.NewGuid(),
                        EvidenceId = evidence.Id,
                        CriterionCode = normalizedCriterion,
                        EvaluationCycleId = cycleId,
                        EmployeeId = employeeId
                    });
                    await SaveEvidenceChangesAsync(db, evidence, relatedCycles);
                }
            });

            return AssessmentAssessorRules.DetachAndMaskEvidence(db, evidence!, evaluationType, nameAccounts!);
        }

        public async Task<AssessmentEvidence> VerifyEvidenceAsync(
            int evidenceId,
            string verificationStatus,
            string? reviewer = null,
            string? rejectReason = null)
        {
            NoteWasUsed = false;
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsVerifyEvidence);
            var status = NormalizeRequired(verificationStatus, InvalidReviewStatusMessage);
            if (!EvidenceVerificationStatuses.IsReviewOutcome(status))
                throw new InvalidOperationException(InvalidReviewStatusMessage);
            if (status == EvidenceVerificationStatuses.Rejected && string.IsNullOrWhiteSpace(rejectReason))
                throw new InvalidOperationException(MissingRejectReasonMessage);
            _ = reviewer;

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsVerifyEvidence);

            var evidence = await db.AssessmentEvidences.FirstOrDefaultAsync(item => item.Id == evidenceId)
                ?? throw new InvalidOperationException(MissingEvidenceMessage);

            EmployeeReadAccess.RequireEmployeeRecord(evidence.EmployeeId);
            EnsureVerifierNotConflicted(evidence);
            string? evaluationType = null;
            IReadOnlyList<PeerEvidenceNameAccount>? nameAccounts = null;
            var selfReview = false;
            var selfReviewConfirmed = false;
            var oldStatus = evidence.VerificationStatus;

            try
            {
            await ExecuteRelatedCycleWriteAsync(db, evidence, extraCycleId: null, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
                AccessGuard.RequirePermission(PermissionKeys.AssessmentsVerifyEvidence);
                selfReview = await EnsureReviewAllowedAsync(db, evidence, rejectReason);
                NoteWasUsed = !selfReview && status == EvidenceVerificationStatuses.Rejected;

                oldStatus = evidence.VerificationStatus;
                evidence.VerificationStatus = status;
                evidence.VerifiedBy = AuthSession.ActorName;
                evidence.VerifiedAt = DateTime.UtcNow;
                db.AssessmentEvidenceVerificationEvents.Add(new AssessmentEvidenceVerificationEvent
                {
                    EvidenceId = evidence.Id,
                    FromStatus = oldStatus,
                    ToStatus = status,
                    Actor = evidence.VerifiedBy,
                    Reason = !selfReview && status == EvidenceVerificationStatuses.Rejected
                        ? rejectReason!.Trim()
                        : null,
                    SelfReviewNote = selfReview ? rejectReason!.Trim() : null,
                    OccurredAt = evidence.VerifiedAt.Value
                });
                evaluationType = await LoadAttemptEvaluationTypeAsync(db, evidence.AttemptId);
                nameAccounts = await AssessmentAssessorRules.LoadAccountsForEvidenceNamesIfNeededAsync(
                    db,
                    evidence.EmployeeId,
                    evidence.AttemptId,
                    evaluationType,
                    evidence.RecordedBy,
                    AuthSession.ActorName);
                if (selfReview)
                {
                    await SaveSelfReviewAsync(db, evidence, oldStatus, status, rejectReason!);
                    selfReviewConfirmed = true;
                    return;
                }

                await SaveEvidenceChangesAsync(db, evidence, extraCycleId: null);
            });
            }
            catch (Exception)
            {
                if (selfReviewConfirmed)
                    WriteSelfReviewNotSavedAudit(evidence.Id, savedKnownFalse: false);
                throw;
            }

            if (selfReviewConfirmed)
                NoteWasUsed = true;

            if (!selfReview && status == EvidenceVerificationStatuses.Rejected)
            {
                EncryptedAudit.Write(new EncryptedAuditWrite
                {
                    Level = "Information",
                    Category = "Assessments.Evidence",
                    Operation = "Reject",
                    EntityType = "AssessmentEvidence",
                    EntityId = evidence.Id.ToString(),
                    Outcome = "success",
                    ActorUser = AuthSession.Current?.Username,
                    ActorRole = AuthSession.Current?.RoleLabel,
                    Context = new Dictionary<string, string>
                    {
                        ["oldStatus"] = oldStatus,
                        ["newStatus"] = status,
                        ["reason"] = rejectReason!.Trim()
                    }
                });
            }

            return AssessmentAssessorRules.DetachAndMaskEvidence(db, evidence, evaluationType, nameAccounts!);
        }

        /// <summary>
        /// پیوند صریح مدرک به یک معیار دیگر. یک فایل نمی‌تواند بی‌صدا چند معیار نامرتبط را پوشش دهد.
        /// </summary>
        public async Task<AssessmentEvidenceCriterionLink> LinkEvidenceToCriterionAsync(
            int evidenceId,
            string criterionCode,
            Guid evaluationCycleId,
            CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            var code = NormalizeCriterionCode(criterionCode)
                ?? throw new InvalidOperationException(MissingCriterionCodeMessage);
            if (evaluationCycleId == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            var evidence = await db.AssessmentEvidences.FirstOrDefaultAsync(item => item.Id == evidenceId, ct)
                ?? throw new InvalidOperationException(MissingEvidenceMessage);
            EmployeeReadAccess.RequireEmployeeRecord(evidence.EmployeeId);
            await EnsureCycleAsync(db, evaluationCycleId);
            AssessmentEvidenceCriterionLink? link = null;
            await ExecuteRelatedCycleWriteAsync(db, evidence, evaluationCycleId, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
                if (evidence.EvaluationCycleId is Guid recordedCycle && recordedCycle != evaluationCycleId)
                    throw new InvalidOperationException(EvidenceCycleMismatchMessage);

                var exists = await db.AssessmentEvidenceCriterionLinks.AsNoTracking()
                    .AnyAsync(item => item.EvidenceId == evidenceId
                        && item.CriterionCode == code
                        && item.EvaluationCycleId == evaluationCycleId, ct);
                if (exists)
                    throw new InvalidOperationException(DuplicateCriterionLinkMessage);

                link = new AssessmentEvidenceCriterionLink
                {
                    Id = Guid.NewGuid(),
                    EvidenceId = evidence.Id,
                    CriterionCode = code,
                    EvaluationCycleId = evaluationCycleId,
                    EmployeeId = evidence.EmployeeId
                };
                db.AssessmentEvidenceCriterionLinks.Add(link);
                if (string.IsNullOrWhiteSpace(evidence.CriterionCode))
                    evidence.CriterionCode = code;
                if (evidence.EvaluationCycleId == null)
                    evidence.EvaluationCycleId = evaluationCycleId;
                if (evidence.JobProfileVersionId == null)
                    evidence.JobProfileVersionId = await ResolveSnapshotVersionAsync(db, evaluationCycleId, evidence.EmployeeId);

                try
                {
                    await SaveEvidenceChangesAsync(db, evidence, evaluationCycleId, ct);
                }
                catch (DbUpdateException)
                {
                    throw new InvalidOperationException(DuplicateCriterionLinkMessage);
                }
            });

            return link!;
        }

        public async Task<EvidenceReviewerCatalog> LoadReviewerCatalogAsync()
        {
            await using var db = _factory.CreateDbContext();
            return await LoadReviewerCatalogAsync(db);
        }

        public async Task<AssessmentEvidenceHistory> GetEvidenceHistoryAsync(int evidenceId)
        {
            RequireEvidenceListAccess();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireEvidenceListAccess();

            var evidence = await db.AssessmentEvidences.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == evidenceId)
                ?? throw new InvalidOperationException(MissingEvidenceMessage);

            RequireHistoryRecordAccess(evidence.EmployeeId);

            var events = await db.AssessmentEvidenceVerificationEvents.AsNoTracking()
                .Where(item => item.EvidenceId == evidenceId)
                .OrderBy(item => item.OccurredAt)
                .ThenBy(item => item.Id)
                .ToListAsync();

            var evaluationType = await LoadAttemptEvaluationTypeAsync(db, evidence.AttemptId);
            var actorNames = events.Select(item => item.Actor).ToArray();
            var nameAccounts = await AssessmentAssessorRules.LoadAccountsForEvidenceNamesIfNeededAsync(
                db,
                evidence.EmployeeId,
                evidence.AttemptId,
                evaluationType,
                evidence.RecordedBy,
                evidence.VerifiedBy,
                actorNames);

            var canReview = PermissionRuntime.Has(PermissionKeys.AssessmentsWrite)
                && PermissionRuntime.Has(PermissionKeys.AssessmentsVerifyEvidence);
            var rows = new List<AssessmentEvidenceHistoryEvent>(events.Count);
            foreach (var item in events)
            {
                var visibleActor = VisibleHistoryActor(
                    evidence, evaluationType, item.Actor, nameAccounts);
                var actorNameVisible = ActorNameIsVisible(item.Actor, visibleActor);
                var isSelfReview = !string.IsNullOrWhiteSpace(item.SelfReviewNote);
                rows.Add(new AssessmentEvidenceHistoryEvent
                {
                    Id = item.Id,
                    OccurredAt = item.OccurredAt,
                    OccurredAtText = EvidenceExecutionUiLabels.FormatDateTime(item.OccurredAt),
                    FromStatus = item.FromStatus,
                    FromStatusLabel = EvidenceExecutionUiLabels.VerificationStatus(item.FromStatus),
                    ToStatus = item.ToStatus,
                    ToStatusLabel = EvidenceExecutionUiLabels.VerificationStatus(item.ToStatus),
                    Actor = visibleActor,
                    IsSelfReview = isSelfReview,
                    SelfReviewLabel = isSelfReview
                        ? AssessmentEvidenceHistoryMessages.SelfReviewYes
                        : AssessmentEvidenceHistoryMessages.SelfReviewNo,
                    Text = canReview && actorNameVisible
                        ? (isSelfReview ? item.SelfReviewNote : item.Reason)
                        : null
                });
            }

            var firstFromStatus = events.Count == 0 ? null : events[0].FromStatus;
            return new AssessmentEvidenceHistory
            {
                EvidenceId = evidence.Id,
                StoredStatus = evidence.VerificationStatus,
                EmptyMessage = AssessmentEvidenceHistoryMessages.EmptyHistoryMessage(
                    evidence.VerificationStatus, events.Count),
                IncompleteHistoryMessage = AssessmentEvidenceHistoryMessages.IncompleteHistoryMessage(
                    firstFromStatus, events.Count),
                Events = rows
            };
        }

        public async Task<List<AssessmentEvidence>> ListEvidenceAsync(
            Guid? employeeId = null,
            Guid? attemptId = null,
            int? projectId = null,
            Guid? competencyId = null,
            string? verificationStatus = null)
        {
            var rows = await ListEvidenceUnmaskedAsync(
                employeeId, attemptId, projectId, competencyId, verificationStatus);
            await using var db = _factory.CreateDbContext();
            await AssessmentAssessorRules.MaskEvidenceListAsync(db, rows);
            return rows;
        }

        internal async Task<List<AssessmentEvidence>> ListEvidenceUnmaskedAsync(
            Guid? employeeId = null,
            Guid? attemptId = null,
            int? projectId = null,
            Guid? competencyId = null,
            string? verificationStatus = null)
        {
            RequireEvidenceListAccess();
            if (!string.IsNullOrWhiteSpace(verificationStatus)
                && !EvidenceVerificationStatuses.IsFilterDefined(verificationStatus.Trim()))
            {
                throw new InvalidOperationException(InvalidVerificationStatusMessage);
            }

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireEvidenceListAccess();

            if (!PermissionRuntime.Has(PermissionKeys.AssessmentsRead))
            {
                var selfEmployeeId = AuthSession.Current?.EmployeeId;
                if (!selfEmployeeId.HasValue)
                {
                    if (EmployeeReadAccess.IsSelfScoped)
                        return new List<AssessmentEvidence>();
                    throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
                }

                if (employeeId is Guid requested && requested != selfEmployeeId.Value)
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                employeeId = selfEmployeeId.Value;
            }
            else if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfEmployeeId = AuthSession.Current?.EmployeeId;
                if (!selfEmployeeId.HasValue)
                    return new List<AssessmentEvidence>();
                if (employeeId is Guid requested && requested != selfEmployeeId.Value)
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                employeeId = selfEmployeeId.Value;
            }
            else if (employeeId is Guid scopedEmployeeId)
            {
                EmployeeReadAccess.RequireEmployeeRecord(scopedEmployeeId);
            }

            var query = db.AssessmentEvidences.AsNoTracking().AsQueryable();
            if (employeeId is Guid empId)
                query = query.Where(item => item.EmployeeId == empId);
            if (attemptId is Guid attId)
                query = query.Where(item => item.AttemptId == attId);
            if (projectId is int projId)
                query = query.Where(item => item.ProjectId == projId);
            if (competencyId is Guid compId)
                query = query.Where(item => item.CompetencyId == compId);

            var rows = await query
                .OrderBy(item => item.RecordedAt)
                .ThenBy(item => item.Id)
                .ToListAsync();

            if (string.IsNullOrWhiteSpace(verificationStatus))
                return rows;

            var status = verificationStatus.Trim();
            var now = DateTime.UtcNow;
            return rows
                .Where(item => EvidenceVerificationStatuses.EffectiveStatus(item.VerificationStatus, item.ValidUntil, now) == status)
                .ToList();
        }

        public async Task<IReadOnlyList<CriterionEvidenceGroup>> ListEvidenceByCriterionAsync(
            Guid? employeeId = null,
            Guid? attemptId = null)
        {
            var evidence = await ListEvidenceAsync(employeeId: employeeId, attemptId: attemptId);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireEvidenceByCriterionAccess(evidence);

            var competencyIds = evidence
                .Where(item => item.CompetencyId.HasValue)
                .Select(item => item.CompetencyId!.Value)
                .Distinct()
                .ToArray();

            var titles = competencyIds.Length == 0
                ? new Dictionary<Guid, string>()
                : await db.Competencies.AsNoTracking()
                    .Where(item => competencyIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, item => item.Title);

            var cycleIds = evidence
                .Where(item => item.EvaluationCycleId.HasValue)
                .Select(item => item.EvaluationCycleId!.Value)
                .Distinct()
                .ToArray();
            var cycleTitles = cycleIds.Length == 0
                ? new Dictionary<Guid, string>()
                : await db.EvaluationCycles.AsNoTracking()
                    .Where(item => cycleIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, item => item.Title);

            var now = DateTime.UtcNow;
            return evidence
                .GroupBy(item => item.CompetencyId)
                .OrderBy(group => group.Key.HasValue ? 0 : 1)
                .ThenBy(group => group.Key.HasValue && titles.TryGetValue(group.Key.Value, out var title) ? title : UnlinkedCriterionTitle)
                .Select(group => new CriterionEvidenceGroup
                {
                    CompetencyId = group.Key,
                    CriterionTitle = group.Key is Guid id && titles.TryGetValue(id, out var title)
                        ? title
                        : UnlinkedCriterionTitle,
                    CriterionCode = group.Select(item => item.CriterionCode).FirstOrDefault(code => !string.IsNullOrWhiteSpace(code)),
                    EvaluationCycleId = group.Select(item => item.EvaluationCycleId).FirstOrDefault(id => id.HasValue),
                    CycleTitle = group.Select(item => item.EvaluationCycleId)
                        .Where(id => id.HasValue && cycleTitles.ContainsKey(id.Value))
                        .Select(id => cycleTitles[id!.Value])
                        .FirstOrDefault(),
                    Evidence = group.Select(item => new CriterionEvidenceItem
                    {
                        EvidenceId = item.Id,
                        Title = item.Title,
                        StoredStatus = item.VerificationStatus,
                        EffectiveStatus = EvidenceVerificationStatuses.EffectiveStatus(
                            item.VerificationStatus, item.ValidUntil, now),
                        ValidUntil = item.ValidUntil,
                        CriterionCode = item.CriterionCode,
                        EvaluationCycleId = item.EvaluationCycleId,
                        CycleTitle = item.EvaluationCycleId is Guid cycleId && cycleTitles.TryGetValue(cycleId, out var cycleTitle)
                            ? cycleTitle
                            : null
                    }).ToList()
                })
                .ToList();
        }

        public async Task<EvidenceCoverageResult> CheckEvidenceCoverageAsync(
            Guid attemptId,
            int minimumRequired = 1)
        {
            RequireEvidenceRead();
            if (minimumRequired < 0)
                throw new InvalidOperationException(InvalidMinimumRequiredMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireEvidenceRead();

            var attempt = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => item.AttemptId == attemptId)
                .Select(item => new { item.EmployeeId })
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException(MissingAttemptMessage);

            EmployeeReadAccess.RequireEmployeeRecord(attempt.EmployeeId);
            if (EmployeeReadAccess.IsSelfScoped && AuthSession.Current?.EmployeeId != attempt.EmployeeId)
                throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);

            var rows = await db.AssessmentEvidences.AsNoTracking()
                .Where(item => item.AttemptId == attemptId)
                .Select(item => new { item.VerificationStatus, item.ValidUntil })
                .ToListAsync();

            var now = DateTime.UtcNow;
            var pending = 0;
            var verified = 0;
            var rejected = 0;
            var expired = 0;
            foreach (var item in rows)
            {
                var effective = EvidenceVerificationStatuses.EffectiveStatus(
                    item.VerificationStatus, item.ValidUntil, now);
                if (effective == EvidenceVerificationStatuses.Pending)
                    pending++;
                else if (effective == EvidenceVerificationStatuses.Verified)
                    verified++;
                else if (effective == EvidenceVerificationStatuses.Rejected)
                    rejected++;
                else if (effective == EvidenceVerificationStatuses.Expired)
                    expired++;
            }

            var activeVerified = verified;

            return new EvidenceCoverageResult
            {
                AttemptId = attemptId,
                TotalCount = rows.Count,
                PendingCount = pending,
                VerifiedCount = verified,
                RejectedCount = rejected,
                ExpiredCount = expired,
                ActiveVerifiedCount = activeVerified,
                MinimumRequired = minimumRequired,
                IsRequirementMet = activeVerified >= minimumRequired
            };
        }

        public async Task<PerformanceBarrierFactor> RecordBarrierFactorAsync(
            Guid employeeId,
            string category,
            int severity,
            string description,
            Guid? evaluationCycleId = null,
            Guid? attemptId = null,
            string? impactNote = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            var normalizedCategory = NormalizeRequired(category, InvalidCategoryMessage);
            if (!BarrierFactorCategories.IsDefined(normalizedCategory))
                throw new InvalidOperationException(InvalidCategoryMessage);
            if (severity < 1 || severity > 5)
                throw new InvalidOperationException(InvalidSeverityMessage);
            var normalizedDescription = NormalizeRequired(description, MissingDescriptionMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            await EnsureEmployeeAsync(db, employeeId);
            await EnsureCycleAsync(db, evaluationCycleId);
            await EnsureAttemptForEmployeeAsync(db, attemptId, employeeId);

            var factor = new PerformanceBarrierFactor
            {
                EmployeeId = employeeId,
                EvaluationCycleId = evaluationCycleId,
                AttemptId = attemptId,
                Category = normalizedCategory,
                Severity = severity,
                Description = normalizedDescription,
                ImpactNote = NormalizeOptional(impactNote),
                RecordedAt = DateTime.UtcNow,
                RecordedBy = AuthSession.ActorName,
                ResolvedAt = null
            };

            db.PerformanceBarrierFactors.Add(factor);
            await db.SaveChangesAsync();
            return factor;
        }

        public async Task<PerformanceBarrierFactor> ResolveBarrierFactorAsync(int factorId)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            var factor = await db.PerformanceBarrierFactors.FirstOrDefaultAsync(item => item.Id == factorId)
                ?? throw new InvalidOperationException(MissingBarrierMessage);

            if (factor.ResolvedAt == null)
            {
                factor.ResolvedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }

            return factor;
        }

        public async Task<List<PerformanceBarrierFactor>> ListBarrierFactorsAsync(
            Guid employeeId,
            Guid? cycleId = null,
            bool includeResolved = true)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            await EnsureEmployeeAsync(db, employeeId);
            if (cycleId is Guid cycle)
                await EnsureCycleAsync(db, cycle);

            var query = db.PerformanceBarrierFactors.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId);
            if (cycleId is Guid evaluationCycleId)
                query = query.Where(item => item.EvaluationCycleId == evaluationCycleId);
            if (!includeResolved)
                query = query.Where(item => item.ResolvedAt == null);

            return await query
                .OrderBy(item => item.RecordedAt)
                .ThenBy(item => item.Id)
                .ToListAsync();
        }

        public async Task<ExternalBarrierSummary> GetExternalBarrierSummaryAsync(
            Guid employeeId,
            Guid? cycleId = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            await EnsureEmployeeAsync(db, employeeId);
            if (cycleId is Guid cycle)
                await EnsureCycleAsync(db, cycle);

            var query = db.PerformanceBarrierFactors.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId);
            if (cycleId is Guid evaluationCycleId)
                query = query.Where(item => item.EvaluationCycleId == evaluationCycleId);

            var rows = await query
                .Select(item => new { item.Category, item.Severity, item.ResolvedAt })
                .ToListAsync();

            var individual = rows.Where(item => item.Category == BarrierFactorCategories.Individual).ToList();
            var external = rows.Where(item => BarrierFactorCategories.IsExternalSystemic(item.Category)).ToList();

            return new ExternalBarrierSummary
            {
                EmployeeId = employeeId,
                EvaluationCycleId = cycleId,
                Individual = Summarize(individual.Select(item => (item.Severity, item.ResolvedAt))),
                ExternalSystemic = Summarize(external.Select(item => (item.Severity, item.ResolvedAt))),
                ManagerialCount = external.Count(item => item.Category == BarrierFactorCategories.Managerial),
                ProcessCount = external.Count(item => item.Category == BarrierFactorCategories.Process),
                ResourceCount = external.Count(item => item.Category == BarrierFactorCategories.Resource),
                ExternalCount = external.Count(item => item.Category == BarrierFactorCategories.External),
                HasActiveExternalBarriers = external.Any(item => item.ResolvedAt == null)
            };
        }

        private static BarrierGroupSummary Summarize(IEnumerable<(int Severity, DateTime? ResolvedAt)> rows)
        {
            var list = rows.ToList();
            if (list.Count == 0)
            {
                return new BarrierGroupSummary();
            }

            var active = list.Count(item => item.ResolvedAt == null);
            return new BarrierGroupSummary
            {
                TotalCount = list.Count,
                ActiveCount = active,
                ResolvedCount = list.Count - active,
                MaxSeverity = list.Max(item => item.Severity),
                AverageSeverity = list.Average(item => item.Severity)
            };
        }

        private static void RequireEvidenceRead()
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (PermissionRuntime.Has(PermissionKeys.AssessmentsRead) || EmployeeReadAccess.IsSelfScoped)
                return;

            throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
        }

        private static void RequireEvidenceListAccess()
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (PermissionRuntime.Has(PermissionKeys.AssessmentsRead) || EmployeeReadAccess.IsSelfScoped)
                return;
            if (AuthSession.Current?.EmployeeId is Guid linked && linked != Guid.Empty)
                return;

            throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
        }

        private static void RequireHistoryRecordAccess(Guid employeeId)
        {
            if (!PermissionRuntime.Has(PermissionKeys.AssessmentsRead))
            {
                var selfEmployeeId = AuthSession.Current?.EmployeeId;
                if (!selfEmployeeId.HasValue)
                {
                    if (EmployeeReadAccess.IsSelfScoped)
                        throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                    throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
                }

                if (employeeId != selfEmployeeId.Value)
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                return;
            }

            if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfEmployeeId = AuthSession.Current?.EmployeeId;
                if (!selfEmployeeId.HasValue || employeeId != selfEmployeeId.Value)
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                return;
            }

            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
        }

        private static string? VisibleHistoryActor(
            AssessmentEvidence evidence,
            string? evaluationType,
            string? storedActor,
            IReadOnlyList<PeerEvidenceNameAccount> accounts)
        {
            if (evidence.AttemptId == null)
                return storedActor;
            var type = string.IsNullOrWhiteSpace(evaluationType) ? EvaluationTypes.Peer : evaluationType;
            return AssessmentAssessorRules.VisiblePeerEvidenceName(
                type, evidence.EmployeeId, storedActor, accounts);
        }

        private static bool ActorNameIsVisible(string? storedActor, string? visibleActor)
        {
            if (string.IsNullOrWhiteSpace(storedActor))
                return true;
            return string.Equals(storedActor, visibleActor, StringComparison.Ordinal);
        }

        private static void RequireEvidenceByCriterionAccess(IReadOnlyList<AssessmentEvidence> evidence)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (PermissionRuntime.Has(PermissionKeys.AssessmentsRead) && !EmployeeReadAccess.IsSelfScoped)
                return;

            var selfEmployeeId = AuthSession.Current?.EmployeeId;
            if (EmployeeReadAccess.IsSelfScoped)
            {
                if (!selfEmployeeId.HasValue)
                {
                    if (evidence.Count == 0)
                        return;
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                }

                if (evidence.Any(item => item.EmployeeId != selfEmployeeId.Value))
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
                return;
            }

            if (selfEmployeeId is Guid linked && linked != Guid.Empty)
            {
                if (evidence.Any(item => item.EmployeeId != linked))
                    throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
                return;
            }

            throw new UnauthorizedAccessException(PermissionService.DeniedMessage);
        }

        private static async Task SaveSelfReviewAsync(
            PersonnelDbContext db,
            AssessmentEvidence evidence,
            string oldStatus,
            string status,
            string note)
        {
            var ownsTransaction = db.Database.IsRelational() && db.Database.CurrentTransaction == null;
            await using var tx = ownsTransaction ? await db.Database.BeginTransactionAsync() : null;
            if (ownsTransaction)
            {
                var relatedCycles = await LoadRelatedCycleIdsAsync(db, evidence);
                foreach (var cycleId in relatedCycles.OrderBy(item => item))
                {
                    if (!db.Database.IsSqlServer())
                        continue;
                    await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [Id]
FROM [EvaluationCycle] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
WHERE [Id] = {cycleId}");
                }
            }

            await SaveEvidenceChangesAsync(db, evidence, extraCycleId: null);
            var confirmed = await EncryptedAudit.WriteAndConfirmAsync(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = "Assessments.Evidence",
                Operation = "SelfReview",
                EntityType = "AssessmentEvidence",
                EntityId = evidence.Id.ToString(),
                Outcome = "success",
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel,
                Context = new Dictionary<string, string>
                {
                    ["oldStatus"] = oldStatus,
                    ["newStatus"] = status,
                    ["note"] = note.Trim(),
                    ["selfReview"] = "true",
                    ["noOtherReviewer"] = "true"
                }
            });
            if (!confirmed)
            {
                if (tx != null)
                    await tx.RollbackAsync();
                WriteSelfReviewNotSavedAudit(evidence.Id, savedKnownFalse: true);
                throw new InvalidOperationException(SelfReviewUnconfirmedMessage());
            }

            if (tx == null)
                return;

            try
            {
                await tx.CommitAsync();
            }
            catch (Exception)
            {
                WriteSelfReviewNotSavedAudit(evidence.Id, savedKnownFalse: false);
                throw;
            }
        }

        private static string SelfReviewUnconfirmedMessage()
        {
            try
            {
                var logger = EncryptedAudit.Current;
                if (logger == null)
                    return SelfReviewAuditUnconfirmedMessage;

                var status = logger.GetStatus();
                if (!status.Enabled)
                    return SelfReviewAuditLoggingDisabledMessage;
                if (!status.HasPublicKey)
                    return SelfReviewAuditMissingPublicKeyMessage;
            }
            catch (Exception)
            {
            }

            return SelfReviewAuditUnconfirmedMessage;
        }

        private static void WriteSelfReviewNotSavedAudit(int evidenceId, bool savedKnownFalse)
        {
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Error",
                Category = "Assessments.Evidence",
                Operation = "SelfReview",
                EntityType = "AssessmentEvidence",
                EntityId = evidenceId.ToString(),
                Outcome = "failure",
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel,
                Message = savedKnownFalse
                    ? "بازبینی خود ذخیره نشد."
                    : "نتیجه ذخیره بازبینی خود پس از تأیید گزارش مشخص نیست.",
                Context = new Dictionary<string, string>
                {
                    ["selfReview"] = "true",
                    ["saved"] = savedKnownFalse ? "false" : "unknown",
                    ["auditConfirmed"] = savedKnownFalse ? "false" : "true"
                }
            });
        }

        internal static void RequireEvidenceRecord(Guid employeeId)
        {
            EmployeeReadAccess.RequireAuthenticated();
            if (PermissionRuntime.Has(PermissionKeys.AssessmentsWrite))
                return;
            if (AuthSession.Current?.EmployeeId is Guid linked
                && linked != Guid.Empty
                && linked == employeeId)
            {
                return;
            }

            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
        }

        private static void EnsureVerifierNotConflicted(AssessmentEvidence evidence)
        {
            if (AuthSession.Current?.EmployeeId is not Guid verifierEmployee
                || verifierEmployee == Guid.Empty
                || verifierEmployee != evidence.EmployeeId)
            {
                return;
            }

            // بازبینی ثبت خود وقتی بازبین دیگری نیست، مسیر جداگانه WP-00-B است.
            if (IsCurrentSubmitter(evidence.RecordedBy))
                return;

            throw new InvalidOperationException(ConflictedVerifierMessage);
        }

        private static async Task ExecuteRelatedCycleWriteAsync(
            PersonnelDbContext db,
            AssessmentEvidence evidence,
            Guid? extraCycleId,
            Func<Task> write)
        {
            for (var attempt = 1; attempt <= RelatedCycleLockAttempts; attempt++)
            {
                await db.Entry(evidence).ReloadAsync();
                var lockedCycles = await LoadRelatedCycleIdsAsync(db, evidence);
                if (extraCycleId is Guid extra && extra != Guid.Empty)
                    lockedCycles.Add(extra);
                lockedCycles = lockedCycles.Distinct().ToList();
                if (TestHookAfterRelatedCycleLoad != null)
                    await TestHookAfterRelatedCycleLoad();

                var retry = false;
                var evidenceGate = EvidenceGates.GetOrAdd(evidence.Id, static _ => new SemaphoreSlim(1, 1));
                await ExecuteEvidenceCycleScopeAsync(db, lockedCycles, async () =>
                {
                    await evidenceGate.WaitAsync();
                    try
                    {
                        await LockEvidenceRowAsync(db, evidence.Id);
                        if (TestHookAfterEvidenceLocks != null)
                            await TestHookAfterEvidenceLocks();
                        await db.Entry(evidence).ReloadAsync();
                        var currentCycles = await LoadRelatedCycleIdsAsync(db, evidence);
                        if (extraCycleId is Guid currentExtra && currentExtra != Guid.Empty)
                            currentCycles.Add(currentExtra);
                        currentCycles = currentCycles.Distinct().ToList();
                        if (currentCycles.Any(id => !lockedCycles.Contains(id)))
                        {
                            retry = true;
                            return;
                        }

                        await EnsureEvidenceCyclesOpenAsync(db, currentCycles);
                        await write();
                    }
                    catch (RelatedCycleSetChangedRetryException)
                    {
                        retry = true;
                    }
                    finally
                    {
                        evidenceGate.Release();
                    }
                });

                if (!retry)
                    return;

                foreach (var entry in db.ChangeTracker.Entries().Where(item => !ReferenceEquals(item.Entity, evidence)).ToList())
                    entry.State = EntityState.Detached;
                await db.Entry(evidence).ReloadAsync();
            }

            throw new InvalidOperationException(RelatedCycleSetChangedMessage);
        }

        private static Task ExecuteEvidenceCycleScopeAsync(
            PersonnelDbContext db,
            IReadOnlyCollection<Guid> cycleIds,
            Func<Task> action)
        {
            if (cycleIds.Any(id => id != Guid.Empty))
                return EvaluationCycleAggregationCoordinator.ExecuteManyAsync(db, cycleIds, action);

            // Zero related cycles still needs a transaction so the evidence-row UPDLOCK is held until commit.
            return EvaluationCycleAggregationCoordinator.ExecuteWithoutCycleLockAsync(db, action);
        }

        private static async Task LockEvidenceRowAsync(PersonnelDbContext db, int evidenceId)
        {
            if (!db.Database.IsSqlServer() || evidenceId <= 0)
                return;

            await db.Database.ExecuteSqlInterpolatedAsync($@"
SELECT [Id]
FROM [AssessmentEvidence] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
WHERE [Id] = {evidenceId}");
        }

        private static async Task SaveEvidenceChangesAsync(
            PersonnelDbContext db,
            AssessmentEvidence evidence,
            Guid? extraCycleId,
            CancellationToken ct = default)
        {
            if (TestHookBeforeEvidenceSaveChanges != null)
                await TestHookBeforeEvidenceSaveChanges();

            if (evidence.Id > 0)
            {
                var lockedCycles = await LoadRelatedCycleIdsAsync(db, evidence);
                // The in-memory evidence row may already carry a pending cycle assignment.
                if (evidence.EvaluationCycleId is Guid pendingCycle && pendingCycle != Guid.Empty)
                    lockedCycles.Add(pendingCycle);
                if (extraCycleId is Guid extra && extra != Guid.Empty)
                    lockedCycles.Add(extra);
                var currentCycles = await LoadRelatedCycleIdsFromStoreAsync(db, evidence.Id);
                if (extraCycleId is Guid currentExtra && currentExtra != Guid.Empty)
                    currentCycles.Add(currentExtra);
                if (currentCycles.Any(id => !lockedCycles.Contains(id)))
                    throw new RelatedCycleSetChangedRetryException();
                await EnsureEvidenceCyclesOpenAsync(db, currentCycles);
            }

            await db.SaveChangesAsync(ct);
        }

        private static async Task SaveEvidenceChangesAsync(
            PersonnelDbContext db,
            AssessmentEvidence evidence,
            IReadOnlyCollection<Guid> lockedCycles)
        {
            if (TestHookBeforeEvidenceSaveChanges != null)
                await TestHookBeforeEvidenceSaveChanges();
            await EnsureEvidenceCyclesOpenAsync(db, lockedCycles);
            await db.SaveChangesAsync();
        }

        private static async Task<List<Guid>> LoadRelatedCycleIdsFromStoreAsync(
            PersonnelDbContext db,
            int evidenceId)
        {
            var stored = await db.AssessmentEvidences.AsNoTracking()
                .Where(item => item.Id == evidenceId)
                .Select(item => new { item.EvaluationCycleId, item.AttemptId })
                .FirstOrDefaultAsync();
            if (stored == null)
                return [];

            return await LoadRelatedCycleIdsAsync(db, new AssessmentEvidence
            {
                Id = evidenceId,
                EvaluationCycleId = stored.EvaluationCycleId,
                AttemptId = stored.AttemptId
            });
        }

        private sealed class RelatedCycleSetChangedRetryException : Exception
        {
        }

        private static async Task EnsureEvidenceCyclesOpenAsync(
            PersonnelDbContext db,
            IReadOnlyCollection<Guid> cycleIds)
        {
            try
            {
                await EvidenceRequirementService.EnsureCyclesOpenForEvidenceChangeAsync(
                    db, cycleIds, CancellationToken.None);
            }
            catch (InvalidOperationException ex) when (ex.Message == EvidenceRequirementService.FinalizedCycleMessage)
            {
                throw new InvalidOperationException(FinalizedCycleStatusChangeMessage);
            }
        }

        private static async Task<List<Guid>> LoadRecordRelatedCycleIdsAsync(
            PersonnelDbContext db,
            Guid? evaluationCycleId,
            Guid? attemptId)
        {
            var cycleIds = new List<Guid>();
            if (evaluationCycleId is Guid cycle && cycle != Guid.Empty)
                cycleIds.Add(cycle);
            if (attemptId is Guid id)
            {
                var attemptCycle = await db.AssessmentAttempts.AsNoTracking()
                    .Where(item => item.AttemptId == id)
                    .Select(item => item.EvaluationCycleId)
                    .FirstOrDefaultAsync();
                if (attemptCycle is Guid attemptCycleId && attemptCycleId != Guid.Empty)
                    cycleIds.Add(attemptCycleId);
            }

            return cycleIds.Distinct().ToList();
        }

        private static async Task<List<Guid>> LoadRelatedCycleIdsAsync(
            PersonnelDbContext db,
            AssessmentEvidence evidence)
        {
            var cycleIds = new List<Guid>();
            if (evidence.EvaluationCycleId is Guid evidenceCycle && evidenceCycle != Guid.Empty)
                cycleIds.Add(evidenceCycle);

            if (evidence.AttemptId is Guid attemptId)
            {
                var attemptCycle = await db.AssessmentAttempts.AsNoTracking()
                    .Where(item => item.AttemptId == attemptId)
                    .Select(item => item.EvaluationCycleId)
                    .FirstOrDefaultAsync();
                if (attemptCycle is Guid id && id != Guid.Empty)
                    cycleIds.Add(id);
            }

            var linkCycles = await db.AssessmentEvidenceCriterionLinks.AsNoTracking()
                .Where(item => item.EvidenceId == evidence.Id)
                .Select(item => item.EvaluationCycleId)
                .ToListAsync();
            cycleIds.AddRange(linkCycles.Where(id => id != Guid.Empty));
            return cycleIds.Distinct().ToList();
        }

        private static async Task<Guid?> ResolveSnapshotVersionAsync(
            PersonnelDbContext db,
            Guid? cycleId,
            Guid employeeId)
        {
            if (cycleId is not Guid id)
                return null;

            var snapshot = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
                db, id, new[] { employeeId });
            if (snapshot.HasSnapshot
                && snapshot.Employees.TryGetValue(employeeId, out var employeeSnapshot))
            {
                return employeeSnapshot.JobProfileVersionId;
            }

            return null;
        }

        private static string? NormalizeCriterionCode(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var code = value.Trim();
            if (code.Length > EvidenceRequirementService.MaxCriterionCodeLength)
                throw new InvalidOperationException(CriterionTooLongMessage);
            return code;
        }

        private static async Task<bool> EnsureReviewAllowedAsync(
            PersonnelDbContext db,
            AssessmentEvidence evidence,
            string? note)
        {
            if (string.IsNullOrWhiteSpace(evidence.RecordedBy) || !IsCurrentSubmitter(evidence.RecordedBy))
                return false;

            var catalog = await LoadReviewerCatalogAsync(db);
            if (catalog.HasAnotherReviewer(evidence.EmployeeId, evidence.RecordedBy))
                throw new InvalidOperationException(SubmitterCannotReviewMessage);

            if (string.IsNullOrWhiteSpace(note))
                throw new InvalidOperationException(MissingSelfReviewNoteMessage);

            return true;
        }

        internal static bool IsCurrentSubmitter(string? recordedBy)
        {
            if (string.IsNullOrWhiteSpace(recordedBy))
                return false;

            var submitter = recordedBy.Trim();
            var current = AuthSession.Current;
            if (current == null)
                return false;

            return string.Equals(submitter, AuthSession.ActorName, StringComparison.Ordinal)
                || string.Equals(submitter, current.Username, StringComparison.Ordinal)
                || (!string.IsNullOrWhiteSpace(current.DisplayName)
                    && string.Equals(submitter, current.DisplayName.Trim(), StringComparison.Ordinal));
        }

        internal static async Task<EvidenceReviewerCatalog> LoadReviewerCatalogAsync(PersonnelDbContext db)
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

            var candidates = new List<EvidenceReviewCandidate>(users.Count);
            foreach (var user in users)
            {
                var roles = user.Roles.Select(link => link.Role.Name).Where(name => !string.IsNullOrWhiteSpace(name)).ToArray();
                var userOverrides = overrides.Where(item => item.AppUserId == user.AppUserId).ToList();
                candidates.Add(new EvidenceReviewCandidate
                {
                    UserId = user.AppUserId,
                    Username = user.Username,
                    DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName.Trim(),
                    EmployeeId = user.EmployeeId,
                    CanWrite = PermissionService.ResolveOne(
                        PermissionKeys.AssessmentsWrite, roles, rules, userOverrides, lastAdminSafety: false).Allowed
                        && PermissionService.ResolveOne(
                            PermissionKeys.AssessmentsVerifyEvidence, roles, rules, userOverrides, lastAdminSafety: false).Allowed,
                    CanDecideAppeals = PermissionService.ResolveOne(
                        PermissionKeys.CareerDevelopmentWrite, roles, rules, userOverrides, lastAdminSafety: false).Allowed,
                    CanReadDirectory = PermissionService.ResolveOne(
                        PermissionKeys.EmployeesRead, roles, rules, userOverrides, lastAdminSafety: false).Allowed,
                    IsHrOrAdmin = AppRoles.CanManagePeople(roles)
                });
            }

            return new EvidenceReviewerCatalog(candidates);
        }

        private static async Task EnsureEmployeeAsync(PersonnelDbContext db, Guid employeeId)
        {
            if (employeeId == Guid.Empty
                || !await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted))
            {
                throw new InvalidOperationException(MissingEmployeeMessage);
            }
        }

        private static async Task<string?> LoadAttemptEvaluationTypeAsync(PersonnelDbContext db, Guid? attemptId)
        {
            if (attemptId is not Guid id)
                return null;

            var types = await AssessmentAssessorRules.LoadAttemptEvaluationTypesAsync(db, new[] { id });
            return types.TryGetValue(id, out var evaluationType) ? evaluationType : null;
        }

        private static async Task EnsureAttemptForEmployeeAsync(
            PersonnelDbContext db,
            Guid? attemptId,
            Guid employeeId)
        {
            if (attemptId is not Guid id)
                return;

            var attempt = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => item.AttemptId == id)
                .Select(item => new { item.EmployeeId })
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException(MissingAttemptMessage);

            if (attempt.EmployeeId != employeeId)
                throw new InvalidOperationException(AttemptEmployeeMismatchMessage);
        }

        private static async Task EnsureProjectAsync(PersonnelDbContext db, int? projectId)
        {
            if (projectId is not int id)
                return;
            if (!await db.Projects.AsNoTracking().AnyAsync(item => item.Id == id))
                throw new InvalidOperationException(MissingProjectMessage);
        }

        private static async Task EnsureCompetencyAsync(PersonnelDbContext db, Guid? competencyId)
        {
            if (competencyId is not Guid id)
                return;
            if (!await db.Competencies.AsNoTracking().AnyAsync(item => item.Id == id))
                throw new InvalidOperationException(MissingCompetencyMessage);
        }

        private static async Task EnsureCycleAsync(PersonnelDbContext db, Guid? cycleId)
        {
            if (cycleId is not Guid id)
                return;
            if (!await db.EvaluationCycles.AsNoTracking().AnyAsync(item => item.Id == id))
                throw new InvalidOperationException(MissingCycleMessage);
        }

        private static string NormalizeRequired(string? value, string message)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(message);
            return value.Trim();
        }

        private static string? NormalizeOptional(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static DateTime? NormalizeUtc(DateTime? value)
        {
            if (value is not DateTime raw)
                return null;
            return raw.Kind switch
            {
                DateTimeKind.Utc => raw,
                DateTimeKind.Local => raw.ToUniversalTime(),
                _ => DateTime.SpecifyKind(raw, DateTimeKind.Utc)
            };
        }
    }
}
