using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// منطق صفحه توسعه شغلی: ماتریس نه‌خانه‌ای، برنامه توسعه فردی و اعتراض/کالیبراسیون.
    /// هر عملیات زمینه را از <see cref="IDbContextFactory{TContext}"/> می‌سازد و به
    /// <see cref="NineBoxTalentService"/> و <see cref="GovernanceAndIdpService"/> وصل می‌شود.
    /// </summary>
    public sealed class CareerDevelopmentWorkspaceService
    {
        public const string MissingEmployeeMessage = NineBoxTalentService.MissingEmployeeMessage;
        public const string MissingPlanMessage = "برنامه توسعه فردی یافت نشد.";
        public const string MissingAppealMessage = "درخواست اعتراض یافت نشد.";
        public const string MissingAttemptMessage = "نتیجه آزمون مورد نظر یافت نشد.";
        public const string MissingRoleMessage = "عنوان نقش هدف الزامی است.";
        public const string MissingReasonMessage = "دلیل اعتراض الزامی است.";
        public const string TalentConfidentialMessage = CareerDevelopmentUiLabels.ConfidentialTalentMessage;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public CareerDevelopmentWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite);

        public static bool CanViewTalent => PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite);

        public static string? ValidateIdpDraft(IdpFormDraft? draft)
        {
            if (draft == null || draft.EmployeeId == Guid.Empty)
                return MissingEmployeeMessage;
            if (string.IsNullOrWhiteSpace(draft.TargetRoleTitle))
                return MissingRoleMessage;
            if (!CareerTracks.IsDefined(CareerTrackOrDefault(draft.TargetCareerTrack)))
                return "مسیر شغلی هدف نامعتبر است.";
            if (!ReadinessLevels.IsDefined(ReadinessLevels.Normalize(draft.ReadinessLevel)))
                return "سطح آمادگی نامعتبر است.";
            if (!string.IsNullOrWhiteSpace(draft.Status) && !IdpStatuses.IsDefined(IdpStatuses.Normalize(draft.Status)))
                return "وضعیت برنامه توسعه فردی نامعتبر است.";
            return null;
        }

        public static string? ValidateAppealDraft(SubmitAppealRequest? request)
        {
            if (request == null || request.EmployeeId == Guid.Empty)
                return MissingEmployeeMessage;
            if (request.AttemptId == Guid.Empty)
                return MissingAttemptMessage;
            if (string.IsNullOrWhiteSpace(request.Reason))
                return MissingReasonMessage;
            return null;
        }

        public async Task<NineBoxGridSnapshot> LoadNineBoxAsync(NineBoxGridFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new NineBoxGridFilter();

            var lookups = await LoadLookupsAsync();
            if (!CanViewTalent)
            {
                return new NineBoxGridSnapshot
                {
                    CanViewTalent = false,
                    CanManage = false,
                    AccessMessage = TalentConfidentialMessage,
                    Cycles = lookups.Cycles,
                    Departments = lookups.Departments,
                    Employees = lookups.Employees
                };
            }

            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var talent = new NineBoxTalentService(_factory);
            var organization = await talent.GetOrganizationNineBoxAsync(filter.DepartmentId);
            var placements = organization.Placements.ToList();

            if (filter.EvaluationCycleId.HasValue)
            {
                var cycleEmployees = await LoadCycleEmployeeIdsAsync(filter.EvaluationCycleId.Value);
                placements = placements.Where(item => cycleEmployees.Contains(item.EmployeeId)).ToList();
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim();
                placements = placements.Where(item =>
                    Contains(item.EmployeeName, term) ||
                    Contains(item.BoxLabelFa, term) ||
                    Contains(item.InsufficientReason, term)).ToList();
            }

            var departmentTitles = lookups.Departments
                .Where(item => item.DepartmentId.HasValue)
                .ToDictionary(item => item.DepartmentId!.Value, item => item.Label);

            var cards = placements.Select(item => ToCard(item, departmentTitles)).ToList();
            var boxes = Enumerable.Range(1, 9)
                .Select(box => ToCell(box, cards.Where(item => item.BoxNumber == box).ToList()))
                .ToList();
            var insufficient = cards
                .Where(item => item.PlacementStatus == PlacementStatus.InsufficientData)
                .ToList();

            return new NineBoxGridSnapshot
            {
                CanViewTalent = true,
                CanManage = CanManage,
                GovernanceDisclaimerFa = organization.GovernanceDisclaimerFa,
                Metrics = new CareerDevelopmentMetrics
                {
                    EmployeeCount = cards.Count,
                    PlacedCount = cards.Count(item => item.PlacementStatus == PlacementStatus.Placed),
                    InsufficientDataCount = insufficient.Count,
                    HighRetentionRiskCount = cards.Count(item => (item.CriticalityView.ReplacementRiskLevel ?? 0) >= 4)
                },
                Boxes = boxes,
                InsufficientData = insufficient,
                Cycles = lookups.Cycles,
                Departments = lookups.Departments,
                Employees = lookups.Employees
            };
        }

        public async Task<TalentThreeViewSnapshot> GetThreeViewsAsync(Guid employeeId)
        {
            AccessGuard.RequireAuthenticated();
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            var talent = new NineBoxTalentService(_factory);
            var views = await talent.GetEmployeeThreeViewsAsync(employeeId);
            var placement = await talent.EvaluateNineBoxAsync(employeeId);

            return new TalentThreeViewSnapshot
            {
                EmployeeId = views.EmployeeId,
                EmployeeName = views.EmployeeName,
                PerformanceScoreLabel = CareerDevelopmentUiLabels.FormatScore(views.PerformanceView.Score),
                PerformanceBandLabel = CareerDevelopmentUiLabels.Band(views.PerformanceView.Band),
                PerformanceDetail = "چرخه‌های معتبر: " + CareerDevelopmentUiLabels.ToPersianDigits(views.PerformanceView.ValidCycleCount)
                    + " · تلاش‌ها: " + CareerDevelopmentUiLabels.ToPersianDigits(views.PerformanceView.ValidAttemptCount),
                PotentialScoreLabel = CareerDevelopmentUiLabels.FormatScore(views.PotentialView.Score),
                PotentialBandLabel = CareerDevelopmentUiLabels.Band(views.PotentialView.Band),
                PotentialDetail = "شواهد: " + CareerDevelopmentUiLabels.ToPersianDigits(views.PotentialView.EvidenceCount)
                    + " · آزمون استعداد: " + CareerDevelopmentUiLabels.ToPersianDigits(views.PotentialView.SubmittedAssessmentCount)
                    + " · شایستگی: " + CareerDevelopmentUiLabels.ToPersianDigits(views.PotentialView.CompetencyLinkedScoreCount),
                CriticalityScoreLabel = CareerDevelopmentUiLabels.FormatScore(views.CriticalityView.SummaryScore),
                CriticalityDetail = views.CriticalityView.HasEvidence
                    ? "نقش: " + CareerDevelopmentUiLabels.ToPersianDigits(views.CriticalityView.RoleCriticalityLevel ?? 0)
                        + " · کمیابی دانش: " + CareerDevelopmentUiLabels.ToPersianDigits(views.CriticalityView.KnowledgeScarcityLevel ?? 0)
                        + " · ریسک جایگزینی: " + CareerDevelopmentUiLabels.ToPersianDigits(views.CriticalityView.ReplacementRiskLevel ?? 0)
                    : CareerDevelopmentUiLabels.NoCriticality,
                RetentionRiskLabel = CareerDevelopmentUiLabels.RetentionRisk(views.CriticalityView),
                GuidanceFa = placement.DevelopmentGuidanceFa ?? placement.InsufficientReason ?? string.Empty,
                GovernanceDisclaimerFa = placement.GovernanceDisclaimerFa,
                AutomaticPromotion = placement.AutomaticPromotion,
                AutomaticTermination = placement.AutomaticTermination,
                Views = views,
                Placement = placement,
                ResultBasisLabel = placement.Basis.SummaryLabel,
                UncountedAttemptsNotice = placement.Basis.UncountedAttemptsNotice,
                SelfManagerDifferenceWarning = placement.Basis.SelfManagerDifferenceWarning
            };
        }

        public async Task<CriticalityAssessmentRecord> RecordCriticalityAsync(CriticalityAssessmentDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var talent = new NineBoxTalentService(_factory);
            return await talent.RecordCriticalityAsync(draft);
        }

        public async Task<IdpListSnapshot> LoadIdpsAsync(IdpListFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new IdpListFilter();

            var governance = new GovernanceAndIdpService(_factory);
            var status = CareerDevelopmentUiLabels.IdpStatusValue(filter.Status);
            var catalog = await governance.ListIdpsAsync(filter.EmployeeId, evaluationCycleId: filter.EvaluationCycleId);
            IEnumerable<IndividualDevelopmentPlanDto> scoped = catalog;
            if (status != null)
            {
                if (!IdpStatuses.IsDefined(status))
                    throw new InvalidOperationException("وضعیت برنامه توسعه فردی نامعتبر است.");
                scoped = scoped.Where(item => item.Status == status);
            }

            var filtered = ApplyIdpSearch(scoped.ToList(), filter.SearchText).ToList();
            var lookups = await LoadLookupsAsync();
            var canManage = CanManage;
            var readinessBasis = await LoadReadinessBasisAsync(filtered);

            return new IdpListSnapshot
            {
                CanManage = canManage,
                CatalogIsEmpty = catalog.Count == 0,
                Metrics = new CareerDevelopmentMetrics
                {
                    IdpCount = catalog.Count,
                    ActiveIdpCount = catalog.Count(item => item.Status == IdpStatuses.Active)
                },
                Plans = filtered.Select(item => ToIdpRow(item, canManage, readinessBasis)).ToList(),
                Employees = lookups.Employees,
                Cycles = lookups.Cycles,
                Statuses = IdpStatusOptions(),
                CareerTracks = CareerTrackOptions(),
                ReadinessLevels = ReadinessOptions(),
                ActionTypes = ActionTypeOptions(),
                ActionStatuses = ActionStatusOptions()
            };
        }

        /// <summary>
        /// زمینه فقط‌خواندنی پیشرفت برنامه و موانع برای یک برنامه یا کارمند انتخاب‌شده.
        /// این خواندن نمره، نه‌باکس، آمادگی یا پیشنهاد را تغییر نمی‌دهد.
        /// </summary>
        public async Task<IdpProgressBarrierContextSnapshot> LoadSelectedIdpContextAsync(
            int? planId,
            Guid? employeeId = null)
        {
            AccessGuard.RequireAuthenticated();
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentRead);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentRead);

            Guid resolvedEmployeeId;
            if (planId is int selectedPlanId && selectedPlanId > 0)
            {
                var ownerId = await db.IndividualDevelopmentPlans.AsNoTracking()
                    .Where(item => item.Id == selectedPlanId)
                    .Select(item => (Guid?)item.EmployeeId)
                    .FirstOrDefaultAsync()
                    ?? throw new InvalidOperationException(MissingPlanMessage);
                resolvedEmployeeId = ownerId;
            }
            else
            {
                resolvedEmployeeId = employeeId ?? Guid.Empty;
            }

            if (resolvedEmployeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            EmployeeReadAccess.RequireEmployeeRecord(resolvedEmployeeId);

            IndividualDevelopmentPlan? plan = null;
            if (planId is int loadedPlanId && loadedPlanId > 0)
            {
                plan = await db.IndividualDevelopmentPlans.AsNoTracking()
                    .Include(item => item.Employee)
                    .Include(item => item.EvaluationCycle)
                    .FirstOrDefaultAsync(item => item.Id == loadedPlanId && item.EmployeeId == resolvedEmployeeId)
                    ?? throw new InvalidOperationException(MissingPlanMessage);
            }

            var employeeName = plan != null
                ? FormatPlanEmployeeName(plan.Employee)
                : await db.Employees.AsNoTracking()
                    .Where(item => item.EmployeeId == resolvedEmployeeId && !item.IsDeleted)
                    .Select(item => (item.FirstName + " " + item.LastName).Trim())
                    .FirstOrDefaultAsync()
                    ?? throw new InvalidOperationException(MissingEmployeeMessage);

            IReadOnlyList<IdpProgressActionInput> actions = Array.Empty<IdpProgressActionInput>();
            if (plan != null)
            {
                actions = await db.IdpActionItems.AsNoTracking()
                    .Where(item => item.PlanId == plan.Id)
                    .OrderBy(item => item.Id)
                    .Select(item => new IdpProgressActionInput
                    {
                        Status = item.Status,
                        DueDate = item.DueDate
                    })
                    .ToListAsync();
            }

            var cycles = await db.EvaluationCycles.AsNoTracking()
                .Select(item => new IdpProgressBarrierCycleInput
                {
                    Id = item.Id,
                    Title = item.Title,
                    StartDate = item.StartDate,
                    EndDate = item.EndDate
                })
                .ToListAsync();

            var canViewBarriers = IdpProgressBarrierContext.CanViewBarriersToday;
            IReadOnlyList<IdpProgressBarrierFactorInput> barriers = Array.Empty<IdpProgressBarrierFactorInput>();
            if (canViewBarriers)
            {
                var barrierRows = await db.PerformanceBarrierFactors.AsNoTracking()
                    .Where(item => item.EmployeeId == resolvedEmployeeId)
                    .OrderBy(item => item.RecordedAt)
                    .ThenBy(item => item.Id)
                    .Select(item => new
                    {
                        item.Id,
                        item.EvaluationCycleId,
                        CycleTitle = item.EvaluationCycle != null ? item.EvaluationCycle.Title : null,
                        item.Category,
                        item.Severity,
                        item.Description,
                        item.RecordedAt,
                        item.ResolvedAt
                    })
                    .ToListAsync();

                barriers = barrierRows.Select(item => new IdpProgressBarrierFactorInput
                {
                    Id = item.Id,
                    EvaluationCycleId = item.EvaluationCycleId,
                    EvaluationCycleTitle = item.CycleTitle,
                    Category = item.Category,
                    Severity = item.Severity,
                    Description = item.Description,
                    RecordedAt = item.RecordedAt,
                    ResolvedAt = item.ResolvedAt
                }).ToList();
            }

            return IdpProgressBarrierContext.Build(new IdpProgressBarrierBuildRequest
            {
                PlanId = plan?.Id,
                EmployeeId = resolvedEmployeeId,
                EmployeeName = employeeName,
                PlanStatus = plan?.Status,
                PlanCycleId = plan?.EvaluationCycleId,
                PlanCycleTitle = plan?.EvaluationCycle?.Title,
                PlanCycleEndDate = plan?.EvaluationCycle?.EndDate,
                Actions = actions,
                Cycles = cycles,
                Barriers = barriers,
                CanViewBarriers = canViewBarriers,
                Today = DateTime.Today
            });
        }

        public async Task<IndividualDevelopmentPlanDto> CreateIdpAsync(IdpFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var error = ValidateIdpDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            var governance = new GovernanceAndIdpService(_factory);
            return await governance.CreateIdpAsync(new CreateIdpRequest
            {
                EmployeeId = draft.EmployeeId,
                EvaluationCycleId = draft.EvaluationCycleId,
                TargetRoleTitle = draft.TargetRoleTitle,
                TargetCareerTrack = CareerTrackOrDefault(draft.TargetCareerTrack),
                ReadinessLevel = ReadinessLevels.Normalize(draft.ReadinessLevel),
                Status = string.IsNullOrWhiteSpace(draft.Status) ? IdpStatuses.Draft : IdpStatuses.Normalize(draft.Status),
                NextReviewDate = draft.NextReviewDate
            });
        }

        public async Task<IndividualDevelopmentPlanDto> UpdateIdpAsync(IdpFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var error = ValidateIdpDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);
            if (draft.Id <= 0)
                throw new InvalidOperationException(MissingPlanMessage);

            var governance = new GovernanceAndIdpService(_factory);
            return await governance.UpdateIdpAsync(new UpdateIdpRequest
            {
                PlanId = draft.Id,
                EvaluationCycleId = draft.EvaluationCycleId,
                TargetRoleTitle = draft.TargetRoleTitle,
                TargetCareerTrack = CareerTrackOrDefault(draft.TargetCareerTrack),
                ReadinessLevel = ReadinessLevels.Normalize(draft.ReadinessLevel),
                Status = string.IsNullOrWhiteSpace(draft.Status) ? null : IdpStatuses.Normalize(draft.Status),
                NextReviewDate = draft.NextReviewDate
            });
        }

        public async Task<IndividualDevelopmentPlanDto> TransitionIdpStatusAsync(int planId, string nextStatus)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            if (planId <= 0)
                throw new InvalidOperationException(MissingPlanMessage);

            var status = CareerDevelopmentUiLabels.IdpStatusValue(nextStatus) ?? IdpStatuses.Normalize(nextStatus);
            if (!IdpStatuses.IsDefined(status))
                throw new InvalidOperationException("وضعیت برنامه توسعه فردی نامعتبر است.");

            var current = await FindPlanAsync(planId);
            var governance = new GovernanceAndIdpService(_factory);
            return await governance.UpdateReadinessAsync(new UpdateReadinessRequest
            {
                PlanId = planId,
                ReadinessLevel = current.ReadinessLevel,
                Status = status,
                NextReviewDate = current.NextReviewDate
            });
        }

        public async Task<IdpActionItemDto> SaveActionItemAsync(IdpActionItemInput input)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var governance = new GovernanceAndIdpService(_factory);
            return await governance.AddOrUpdateActionItemAsync(input);
        }

        public async Task<IReadOnlyList<EmployeeCompetencyGapRow>> LoadEmployeeCompetencyGapsAsync(Guid employeeId)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            var recommendations = new RecommendationsWorkspaceService(_factory);
            return await recommendations.LoadEmployeeCompetencyGapsAsync(employeeId);
        }

        public static string BuildGapActionDescription(EmployeeCompetencyGapRow gap)
        {
            ArgumentNullException.ThrowIfNull(gap);
            return "شکاف شایستگی «" + gap.CompetencyTitle + "»: نمره فعلی "
                + RecommendationUiLabels.FormatScore(gap.ActualScore)
                + "، نمره لازم " + RecommendationUiLabels.FormatScore(gap.RequiredScore)
                + "، میزان شکاف " + RecommendationUiLabels.FormatScore(gap.Gap) + ".";
        }

        public static IdpActionItemInput PrefillActionFromGap(int planId, Guid employeeId, EmployeeCompetencyGapRow gap, string? actionType = null)
        {
            ArgumentNullException.ThrowIfNull(gap);
            return new IdpActionItemInput
            {
                PlanId = planId,
                EmployeeId = employeeId,
                CompetencyId = gap.CompetencyId,
                CurrentLevel = 0,
                TargetLevel = 0,
                ActionType = string.IsNullOrWhiteSpace(actionType) ? IdpActionTypes.Training : actionType,
                Description = BuildGapActionDescription(gap),
                FromCompetencyGap = true
            };
        }

        public async Task<IdpActionFromGapResult> SaveActionItemFromGapAsync(IdpActionItemInput input)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            if (input == null)
                throw new ArgumentNullException(nameof(input));
            input.FromCompetencyGap = true;
            var governance = new GovernanceAndIdpService(_factory);
            return await governance.AddOrUpdateActionItemFromGapAsync(input);
        }

        public async Task<IdpActionItemDto> CompleteActionItemAsync(int actionItemId, string? effectivenessNote = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var governance = new GovernanceAndIdpService(_factory);
            return await governance.CompleteActionItemAsync(actionItemId, effectivenessNote);
        }

        public async Task<AppealsCalibrationSnapshot> LoadAppealsAsync(AppealListFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new AppealListFilter();

            var governance = new GovernanceAndIdpService(_factory);
            var status = CareerDevelopmentUiLabels.AppealStatusValue(filter.Status);
            var catalog = await governance.ListAppealsAsync(filter.EmployeeId);
            IEnumerable<AssessmentAppealDto> scoped = catalog;
            if (status != null)
            {
                if (!AppealStatuses.IsDefined(status))
                    throw new InvalidOperationException("وضعیت فیلتر اعتراض نامعتبر است.");
                scoped = scoped.Where(item => item.Status == status);
            }

            var appeals = scoped.ToList();
            var history = await governance.ListScoreAuditHistoryAsync();
            var filtered = ApplyAppealSearch(appeals, filter.SearchText).ToList();
            var lookups = await LoadLookupsAsync();
            var canManage = CanManage;
            var historyByAppeal = history
                .Where(item => item.AppealId.HasValue)
                .GroupBy(item => item.AppealId!.Value)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<ScoreAdjustmentAuditDto>)group.ToList());
            var reviewers = await new AssessmentEvidenceService(_factory).LoadReviewerCatalogAsync();
            var scorers = await LoadOriginalScorerIdsAsync(filtered);

            return new AppealsCalibrationSnapshot
            {
                CanManage = canManage,
                CanSubmitAppeal = true,
                CatalogIsEmpty = catalog.Count == 0,
                Metrics = new CareerDevelopmentMetrics
                {
                    OpenAppealCount = catalog.Count(item => !AppealStatuses.IsResolved(item.Status)),
                    CalibrationCount = history.Count(item => item.IsCalibrationAdjustment)
                },
                Appeals = filtered.Select(item => ToAppealRow(item, canManage, historyByAppeal, reviewers, scorers)).ToList(),
                History = history.Select(item => ToHistoryRow(item, lookups.Attempts)).ToList(),
                Employees = lookups.Employees,
                Attempts = lookups.Attempts,
                ResolutionStatuses = ResolutionStatusOptions()
            };
        }

        public async Task<AssessmentAppealDto> SubmitAppealAsync(SubmitAppealRequest request)
        {
            AccessGuard.RequireAuthenticated();
            var error = ValidateAppealDraft(request);
            if (error != null)
                throw new InvalidOperationException(error);

            var governance = new GovernanceAndIdpService(_factory);
            return await governance.SubmitAppealAsync(request);
        }

        public async Task<AssessmentAppealDto> AssignReviewerAsync(int appealId, Guid reviewerEmployeeId, string? note = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var governance = new GovernanceAndIdpService(_factory);
            return await governance.AssignReviewerAsync(appealId, reviewerEmployeeId, note: note);
        }

        public async Task<AssessmentAppealDto> ResolveAppealAsync(ResolveAppealRequest request)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var governance = new GovernanceAndIdpService(_factory);
            return await governance.ResolveAppealAsync(request);
        }

        public async Task<ScoreAdjustmentAuditDto> RecordCalibrationAsync(CalibrationAdjustmentRequest request)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var governance = new GovernanceAndIdpService(_factory);
            return await governance.RecordCalibrationAdjustmentAsync(request);
        }

        public async Task<IReadOnlyList<ScoreAdjustmentAuditDto>> LoadAppealHistoryAsync(int appealId)
        {
            AccessGuard.RequireAuthenticated();
            var governance = new GovernanceAndIdpService(_factory);
            return await governance.ListScoreAuditHistoryAsync(appealId: appealId);
        }

        private async Task<IndividualDevelopmentPlanDto> FindPlanAsync(int planId)
        {
            var governance = new GovernanceAndIdpService(_factory);
            var plans = await governance.ListIdpsAsync();
            return plans.FirstOrDefault(item => item.Id == planId)
                ?? throw new InvalidOperationException(MissingPlanMessage);
        }

        private async Task<HashSet<Guid>> LoadCycleEmployeeIdsAsync(Guid cycleId)
        {
            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            var ids = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => item.EvaluationCycleId == cycleId && item.SubmittedAt != null)
                .Select(item => item.EmployeeId)
                .Distinct()
                .ToListAsync();
            return ids.ToHashSet();
        }

        private async Task<LookupBundle> LoadLookupsAsync()
        {
            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var cycles = new List<CareerLookupOption>
            {
                new() { Label = CareerDevelopmentUiLabels.AllFilter }
            };
            var cycleRows = await db.EvaluationCycles.AsNoTracking()
                .OrderByDescending(item => item.StartDate)
                .ThenBy(item => item.Title)
                .Select(item => new { item.Id, item.Title, item.Code, item.EndDate })
                .ToListAsync();
            var cycleEndDates = cycleRows.ToDictionary(item => item.Id, item => item.EndDate);
            cycles.AddRange(cycleRows.Select(item => new CareerLookupOption
            {
                Id = item.Id,
                Label = item.Title + " · " + item.Code
            }));

            var departments = new List<CareerLookupOption>
            {
                new() { Label = CareerDevelopmentUiLabels.AllFilter }
            };
            var departmentRows = await db.Departments.AsNoTracking()
                .Where(item => item.IsActive)
                .OrderBy(item => item.Title)
                .Select(item => new { item.DepartmentId, item.Title })
                .ToListAsync();
            departments.AddRange(departmentRows.Select(item => new CareerLookupOption
            {
                DepartmentId = item.DepartmentId,
                Label = item.Title
            }));

            var employeeQuery = db.Employees.AsNoTracking().Where(item => !item.IsDeleted);
            if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfId = AuthSession.Current?.EmployeeId;
                employeeQuery = selfId.HasValue
                    ? employeeQuery.Where(item => item.EmployeeId == selfId.Value)
                    : employeeQuery.Where(item => false);
            }

            var employees = await employeeQuery
                .OrderBy(item => item.LastName)
                .ThenBy(item => item.FirstName)
                .Select(item => new CareerEmployeeOption
                {
                    EmployeeId = item.EmployeeId,
                    Name = (item.FirstName + " " + item.LastName).Trim()
                })
                .ToListAsync();

            var attemptQuery = db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => item.SubmittedAt != null);
            if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfId = AuthSession.Current?.EmployeeId;
                attemptQuery = selfId.HasValue
                    ? attemptQuery.Where(item => item.EmployeeId == selfId.Value)
                    : attemptQuery.Where(item => false);
            }

            var attempts = await attemptQuery
                .OrderByDescending(item => item.SubmittedAt)
                .Select(item => new
                {
                    item.AttemptId,
                    item.EmployeeId,
                    item.EvaluationCycleId,
                    Title = item.AssessmentTitleSnapshot ?? item.Assessment.Title,
                    item.TotalScore,
                    FirstName = item.Employee.FirstName,
                    LastName = item.Employee.LastName
                })
                .ToListAsync();

            return new LookupBundle(
                cycles,
                departments,
                employees,
                attempts.Select(item =>
                {
                    DateTime? cycleEndDate = null;
                    if (item.EvaluationCycleId is Guid cycleId && cycleEndDates.TryGetValue(cycleId, out var endDate))
                        cycleEndDate = endDate;
                    return new CareerAttemptOption
                    {
                        AttemptId = item.AttemptId,
                        EmployeeId = item.EmployeeId,
                        Label = (item.FirstName + " " + item.LastName).Trim()
                            + " · " + item.Title
                            + " · " + CareerDevelopmentUiLabels.FormatScore(item.TotalScore),
                        AppealLastAllowedDay = AppealWindow.LastAllowedDay(cycleEndDate),
                        AppealWindowPassed = AppealWindow.HasPassed(cycleEndDate),
                        AppealWindowLabel = AppealWindow.FormLabel(cycleEndDate)
                    };
                }).ToList());
        }

        private static NineBoxEmployeeCard ToCard(
            NineBoxPlacement placement,
            IReadOnlyDictionary<short, string> departmentTitles)
        {
            var retention = CareerDevelopmentUiLabels.RetentionTone(placement.CriticalityView);
            var boxTone = CareerDevelopmentUiLabels.BoxTone(placement.BoxNumber);
            var departmentLabel = placement.DepartmentId.HasValue &&
                departmentTitles.TryGetValue(placement.DepartmentId.Value, out var title)
                ? title
                : CareerDevelopmentUiLabels.Unassigned;

            return new NineBoxEmployeeCard
            {
                EmployeeId = placement.EmployeeId,
                EmployeeName = placement.EmployeeName,
                DepartmentId = placement.DepartmentId,
                DepartmentLabel = departmentLabel,
                PlacementStatus = placement.PlacementStatus,
                BoxNumber = placement.BoxNumber,
                BoxLabelFa = placement.PlacementStatus == PlacementStatus.InsufficientData
                    ? CareerDevelopmentUiLabels.InsufficientData
                    : placement.BoxLabelFa ?? CareerDevelopmentUiLabels.Unassigned,
                InsufficientReason = placement.InsufficientReason,
                PerformanceLabel = CareerDevelopmentUiLabels.FormatScore(placement.PerformanceScore)
                    + " · " + CareerDevelopmentUiLabels.Band(placement.PerformanceBand),
                PotentialLabel = CareerDevelopmentUiLabels.FormatScore(placement.PotentialScore)
                    + " · " + CareerDevelopmentUiLabels.Band(placement.PotentialBand),
                CriticalityLabel = placement.CriticalityView.HasEvidence
                    ? CareerDevelopmentUiLabels.FormatScore(placement.CriticalityView.SummaryScore)
                    : CareerDevelopmentUiLabels.NoCriticality,
                RetentionRiskLabel = CareerDevelopmentUiLabels.RetentionRisk(placement.CriticalityView),
                RetentionForeground = retention.Foreground,
                RetentionBackground = retention.Background,
                RetentionBorder = retention.Border,
                BoxForeground = boxTone.Foreground,
                BoxBackground = boxTone.Background,
                BoxBorder = boxTone.Border,
                GuidanceFa = placement.DevelopmentGuidanceFa ?? placement.InsufficientReason ?? string.Empty,
                AutomaticPromotion = placement.AutomaticPromotion,
                AutomaticTermination = placement.AutomaticTermination,
                PerformanceView = placement.PerformanceView,
                PotentialView = placement.PotentialView,
                CriticalityView = placement.CriticalityView,
                BasisLabel = placement.Basis.CardSummaryLabel,
                UncountedAttemptsNotice = placement.Basis.UncountedAttemptsNotice,
                SelfManagerDifferenceWarning = placement.Basis.SelfManagerDifferenceWarning,
                Basis = placement.Basis
            };
        }

        private static NineBoxCellSnapshot ToCell(int boxNumber, IReadOnlyList<NineBoxEmployeeCard> employees)
        {
            var labels = NineBoxCatalog.Describe(boxNumber);
            var tone = CareerDevelopmentUiLabels.BoxTone(boxNumber);
            return new NineBoxCellSnapshot
            {
                BoxNumber = boxNumber,
                LabelFa = labels.Fa,
                GuidanceFa = labels.GuidanceFa,
                Count = employees.Count,
                BoxForeground = tone.Foreground,
                BoxBackground = "#111827",
                BoxBorder = tone.Border,
                Employees = employees
            };
        }

        private async Task<IReadOnlyDictionary<int, TalentResultBasisSnapshot>> LoadReadinessBasisAsync(
            IReadOnlyList<IndividualDevelopmentPlanDto> plans)
        {
            AccessGuard.RequireAuthenticated();
            if (plans.Count == 0)
                return new Dictionary<int, TalentResultBasisSnapshot>();

            var employeeIds = plans.Select(item => item.EmployeeId).Distinct().ToArray();
            if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfId = AuthSession.Current?.EmployeeId;
                if (!selfId.HasValue || employeeIds.Any(id => id != selfId.Value))
                    throw new UnauthorizedAccessException(EmployeeReadAccess.SelfScopeDeniedMessage);
            }

            if (!PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite))
            {
                return plans.ToDictionary(
                    item => item.Id,
                    item => TalentResultBasis.BuildRestrictedReadinessBasis(
                        item.EvaluationCycleId,
                        item.EvaluationCycleTitle,
                        item.ReadinessLevel));
            }

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var now = DateTime.UtcNow;
            var attempts = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => employeeIds.Contains(item.EmployeeId)
                    && item.Assessment.Code == TalentResultBasis.PromotionSuccessionCode
                    && item.SubmittedAt != null
                    && item.TotalScore != null
                    && (item.ValidUntil == null || item.ValidUntil >= now))
                .Select(item => new TalentBasisAttempt
                {
                    AttemptId = item.AttemptId,
                    EmployeeId = item.EmployeeId,
                    AssessmentId = item.AssessmentId,
                    EvaluationCycleId = item.EvaluationCycleId,
                    SubmittedAt = item.SubmittedAt!.Value,
                    TotalScore = item.TotalScore!.Value,
                    Axis = item.Assessment.EvaluationAxis,
                    EvaluationType = item.EvaluationType,
                    EvaluatorEmployeeId = item.EvaluatorEmployeeId,
                    NormalizeTo100 = item.Assessment.NormalizeTo100,
                    AssessmentCode = item.Assessment.Code
                })
                .ToListAsync();

            var cycleIds = attempts
                .Where(item => item.EvaluationCycleId.HasValue)
                .Select(item => item.EvaluationCycleId!.Value)
                .Concat(plans.Where(item => item.EvaluationCycleId.HasValue).Select(item => item.EvaluationCycleId!.Value))
                .Distinct()
                .ToArray();
            var cycleTitles = cycleIds.Length == 0
                ? new Dictionary<Guid, string>()
                : await db.EvaluationCycles.AsNoTracking()
                    .Where(item => cycleIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, item => item.Title);

            var attemptsByEmployee = attempts
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<TalentBasisAttempt>)group.ToList());

            return plans.ToDictionary(
                item => item.Id,
                item => TalentResultBasis.BuildReadinessBasis(
                    item.EmployeeId,
                    item.EvaluationCycleId,
                    item.EvaluationCycleTitle,
                    item.ReadinessLevel,
                    attemptsByEmployee.TryGetValue(item.EmployeeId, out var employeeAttempts)
                        ? employeeAttempts
                        : Array.Empty<TalentBasisAttempt>(),
                    cycleTitles));
        }

        private static IdpListRow ToIdpRow(
            IndividualDevelopmentPlanDto item,
            bool canManage,
            IReadOnlyDictionary<int, TalentResultBasisSnapshot> readinessBasis)
        {
            var tone = CareerDevelopmentUiLabels.IdpStatusTone(item.Status);
            readinessBasis.TryGetValue(item.Id, out var basis);
            basis ??= new TalentResultBasisSnapshot();
            return new IdpListRow
            {
                Id = item.Id,
                EmployeeId = item.EmployeeId,
                EmployeeName = item.EmployeeName,
                EvaluationCycleId = item.EvaluationCycleId,
                CycleLabel = string.IsNullOrWhiteSpace(item.EvaluationCycleTitle)
                    ? CareerDevelopmentUiLabels.Unassigned
                    : item.EvaluationCycleTitle,
                TargetRoleTitle = item.TargetRoleTitle,
                TargetCareerTrack = item.TargetCareerTrack,
                CareerTrackLabel = CareerDevelopmentUiLabels.CareerTrack(item.TargetCareerTrack),
                ReadinessLevel = item.ReadinessLevel,
                ReadinessLabel = CareerDevelopmentUiLabels.Readiness(item.ReadinessLevel),
                Status = item.Status,
                StatusLabel = CareerDevelopmentUiLabels.IdpStatus(item.Status),
                StatusForeground = tone.Foreground,
                StatusBackground = tone.Background,
                StatusBorder = tone.Border,
                NextReviewDate = item.NextReviewDate,
                NextReviewLabel = CareerDevelopmentUiLabels.FormatDate(item.NextReviewDate),
                ActionItemCount = item.ActionItems.Count,
                ActionSummary = CareerDevelopmentUiLabels.ToPersianDigits(item.ActionItems.Count) + " اقدام توسعه‌ای",
                CanManage = canManage,
                ActionItems = item.ActionItems,
                ReadinessBasisLabel = basis.SummaryLabel,
                UncountedAttemptsNotice = basis.UncountedAttemptsNotice,
                SelfManagerDifferenceWarning = basis.SelfManagerDifferenceWarning,
                ReadinessBasis = basis
            };
        }

        private async Task<IReadOnlyDictionary<Guid, Guid?>> LoadOriginalScorerIdsAsync(
            IReadOnlyList<AssessmentAppealDto> appeals)
        {
            if (appeals.Count == 0)
                return new Dictionary<Guid, Guid?>();

            var attemptIds = appeals.Select(item => item.AttemptId).Distinct().ToArray();
            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            var attempts = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => attemptIds.Contains(item.AttemptId))
                .ToListAsync();
            return attempts.ToDictionary(
                item => item.AttemptId,
                item => GovernanceAndIdpService.ResolveOriginalScorerEmployeeIdForReview(item));
        }

        private static AppealListRow ToAppealRow(
            AssessmentAppealDto item,
            bool canManage,
            IReadOnlyDictionary<int, IReadOnlyList<ScoreAdjustmentAuditDto>> historyByAppeal,
            EvidenceReviewerCatalog reviewers,
            IReadOnlyDictionary<Guid, Guid?> scorers)
        {
            var tone = CareerDevelopmentUiLabels.AppealStatusTone(item.Status);
            var resolved = AppealStatuses.IsResolved(item.Status);
            historyByAppeal.TryGetValue(item.Id, out var history);
            var currentEmployeeId = AuthSession.Current?.EmployeeId;
            scorers.TryGetValue(item.AttemptId, out var originalScorerId);
            var isAppellant = currentEmployeeId == item.EmployeeId;
            var isScorer = currentEmployeeId.HasValue
                && originalScorerId.HasValue
                && currentEmployeeId.Value == originalScorerId.Value;
            var conflict = isAppellant || isScorer;
            var another = reviewers.HasAnotherAppealReviewer(item.EmployeeId, originalScorerId);
            var blocked = canManage && !resolved && conflict && another;
            var sole = canManage && !resolved && conflict && !another;
            var blockedReason = string.Empty;
            if (blocked)
            {
                blockedReason = isScorer && isAppellant
                    ? GovernanceAndIdpService.ScorerAndAppellantCannotReviewAppealMessage
                    : isScorer
                        ? GovernanceAndIdpService.OriginalScorerCannotReviewAppealMessage
                        : GovernanceAndIdpService.AppellantCannotReviewAppealMessage;
            }

            return new AppealListRow
            {
                Id = item.Id,
                EmployeeId = item.EmployeeId,
                EmployeeName = item.EmployeeName,
                AttemptId = item.AttemptId,
                ScoreLabel = CareerDevelopmentUiLabels.FormatScore(item.AttemptTotalScore),
                Reason = item.Reason,
                ReasonPreview = CareerDevelopmentUiLabels.Preview(item.Reason),
                EvidenceSummary = item.EvidenceSummary,
                Status = item.Status,
                StatusLabel = CareerDevelopmentUiLabels.AppealStatus(item.Status),
                StatusForeground = tone.Foreground,
                StatusBackground = tone.Background,
                StatusBorder = tone.Border,
                SubmittedLabel = CareerDevelopmentUiLabels.FormatDate(item.SubmittedAt),
                ReviewerEmployeeId = item.ReviewerEmployeeId,
                ReviewerLabel = string.IsNullOrWhiteSpace(item.ReviewerEmployeeName)
                    ? CareerDevelopmentUiLabels.Unassigned
                    : item.ReviewerEmployeeName,
                ScorerStatusLabel = item.ScorerStatusLabel,
                AssessorIdentityConfidential = item.AssessorIdentityConfidential,
                AssessorIdentityLabel = item.AssessorIdentityLabel,
                ReviewNotes = item.ReviewNotes,
                ResolutionDecision = item.ResolutionDecision,
                ResolvedLabel = CareerDevelopmentUiLabels.FormatDate(item.ResolvedAt),
                CanManage = canManage,
                CanAssignReviewer = canManage && !resolved && !blocked,
                CanResolve = canManage && !resolved && !blocked,
                ReviewBlockedReason = blockedReason,
                SelfReviewHint = sole ? GovernanceAndIdpService.AppealSelfReviewHintMessage : string.Empty,
                History = history ?? Array.Empty<ScoreAdjustmentAuditDto>()
            };
        }

        private static CalibrationHistoryRow ToHistoryRow(
            ScoreAdjustmentAuditDto item,
            IReadOnlyList<CareerAttemptOption> attempts)
        {
            var attempt = attempts.FirstOrDefault(option => option.AttemptId == item.AttemptId);
            return new CalibrationHistoryRow
            {
                Id = item.Id,
                AttemptId = item.AttemptId,
                AttemptLabel = attempt?.Label ?? item.AttemptId.ToString("N")[..8],
                ScoreChangeLabel = CareerDevelopmentUiLabels.FormatScore(item.OldScore)
                    + " → " + CareerDevelopmentUiLabels.FormatScore(item.NewScore),
                Reason = item.Reason,
                ChangedBy = item.ChangedBy,
                ApprovedBy = string.IsNullOrWhiteSpace(item.ApprovedBy)
                    ? CareerDevelopmentUiLabels.Unassigned
                    : item.ApprovedBy,
                ChangedAtLabel = CareerDevelopmentUiLabels.FormatDate(item.ChangedAt),
                IsCalibrationAdjustment = item.IsCalibrationAdjustment,
                KindLabel = item.IsCalibrationAdjustment ? "کالیبراسیون" : "تعدیل اعتراض"
            };
        }

        private static IEnumerable<IndividualDevelopmentPlanDto> ApplyIdpSearch(
            IReadOnlyList<IndividualDevelopmentPlanDto> rows,
            string? searchText)
        {
            if (string.IsNullOrWhiteSpace(searchText))
                return rows;
            var term = searchText.Trim();
            return rows.Where(item =>
                Contains(item.EmployeeName, term) ||
                Contains(item.TargetRoleTitle, term) ||
                Contains(item.EvaluationCycleTitle, term) ||
                Contains(CareerDevelopmentUiLabels.IdpStatus(item.Status), term) ||
                Contains(CareerDevelopmentUiLabels.CareerTrack(item.TargetCareerTrack), term) ||
                Contains(CareerDevelopmentUiLabels.Readiness(item.ReadinessLevel), term));
        }

        private static IEnumerable<AssessmentAppealDto> ApplyAppealSearch(
            IReadOnlyList<AssessmentAppealDto> rows,
            string? searchText)
        {
            if (string.IsNullOrWhiteSpace(searchText))
                return rows;
            var term = searchText.Trim();
            return rows.Where(item =>
                Contains(item.EmployeeName, term) ||
                Contains(item.Reason, term) ||
                Contains(item.EvidenceSummary, term) ||
                Contains(item.ReviewerEmployeeName, term) ||
                Contains(CareerDevelopmentUiLabels.AppealStatus(item.Status), term));
        }

        private static IReadOnlyList<CareerValueOption> IdpStatusOptions()
            =>
            [
                new() { Value = IdpStatuses.Draft, Label = CareerDevelopmentUiLabels.IdpStatus(IdpStatuses.Draft) },
                new() { Value = IdpStatuses.Active, Label = CareerDevelopmentUiLabels.IdpStatus(IdpStatuses.Active) },
                new() { Value = IdpStatuses.Completed, Label = CareerDevelopmentUiLabels.IdpStatus(IdpStatuses.Completed) },
                new() { Value = IdpStatuses.Reviewed, Label = CareerDevelopmentUiLabels.IdpStatus(IdpStatuses.Reviewed) }
            ];

        private static IReadOnlyList<CareerValueOption> CareerTrackOptions()
            =>
            [
                new() { Value = CareerTracks.Specialist, Label = CareerDevelopmentUiLabels.CareerTrack(CareerTracks.Specialist) },
                new() { Value = CareerTracks.Management, Label = CareerDevelopmentUiLabels.CareerTrack(CareerTracks.Management) },
                new() { Value = CareerTracks.Project, Label = CareerDevelopmentUiLabels.CareerTrack(CareerTracks.Project) }
            ];

        private static IReadOnlyList<CareerValueOption> ReadinessOptions()
            =>
            [
                new() { Value = ReadinessLevels.NotYetAssessed, Label = CareerDevelopmentUiLabels.Readiness(ReadinessLevels.NotYetAssessed) },
                new() { Value = ReadinessLevels.Developing, Label = CareerDevelopmentUiLabels.Readiness(ReadinessLevels.Developing) },
                new() { Value = ReadinessLevels.ReadySoon, Label = CareerDevelopmentUiLabels.Readiness(ReadinessLevels.ReadySoon) },
                new() { Value = ReadinessLevels.ReadyNow, Label = CareerDevelopmentUiLabels.Readiness(ReadinessLevels.ReadyNow) }
            ];

        private static IReadOnlyList<CareerValueOption> ActionTypeOptions()
            => IdpActionTypes.All.Select(item => new CareerValueOption
            {
                Value = item,
                Label = CareerDevelopmentUiLabels.ActionType(item)
            }).ToList();

        private static IReadOnlyList<CareerValueOption> ActionStatusOptions()
            => IdpActionStatuses.All.Select(item => new CareerValueOption
            {
                Value = item,
                Label = CareerDevelopmentUiLabels.ActionStatus(item)
            }).ToList();

        private static IReadOnlyList<CareerValueOption> ResolutionStatusOptions()
            =>
            [
                new() { Value = AppealStatuses.Upheld, Label = CareerDevelopmentUiLabels.AppealStatus(AppealStatuses.Upheld) },
                new() { Value = AppealStatuses.Adjusted, Label = CareerDevelopmentUiLabels.AppealStatus(AppealStatuses.Adjusted) },
                new() { Value = AppealStatuses.Rejected, Label = CareerDevelopmentUiLabels.AppealStatus(AppealStatuses.Rejected) }
            ];

        private static string CareerTrackOrDefault(string? track)
        {
            if (string.IsNullOrWhiteSpace(track))
                return CareerTracks.Specialist;
            return track.Trim();
        }

        private static string FormatPlanEmployeeName(Employee? employee)
        {
            if (employee == null)
                return string.Empty;
            return (employee.FirstName + " " + employee.LastName).Trim();
        }

        private static bool Contains(string? value, string term)
            => !string.IsNullOrWhiteSpace(value) &&
               value.Contains(term, StringComparison.OrdinalIgnoreCase);

        private sealed record LookupBundle(
            IReadOnlyList<CareerLookupOption> Cycles,
            IReadOnlyList<CareerLookupOption> Departments,
            IReadOnlyList<CareerEmployeeOption> Employees,
            IReadOnlyList<CareerAttemptOption> Attempts);
    }
}
