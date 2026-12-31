using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// منطق قابل تست صفحه «شواهد، موانع بیرونی و اجرای ارزیابی».
    /// اتصال یکپارچه به <see cref="AssessmentExecutionService"/>، <see cref="AssessmentEvidenceService"/>
    /// و <see cref="DocumentLinkService"/> با رعایت کامل <see cref="AccessGuard"/>.
    /// </summary>
    public sealed class AssessmentEvidenceExecutionWorkspaceService
    {
        public const string MissingEmployeeMessage = "انتخاب کارمند الزامی است.";
        public const string MissingAssessmentCodeMessage = "انتخاب آزمون الزامی است.";
        public const string MissingDueDateMessage = "تاریخ سررسید الزامی است.";
        public const string InvalidExpiresAtMessage = "تاریخ انقضا نمی‌تواند قبل از سررسید باشد.";
        public const string InvalidEvaluationTypeMessage = "نوع ارزیابی معتبر نیست.";
        public const string InvalidStatusTransitionMessage = "تغییر وضعیت به این حالت برای اختصاص انتخاب‌شده مجاز نیست.";
        public const string MissingTitleMessage = "عنوان مدرک یا مستند الزامی است.";
        public const string TitleTooLongMessage = "عنوان نمی‌تواند بیش از ۲۰۰ کاراکتر باشد.";
        public const string InvalidEvidenceTypeMessage = "نوع شاهد معتبر نیست.";
        public const string InvalidBarrierCategoryMessage = "دسته عامل مانع معتبر نیست.";
        public const string InvalidBarrierSeverityMessage = "شدت مانع باید عددی بین ۱ تا ۵ باشد.";
        public const string MissingBarrierDescriptionMessage = "شرح عامل مانع عملکرد الزامی است.";
        public const string MissingReferenceMessage = "نشانی اینترنتی یا مسیر مستند الزامی است.";
        public const string ReferenceTooLongMessage = "نشانی یا مسیر مستند بیش از حد طولانی است.";
        public const string UnsafeReferenceMessage = "نشانی یا مسیر مستند نامعتبر یا ناامن است. فقط نشانی http/https یا مسیر فایل مجاز است.";
        public const string MissingLinkTargetMessage = "شناسه پیوند مستند مشخص نیست.";
        public const string MissingFileTypeMessage = "نوع فایل معتبری در پایگاه داده برای همگام‌سازی یافت نشد.";
        public const int MaxTitleLength = 200;
        public const int MaxReferenceLength = 1000;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly AssessmentExecutionService _execution;
        private readonly AssessmentEvidenceService _evidence;
        private readonly FileStorageService? _fileStorage;

        public AssessmentEvidenceExecutionWorkspaceService(
            IDbContextFactory<PersonnelDbContext> factory,
            FileStorageService? fileStorage = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _execution = new AssessmentExecutionService(factory);
            _evidence = new AssessmentEvidenceService(factory);
            _fileStorage = fileStorage;
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.AssessmentsWrite);

        public static bool CanVerifyEvidence
            => PermissionRuntime.Has(PermissionKeys.AssessmentsWrite)
               && PermissionRuntime.Has(PermissionKeys.AssessmentsVerifyEvidence);

        public static bool CanDefineRequirements => PermissionRuntime.Has(PermissionKeys.JobProfilesWrite);

        public static bool CanAttachOwnEvidence
            => AuthSession.Current?.EmployeeId is Guid linked && linked != Guid.Empty;

        public static string? ValidateAssignmentDraft(ExecutionAssignmentDraft? draft)
        {
            if (draft == null || draft.EmployeeId == Guid.Empty)
                return MissingEmployeeMessage;
            if (string.IsNullOrWhiteSpace(draft.AssessmentCode))
                return MissingAssessmentCodeMessage;
            if (draft.DueDate == null || draft.DueDate.Value == default)
                return MissingDueDateMessage;
            if (draft.ExpiresAt != null && draft.ExpiresAt.Value.Date < draft.DueDate.Value.Date)
                return InvalidExpiresAtMessage;

            var evalType = EvaluationTypes.Normalize(draft.EvaluationType);
            if (!EvaluationTypes.IsDefined(evalType))
                return InvalidEvaluationTypeMessage;

            return null;
        }

        public static string? ValidateEvidenceDraft(EvidenceFormDraft? draft)
        {
            if (draft == null || draft.EmployeeId == Guid.Empty)
                return MissingEmployeeMessage;
            if (string.IsNullOrWhiteSpace(draft.EvidenceType) || !EvidenceTypes.IsDefined(draft.EvidenceType.Trim()))
                return InvalidEvidenceTypeMessage;
            if (string.IsNullOrWhiteSpace(draft.Title))
                return MissingTitleMessage;
            if (draft.Title.Trim().Length > MaxTitleLength)
                return TitleTooLongMessage;
            if (!string.IsNullOrWhiteSpace(draft.ReferencePathOrUrl))
            {
                var refError = ValidateReferencePathOrUrl(draft.ReferencePathOrUrl);
                if (refError != null)
                    return refError;
            }

            return null;
        }

        public static string? ValidateBarrierDraft(BarrierFactorFormDraft? draft)
        {
            if (draft == null || draft.EmployeeId == Guid.Empty)
                return MissingEmployeeMessage;
            if (string.IsNullOrWhiteSpace(draft.Category) || !BarrierFactorCategories.IsDefined(draft.Category.Trim()))
                return InvalidBarrierCategoryMessage;
            if (draft.Severity < 1 || draft.Severity > 5)
                return InvalidBarrierSeverityMessage;
            if (string.IsNullOrWhiteSpace(draft.Description))
                return MissingBarrierDescriptionMessage;

            return null;
        }

        public static string? ValidateDocumentLinkDraft(DocumentLinkFormDraft? draft)
        {
            if (draft == null || draft.EmployeeId == Guid.Empty)
                return MissingEmployeeMessage;
            if (string.IsNullOrWhiteSpace(draft.Title))
                return MissingTitleMessage;
            if (draft.Title.Trim().Length > MaxTitleLength)
                return TitleTooLongMessage;

            return ValidateReferencePathOrUrl(draft.ReferencePathOrUrl);
        }

        public static string? ValidateReferencePathOrUrl(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return MissingReferenceMessage;

            var value = raw.Trim();
            if (value.Length > MaxReferenceLength)
                return ReferenceTooLongMessage;

            if (value.Any(char.IsControl))
                return UnsafeReferenceMessage;

            if (value.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("vbscript:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                return UnsafeReferenceMessage;
            }

            if (value.Contains("://", StringComparison.Ordinal))
            {
                if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
                    return UnsafeReferenceMessage;
                if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    return UnsafeReferenceMessage;
                }

                if (string.IsNullOrWhiteSpace(uri.Host))
                    return UnsafeReferenceMessage;

                return null;
            }

            var normalized = value.Replace('\\', '/');
            var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(seg => seg == ".."))
                return UnsafeReferenceMessage;

            var invalidChars = Path.GetInvalidPathChars();
            if (value.IndexOfAny(invalidChars) >= 0)
                return UnsafeReferenceMessage;

            return null;
        }

        public async Task<AssessmentEvidenceExecutionSnapshot> LoadSnapshotAsync(
            ExecutionListFilter? executionFilter = null,
            EvidenceBarrierFilter? evidenceFilter = null)
        {
            AccessGuard.RequireAuthenticated();
            executionFilter ??= new ExecutionListFilter();
            evidenceFilter ??= new EvidenceBarrierFilter();

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            if (!EmployeeReadAccess.IsSelfScoped && !PermissionRuntime.Has(PermissionKeys.AssessmentsRead))
                throw new UnauthorizedAccessException(PermissionService.DeniedMessage);

            var canManage = CanManage;
            var selfScoped = EmployeeReadAccess.IsSelfScoped;
            var selfEmployeeId = AuthSession.Current?.EmployeeId;

            var employeeQuery = db.Employees.AsNoTracking().Where(e => !e.IsDeleted);
            if (selfScoped)
            {
                employeeQuery = selfEmployeeId.HasValue
                    ? employeeQuery.Where(e => e.EmployeeId == selfEmployeeId.Value)
                    : employeeQuery.Where(_ => false);
            }

            var employees = await employeeQuery
                .OrderBy(e => e.LastName)
                .ThenBy(e => e.FirstName)
                .Select(e => new EmployeeLookupOption
                {
                    Id = e.EmployeeId,
                    FullName = (e.FirstName + " " + e.LastName).Trim(),
                    NationalCode = e.NationalCode
                })
                .ToListAsync();

            var employeeNames = employees.ToDictionary(e => e.Id, e => e.FullName);

            var cycles = await db.EvaluationCycles.AsNoTracking()
                .OrderByDescending(c => c.Status == EvaluationCycleStatuses.Active)
                .ThenByDescending(c => c.StartDate)
                .Select(c => new CycleLookupOption
                {
                    Id = c.Id,
                    Code = c.Code,
                    Title = c.Title,
                    Status = c.Status
                })
                .ToListAsync();

            var activeCycleId = cycles.FirstOrDefault(c => c.Status == EvaluationCycleStatuses.Active)?.Id;
            var effectiveCycleId = executionFilter.AllCycles
                ? null
                : executionFilter.EvaluationCycleId ?? activeCycleId;

            var assessments = await db.Assessments.AsNoTracking()
                .Where(a => a.IsActive && a.Status == AssessmentStatuses.Published)
                .OrderBy(a => a.Title)
                .Select(a => new AssessmentLookupOption
                {
                    Id = a.AssessmentId,
                    Code = a.Code,
                    Title = a.Title
                })
                .ToListAsync();

            var projects = await db.Projects.AsNoTracking()
                .OrderBy(p => p.Title)
                .Select(p => new ProjectLookupOption
                {
                    Id = p.Id,
                    Code = p.Code,
                    Title = p.Title
                })
                .ToListAsync();

            var competencies = await db.Competencies.AsNoTracking()
                .Where(c => c.IsActive)
                .OrderBy(c => c.Title)
                .Select(c => new CompetencyLookupOption
                {
                    Id = c.Id,
                    Code = c.Code,
                    Title = c.Title
                })
                .ToListAsync();

            var attemptQuery = db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Include(a => a.Assessment)
                .AsQueryable();
            if (selfScoped)
            {
                attemptQuery = selfEmployeeId.HasValue
                    ? attemptQuery.Where(a => a.EmployeeId == selfEmployeeId.Value)
                    : attemptQuery.Where(_ => false);
            }

            var rawAttempts = await attemptQuery
                .OrderByDescending(a => a.SubmittedAt ?? a.StartedAt)
                .Take(100)
                .Select(a => new
                {
                    a.AttemptId,
                    a.EmployeeId,
                    AssessmentTitle = a.AssessmentTitleSnapshot ?? a.Assessment.Title,
                    Date = a.SubmittedAt ?? a.StartedAt,
                    a.TotalScore
                })
                .ToListAsync();

            var attempts = rawAttempts.Select(a => new AttemptLookupOption
            {
                Id = a.AttemptId,
                EmployeeId = a.EmployeeId,
                Label = $"{a.AssessmentTitle} — {EvidenceExecutionUiLabels.FormatDate(a.Date)}"
                    + (a.TotalScore.HasValue ? $" ({EvidenceExecutionUiLabels.ToPersianDigits((int)Math.Round(a.TotalScore.Value))})" : string.Empty)
            }).ToList();

            // 1. Execution assignments
            var assignmentQuery = db.AssessmentAssignments.AsNoTracking()
                .Include(a => a.Employee)
                .Include(a => a.Assessment)
                .Include(a => a.EvaluationCycle)
                .Include(a => a.Project)
                .AsQueryable();

            if (selfScoped)
            {
                assignmentQuery = selfEmployeeId.HasValue
                    ? assignmentQuery.Where(a => a.EmployeeId == selfEmployeeId.Value || a.EvaluatorEmployeeId == selfEmployeeId.Value)
                    : assignmentQuery.Where(_ => false);
            }

            if (effectiveCycleId.HasValue)
                assignmentQuery = assignmentQuery.Where(a => a.EvaluationCycleId == effectiveCycleId.Value);

            var cycleAssignments = await assignmentQuery
                .OrderByDescending(a => a.AssignedAt)
                .ThenBy(a => a.AssignmentId)
                .ToListAsync();

            var today = DateTime.Today;
            var executionMetrics = BuildExecutionMetrics(cycleAssignments, today);

            var filteredAssignments = ApplyExecutionFilter(cycleAssignments, executionFilter, employeeNames)
                .Select(a => ToAssignmentRow(a, today, canManage, employeeNames))
                .ToList();

            // 2. Evidence (via AssessmentEvidenceService + search filter)
            var effectiveEvidenceEmployeeId = selfScoped ? selfEmployeeId : evidenceFilter.EmployeeId;
            var rawEvidence = await _evidence.ListEvidenceUnmaskedAsync(
                employeeId: effectiveEvidenceEmployeeId,
                verificationStatus: string.IsNullOrWhiteSpace(evidenceFilter.VerificationStatus)
                    || string.Equals(evidenceFilter.VerificationStatus, EvidenceExecutionUiLabels.AllFilter, StringComparison.Ordinal)
                    ? null
                    : evidenceFilter.VerificationStatus.Trim());

            if (selfScoped && !selfEmployeeId.HasValue)
                rawEvidence = new List<AssessmentEvidence>();

            var now = DateTime.UtcNow;
            var currentActor = AuthSession.ActorName;
            var currentUsername = AuthSession.Current?.Username;
            var reviewers = await _evidence.LoadReviewerCatalogAsync();
            var attemptIds = rawEvidence
                .Where(item => item.AttemptId.HasValue)
                .Select(item => item.AttemptId!.Value)
                .Distinct()
                .ToArray();
            var attemptTypes = await AssessmentAssessorRules.LoadAttemptEvaluationTypesAsync(db, attemptIds);
            var nameAccounts = await AssessmentAssessorRules.LoadAccountsForEvidenceNamesIfNeededAsync(
                db, rawEvidence, attemptTypes);
            var cycleTitles = cycles.ToDictionary(item => item.Id, item => item.Title);
            var canVerify = CanVerifyEvidence;
            var filteredEvidence = ApplyEvidenceSearch(rawEvidence, evidenceFilter.SearchText, employeeNames)
                .Select(e => ToEvidenceRow(e, canManage, canVerify, employeeNames, cycleTitles, now, currentActor, currentUsername, reviewers, attemptTypes, nameAccounts))
                .ToList();
            var criterionGroups = await BuildCriterionEvidenceGroupsAsync(db, rawEvidence, cycleTitles, now);

            // 3. Barriers & external factors
            List<PerformanceBarrierFactor> rawBarriers;
            ExternalBarrierSummary? barrierSummary = null;
            var effectiveBarrierCycleId = evidenceFilter.EvaluationCycleId;

            if (effectiveEvidenceEmployeeId.HasValue)
            {
                rawBarriers = await _evidence.ListBarrierFactorsAsync(
                    effectiveEvidenceEmployeeId.Value,
                    effectiveBarrierCycleId,
                    evidenceFilter.IncludeResolvedBarriers);
                barrierSummary = await _evidence.GetExternalBarrierSummaryAsync(
                    effectiveEvidenceEmployeeId.Value,
                    effectiveBarrierCycleId);
            }
            else if (selfScoped)
            {
                rawBarriers = new List<PerformanceBarrierFactor>();
            }
            else
            {
                var barrierQuery = db.PerformanceBarrierFactors.AsNoTracking().AsQueryable();
                if (effectiveBarrierCycleId.HasValue)
                    barrierQuery = barrierQuery.Where(b => b.EvaluationCycleId == effectiveBarrierCycleId.Value);
                if (!evidenceFilter.IncludeResolvedBarriers)
                    barrierQuery = barrierQuery.Where(b => b.ResolvedAt == null);

                rawBarriers = await barrierQuery
                    .OrderByDescending(b => b.RecordedAt)
                    .ThenByDescending(b => b.Id)
                    .ToListAsync();
            }

            var filteredBarriers = ApplyBarrierSearch(rawBarriers, evidenceFilter.SearchText, employeeNames)
                .Select(b => ToBarrierRow(b, canManage, employeeNames))
                .ToList();

            // 4. Document links (synced Documents + Evidence reference links)
            var docQuery = db.Documents.AsNoTracking()
                .Include(d => d.Type)
                .Where(d => !d.IsDeleted);

            if (selfScoped)
            {
                docQuery = selfEmployeeId.HasValue
                    ? docQuery.Where(d => d.EmployeeId == selfEmployeeId.Value)
                    : docQuery.Where(_ => false);
            }
            else if (effectiveEvidenceEmployeeId.HasValue)
            {
                docQuery = docQuery.Where(d => d.EmployeeId == effectiveEvidenceEmployeeId.Value);
            }

            var linkedDocs = await docQuery
                .OrderByDescending(d => d.CreatedAt)
                .Take(100)
                .ToListAsync();

            var docRows = new List<DocumentLinkRowItem>(linkedDocs.Count + rawEvidence.Count);
            foreach (var doc in linkedDocs)
            {
                var empName = doc.EmployeeId.HasValue && employeeNames.TryGetValue(doc.EmployeeId.Value, out var name)
                    ? name
                    : "عمومی";
                docRows.Add(new DocumentLinkRowItem
                {
                    SourceKind = "Document",
                    SourceKindLabel = "فایل همگام‌سازی‌شده",
                    DocumentId = doc.DocumentId,
                    EmployeeId = doc.EmployeeId,
                    EmployeeName = empName,
                    Title = doc.OriginalFileName,
                    ReferencePathOrUrl = doc.StoredRelativePath,
                    DocumentTypeLabel = doc.Type?.Title ?? "سند",
                    SizeText = EvidenceExecutionUiLabels.FormatSize(doc.SizeBytes),
                    CreatedAtText = EvidenceExecutionUiLabels.FormatDate(doc.CreatedAt),
                    VerificationStatusLabel = "ثبت‌شده در مخزن اسناد",
                    CanRemove = canManage
                });
            }

            foreach (var ev in rawEvidence.Where(item => !string.IsNullOrWhiteSpace(item.ReferencePathOrUrl)))
            {
                var empName = employeeNames.TryGetValue(ev.EmployeeId, out var name) ? name : "—";
                docRows.Add(new DocumentLinkRowItem
                {
                    SourceKind = "EvidenceReference",
                    SourceKindLabel = "پیوند مدرک ارزیابی",
                    EvidenceId = ev.Id,
                    EmployeeId = ev.EmployeeId,
                    EmployeeName = empName,
                    Title = ev.Title,
                    ReferencePathOrUrl = ev.ReferencePathOrUrl!,
                    DocumentTypeLabel = EvidenceExecutionUiLabels.EvidenceType(ev.EvidenceType),
                    SizeText = "—",
                    CreatedAtText = EvidenceExecutionUiLabels.FormatDate(ev.RecordedAt),
                    VerificationStatusLabel = EvidenceExecutionUiLabels.VerificationStatus(
                        EvidenceVerificationStatuses.EffectiveStatus(ev.VerificationStatus, ev.ValidUntil, now)),
                    CanRemove = canManage
                });
            }

            if (!string.IsNullOrWhiteSpace(evidenceFilter.SearchText))
            {
                var term = evidenceFilter.SearchText.Trim();
                docRows = docRows.Where(item =>
                    Contains(item.Title, term)
                    || Contains(item.ReferencePathOrUrl, term)
                    || Contains(item.EmployeeName, term)
                    || Contains(item.DocumentTypeLabel, term)).ToList();
            }

            var evidenceMetrics = new EvidenceBarrierMetrics
            {
                TotalEvidence = rawEvidence.Count,
                PendingEvidence = rawEvidence.Count(e =>
                    EvidenceVerificationStatuses.EffectiveStatus(e.VerificationStatus, e.ValidUntil, now) == EvidenceVerificationStatuses.Pending),
                VerifiedEvidence = rawEvidence.Count(e =>
                    EvidenceVerificationStatuses.EffectiveStatus(e.VerificationStatus, e.ValidUntil, now) == EvidenceVerificationStatuses.Verified),
                RejectedEvidence = rawEvidence.Count(e =>
                    EvidenceVerificationStatuses.EffectiveStatus(e.VerificationStatus, e.ValidUntil, now) == EvidenceVerificationStatuses.Rejected),
                ExpiredEvidence = rawEvidence.Count(e =>
                    EvidenceVerificationStatuses.EffectiveStatus(e.VerificationStatus, e.ValidUntil, now) == EvidenceVerificationStatuses.Expired),
                ActiveExternalBarriers = rawBarriers.Count(b => b.ResolvedAt == null && BarrierFactorCategories.IsExternalSystemic(b.Category)),
                ActiveIndividualBarriers = rawBarriers.Count(b => b.ResolvedAt == null && !BarrierFactorCategories.IsExternalSystemic(b.Category)),
                ResolvedBarriers = rawBarriers.Count(b => b.ResolvedAt != null),
                TotalDocumentLinks = docRows.Count
            };

            return new AssessmentEvidenceExecutionSnapshot
            {
                CanManage = canManage,
                CanAttachOwnEvidence = CanAttachOwnEvidence,
                ActiveCycleId = activeCycleId,
                SelectedCycleId = effectiveCycleId,
                SelectedEmployeeId = effectiveEvidenceEmployeeId,
                Cycles = cycles,
                Employees = employees,
                Assessments = assessments,
                Projects = projects,
                Competencies = competencies,
                Attempts = attempts,
                ExecutionMetrics = executionMetrics,
                Assignments = filteredAssignments,
                EvidenceMetrics = evidenceMetrics,
                EvidenceItems = filteredEvidence,
                CriterionEvidenceGroups = criterionGroups,
                BarrierFactors = filteredBarriers,
                BarrierSummary = barrierSummary,
                DocumentLinks = docRows
            };
        }

        public async Task<AssessmentAssignment> AssignEvaluationAsync(ExecutionAssignmentDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            var error = ValidateAssignmentDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            return await _execution.AssignContextualAsync(new ContextualAssignmentRequest
            {
                EmployeeId = draft.EmployeeId,
                AssessmentCode = draft.AssessmentCode.Trim(),
                DueDate = draft.DueDate!.Value.Date,
                EvaluationCycleId = draft.EvaluationCycleId,
                ProjectId = draft.ProjectId,
                EvaluatorEmployeeId = draft.EvaluatorEmployeeId,
                EvaluationType = EvaluationTypes.Normalize(draft.EvaluationType),
                ExpiresAt = draft.ExpiresAt
            });
        }

        public async Task<AssessmentAssignment> UpdateAssignmentStatusAsync(Guid assignmentId, string newStatus)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (assignmentId == Guid.Empty)
                throw new InvalidOperationException(AssessmentExecutionService.MissingAssignmentMessage);

            var normalized = AssignmentStatuses.Normalize(newStatus);
            if (normalized == AssignmentStatuses.Cancelled)
                return await _execution.CancelAssignmentAsync(assignmentId);

            if (normalized is not (AssignmentStatuses.Assigned or AssignmentStatuses.InProgress))
                throw new InvalidOperationException(InvalidStatusTransitionMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            var assignment = await db.AssessmentAssignments.FirstOrDefaultAsync(item => item.AssignmentId == assignmentId)
                ?? throw new InvalidOperationException(AssessmentExecutionService.MissingAssignmentMessage);

            if (!AssignmentStatuses.IsOpen(assignment.Status))
                throw new InvalidOperationException(InvalidStatusTransitionMessage);

            assignment.Status = normalized;
            await db.SaveChangesAsync();
            return AssessmentAssessorRules.DetachAndMaskAssignment(db, assignment);
        }

        public Task<int> ExpireOverdueAssignmentsAsync(DateTime? now = null)
            => _execution.ExpireOverdueAssignmentsAsync(now);

        public async Task<AssessmentEvidence> RecordEvidenceAsync(EvidenceFormDraft draft)
        {
            AssessmentEvidenceService.RequireEvidenceRecord(draft.EmployeeId);
            var error = ValidateEvidenceDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            return await _evidence.RecordEvidenceAsync(
                employeeId: draft.EmployeeId,
                evidenceType: draft.EvidenceType.Trim(),
                title: draft.Title.Trim(),
                attemptId: draft.AttemptId,
                projectId: draft.ProjectId,
                competencyId: draft.CompetencyId,
                description: draft.Description,
                referencePathOrUrl: draft.ReferencePathOrUrl,
                validUntil: draft.ValidUntil,
                evaluationCycleId: draft.EvaluationCycleId,
                criterionCode: draft.CriterionCode);
        }

        public Task<AssessmentEvidenceCriterionLink> LinkEvidenceToCriterionAsync(
            int evidenceId,
            string criterionCode,
            Guid evaluationCycleId)
            => _evidence.LinkEvidenceToCriterionAsync(evidenceId, criterionCode, evaluationCycleId);

        public Task ReplaceEvidenceRequirementsAsync(
            Guid jobProfileVersionId,
            IReadOnlyList<EvidenceRequirementDraft> rows)
            => new EvidenceRequirementService(_factory).ReplaceForProfileVersionAsync(
                jobProfileVersionId, rows, CancellationToken.None);

        public Task UpsertEvidenceRequirementAsync(
            Guid jobProfileVersionId,
            EvidenceRequirementDraft row)
            => new EvidenceRequirementService(_factory).UpsertForCriterionAsync(
                jobProfileVersionId, row, CancellationToken.None);

        public Task<CriterionEvidenceStatus> EvaluateCriterionAsync(
            Guid employeeId,
            Guid cycleId,
            string criterionCode)
            => new EvidenceRequirementService(_factory).EvaluateCriterionAsync(
                employeeId, cycleId, criterionCode, CancellationToken.None);

        public async Task<Guid?> GetSnapshotJobProfileVersionIdAsync(Guid cycleId, Guid employeeId)
        {
            EmployeeReadAccess.RequireAuthenticated();
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);

            var snapshot = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
                db, cycleId, new[] { employeeId });
            if (snapshot.HasSnapshot
                && snapshot.Employees.TryGetValue(employeeId, out var employeeSnapshot))
            {
                return employeeSnapshot.JobProfileVersionId;
            }

            return null;
        }

        public async Task<AssessmentEvidence> ReviewEvidenceAsync(
            int evidenceId,
            string verificationStatus,
            string? rejectReason = null)
        {
            var evidence = await _evidence.VerifyEvidenceAsync(evidenceId, verificationStatus, rejectReason: rejectReason);
            NoteWasUsed = _evidence.NoteWasUsed;
            return evidence;
        }

        public bool NoteWasUsed { get; private set; }

        public Task<AssessmentEvidenceHistory> GetEvidenceHistoryAsync(int evidenceId)
            => _evidence.GetEvidenceHistoryAsync(evidenceId);

        public async Task<PerformanceBarrierFactor> RecordBarrierFactorAsync(BarrierFactorFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            var error = ValidateBarrierDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            return await _evidence.RecordBarrierFactorAsync(
                employeeId: draft.EmployeeId,
                category: draft.Category.Trim(),
                severity: draft.Severity,
                description: draft.Description.Trim(),
                evaluationCycleId: draft.EvaluationCycleId,
                attemptId: draft.AttemptId,
                impactNote: draft.ImpactNote);
        }

        public Task<PerformanceBarrierFactor> ResolveBarrierFactorAsync(int factorId)
            => _evidence.ResolveBarrierFactorAsync(factorId);

        public async Task<AssessmentEvidence> AddDocumentLinkAsync(DocumentLinkFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            var error = ValidateDocumentLinkDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            var reference = draft.ReferencePathOrUrl.Trim();
            if (draft.SyncEmployeeFile && !reference.Contains("://", StringComparison.Ordinal))
            {
                reference = await AttachAndSyncEmployeeFileAsync(draft.EmployeeId, reference, draft.FileTypeId);
            }

            return await _evidence.RecordEvidenceAsync(
                employeeId: draft.EmployeeId,
                evidenceType: EvidenceTypes.Document,
                title: draft.Title.Trim(),
                attemptId: draft.AttemptId,
                projectId: draft.ProjectId,
                competencyId: draft.CompetencyId,
                description: draft.Description,
                referencePathOrUrl: reference);
        }

        public async Task<int> SyncEmployeeDocumentsAsync(Guid employeeId)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            var employee = await db.Employees
                .Include(e => e.PersonFiles)
                .FirstOrDefaultAsync(e => e.EmployeeId == employeeId && !e.IsDeleted)
                ?? throw new InvalidOperationException(AssessmentEvidenceService.MissingEmployeeMessage);

            var docLinks = new DocumentLinkService(_fileStorage);
            await using var transaction = await db.Database.BeginTransactionAsync();
            try
            {
                await docLinks.SyncEmployeeAsync(db, employee);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }

            return await db.Documents.AsNoTracking()
                .CountAsync(d => d.EmployeeId == employeeId && !d.IsDeleted);
        }

        public async Task RemoveDocumentLinkAsync(Guid? documentId, int? evidenceId)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (documentId == null && evidenceId == null)
                throw new InvalidOperationException(MissingLinkTargetMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            if (documentId.HasValue)
            {
                var doc = await db.Documents.FirstOrDefaultAsync(d => d.DocumentId == documentId.Value && !d.IsDeleted)
                    ?? throw new InvalidOperationException(MissingLinkTargetMessage);
                doc.IsDeleted = true;
                await db.SaveChangesAsync();
                return;
            }

            var evidence = await db.AssessmentEvidences.FirstOrDefaultAsync(e => e.Id == evidenceId!.Value)
                ?? throw new InvalidOperationException(AssessmentEvidenceService.MissingEvidenceMessage);
            evidence.ReferencePathOrUrl = null;
            await db.SaveChangesAsync();
        }

        private async Task<string> AttachAndSyncEmployeeFileAsync(Guid employeeId, string filePath, byte? preferredFileTypeId)
        {
            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            var employee = await db.Employees
                .Include(e => e.PersonFiles)
                .FirstOrDefaultAsync(e => e.EmployeeId == employeeId && !e.IsDeleted)
                ?? throw new InvalidOperationException(AssessmentEvidenceService.MissingEmployeeMessage);

            var fileTypeId = preferredFileTypeId;
            if (!fileTypeId.HasValue)
            {
                fileTypeId = await db.FileTypes.AsNoTracking()
                    .OrderBy(t => t.FileTypeId)
                    .Select(t => (byte?)t.FileTypeId)
                    .FirstOrDefaultAsync();
            }

            if (!fileTypeId.HasValue)
                throw new InvalidOperationException(MissingFileTypeMessage);

            var personFile = new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = employee.EmployeeId,
                FileTypeId = fileTypeId.Value,
                FileAddress = filePath,
                FileSize = 0
            };
            db.PersonFiles.Add(personFile);

            var docLinks = new DocumentLinkService(_fileStorage);
            await using var transaction = await db.Database.BeginTransactionAsync();
            try
            {
                await docLinks.SyncEmployeeAsync(db, employee);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }

            return personFile.FileAddress;
        }

        private static ExecutionWorkspaceMetrics BuildExecutionMetrics(
            IReadOnlyList<AssessmentAssignment> rows,
            DateTime today)
        {
            var assigned = 0;
            var inProgress = 0;
            var submitted = 0;
            var overdue = 0;
            var expiredOrCancelled = 0;

            foreach (var row in rows)
            {
                var status = AssignmentStatuses.Normalize(row.Status);
                switch (status)
                {
                    case AssignmentStatuses.Assigned:
                        assigned++;
                        if (row.DueDate.Date < today)
                            overdue++;
                        break;
                    case AssignmentStatuses.InProgress:
                        inProgress++;
                        if (row.DueDate.Date < today)
                            overdue++;
                        break;
                    case AssignmentStatuses.Submitted:
                        submitted++;
                        break;
                    case AssignmentStatuses.Expired:
                    case AssignmentStatuses.Cancelled:
                        expiredOrCancelled++;
                        break;
                }
            }

            return new ExecutionWorkspaceMetrics
            {
                Total = rows.Count,
                Assigned = assigned,
                InProgress = inProgress,
                Submitted = submitted,
                Overdue = overdue,
                ExpiredOrCancelled = expiredOrCancelled
            };
        }

        private static IEnumerable<AssessmentAssignment> ApplyExecutionFilter(
            IReadOnlyList<AssessmentAssignment> rows,
            ExecutionListFilter filter,
            IReadOnlyDictionary<Guid, string> employeeNames)
        {
            IEnumerable<AssessmentAssignment> query = rows;

            if (filter.EmployeeId.HasValue)
                query = query.Where(item => item.EmployeeId == filter.EmployeeId.Value);

            if (!string.IsNullOrWhiteSpace(filter.Status)
                && !string.Equals(filter.Status.Trim(), EvidenceExecutionUiLabels.AllFilter, StringComparison.Ordinal))
            {
                var status = AssignmentStatuses.Normalize(filter.Status);
                query = query.Where(item => string.Equals(
                    AssignmentStatuses.Normalize(item.Status), status, StringComparison.Ordinal));
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim();
                query = query.Where(item =>
                {
                    var empName = ResolveEmployeeName(item.EmployeeId, item.Employee, employeeNames);
                    return Contains(empName, term)
                        || Contains(item.Assessment?.Code, term)
                        || Contains(item.Assessment?.Title, term)
                        || Contains(item.EvaluationCycle?.Title, term)
                        || Contains(item.Project?.Title, term);
                });
            }

            return query;
        }

        private static ExecutionAssignmentRow ToAssignmentRow(
            AssessmentAssignment item,
            DateTime today,
            bool canManage,
            IReadOnlyDictionary<Guid, string> employeeNames)
        {
            var status = AssignmentStatuses.Normalize(item.Status);
            var isOpen = AssignmentStatuses.IsOpen(status);
            var isOverdue = isOpen && item.DueDate.Date < today;
            var (fg, bg) = EvidenceExecutionUiLabels.AssignmentStatusColors(status, isOverdue);

            return new ExecutionAssignmentRow
            {
                AssignmentId = item.AssignmentId,
                EmployeeId = item.EmployeeId,
                EmployeeName = ResolveEmployeeName(item.EmployeeId, item.Employee, employeeNames),
                AssessmentCode = item.Assessment?.Code ?? string.Empty,
                AssessmentTitle = item.Assessment?.Title ?? string.Empty,
                CycleTitle = item.EvaluationCycle?.Title ?? EvidenceExecutionUiLabels.NoCycleLabel,
                ProjectTitle = item.Project?.Title ?? EvidenceExecutionUiLabels.NoProjectLabel,
                EvaluationType = EvaluationTypes.Normalize(item.EvaluationType),
                EvaluationTypeLabel = EvidenceExecutionUiLabels.EvaluationType(item.EvaluationType),
                Status = status,
                StatusLabel = isOverdue
                    ? $"{EvidenceExecutionUiLabels.AssignmentStatus(status)} (معوق)"
                    : EvidenceExecutionUiLabels.AssignmentStatus(status),
                StatusForeground = fg,
                StatusBackground = bg,
                DueDate = item.DueDate,
                DueDateText = EvidenceExecutionUiLabels.FormatDate(item.DueDate),
                ExpiresAtText = EvidenceExecutionUiLabels.FormatDate(item.ExpiresAt),
                IsOverdue = isOverdue,
                CanMarkInProgress = canManage && status == AssignmentStatuses.Assigned,
                CanMarkAssigned = canManage && status == AssignmentStatuses.InProgress,
                CanCancel = canManage && isOpen
            };
        }

        private static IEnumerable<AssessmentEvidence> ApplyEvidenceSearch(
            IReadOnlyList<AssessmentEvidence> rows,
            string? searchText,
            IReadOnlyDictionary<Guid, string> employeeNames)
        {
            if (string.IsNullOrWhiteSpace(searchText))
                return rows;

            var term = searchText.Trim();
            return rows.Where(item =>
                Contains(item.Title, term)
                || Contains(item.Description, term)
                || Contains(item.ReferencePathOrUrl, term)
                || Contains(EvidenceExecutionUiLabels.EvidenceType(item.EvidenceType), term)
                || (employeeNames.TryGetValue(item.EmployeeId, out var empName) && Contains(empName, term)));
        }

        private static EvidenceRowItem ToEvidenceRow(
            AssessmentEvidence item,
            bool canManage,
            bool canVerify,
            IReadOnlyDictionary<Guid, string> employeeNames,
            IReadOnlyDictionary<Guid, string> cycleTitles,
            DateTime now,
            string currentActor,
            string? currentUsername,
            EvidenceReviewerCatalog reviewers,
            IReadOnlyDictionary<Guid, string> attemptTypes,
            IReadOnlyList<PeerEvidenceNameAccount> nameAccounts)
        {
            var effective = EvidenceVerificationStatuses.EffectiveStatus(
                item.VerificationStatus, item.ValidUntil, now);
            var (fg, bg) = EvidenceExecutionUiLabels.VerificationStatusColors(effective);
            var isPending = effective == EvidenceVerificationStatuses.Pending;
            var submittedByCurrentUser = IsCurrentSubmitter(item.RecordedBy, currentActor, currentUsername);
            var anotherReviewer = reviewers.HasAnotherReviewer(item.EmployeeId, item.RecordedBy);
            var blocked = canVerify && isPending && submittedByCurrentUser && anotherReviewer;
            var selfReview = canVerify && isPending && submittedByCurrentUser && !anotherReviewer;
            string? evaluationType = null;
            if (item.AttemptId is Guid attemptId
                && (!attemptTypes.TryGetValue(attemptId, out evaluationType)
                    || string.IsNullOrWhiteSpace(evaluationType)))
            {
                evaluationType = EvaluationTypes.Peer;
            }

            var recordedBy = item.AttemptId == null
                ? item.RecordedBy
                : AssessmentAssessorRules.VisiblePeerEvidenceName(evaluationType, item.EmployeeId, item.RecordedBy, nameAccounts);
            var verifiedBy = item.AttemptId == null
                ? item.VerifiedBy
                : AssessmentAssessorRules.VisiblePeerEvidenceName(evaluationType, item.EmployeeId, item.VerifiedBy, nameAccounts);

            return new EvidenceRowItem
            {
                Id = item.Id,
                EmployeeId = item.EmployeeId,
                EmployeeName = employeeNames.TryGetValue(item.EmployeeId, out var name) ? name : "—",
                EvidenceType = item.EvidenceType,
                EvidenceTypeLabel = EvidenceExecutionUiLabels.EvidenceType(item.EvidenceType),
                Title = item.Title,
                DescriptionPreview = EvidenceExecutionUiLabels.Preview(item.Description),
                ReferencePathOrUrl = item.ReferencePathOrUrl,
                VerificationStatus = effective,
                StatusLabel = EvidenceExecutionUiLabels.VerificationStatus(effective),
                StatusForeground = fg,
                StatusBackground = bg,
                RecordedAtText = EvidenceExecutionUiLabels.FormatDate(item.RecordedAt),
                RecordedBy = recordedBy ?? "—",
                VerifiedBy = verifiedBy ?? "—",
                CriterionCode = item.CriterionCode,
                EvaluationCycleId = item.EvaluationCycleId,
                CycleTitle = item.EvaluationCycleId is Guid cycleId && cycleTitles.TryGetValue(cycleId, out var cycleTitle)
                    ? cycleTitle
                    : EvidenceExecutionUiLabels.NoCycleLabel,
                CanLinkCriterion = canManage,
                CanVerify = canVerify && isPending && !blocked,
                CanReject = canVerify && isPending && !blocked,
                ReviewBlockedReason = blocked ? AssessmentEvidenceService.SubmitterCannotReviewMessage : string.Empty,
                SelfReviewHint = selfReview ? AssessmentEvidenceService.SelfReviewHintMessage : string.Empty
            };
        }

        private static bool IsCurrentSubmitter(string? recordedBy, string currentActor, string? currentUsername)
        {
            if (string.IsNullOrWhiteSpace(recordedBy))
                return false;
            var submitter = recordedBy.Trim();
            return string.Equals(submitter, currentActor, StringComparison.Ordinal)
                || (!string.IsNullOrWhiteSpace(currentUsername)
                    && string.Equals(submitter, currentUsername, StringComparison.Ordinal));
        }

        private static async Task<IReadOnlyList<CriterionEvidenceGroupRow>> BuildCriterionEvidenceGroupsAsync(
            PersonnelDbContext db,
            IReadOnlyList<AssessmentEvidence> evidence,
            IReadOnlyDictionary<Guid, string> cycleTitles,
            DateTime now)
        {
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

            var rows = evidence
                .GroupBy(item => item.CompetencyId)
                .OrderBy(group => group.Key.HasValue ? 0 : 1)
                .ThenBy(group => group.Key is Guid id && titles.TryGetValue(id, out var title) ? title : AssessmentEvidenceService.UnlinkedCriterionTitle)
                .Select(group => ToCriterionGroup(
                    group.Key,
                    group.Key is Guid id && titles.TryGetValue(id, out var title)
                        ? title
                        : AssessmentEvidenceService.UnlinkedCriterionTitle,
                    group.ToList(),
                    cycleTitles,
                    now))
                .ToList();

            return rows;
        }

        private static CriterionEvidenceGroupRow ToCriterionGroup(
            Guid? competencyId,
            string title,
            IReadOnlyList<AssessmentEvidence>? items,
            IReadOnlyDictionary<Guid, string> cycleTitles,
            DateTime now)
        {
            var rows = items ?? Array.Empty<AssessmentEvidence>();
            var lines = rows
                .Select(item =>
                {
                    var effective = EvidenceVerificationStatuses.EffectiveStatus(
                        item.VerificationStatus, item.ValidUntil, now);
                    var (fg, bg) = EvidenceExecutionUiLabels.VerificationStatusColors(effective);
                    return new CriterionEvidenceLine
                    {
                        EvidenceId = item.Id,
                        Title = item.Title,
                        StatusLabel = EvidenceExecutionUiLabels.VerificationStatus(effective),
                        StatusForeground = fg,
                        StatusBackground = bg,
                        CriterionCode = item.CriterionCode,
                        CycleTitle = item.EvaluationCycleId is Guid cycleId && cycleTitles.TryGetValue(cycleId, out var cycleTitle)
                            ? cycleTitle
                            : EvidenceExecutionUiLabels.NoCycleLabel
                    };
                })
                .ToList();

            var first = rows.FirstOrDefault();
            return new CriterionEvidenceGroupRow
            {
                CompetencyId = competencyId,
                CriterionTitle = title,
                CriterionCode = rows.Select(item => item.CriterionCode).FirstOrDefault(code => !string.IsNullOrWhiteSpace(code)),
                CycleTitle = first?.EvaluationCycleId is Guid groupCycle && cycleTitles.TryGetValue(groupCycle, out var groupCycleTitle)
                    ? groupCycleTitle
                    : EvidenceExecutionUiLabels.NoCycleLabel,
                Evidence = lines
            };
        }

        private static IEnumerable<PerformanceBarrierFactor> ApplyBarrierSearch(
            IReadOnlyList<PerformanceBarrierFactor> rows,
            string? searchText,
            IReadOnlyDictionary<Guid, string> employeeNames)
        {
            if (string.IsNullOrWhiteSpace(searchText))
                return rows;

            var term = searchText.Trim();
            return rows.Where(item =>
                Contains(item.Description, term)
                || Contains(item.ImpactNote, term)
                || Contains(EvidenceExecutionUiLabels.BarrierCategory(item.Category), term)
                || (employeeNames.TryGetValue(item.EmployeeId, out var empName) && Contains(empName, term)));
        }

        private static BarrierFactorRowItem ToBarrierRow(
            PerformanceBarrierFactor item,
            bool canManage,
            IReadOnlyDictionary<Guid, string> employeeNames)
        {
            var isExternal = BarrierFactorCategories.IsExternalSystemic(item.Category);
            var isResolved = item.ResolvedAt != null;
            var (sevFg, sevBg) = EvidenceExecutionUiLabels.SeverityColors(item.Severity);

            return new BarrierFactorRowItem
            {
                Id = item.Id,
                EmployeeId = item.EmployeeId,
                EmployeeName = employeeNames.TryGetValue(item.EmployeeId, out var name) ? name : "—",
                Category = item.Category,
                CategoryLabel = EvidenceExecutionUiLabels.BarrierCategory(item.Category),
                IsExternalSystemic = isExternal,
                ScopeBadgeLabel = isExternal ? "مانع بیرونی / سیستمی" : "عامل فردی",
                Severity = item.Severity,
                SeverityText = $"شدت {EvidenceExecutionUiLabels.ToPersianDigits(item.Severity)} از ۵",
                SeverityForeground = sevFg,
                SeverityBackground = sevBg,
                Description = item.Description,
                ImpactNote = string.IsNullOrWhiteSpace(item.ImpactNote)
                    ? EvidenceExecutionUiLabels.EmptyDescription
                    : item.ImpactNote.Trim(),
                RecordedAtText = EvidenceExecutionUiLabels.FormatDate(item.RecordedAt),
                IsResolved = isResolved,
                StatusLabel = isResolved ? "برطرف‌شده" : "فعال",
                StatusForeground = isResolved ? "#34D399" : "#F87171",
                StatusBackground = isResolved ? "#0D2B22" : "#2B1419",
                CanResolve = canManage && !isResolved
            };
        }

        private static string ResolveEmployeeName(
            Guid employeeId,
            Employee? entity,
            IReadOnlyDictionary<Guid, string> employeeNames)
        {
            if (employeeNames.TryGetValue(employeeId, out var cached) && !string.IsNullOrWhiteSpace(cached))
                return cached;
            if (entity != null)
                return $"{entity.FirstName} {entity.LastName}".Trim();
            return "—";
        }

        private static bool Contains(string? source, string term)
            => !string.IsNullOrWhiteSpace(source)
                && source.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
