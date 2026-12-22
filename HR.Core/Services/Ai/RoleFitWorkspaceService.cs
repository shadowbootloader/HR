using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Ai
{
    /// <summary>
    /// استنتاج شایستگی نقش و رتبه‌بندی شایسته‌ترین افراد.
    /// منطق داخلی همیشه کار می‌کند؛ مدل فقط پیشنهاد و روایت را غنی می‌کند.
    /// </summary>
    public sealed class RoleFitWorkspaceService : IRoleCompetencyRecommendationService
    {
        public const string MissingProfileMessage = JobProfileService.MissingProfileMessage;
        public const string MissingPositionMessage = "جایگاه سازمانی یافت نشد.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly AiOrchestratorService _orchestrator;
        private readonly AiLocalStore _store;

        public RoleFitWorkspaceService(
            IDbContextFactory<PersonnelDbContext> factory,
            AiOrchestratorService? orchestrator = null,
            AiLocalStore? store = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _store = store ?? orchestrator?.Store ?? new AiLocalStore();
            _orchestrator = orchestrator ?? new AiOrchestratorService(_store);
        }

        public static bool CanManage => AuthSession.Current?.CanManagePeople == true;

        public Task<RoleCompetencyInferenceResult> InferForJobProfileAsync(
            Guid jobProfileId,
            bool includeAiSuggestions = true,
            CancellationToken cancellationToken = default)
            => InferCoreAsync(jobProfileId, orgPositionId: null, includeAiSuggestions, cancellationToken);

        public async Task<RoleCompetencyInferenceResult> InferForOrgPositionAsync(
            Guid orgPositionId,
            bool includeAiSuggestions = true,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);

            var position = await db.OrgPositions.AsNoTracking()
                .Include(item => item.Department)
                .FirstOrDefaultAsync(item => item.Id == orgPositionId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException(MissingPositionMessage);

            if (position.JobProfileId is Guid profileId)
            {
                var inferred = await InferCoreAsync(profileId, orgPositionId, includeAiSuggestions, cancellationToken)
                    .ConfigureAwait(false);
                return inferred;
            }

            return await InferFromLoosePositionAsync(position, includeAiSuggestions, cancellationToken).ConfigureAwait(false);
        }

        public async Task<RoleFitRankingResult> RankCandidatesAsync(
            Guid jobProfileId,
            int topN = 10,
            bool includeAiNarrative = true,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            if (topN <= 0)
                topN = 10;

            var inference = await InferForJobProfileAsync(jobProfileId, includeAiSuggestions: false, cancellationToken)
                .ConfigureAwait(false);
            var requirements = inference.Requirements;
            if (requirements.Count == 0)
            {
                return new RoleFitRankingResult
                {
                    TargetTitle = inference.TargetTitle,
                    Candidates = Array.Empty<RoleFitCandidateRow>()
                };
            }

            using var employees = new EmployeeService(_factory);
            var visible = await employees.GetAllAsync().ConfigureAwait(false);
            var analytics = new AssessmentAnalyticsService(_factory);
            var approved = _store.LoadAllApprovedSkills();

            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);

            var histories = await db.EmploymentHistories.AsNoTracking()
                .Select(item => new { item.EmployeeId, item.StartDate, item.EndDate })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var abilities = await db.EmployeeAbilities.AsNoTracking()
                .Include(item => item.Ability)
                .Include(item => item.SkillLevel)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var axisScores = await LoadAxisScoresAsync(db, cancellationToken).ConfigureAwait(false);

            var rows = new List<RoleFitCandidateRow>();
            foreach (var employee in visible)
            {
                EmployeeCompetencyProfile profile;
                try
                {
                    profile = await analytics.GetEmployeeCompetencyProfileAsync(employee.EmployeeId, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception)
                {
                    continue;
                }

                var scoreByCode = profile.Competencies.ToDictionary(
                    item => item.CompetencyCode,
                    item => item.LatestScore,
                    StringComparer.OrdinalIgnoreCase);

                var employeeAbilities = abilities.Where(item => item.EmployeeId == employee.EmployeeId).ToList();
                var employeeResume = approved.Where(item => item.EmployeeId == employee.EmployeeId).ToList();
                var years = EstimateExperienceYears(histories
                    .Where(item => item.EmployeeId == employee.EmployeeId)
                    .Select(item => (item.StartDate, item.EndDate)));

                double weighted = 0;
                double weightTotal = 0;
                var strengths = new List<string>();
                var gaps = new List<string>();

                foreach (var requirement in requirements)
                {
                    var actual = ResolveActualScore(
                        requirement,
                        scoreByCode,
                        employeeAbilities,
                        employeeResume);
                    var requiredScore = RecommendationUiLabels.RequiredScoreFromLevel(requirement.RequiredLevel);
                    var weight = requirement.IsCritical ? Math.Max(2.0, requirement.Weight) : Math.Max(1.0, requirement.Weight);
                    var effective = actual ?? 0;
                    weighted += Math.Clamp(effective, 0, 100) * weight;
                    weightTotal += weight;

                    if (actual.HasValue && actual.Value + 0.01 >= requiredScore)
                        strengths.Add(requirement.CompetencyTitle);
                    else
                        gaps.Add(requirement.CompetencyTitle);
                }

                var competencyScore = weightTotal > 0 ? weighted / weightTotal : 0;
                var resumeBoost = ResumeOverlapBoost(requirements, employeeResume, employeeAbilities);
                var experienceBoost = Math.Min(100, years * 12);
                axisScores.TryGetValue(employee.EmployeeId, out var axes);
                var talentBoost = axes.Performance.HasValue || axes.Potential.HasValue
                    ? ((axes.Performance ?? 50) + (axes.Potential ?? 50)) / 2.0
                    : 50;

                var match = Math.Round(
                    (competencyScore * 0.70) + (resumeBoost * 0.15) + (experienceBoost * 0.10) + (talentBoost * 0.05),
                    2);

                var department = employee.Supplement?.Department?.Title ?? "—";
                var explanation = BuildExplanation(employee.FirstName + " " + employee.LastName, match, strengths, gaps, years);
                rows.Add(new RoleFitCandidateRow
                {
                    EmployeeId = employee.EmployeeId,
                    EmployeeName = (employee.FirstName + " " + employee.LastName).Trim(),
                    DepartmentName = department,
                    MatchScore = match,
                    MatchScoreLabel = RecommendationUiLabels.FormatScore(match),
                    Strengths = strengths,
                    Gaps = gaps,
                    StrengthsPreview = RecommendationUiLabels.Preview(strengths),
                    GapsPreview = RecommendationUiLabels.Preview(gaps),
                    Explanation = explanation
                });
            }

            var ranked = rows
                .OrderByDescending(item => item.MatchScore)
                .ThenBy(item => item.EmployeeName, StringComparer.Ordinal)
                .Take(topN)
                .ToList();

            var usedAi = false;
            if (includeAiNarrative && _orchestrator.CanUseModel && ranked.Count > 0)
            {
                ranked = await AttachNarrativesAsync(inference.TargetTitle, ranked, cancellationToken).ConfigureAwait(false);
                usedAi = ranked.Any(item => !string.IsNullOrWhiteSpace(item.AiNarrative));
            }

            return new RoleFitRankingResult
            {
                TargetTitle = inference.TargetTitle,
                UsedAiNarrative = usedAi,
                Candidates = ranked
            };
        }

        public async Task ApplySuggestionsToJobProfileAsync(
            Guid jobProfileId,
            IReadOnlyList<InferredCompetencyRequirement> suggestions,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequirePeopleManagement();
            ArgumentNullException.ThrowIfNull(suggestions);

            var profiles = new JobProfileService(_factory);
            var current = await LoadProfileAsync(jobProfileId, cancellationToken).ConfigureAwait(false);
            var merged = current.CompetencyRequirements
                .Select(item => new JobProfileCompetencyRecord
                {
                    Id = item.Id,
                    JobProfileId = jobProfileId,
                    CompetencyId = item.CompetencyId,
                    CompetencyCode = item.CompetencyCode,
                    CompetencyTitle = item.CompetencyTitle,
                    RequiredLevel = item.RequiredLevel,
                    IsCritical = item.IsCritical
                })
                .ToList();

            foreach (var suggestion in suggestions.Where(item => item.CompetencyId != Guid.Empty))
            {
                var existing = merged.FirstOrDefault(item => item.CompetencyId == suggestion.CompetencyId);
                if (existing == null)
                {
                    merged.Add(new JobProfileCompetencyRecord
                    {
                        JobProfileId = jobProfileId,
                        CompetencyId = suggestion.CompetencyId,
                        CompetencyCode = suggestion.CompetencyCode,
                        CompetencyTitle = suggestion.CompetencyTitle,
                        RequiredLevel = Math.Clamp(suggestion.RequiredLevel, 1, 5),
                        IsCritical = suggestion.IsCritical
                    });
                }
                else
                {
                    existing.RequiredLevel = Math.Max(existing.RequiredLevel, Math.Clamp(suggestion.RequiredLevel, 1, 5));
                    existing.IsCritical = existing.IsCritical || suggestion.IsCritical;
                }
            }

            await profiles.SetCompetencyRequirementsAsync(jobProfileId, merged, cancellationToken).ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<RoleFitLookupOption>> ListJobProfilesAsync(CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            var profiles = new JobProfileService(_factory);
            var rows = await profiles.ListAsync(includeInactive: false, cancellationToken).ConfigureAwait(false);
            return rows.Select(item => new RoleFitLookupOption
            {
                Id = item.Id,
                Label = string.IsNullOrWhiteSpace(item.Code) ? item.Title : item.Code + " · " + item.Title,
                Kind = "job-profile"
            }).ToList();
        }

        public async Task<IReadOnlyList<RoleFitLookupOption>> ListOrgPositionsAsync(CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);
            var rows = await db.OrgPositions.AsNoTracking()
                .Include(item => item.Department)
                .Where(item => item.IsActive)
                .OrderBy(item => item.Title)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return rows.Select(item => new RoleFitLookupOption
            {
                Id = item.Id,
                Label = item.Title + " · " + (item.Department?.Title ?? "واحد"),
                Kind = "org-position"
            }).ToList();
        }

        public async Task<IReadOnlyList<EmployeeLookupOption>> ListEmployeesAsync(CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            using var employees = new EmployeeService(_factory);
            var rows = await employees.GetAllAsync().ConfigureAwait(false);
            return rows
                .OrderBy(item => item.LastName)
                .ThenBy(item => item.FirstName)
                .Select(item => new EmployeeLookupOption
                {
                    Id = item.EmployeeId,
                    Label = (item.FirstName + " " + item.LastName).Trim()
                })
                .ToList();
        }

        private async Task<RoleCompetencyInferenceResult> InferCoreAsync(
            Guid jobProfileId,
            Guid? orgPositionId,
            bool includeAiSuggestions,
            CancellationToken cancellationToken)
        {
            AccessGuard.RequireAuthenticated();
            var profile = await LoadProfileAsync(jobProfileId, cancellationToken).ConfigureAwait(false);
            var catalog = await new CompetencyService(_factory).ListAsync().ConfigureAwait(false);
            var departmentMatrix = await LoadDepartmentMatrixAsync(profile.DepartmentId, cancellationToken).ConfigureAwait(false);

            var inferred = InferDeterministic(profile, catalog, departmentMatrix);
            IReadOnlyList<InferredCompetencyRequirement> aiSuggestions = Array.Empty<InferredCompetencyRequirement>();
            var usedAi = false;
            string? warning = null;

            if (includeAiSuggestions && _orchestrator.CanUseModel)
            {
                var ai = await SuggestWithAiAsync(profile, catalog, inferred, cancellationToken).ConfigureAwait(false);
                if (ai.Succeeded)
                {
                    aiSuggestions = ai.Items;
                    usedAi = aiSuggestions.Count > 0;
                }
                else
                {
                    warning = "مدل در دسترس نبود؛ استنتاج با منطق داخلی انجام شد.";
                }
            }

            return new RoleCompetencyInferenceResult
            {
                JobProfileId = profile.Id,
                OrgPositionId = orgPositionId,
                TargetTitle = profile.Title,
                DepartmentName = await ResolveDepartmentNameAsync(profile.DepartmentId, cancellationToken).ConfigureAwait(false),
                UsedAi = usedAi,
                SourceLabel = usedAi ? "منطق داخلی + پیشنهاد هوش مصنوعی" : "منطق داخلی / بدون مدل",
                Requirements = inferred,
                AiSuggestions = aiSuggestions,
                Warning = warning
            };
        }

        private async Task<RoleCompetencyInferenceResult> InferFromLoosePositionAsync(
            OrgPosition position,
            bool includeAiSuggestions,
            CancellationToken cancellationToken)
        {
            var catalog = await new CompetencyService(_factory).ListAsync().ConfigureAwait(false);
            var fake = new JobProfileRecord
            {
                Id = Guid.Empty,
                Title = position.Title,
                Purpose = position.Description,
                Responsibilities = position.Description,
                DepartmentId = position.DepartmentId,
                Level = TitleSeniority(position.Title),
                JobFamily = GuessFamily(position.Title + " " + position.Description),
                CareerTrack = GuessTrack(position.Title)
            };
            var matrix = await LoadDepartmentMatrixAsync(position.DepartmentId, cancellationToken).ConfigureAwait(false);
            var inferred = InferDeterministic(fake, catalog, matrix);
            IReadOnlyList<InferredCompetencyRequirement> ai = Array.Empty<InferredCompetencyRequirement>();
            var usedAi = false;
            if (includeAiSuggestions && _orchestrator.CanUseModel)
            {
                var suggested = await SuggestWithAiAsync(fake, catalog, inferred, cancellationToken).ConfigureAwait(false);
                if (suggested.Succeeded)
                {
                    ai = suggested.Items;
                    usedAi = ai.Count > 0;
                }
            }

            return new RoleCompetencyInferenceResult
            {
                OrgPositionId = position.Id,
                TargetTitle = position.Title,
                DepartmentName = position.Department?.Title ?? string.Empty,
                UsedAi = usedAi,
                SourceLabel = usedAi ? "منطق داخلی + پیشنهاد هوش مصنوعی" : "منطق داخلی / بدون مدل",
                Requirements = inferred,
                AiSuggestions = ai
            };
        }

        internal static List<InferredCompetencyRequirement> InferDeterministic(
            JobProfileRecord profile,
            IReadOnlyList<CompetencyRecord> catalog,
            IReadOnlyList<JobProfileCompetencyRecord> departmentMatrix)
        {
            var byCode = catalog.ToDictionary(item => item.Code, StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<Guid, InferredCompetencyRequirement>();

            foreach (var requirement in profile.CompetencyRequirements ?? Array.Empty<JobProfileCompetencyRecord>())
            {
                result[requirement.CompetencyId] = new InferredCompetencyRequirement
                {
                    CompetencyId = requirement.CompetencyId,
                    CompetencyCode = requirement.CompetencyCode ?? string.Empty,
                    CompetencyTitle = requirement.CompetencyTitle ?? requirement.CompetencyCode ?? string.Empty,
                    RequiredLevel = Math.Clamp(requirement.RequiredLevel, 1, 5),
                    IsCritical = requirement.IsCritical,
                    Weight = requirement.IsCritical ? 2 : 1,
                    SourceLabel = "شناسنامه شغل",
                    Rationale = "از الزام ثبت‌شده در شناسنامه شغل خوانده شد."
                };
            }

            foreach (var peer in departmentMatrix)
            {
                if (result.ContainsKey(peer.CompetencyId))
                    continue;
                result[peer.CompetencyId] = new InferredCompetencyRequirement
                {
                    CompetencyId = peer.CompetencyId,
                    CompetencyCode = peer.CompetencyCode ?? string.Empty,
                    CompetencyTitle = peer.CompetencyTitle ?? string.Empty,
                    RequiredLevel = Math.Clamp(peer.RequiredLevel, 1, 5),
                    IsCritical = false,
                    Weight = 1,
                    SourceLabel = "ماتریس شایستگی واحد",
                    Rationale = "از شناسنامه‌های شغل همین واحد سازمانی برداشت شد."
                };
            }

            var seniority = LevelFromSeniority(profile.Level, profile.Title);
            foreach (var code in CodesForFamily(profile.JobFamily, profile.CareerTrack, profile.Title, profile.Purpose, profile.Responsibilities))
                TryAdd(result, byCode, code, seniority, critical: IsCriticalForRole(code, profile), source: "عنوان و خانواده شغلی",
                    rationale: "از عنوان، خانواده شغلی، مسیر پیشرفت و سطح نقش استنتاج شد.");

            foreach (var kpi in profile.Kpis ?? Array.Empty<JobProfileKpiRecord>())
            {
                foreach (var code in CodesForKpi(kpi.Dimension, kpi.Title))
                    TryAdd(result, byCode, code, Math.Max(3, seniority - 1), critical: false, source: "شاخص بهره‌وری",
                        rationale: "شاخص «" + kpi.Title + "» به این شایستگی وابسته است.");
            }

            if (result.Count == 0)
            {
                TryAdd(result, byCode, "communication", 3, false, "پیش‌فرض نقش", "برای هر نقش، ارتباط مؤثر پایه در نظر گرفته شد.");
                TryAdd(result, byCode, "accountability", 3, false, "پیش‌فرض نقش", "پاسخ‌گویی برای هر نقش سازمانی لازم است.");
            }

            return result.Values
                .OrderByDescending(item => item.IsCritical)
                .ThenByDescending(item => item.RequiredLevel)
                .ThenBy(item => item.CompetencyTitle, StringComparer.Ordinal)
                .ToList();
        }

        private async Task<(bool Succeeded, InferredCompetencyRequirement[] Items)> SuggestWithAiAsync(
            JobProfileRecord profile,
            IReadOnlyList<CompetencyRecord> catalog,
            IReadOnlyList<InferredCompetencyRequirement> baseline,
            CancellationToken cancellationToken)
        {
            var catalogText = string.Join("، ", catalog.Select(item => item.Code + "=" + item.Title));
            var baselineText = string.Join("، ", baseline.Select(item => item.CompetencyCode + "@" + item.RequiredLevel));
            var prompt =
                "برای نقش زیر شایستگی‌های لازم را پیشنهاد بده و فقط JSON برگردان با کلید suggestions. " +
                "هر مورد code, title, level, weight, rationale, critical دارد. rationale فارسی باشد. " +
                "فقط از این کاتالوگ استفاده کن: " + catalogText +
                "\nنقش: " + profile.Title +
                "\nخانواده: " + profile.JobFamily +
                "\nسطح: " + profile.Level +
                "\nشرح: " + profile.Purpose + " " + profile.Responsibilities +
                "\nخط پایه: " + baselineText;

            var ai = await _orchestrator.TryCompleteAsync(
                new AiChatRequest
                {
                    Messages = new[]
                    {
                        new AiChatMessage { Role = "system", Content = "You recommend job competencies. Reply with JSON only." },
                        new AiChatMessage { Role = "user", Content = prompt }
                    }
                },
                cancellationToken).ConfigureAwait(false);

            if (!ai.Succeeded)
                return (false, Array.Empty<InferredCompetencyRequirement>());

            var payload = AiJson.TryDeserialize<AiRoleSuggestionPayload>(ai.Content);
            if (payload?.Suggestions == null)
                return (false, Array.Empty<InferredCompetencyRequirement>());

            var byCode = catalog.ToDictionary(item => item.Code, StringComparer.OrdinalIgnoreCase);
            var items = new List<InferredCompetencyRequirement>();
            foreach (var suggestion in payload.Suggestions)
            {
                CompetencyRecord? match = null;
                if (!string.IsNullOrWhiteSpace(suggestion.Code) && byCode.TryGetValue(suggestion.Code.Trim(), out var byExact))
                    match = byExact;
                else if (!string.IsNullOrWhiteSpace(suggestion.Title))
                    match = catalog.FirstOrDefault(item => string.Equals(item.Title, suggestion.Title.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match == null)
                    continue;
                if (baseline.Any(item => item.CompetencyId == match.Id) && items.All(item => item.CompetencyId != match.Id))
                {
                    // پیشنهاد تکراری با خط پایه را فقط اگر سطح بالاتری دارد نگه می‌داریم.
                }

                items.Add(new InferredCompetencyRequirement
                {
                    CompetencyId = match.Id,
                    CompetencyCode = match.Code,
                    CompetencyTitle = match.Title,
                    RequiredLevel = Math.Clamp(suggestion.Level ?? 3, 1, 5),
                    IsCritical = suggestion.Critical == true,
                    Weight = suggestion.Weight is > 0 ? suggestion.Weight.Value : 1,
                    AiSuggested = true,
                    SourceLabel = "پیشنهاد هوش مصنوعی",
                    Rationale = string.IsNullOrWhiteSpace(suggestion.Rationale)
                        ? "پیشنهاد مدل برای این نقش."
                        : suggestion.Rationale.Trim()
                });
            }

            return (true, items
                .GroupBy(item => item.CompetencyId)
                .Select(group => group.First())
                .ToArray());
        }

        private async Task<List<RoleFitCandidateRow>> AttachNarrativesAsync(
            string targetTitle,
            List<RoleFitCandidateRow> ranked,
            CancellationToken cancellationToken)
        {
            var updated = new List<RoleFitCandidateRow>(ranked.Count);
            foreach (var row in ranked.Take(5))
            {
                var prompt =
                    "یک جمله فارسی مشورتی بنویس که چرا این فرد برای نقش مناسب است یا چه شکافی دارد. تصمیم استخدام نگیر.\n" +
                    "نقش: " + targetTitle + "\nفرد: " + row.EmployeeName +
                    "\nنمره: " + row.MatchScore +
                    "\nقوت: " + string.Join("، ", row.Strengths) +
                    "\nشکاف: " + string.Join("، ", row.Gaps);
                var ai = await _orchestrator.TryCompleteAsync(
                    new AiChatRequest
                    {
                        MaxTokens = 180,
                        Messages = new[] { new AiChatMessage { Role = "user", Content = prompt } }
                    },
                    cancellationToken).ConfigureAwait(false);

                updated.Add(CloneWithNarrative(row, ai.Succeeded ? ai.Content : null));
            }

            updated.AddRange(ranked.Skip(updated.Count));
            return updated;
        }

        private static RoleFitCandidateRow CloneWithNarrative(RoleFitCandidateRow row, string? narrative)
            => new()
            {
                EmployeeId = row.EmployeeId,
                EmployeeName = row.EmployeeName,
                DepartmentName = row.DepartmentName,
                MatchScore = row.MatchScore,
                MatchScoreLabel = row.MatchScoreLabel,
                Strengths = row.Strengths,
                Gaps = row.Gaps,
                StrengthsPreview = row.StrengthsPreview,
                GapsPreview = row.GapsPreview,
                Explanation = row.Explanation,
                AiNarrative = string.IsNullOrWhiteSpace(narrative) ? null : narrative.Trim()
            };

        private async Task<JobProfileRecord> LoadProfileAsync(Guid jobProfileId, CancellationToken cancellationToken)
        {
            if (jobProfileId == Guid.Empty)
                throw new InvalidOperationException(MissingProfileMessage);

            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);
            var entity = await db.JobProfiles.AsNoTracking()
                .Include(item => item.Kpis)
                .Include(item => item.CompetencyRequirements)
                    .ThenInclude(item => item.Competency)
                .FirstOrDefaultAsync(item => item.Id == jobProfileId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException(MissingProfileMessage);

            return new JobProfileRecord
            {
                Id = entity.Id,
                Code = entity.Code,
                Title = entity.Title,
                JobFamily = entity.JobFamily,
                CareerTrack = entity.CareerTrack,
                Level = entity.Level,
                Purpose = entity.Purpose,
                Responsibilities = entity.Responsibilities,
                AuthorityLimits = entity.AuthorityLimits,
                DepartmentId = entity.DepartmentId,
                IsActive = entity.IsActive,
                Kpis = entity.Kpis.Select(item => new JobProfileKpiRecord
                {
                    Id = item.Id,
                    JobProfileId = item.JobProfileId,
                    Code = item.Code,
                    Title = item.Title,
                    Dimension = item.Dimension,
                    WeightPercent = item.WeightPercent
                }).ToList(),
                CompetencyRequirements = entity.CompetencyRequirements.Select(item => new JobProfileCompetencyRecord
                {
                    Id = item.Id,
                    JobProfileId = item.JobProfileId,
                    CompetencyId = item.CompetencyId,
                    CompetencyCode = item.Competency?.Code,
                    CompetencyTitle = item.Competency?.Title,
                    RequiredLevel = item.RequiredLevel,
                    IsCritical = item.IsCritical
                }).ToList()
            };
        }

        private async Task<IReadOnlyList<JobProfileCompetencyRecord>> LoadDepartmentMatrixAsync(
            short? departmentId,
            CancellationToken cancellationToken)
        {
            if (departmentId is not short id)
                return Array.Empty<JobProfileCompetencyRecord>();

            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var rows = await db.JobProfileCompetencies.AsNoTracking()
                .Include(item => item.Competency)
                .Include(item => item.JobProfile)
                .Where(item => item.JobProfile.DepartmentId == id && item.JobProfile.IsActive)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return rows
                .GroupBy(item => item.CompetencyId)
                .Select(group =>
                {
                    var best = group.OrderByDescending(item => item.RequiredLevel).First();
                    return new JobProfileCompetencyRecord
                    {
                        CompetencyId = best.CompetencyId,
                        CompetencyCode = best.Competency?.Code,
                        CompetencyTitle = best.Competency?.Title,
                        RequiredLevel = best.RequiredLevel,
                        IsCritical = group.Any(item => item.IsCritical)
                    };
                })
                .ToList();
        }

        private async Task<string> ResolveDepartmentNameAsync(short? departmentId, CancellationToken cancellationToken)
        {
            if (departmentId is not short id)
                return string.Empty;
            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await db.Departments.AsNoTracking()
                .Where(item => item.DepartmentId == id)
                .Select(item => item.Title)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false) ?? string.Empty;
        }

        private static async Task<Dictionary<Guid, (double? Performance, double? Potential)>> LoadAxisScoresAsync(
            PersonnelDbContext db,
            CancellationToken cancellationToken)
        {
            var attempts = await db.AssessmentAttempts.AsNoTracking()
                .Where(item => item.Status == "Completed" && item.TotalScore != null)
                .Select(item => new AxisAttemptScore(item.EmployeeId, item.AssessmentId, item.TotalScore!.Value))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var axes = await db.Assessments.AsNoTracking()
                .Select(item => new { item.AssessmentId, item.EvaluationAxis })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var axisById = axes.ToDictionary(item => item.AssessmentId, item => item.EvaluationAxis);

            var result = new Dictionary<Guid, (double? Performance, double? Potential)>();
            foreach (var group in attempts.GroupBy(item => item.EmployeeId))
            {
                double? performance = AverageAxis(group, axisById, EvaluationAxes.Performance);
                double? potential = AverageAxis(group, axisById, EvaluationAxes.Potential);
                result[group.Key] = (performance, potential);
            }

            return result;
        }

        private static double? AverageAxis(
            IEnumerable<AxisAttemptScore> attempts,
            IReadOnlyDictionary<Guid, string> axisById,
            string axis)
        {
            var scores = new List<double>();
            foreach (var attempt in attempts)
            {
                if (axisById.TryGetValue(attempt.AssessmentId, out var value)
                    && string.Equals(value, axis, StringComparison.OrdinalIgnoreCase))
                    scores.Add(attempt.Score);
            }

            return scores.Count == 0 ? null : scores.Average();
        }

        private readonly record struct AxisAttemptScore(Guid EmployeeId, Guid AssessmentId, double Score);

        private static double? ResolveActualScore(
            InferredCompetencyRequirement requirement,
            IReadOnlyDictionary<string, double> assessmentScores,
            IReadOnlyList<EmployeeAbility> abilities,
            IReadOnlyList<ResumeApprovedSkillRecord> resume)
        {
            double? best = null;
            if (!string.IsNullOrWhiteSpace(requirement.CompetencyCode)
                && assessmentScores.TryGetValue(requirement.CompetencyCode, out var assessed))
                best = assessed;

            foreach (var ability in abilities)
            {
                if (!TitleMatches(ability.Ability?.Title, requirement))
                    continue;
                var mapped = SkillLevelToScore(ability.SkillLevelId) * AbilityVerificationWeight(ability.Description);
                best = best.HasValue ? Math.Max(best.Value, mapped) : mapped;
            }

            foreach (var skill in resume)
            {
                var matches = (!string.IsNullOrWhiteSpace(skill.CompetencyCode)
                               && string.Equals(skill.CompetencyCode, requirement.CompetencyCode, StringComparison.OrdinalIgnoreCase))
                              || TitleMatches(skill.Name, requirement);
                if (!matches)
                    continue;
                var mapped = ProficiencyToScore(skill.ProficiencyLevel)
                    * SkillVerificationStatuses.RankingWeight(skill.VerificationStatus);
                best = best.HasValue ? Math.Max(best.Value, mapped) : mapped;
            }

            return best;
        }

        private static double ResumeOverlapBoost(
            IReadOnlyList<InferredCompetencyRequirement> requirements,
            IReadOnlyList<ResumeApprovedSkillRecord> resume,
            IReadOnlyList<EmployeeAbility> abilities)
        {
            if (requirements.Count == 0)
                return 0;
            var hits = 0;
            foreach (var requirement in requirements)
            {
                var matched = resume.Any(item =>
                                   (!string.IsNullOrWhiteSpace(item.CompetencyCode)
                                    && string.Equals(item.CompetencyCode, requirement.CompetencyCode, StringComparison.OrdinalIgnoreCase))
                                   || TitleMatches(item.Name, requirement))
                               || abilities.Any(item => TitleMatches(item.Ability?.Title, requirement));
                if (matched)
                    hits++;
            }

            return Math.Round(hits * 100.0 / requirements.Count, 2);
        }

        private static bool TitleMatches(string? title, InferredCompetencyRequirement requirement)
        {
            if (string.IsNullOrWhiteSpace(title))
                return false;
            return title.Contains(requirement.CompetencyTitle, StringComparison.OrdinalIgnoreCase)
                   || requirement.CompetencyTitle.Contains(title, StringComparison.OrdinalIgnoreCase)
                   || (!string.IsNullOrWhiteSpace(requirement.CompetencyCode)
                       && title.Contains(requirement.CompetencyCode, StringComparison.OrdinalIgnoreCase));
        }

        private static double AbilityVerificationWeight(string? description)
        {
            if (string.IsNullOrWhiteSpace(description))
                return SkillVerificationStatuses.RankingWeight(SkillVerificationStatuses.Claimed);
            if (description.Contains("تأییدشده", StringComparison.Ordinal)
                || description.Contains("Verified", StringComparison.OrdinalIgnoreCase))
                return SkillVerificationStatuses.RankingWeight(SkillVerificationStatuses.Verified);
            if (description.Contains("خوداظهاری", StringComparison.Ordinal)
                || description.Contains("Claimed", StringComparison.OrdinalIgnoreCase))
                return SkillVerificationStatuses.RankingWeight(SkillVerificationStatuses.Claimed);
            return 1.0;
        }

        private static double SkillLevelToScore(byte skillLevelId)
            => skillLevelId switch
            {
                <= 1 => 40,
                2 => 60,
                3 => 80,
                _ => 95
            };

        private static double ProficiencyToScore(int level)
            => Math.Clamp(level, 1, 5) * 20.0;

        private static double EstimateExperienceYears(IEnumerable<(DateTime StartDate, DateTime? EndDate)> rows)
        {
            double years = 0;
            foreach (var row in rows)
            {
                var end = row.EndDate ?? DateTime.UtcNow;
                if (end < row.StartDate)
                    continue;
                years += (end - row.StartDate).TotalDays / 365.25;
            }

            return Math.Round(years, 2);
        }

        private static string BuildExplanation(
            string name,
            double score,
            IReadOnlyList<string> strengths,
            IReadOnlyList<string> gaps,
            double years)
        {
            var strengthText = strengths.Count == 0 ? "نقطه قوت منطبق ثبت نشده" : "نقاط قوت منطبق: " + string.Join("، ", strengths.Take(4));
            var gapText = gaps.Count == 0 ? "شکاف مهارتی اولویت‌دار ندارد" : "شکاف‌های مهارتی: " + string.Join("، ", gaps.Take(4));
            return name.Trim() + " با نمره تطبیق " + RecommendationUiLabels.FormatScore(score)
                   + " ارزیابی شد. " + strengthText + ". " + gapText
                   + ". سابقه تقریبی " + RecommendationUiLabels.ToPersianDigits(Math.Round(years, 1).ToString("0.#")) + " سال.";
        }

        private static void TryAdd(
            IDictionary<Guid, InferredCompetencyRequirement> result,
            IReadOnlyDictionary<string, CompetencyRecord> byCode,
            string code,
            int level,
            bool critical,
            string source,
            string rationale)
        {
            if (!byCode.TryGetValue(code, out var competency))
                return;
            if (result.ContainsKey(competency.Id))
                return;
            result[competency.Id] = new InferredCompetencyRequirement
            {
                CompetencyId = competency.Id,
                CompetencyCode = competency.Code,
                CompetencyTitle = competency.Title,
                RequiredLevel = Math.Clamp(level, 1, 5),
                IsCritical = critical,
                Weight = critical ? 2 : 1,
                SourceLabel = source,
                Rationale = rationale
            };
        }

        private static IEnumerable<string> CodesForFamily(
            string? family,
            string? track,
            string? title,
            string? purpose,
            string? responsibilities)
        {
            var text = ((title ?? string.Empty) + " " + (purpose ?? string.Empty) + " " + (responsibilities ?? string.Empty)).ToLowerInvariant();
            yield return "communication";
            yield return "accountability";

            if (string.Equals(family, JobFamilies.Management, StringComparison.OrdinalIgnoreCase)
                || string.Equals(track, CareerTracks.Management, StringComparison.OrdinalIgnoreCase)
                || ContainsAny(text, "مدیر", "manager", "رئیس", "سرپرست"))
            {
                yield return "leadership";
                yield return "decision-making";
                yield return "delegation";
                yield return "planning";
            }

            if (string.Equals(family, JobFamilies.Technical, StringComparison.OrdinalIgnoreCase)
                || ContainsAny(text, "فنی", "نرم افزار", "برنامه", "مهندس", "developer", "engineer"))
            {
                yield return "technical-execution";
                yield return "problem-solving";
                yield return "documentation";
                yield return "attention-detail";
            }

            if (string.Equals(family, JobFamilies.Service, StringComparison.OrdinalIgnoreCase)
                || ContainsAny(text, "خدمات", "پشتیبانی", "مشتری"))
            {
                yield return "empathy";
                yield return "stakeholder-management";
            }

            if (string.Equals(family, JobFamilies.Operational, StringComparison.OrdinalIgnoreCase))
            {
                yield return "attention-detail";
                yield return "planning";
            }

            if (string.Equals(track, CareerTracks.Project, StringComparison.OrdinalIgnoreCase)
                || ContainsAny(text, "پروژه", "project"))
            {
                yield return "planning";
                yield return "stakeholder-management";
            }

            yield return "teamwork";
            yield return "learning-agility";
        }

        private static IEnumerable<string> CodesForKpi(string? dimension, string? title)
        {
            if (string.Equals(dimension, JobProfileKpiDimensions.Quality, StringComparison.OrdinalIgnoreCase))
            {
                yield return "attention-detail";
                yield return "documentation";
            }
            else if (string.Equals(dimension, JobProfileKpiDimensions.Timeliness, StringComparison.OrdinalIgnoreCase))
            {
                yield return "planning";
            }
            else if (string.Equals(dimension, JobProfileKpiDimensions.OrganizationalImpact, StringComparison.OrdinalIgnoreCase))
            {
                yield return "stakeholder-management";
                yield return "org-stewardship";
            }
            else if (string.Equals(dimension, JobProfileKpiDimensions.Quantity, StringComparison.OrdinalIgnoreCase))
            {
                yield return "technical-execution";
            }

            if (!string.IsNullOrWhiteSpace(title) && title.Contains("ایمن", StringComparison.OrdinalIgnoreCase))
                yield return "ethics-fairness";
        }

        private static bool IsCriticalForRole(string code, JobProfileRecord profile)
        {
            if (code is "leadership" or "decision-making")
                return string.Equals(profile.JobFamily, JobFamilies.Management, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(profile.CareerTrack, CareerTracks.Management, StringComparison.OrdinalIgnoreCase);
            if (code is "technical-execution")
                return string.Equals(profile.JobFamily, JobFamilies.Technical, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        private static int LevelFromSeniority(int level, string? title)
        {
            var seniority = TitleSeniority(title);
            var fromProfile = level switch
            {
                <= 2 => 2,
                <= 4 => 3,
                <= 7 => 4,
                _ => 5
            };
            return Math.Max(fromProfile, seniority);
        }

        private static int TitleSeniority(string? title)
        {
            var text = title ?? string.Empty;
            if (ContainsAny(text, "مدیر", "director", "head", "chief"))
                return 5;
            if (ContainsAny(text, "سرپرست", "lead", "ارشد", "senior"))
                return 4;
            if (ContainsAny(text, "کارشناس", "specialist"))
                return 3;
            return 3;
        }

        private static string GuessFamily(string text)
        {
            if (ContainsAny(text, "مدیر", "manager"))
                return JobFamilies.Management;
            if (ContainsAny(text, "فنی", "مهندس", "برنامه", "developer"))
                return JobFamilies.Technical;
            if (ContainsAny(text, "خدمات", "پشتیبانی"))
                return JobFamilies.Service;
            return JobFamilies.Administrative;
        }

        private static string GuessTrack(string text)
            => ContainsAny(text, "مدیر", "manager") ? CareerTracks.Management : CareerTracks.Specialist;

        private static bool ContainsAny(string text, params string[] terms)
            => terms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
    }
}
