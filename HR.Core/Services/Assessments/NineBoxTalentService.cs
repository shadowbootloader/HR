using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Confidential talent views: Performance, Potential, and Criticality stay independent.
    /// Nine-box placement uses Performance × Potential only and never auto-promotes or auto-terminates.
    /// Every public method requires people-management authorization.
    /// </summary>
    public sealed class NineBoxTalentService
    {
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string InvalidLevelMessage = "سطح‌های بحرانیت باید بین ۱ تا ۵ باشند.";
        public const string InvalidOptionsMessage = "گزینه‌های شبکه نه‌خانه‌ای نامعتبر است.";
        public const string InsufficientPerformanceReason = "برای محور عملکرد حداقل دو چرخه معتبر لازم است.";
        public const string InsufficientPotentialReason = "شواهد معتبر برای محور استعداد وجود ندارد.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public NineBoxTalentService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static decimal ComputeSummaryScore(int roleCriticalityLevel, int knowledgeScarcityLevel, int replacementRiskLevel)
        {
            RequireLevel(roleCriticalityLevel);
            RequireLevel(knowledgeScarcityLevel);
            RequireLevel(replacementRiskLevel);
            var total = roleCriticalityLevel + knowledgeScarcityLevel + replacementRiskLevel;
            return Math.Round(total / 15m * 100m, 2, MidpointRounding.AwayFromZero);
        }

        public async Task<CriticalityAssessmentRecord> RecordCriticalityAsync(CriticalityAssessmentDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.EmployeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            RequireLevel(draft.RoleCriticalityLevel);
            RequireLevel(draft.KnowledgeScarcityLevel);
            RequireLevel(draft.ReplacementRiskLevel);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);

            await RequireLiveEmployeeAsync(db, draft.EmployeeId);

            var entity = new EmployeeCriticalityAssessment
            {
                Id = Guid.NewGuid(),
                EmployeeId = draft.EmployeeId,
                RoleCriticalityLevel = draft.RoleCriticalityLevel,
                KnowledgeScarcityLevel = draft.KnowledgeScarcityLevel,
                ReplacementRiskLevel = draft.ReplacementRiskLevel,
                SummaryScore = ComputeSummaryScore(
                    draft.RoleCriticalityLevel,
                    draft.KnowledgeScarcityLevel,
                    draft.ReplacementRiskLevel),
                Notes = string.IsNullOrWhiteSpace(draft.Notes) ? null : draft.Notes.Trim(),
                AssessedAt = DateTime.UtcNow,
                AssessedBy = AuthSession.ActorName,
                ValidUntil = draft.ValidUntil
            };

            db.EmployeeCriticalityAssessments.Add(entity);
            await db.SaveChangesAsync();
            return ToRecord(entity);
        }

        public async Task<CriticalityAssessmentRecord?> GetLatestCriticalityAsync(Guid employeeId)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);

            await RequireLiveEmployeeAsync(db, employeeId);

            var latest = await db.EmployeeCriticalityAssessments.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId)
                .OrderByDescending(item => item.AssessedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync();

            return latest == null ? null : ToRecord(latest);
        }

        public async Task<EmployeeThreeViewsResult> GetEmployeeThreeViewsAsync(Guid employeeId)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);

            var employee = await RequireLiveEmployeeAsync(db, employeeId);
            var snapshot = await LoadTalentSnapshotAsync(db, new[] { employeeId });
            return BuildThreeViews(employee, snapshot, NineBoxOptionsDefaults.Value);
        }

        public async Task<NineBoxPlacement> EvaluateNineBoxAsync(Guid employeeId, NineBoxOptions? options = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            var resolved = NormalizeOptions(options);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);

            var employee = await RequireLiveEmployeeAsync(db, employeeId);
            var snapshot = await LoadTalentSnapshotAsync(db, new[] { employeeId });
            return BuildPlacement(employee, snapshot, resolved);
        }

        public async Task<OrganizationNineBoxResult> GetOrganizationNineBoxAsync(
            short? departmentId = null,
            NineBoxOptions? options = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);
            var resolved = NormalizeOptions(options);

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CareerDevelopmentWrite);

            var employees = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted)
                .Select(item => new EmployeeSnapshot(
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.Supplement != null ? item.Supplement.DepartmentId : null))
                .ToListAsync();

            if (departmentId.HasValue)
                employees = employees.Where(item => item.DepartmentId == departmentId.Value).ToList();

            var snapshot = await LoadTalentSnapshotAsync(db, employees.Select(item => item.EmployeeId).ToArray());
            var placements = employees
                .OrderBy(item => item.LastName, StringComparer.Ordinal)
                .ThenBy(item => item.FirstName, StringComparer.Ordinal)
                .ThenBy(item => item.EmployeeId)
                .Select(item => BuildPlacement(item, snapshot, resolved))
                .ToList();

            var boxCounts = Enumerable.Range(1, 9).ToDictionary(box => box, _ => 0);
            foreach (var placement in placements)
            {
                if (placement.BoxNumber is int box)
                    boxCounts[box]++;
            }

            return new OrganizationNineBoxResult
            {
                DepartmentId = departmentId,
                EmployeeCount = placements.Count,
                PlacedCount = placements.Count(item => item.PlacementStatus == PlacementStatus.Placed),
                InsufficientDataCount = placements.Count(item => item.PlacementStatus == PlacementStatus.InsufficientData),
                BoxCounts = boxCounts,
                Placements = placements
            };
        }

        private static NineBoxOptions NormalizeOptions(NineBoxOptions? options)
        {
            var resolved = options ?? NineBoxOptionsDefaults.Value;
            if (resolved.MinValidCycles < 1)
                throw new InvalidOperationException(InvalidOptionsMessage);
            if (resolved.LowExclusiveUpperBound <= 0 || resolved.HighInclusiveLowerBound > 100)
                throw new InvalidOperationException(InvalidOptionsMessage);
            if (resolved.LowExclusiveUpperBound >= resolved.HighInclusiveLowerBound)
                throw new InvalidOperationException(InvalidOptionsMessage);
            return resolved;
        }

        private static async Task<EmployeeSnapshot> RequireLiveEmployeeAsync(PersonnelDbContext db, Guid employeeId)
        {
            var employee = await db.Employees.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && !item.IsDeleted)
                .Select(item => new EmployeeSnapshot(
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.Supplement != null ? item.Supplement.DepartmentId : null))
                .FirstOrDefaultAsync();

            return employee ?? throw new InvalidOperationException(MissingEmployeeMessage);
        }

        private static async Task<TalentSnapshot> LoadTalentSnapshotAsync(
            PersonnelDbContext db,
            IReadOnlyCollection<Guid> employeeIds)
        {
            if (employeeIds.Count == 0)
                return TalentSnapshot.Empty;

            var now = DateTime.UtcNow;
            var attempts = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => employeeIds.Contains(item.EmployeeId)
                    && item.SubmittedAt != null
                    && item.TotalScore != null
                    && (item.ValidUntil == null || item.ValidUntil >= now))
                .Select(item => new AttemptRow(
                    item.AttemptId,
                    item.EmployeeId,
                    item.AssessmentId,
                    item.EvaluationCycleId,
                    item.SubmittedAt!.Value,
                    item.TotalScore!.Value,
                    item.Assessment.EvaluationAxis,
                    item.EvaluationType,
                    item.EvaluatorEmployeeId,
                    item.Assessment.NormalizeTo100,
                    item.Assessment.Code))
                .ToListAsync();

            var attemptIds = attempts.Select(item => item.AttemptId).ToArray();
            var dimensionScores = attemptIds.Length == 0
                ? new List<DimensionRow>()
                : await db.AttemptDimensionScores.AsNoTracking()
                    .Where(item => attemptIds.Contains(item.AttemptId) && item.CompetencyId != null)
                    .Select(item => new DimensionRow(
                        item.AttemptId,
                        item.CompetencyId!.Value,
                        item.NormalizedScore,
                        item.DimensionKey))
                    .ToListAsync();

            var storedAnswers = await StoredDimensionAnswerRule.LoadAsync(db, attemptIds);
            var answerIndex = StoredDimensionAnswerRule.Index(storedAnswers);
            dimensionScores = dimensionScores
                .Where(item => !StoredDimensionAnswerRule.LeaveOutDimension(
                    item.AttemptId,
                    item.DimensionKey,
                    answerIndex.AttemptsWithAnswers,
                    answerIndex.AnsweredDimensions))
                .ToList();

            var criticality = await db.EmployeeCriticalityAssessments.AsNoTracking()
                .Where(item => employeeIds.Contains(item.EmployeeId))
                .ToListAsync();

            var cycleIds = attempts
                .Where(item => item.EvaluationCycleId.HasValue)
                .Select(item => item.EvaluationCycleId!.Value)
                .Distinct()
                .ToArray();
            var cycleTitles = cycleIds.Length == 0
                ? new Dictionary<Guid, string>()
                : await db.EvaluationCycles.AsNoTracking()
                    .Where(item => cycleIds.Contains(item.Id))
                    .ToDictionaryAsync(item => item.Id, item => item.Title);

            var publishedRows = await db.EvaluationAggregates.AsNoTracking()
                .Where(item => employeeIds.Contains(item.EmployeeId)
                    && item.Status == EvaluationAggregateStatuses.Published
                    && item.Score != null)
                .Select(item => new PublishedAggregateRow(
                    item.Id,
                    item.EmployeeId,
                    item.EvaluationCycleId,
                    item.PolicyVersionId,
                    item.Score!.Value,
                    item.ComputedAt))
                .ToListAsync();
            var publishedByEmployeeCycle = publishedRows
                .GroupBy(item => (item.EmployeeId, item.EvaluationCycleId))
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .OrderByDescending(item => item.ComputedAt)
                        .ThenByDescending(item => item.Id)
                        .First());

            var attemptsByEmployee = attempts
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<AttemptRow>)group.ToList());
            var competencyAttemptIds = dimensionScores.Select(item => item.AttemptId).ToHashSet();

            return new TalentSnapshot(
                attempts,
                dimensionScores,
                criticality,
                cycleTitles,
                attemptsByEmployee,
                competencyAttemptIds,
                publishedByEmployeeCycle);
        }

        private static EmployeeThreeViewsResult BuildThreeViews(
            EmployeeSnapshot employee,
            TalentSnapshot snapshot,
            NineBoxOptions options,
            TalentResultBasisSnapshot? basis = null)
        {
            var performance = BuildPerformanceView(employee.EmployeeId, snapshot, options);
            var potential = BuildPotentialView(employee.EmployeeId, snapshot, options);
            return new EmployeeThreeViewsResult
            {
                EmployeeId = employee.EmployeeId,
                EmployeeName = FormatName(employee),
                PerformanceView = performance,
                PotentialView = potential,
                CriticalityView = BuildCriticalityView(employee.EmployeeId, snapshot),
                Basis = basis ?? BuildBasis(employee.EmployeeId, snapshot, options, performance, potential)
            };
        }

        private static NineBoxPlacement BuildPlacement(
            EmployeeSnapshot employee,
            TalentSnapshot snapshot,
            NineBoxOptions options)
        {
            var views = BuildThreeViews(employee, snapshot, options);
            var performanceReady = views.PerformanceView.ValidCycleCount >= options.MinValidCycles
                && views.PerformanceView.Score.HasValue;
            var potentialReady = views.PotentialView.Score.HasValue && views.PotentialView.EvidenceCount > 0;
            var basis = views.Basis;

            if (!performanceReady || !potentialReady)
            {
                var reasons = new List<string>();
                if (!performanceReady)
                    reasons.Add(InsufficientPerformanceReason);
                if (!potentialReady)
                    reasons.Add(InsufficientPotentialReason);

                return new NineBoxPlacement
                {
                    EmployeeId = employee.EmployeeId,
                    EmployeeName = FormatName(employee),
                    DepartmentId = employee.DepartmentId,
                    PlacementStatus = PlacementStatus.InsufficientData,
                    InsufficientReason = string.Join(" ", reasons),
                    PerformanceScore = views.PerformanceView.Score,
                    PotentialScore = views.PotentialView.Score,
                    PerformanceBand = views.PerformanceView.Band,
                    PotentialBand = views.PotentialView.Band,
                    AutomaticPromotion = false,
                    AutomaticTermination = false,
                    PerformanceView = views.PerformanceView,
                    PotentialView = views.PotentialView,
                    CriticalityView = views.CriticalityView,
                    Basis = basis
                };
            }

            var performanceBand = views.PerformanceView.Band!.Value;
            var potentialBand = views.PotentialView.Band!.Value;
            var box = NineBoxCatalog.MapBox(performanceBand, potentialBand);
            var labels = NineBoxCatalog.Describe(box);

            return new NineBoxPlacement
            {
                EmployeeId = employee.EmployeeId,
                EmployeeName = FormatName(employee),
                DepartmentId = employee.DepartmentId,
                PlacementStatus = PlacementStatus.Placed,
                PerformanceScore = views.PerformanceView.Score,
                PotentialScore = views.PotentialView.Score,
                PerformanceBand = performanceBand,
                PotentialBand = potentialBand,
                BoxNumber = box,
                BoxLabelEn = labels.En,
                BoxLabelFa = labels.Fa,
                DevelopmentGuidanceEn = labels.GuidanceEn,
                DevelopmentGuidanceFa = labels.GuidanceFa,
                AutomaticPromotion = false,
                AutomaticTermination = false,
                PerformanceView = views.PerformanceView,
                PotentialView = views.PotentialView,
                CriticalityView = views.CriticalityView,
                Basis = basis
            };
        }

        private static TalentResultBasisSnapshot BuildBasis(
            Guid employeeId,
            TalentSnapshot snapshot,
            NineBoxOptions options,
            PerformanceView performance,
            PotentialView potential)
        {
            var rows = snapshot.AttemptsByEmployee.TryGetValue(employeeId, out var employeeAttempts)
                ? employeeAttempts
                : Array.Empty<AttemptRow>();
            var attempts = rows.Select(item => new TalentBasisAttempt
            {
                AttemptId = item.AttemptId,
                EmployeeId = item.EmployeeId,
                AssessmentId = item.AssessmentId,
                EvaluationCycleId = item.EvaluationCycleId,
                SubmittedAt = item.SubmittedAt,
                TotalScore = item.TotalScore,
                Axis = item.EvaluationAxis,
                EvaluationType = item.EvaluationType,
                EvaluatorEmployeeId = item.EvaluatorEmployeeId,
                NormalizeTo100 = item.NormalizeTo100,
                AssessmentCode = item.AssessmentCode
            }).ToList();

            return TalentResultBasis.BuildNineBoxBasis(
                employeeId,
                attempts,
                snapshot.CycleTitles,
                options,
                performance.ValidCycleCount,
                performance.Score,
                potential.Score,
                potential.EvidenceCount,
                snapshot.CompetencyAttemptIds,
                performance.PublishedAggregates);
        }

        private static PerformanceView BuildPerformanceView(
            Guid employeeId,
            TalentSnapshot snapshot,
            NineBoxOptions options)
        {
            var attempts = snapshot.Attempts
                .Where(item => item.EmployeeId == employeeId
                    && EvaluationAxes.Normalize(item.EvaluationAxis) == EvaluationAxes.Performance)
                .OrderBy(item => item.SubmittedAt)
                .ThenBy(item => item.AttemptId)
                .ToList();

            var cycles = attempts
                .GroupBy(item => item.EvaluationCycleId ?? item.AttemptId)
                .Select(group => group.OrderByDescending(item => item.SubmittedAt).ThenByDescending(item => item.AttemptId).First())
                .ToList();

            var cycleScores = new List<double>(cycles.Count);
            var publishedAggregates = new List<TalentPublishedAggregateReference>();
            foreach (var cycle in cycles)
            {
                if (cycle.EvaluationCycleId is Guid cycleId
                    && snapshot.TryGetPublishedAggregate(employeeId, cycleId, out var published)
                    && published != null)
                {
                    cycleScores.Add(published.Score);
                    publishedAggregates.Add(new TalentPublishedAggregateReference
                    {
                        EvaluationCycleId = published.EvaluationCycleId,
                        AggregateId = published.Id,
                        PolicyVersionId = published.PolicyVersionId,
                        Score = published.Score
                    });
                }
                else
                {
                    cycleScores.Add(cycle.TotalScore);
                }
            }

            double? score = cycleScores.Count == 0
                ? null
                : Math.Round(cycleScores.Average(), 2, MidpointRounding.AwayFromZero);

            return new PerformanceView
            {
                EmployeeId = employeeId,
                Score = score,
                ValidCycleCount = cycles.Count,
                ValidAttemptCount = attempts.Count,
                Band = score.HasValue ? Classify(score.Value, options) : null,
                LastAssessedAt = attempts.Count == 0 ? null : attempts.Max(item => item.SubmittedAt),
                AttemptIds = attempts.Select(item => item.AttemptId).ToList(),
                PublishedAggregates = publishedAggregates
            };
        }

        private static PotentialView BuildPotentialView(
            Guid employeeId,
            TalentSnapshot snapshot,
            NineBoxOptions options)
        {
            var attempts = snapshot.Attempts
                .Where(item => item.EmployeeId == employeeId)
                .ToList();

            var potentialAttempts = attempts
                .Where(item => EvaluationAxes.Normalize(item.EvaluationAxis) == EvaluationAxes.Potential)
                .ToList();

            var competencySourceIds = attempts
                .Where(item =>
                {
                    var axis = EvaluationAxes.Normalize(item.EvaluationAxis);
                    return axis is EvaluationAxes.Potential or EvaluationAxes.General;
                })
                .Select(item => item.AttemptId)
                .ToHashSet();

            var countedCompetencyRows = snapshot.DimensionScores
                .Where(item => competencySourceIds.Contains(item.AttemptId))
                .ToList();
            var competencyScores = countedCompetencyRows
                .Select(item => item.NormalizedScore)
                .ToList();

            var evidence = new List<double>();
            evidence.AddRange(potentialAttempts.Select(item => item.TotalScore));
            evidence.AddRange(competencyScores);

            double? score = evidence.Count == 0
                ? null
                : Math.Round(evidence.Average(), 2, MidpointRounding.AwayFromZero);

            DateTime? lastAssessed = null;
            if (potentialAttempts.Count > 0)
                lastAssessed = potentialAttempts.Max(item => item.SubmittedAt);
            else if (countedCompetencyRows.Count > 0)
            {
                var countedAttemptIds = countedCompetencyRows.Select(item => item.AttemptId).ToHashSet();
                lastAssessed = attempts
                    .Where(item => countedAttemptIds.Contains(item.AttemptId))
                    .Max(item => item.SubmittedAt);
            }

            return new PotentialView
            {
                EmployeeId = employeeId,
                Score = score,
                EvidenceCount = evidence.Count,
                SubmittedAssessmentCount = potentialAttempts.Count,
                CompetencyLinkedScoreCount = competencyScores.Count,
                Band = score.HasValue ? Classify(score.Value, options) : null,
                LastAssessedAt = lastAssessed
            };
        }

        private static CriticalityView BuildCriticalityView(Guid employeeId, TalentSnapshot snapshot)
        {
            var latest = snapshot.Criticality
                .Where(item => item.EmployeeId == employeeId)
                .OrderByDescending(item => item.AssessedAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefault();

            if (latest == null)
            {
                return new CriticalityView
                {
                    EmployeeId = employeeId,
                    HasEvidence = false
                };
            }

            return new CriticalityView
            {
                EmployeeId = employeeId,
                SummaryScore = latest.SummaryScore,
                RoleCriticalityLevel = latest.RoleCriticalityLevel,
                KnowledgeScarcityLevel = latest.KnowledgeScarcityLevel,
                ReplacementRiskLevel = latest.ReplacementRiskLevel,
                AssessedAt = latest.AssessedAt,
                AssessedBy = latest.AssessedBy,
                ValidUntil = latest.ValidUntil,
                Notes = latest.Notes,
                AssessmentId = latest.Id,
                HasEvidence = true
            };
        }

        private static TalentBand Classify(double score, NineBoxOptions options)
        {
            if (score < options.LowExclusiveUpperBound)
                return TalentBand.Low;
            if (score < options.HighInclusiveLowerBound)
                return TalentBand.Medium;
            return TalentBand.High;
        }

        private static void RequireLevel(int level)
        {
            if (level is < 1 or > 5)
                throw new InvalidOperationException(InvalidLevelMessage);
        }

        private static CriticalityAssessmentRecord ToRecord(EmployeeCriticalityAssessment entity) => new()
        {
            Id = entity.Id,
            EmployeeId = entity.EmployeeId,
            RoleCriticalityLevel = entity.RoleCriticalityLevel,
            KnowledgeScarcityLevel = entity.KnowledgeScarcityLevel,
            ReplacementRiskLevel = entity.ReplacementRiskLevel,
            SummaryScore = entity.SummaryScore,
            Notes = entity.Notes,
            AssessedAt = entity.AssessedAt,
            AssessedBy = entity.AssessedBy,
            ValidUntil = entity.ValidUntil
        };

        private static string FormatName(EmployeeSnapshot employee)
            => (employee.FirstName + " " + employee.LastName).Trim();

        private sealed record EmployeeSnapshot(Guid EmployeeId, string FirstName, string LastName, short? DepartmentId);

        private sealed record AttemptRow(
            Guid AttemptId,
            Guid EmployeeId,
            Guid AssessmentId,
            Guid? EvaluationCycleId,
            DateTime SubmittedAt,
            double TotalScore,
            string EvaluationAxis,
            string EvaluationType,
            Guid? EvaluatorEmployeeId,
            bool NormalizeTo100,
            string AssessmentCode);

        private sealed record DimensionRow(Guid AttemptId, Guid CompetencyId, double NormalizedScore, string DimensionKey);

        private sealed record PublishedAggregateRow(
            Guid Id,
            Guid EmployeeId,
            Guid EvaluationCycleId,
            Guid PolicyVersionId,
            double Score,
            DateTime ComputedAt);

        private sealed class TalentSnapshot
        {
            public static TalentSnapshot Empty { get; } = new(
                Array.Empty<AttemptRow>(),
                Array.Empty<DimensionRow>(),
                Array.Empty<EmployeeCriticalityAssessment>(),
                new Dictionary<Guid, string>(),
                new Dictionary<Guid, IReadOnlyList<AttemptRow>>(),
                new HashSet<Guid>(),
                new Dictionary<(Guid EmployeeId, Guid EvaluationCycleId), PublishedAggregateRow>());

            public TalentSnapshot(
                IReadOnlyList<AttemptRow> attempts,
                IReadOnlyList<DimensionRow> dimensionScores,
                IReadOnlyList<EmployeeCriticalityAssessment> criticality,
                IReadOnlyDictionary<Guid, string> cycleTitles,
                IReadOnlyDictionary<Guid, IReadOnlyList<AttemptRow>> attemptsByEmployee,
                IReadOnlySet<Guid> competencyAttemptIds,
                IReadOnlyDictionary<(Guid EmployeeId, Guid EvaluationCycleId), PublishedAggregateRow> publishedAggregates)
            {
                Attempts = attempts;
                DimensionScores = dimensionScores;
                Criticality = criticality;
                CycleTitles = cycleTitles;
                AttemptsByEmployee = attemptsByEmployee;
                CompetencyAttemptIds = competencyAttemptIds;
                PublishedAggregates = publishedAggregates;
            }

            public IReadOnlyList<AttemptRow> Attempts { get; }
            public IReadOnlyList<DimensionRow> DimensionScores { get; }
            public IReadOnlyList<EmployeeCriticalityAssessment> Criticality { get; }
            public IReadOnlyDictionary<Guid, string> CycleTitles { get; }
            public IReadOnlyDictionary<Guid, IReadOnlyList<AttemptRow>> AttemptsByEmployee { get; }
            public IReadOnlySet<Guid> CompetencyAttemptIds { get; }
            public IReadOnlyDictionary<(Guid EmployeeId, Guid EvaluationCycleId), PublishedAggregateRow> PublishedAggregates { get; }

            public bool TryGetPublishedAggregate(
                Guid employeeId,
                Guid evaluationCycleId,
                out PublishedAggregateRow? published)
                => PublishedAggregates.TryGetValue((employeeId, evaluationCycleId), out published);
        }

        private static class NineBoxOptionsDefaults
        {
            public static readonly NineBoxOptions Value = new();
        }
    }
}
