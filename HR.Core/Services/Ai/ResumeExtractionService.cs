using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Ai
{
    /// <summary>
    /// استخراج مهارت از رزومه. اگر مدل در دسترس باشد پیشنهاد ساخت‌یافته می‌گیرد،
    /// وگرنه پارسر داخلی روی کاتالوگ شایستگی کار می‌کند. ثبت نهایی فقط پس از تأیید انسان است.
    /// </summary>
    public sealed class ResumeExtractionService : IResumeExtractorService
    {
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string NothingSelectedMessage = "حداقل یک مهارت تأییدشده لازم است.";
        public const string VerifiedWithoutEvidenceMessage = "برای تأیید مهارت، نوع شاهد و نقل‌قول یا نشانی مرجع لازم است. گواهی اجباری نیست.";
        public const string UngroundedOverrideMessage = "نقل‌قول تأییدنشده هوش مصنوعی فقط با یادداشت بازبینی انسانی قابل تأیید است.";
        public const string UnknownCompetencyMessage = "کد شایستگی ناشناخته است و بدون بازبینی انسانی قابل تأیید خودکار نیست.";
        public const string AutoApprovalBlockedMessage = "برخی ردیف‌ها نقل‌قول نامنطبق یا کد شایستگی ناشناخته دارند. ابتدا بازبینی کنید.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly AiOrchestratorService _orchestrator;
        private readonly AiLocalStore _store;
        private readonly AssessmentEvidenceService _evidence;

        public ResumeExtractionService(
            IDbContextFactory<PersonnelDbContext> factory,
            AiOrchestratorService? orchestrator = null,
            AiLocalStore? store = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _store = store ?? orchestrator?.Store ?? new AiLocalStore();
            _orchestrator = orchestrator ?? new AiOrchestratorService(_store);
            _evidence = new AssessmentEvidenceService(_factory);
        }

        public async Task<ResumeExtractionResult> ExtractFromFileAsync(
            Guid employeeId,
            string filePath,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await EnsureEmployeeExistsAsync(employeeId, cancellationToken).ConfigureAwait(false);

            var raw = await ResumeTextExtractor.ExtractAsync(filePath, cancellationToken).ConfigureAwait(false);
            var catalog = await LoadCatalogAsync(cancellationToken).ConfigureAwait(false);
            var result = await ExtractCoreAsync(employeeId, raw, catalog, cancellationToken).ConfigureAwait(false);
            result.FileName = Path.GetFileName(filePath);
            AppLog.Info("resume.extract.file", "استخراج رزومه از فایل انجام شد.", new Dictionary<string, string?>
            {
                ["employeeId"] = employeeId.ToString("D"),
                ["usedAi"] = result.UsedAi.ToString(),
                ["skillCount"] = result.Skills.Count.ToString()
            });
            return result;
        }

        public ResumeExtractionResult ExtractFromText(
            Guid employeeId,
            string rawText,
            IReadOnlyList<CompetencyRecord> catalog)
        {
            var parsed = LocalResumeParser.Parse(rawText, catalog);
            parsed.EmployeeId = employeeId;
            LocalResumeParser.MapCatalog(parsed, catalog);
            return parsed;
        }

        public async Task<ResumeApplyResult> ApplyApprovedAsync(
            Guid employeeId,
            IReadOnlyList<ResumeSkillItem> approved,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequirePeopleManagement();
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            ArgumentNullException.ThrowIfNull(approved);

            var selected = approved
                .Where(item => item.Selected && !string.IsNullOrWhiteSpace(item.Name))
                .Select(NormalizeSkill)
                .Where(item => item.VerificationStatus != SkillVerificationStatuses.Rejected)
                .ToList();
            if (selected.Count == 0)
                throw new InvalidOperationException(NothingSelectedMessage);

            foreach (var skill in selected)
                EnsurePersistable(skill);

            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);
            AccessGuard.RequirePeopleManagement();

            var employee = await db.Employees
                .Include(item => item.Abilities)
                .FirstOrDefaultAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);

            var levels = await db.SkillLevels.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
            if (levels.Count == 0)
                throw new InvalidOperationException("سطح مهارت در سامانه تعریف نشده است.");

            var savedAbilities = 0;
            var savedVerified = 0;
            var savedClaimed = 0;
            foreach (var skill in selected)
            {
                var title = TrimTitle(skill.Name);
                var ability = await db.AbilitiesLookup.FirstOrDefaultAsync(
                    item => item.Title == title,
                    cancellationToken).ConfigureAwait(false);
                if (ability == null)
                {
                    ability = new Ability { Title = title };
                    db.AbilitiesLookup.Add(ability);
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                var skillLevelId = MapSkillLevel(skill.ProficiencyLevel, levels);
                var statusLabel = SkillVerificationStatuses.ToPersian(skill.VerificationStatus);
                var description = TrimDescription(statusLabel + " · رزومه · " + skill.Category);
                var existing = employee.Abilities.FirstOrDefault(item => item.AbilityId == ability.AbilityId);
                if (existing == null)
                {
                    db.EmployeeAbilities.Add(new EmployeeAbility
                    {
                        EmployeeAbilityId = Guid.NewGuid(),
                        EmployeeId = employeeId,
                        AbilityId = ability.AbilityId,
                        SkillLevelId = skillLevelId,
                        Description = description
                    });
                    savedAbilities++;
                }
                else
                {
                    existing.SkillLevelId = skillLevelId;
                    existing.Description = description;
                    savedAbilities++;
                }

                if (skill.VerificationStatus == SkillVerificationStatuses.Verified)
                    savedVerified++;
                else
                    savedClaimed++;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            var savedEvidence = 0;
            foreach (var skill in selected.Where(item => item.VerificationStatus == SkillVerificationStatuses.Verified))
            {
                var recorded = await _evidence.RecordEvidenceAsync(
                    employeeId,
                    skill.EvidenceType!,
                    TrimEvidenceTitle(skill.Name),
                    competencyId: skill.CompetencyId,
                    description: BuildEvidenceDescription(skill),
                    referencePathOrUrl: TrimReference(skill.ReferencePathOrUrl)).ConfigureAwait(false);
                await _evidence.VerifyEvidenceAsync(
                    recorded.Id,
                    EvidenceVerificationStatuses.Verified).ConfigureAwait(false);
                savedEvidence++;
            }

            var cache = selected.Select(item => new ResumeApprovedSkillRecord
            {
                EmployeeId = employeeId,
                Name = item.Name,
                Category = item.Category,
                ProficiencyLevel = item.ProficiencyLevel,
                CompetencyCode = item.CompetencyCode,
                VerificationStatus = item.VerificationStatus,
                EvidenceType = item.EvidenceType,
                ApprovedAtUtc = DateTime.UtcNow
            }).ToList();
            _store.SaveApprovedSkills(employeeId, cache);

            AppLog.Info("resume.apply", "مهارت‌های بازبینی‌شده در پرونده ثبت شد.", new Dictionary<string, string?>
            {
                ["employeeId"] = employeeId.ToString("D"),
                ["savedAbilities"] = savedAbilities.ToString(),
                ["savedVerified"] = savedVerified.ToString(),
                ["savedClaimed"] = savedClaimed.ToString(),
                ["savedEvidence"] = savedEvidence.ToString()
            });

            return new ResumeApplyResult
            {
                SavedAbilities = savedAbilities,
                SavedCompetencyLinks = selected.Count(item => !string.IsNullOrWhiteSpace(item.CompetencyCode)),
                SavedEvidence = savedEvidence,
                SavedClaimed = savedClaimed,
                SavedVerified = savedVerified,
                Message = savedVerified > 0
                    ? "مهارت‌های تأییدشده با شاهد در پرونده ثبت شد. موارد خوداظهاری جداگانه مشخص ماندند."
                    : "مهارت‌های خوداظهاری در پرونده ثبت شد. برای وزن کامل رتبه‌بندی، شاهد لازم است."
            };
        }

        public static void EnsurePersistable(ResumeSkillItem skill)
        {
            ArgumentNullException.ThrowIfNull(skill);
            if (skill.VerificationStatus != SkillVerificationStatuses.Verified)
                return;

            if (string.IsNullOrWhiteSpace(skill.EvidenceType) || !EvidenceTypes.IsDefined(skill.EvidenceType))
                throw new InvalidOperationException(VerifiedWithoutEvidenceMessage);

            var hasReference = !string.IsNullOrWhiteSpace(skill.ReferencePathOrUrl)
                || !string.IsNullOrWhiteSpace(skill.EvidenceQuote)
                || !string.IsNullOrWhiteSpace(skill.ReviewNote);
            if (!hasReference)
                throw new InvalidOperationException(VerifiedWithoutEvidenceMessage);

            if (!string.IsNullOrWhiteSpace(skill.ReferencePathOrUrl))
            {
                var referenceError = AssessmentEvidenceExecutionWorkspaceService.ValidateReferencePathOrUrl(skill.ReferencePathOrUrl);
                if (referenceError != null)
                    throw new InvalidOperationException(referenceError);
            }

            if (skill.UnknownCompetency && !skill.HumanOverride)
                throw new InvalidOperationException(UnknownCompetencyMessage);

            var aiUngrounded = string.Equals(skill.Source, ResumeSkillSources.Ai, StringComparison.Ordinal)
                && !skill.QuoteVerified;
            if (aiUngrounded && !skill.HumanOverride)
                throw new InvalidOperationException(UngroundedOverrideMessage);
            if (aiUngrounded && string.IsNullOrWhiteSpace(skill.ReviewNote))
                throw new InvalidOperationException(UngroundedOverrideMessage);
        }

        public static void EnsureAutoApprovalAllowed(IEnumerable<ResumeSkillItem> skills)
        {
            if (skills.Any(item => item.Selected
                && item.VerificationStatus != SkillVerificationStatuses.Rejected
                && item.BlocksAutoApproval))
            {
                throw new InvalidOperationException(AutoApprovalBlockedMessage);
            }
        }

        private async Task<ResumeExtractionResult> ExtractCoreAsync(
            Guid employeeId,
            string raw,
            IReadOnlyList<CompetencyRecord> catalog,
            CancellationToken cancellationToken)
        {
            var local = ExtractFromText(employeeId, raw, catalog);
            if (!_orchestrator.CanUseModel)
                return local;

            var catalogText = string.Join("، ", catalog.Select(item => item.Code + "=" + item.Title));
            var prompt =
                "از متن رزومه فقط مهارت‌های مرتبط با شغل را استخراج کن و فقط JSON معتبر برگردان. " +
                "ویژگی‌های شخصی حساس مانند سن، جنسیت، محل زندگی، ملیت، مذهب، وضعیت تأهل یا عکس را استخراج نکن. " +
                "کلیدها: technicalSkills, softSkills, suggestedCompetencies, experience, education, certifications, summary. " +
                "هر مهارت باید name، level بین ۱ تا ۵، evidenceQuote دقیقاً نقل‌شده از متن، sourceSection، " +
                "confidenceLevel فقط یکی از Low یا Medium یا High، evidenceType در صورت وجود، و referencePathOrUrl اختیاری داشته باشد. " +
                "عدد اطمینان ۰ تا ۱۰۰ نفرست. نقل‌قول باید عیناً در متن رزومه باشد. " +
                "suggestedCompetencies باید با این کاتالوگ سازمان نگاشت شود: " +
                catalogText + "\n\nرزومه:\n" + Truncate(raw, 8000);

            var ai = await _orchestrator.TryCompleteAsync(
                new AiChatRequest
                {
                    Messages = new[]
                    {
                        new AiChatMessage
                        {
                            Role = "system",
                            Content = "You extract only job-relevant HR resume skills with exact quotes from the source text. Never extract age, gender, location, nationality, religion, marital status, or photos. Reply with JSON only. Persian or English is accepted. confidenceLevel must be Low, Medium, or High."
                        },
                        new AiChatMessage { Role = "user", Content = prompt }
                    }
                },
                cancellationToken).ConfigureAwait(false);

            if (!ai.Succeeded)
            {
                local.Warning = "مدل در دسترس نبود؛ استخراج با منطق داخلی انجام شد.";
                return local;
            }

            var payload = AiJson.TryDeserialize<AiResumePayload>(ai.Content);
            if (payload == null)
            {
                local.Warning = "پاسخ مدل قابل خواندن نبود؛ استخراج با منطق داخلی انجام شد.";
                return local;
            }

            var merged = new ResumeExtractionResult
            {
                EmployeeId = employeeId,
                RawText = raw,
                UsedAi = true,
                SourceLabel = "هوش مصنوعی + بازبینی انسانی",
                DraftSource = ResumeSkillSources.Ai,
                Summary = string.IsNullOrWhiteSpace(payload.Summary) ? local.Summary : payload.Summary.Trim()
            };

            AddAiSkills(merged, payload.TechnicalSkills, ResumeSkillCategories.Technical, raw);
            AddAiSkills(merged, payload.SoftSkills, ResumeSkillCategories.Soft, raw);
            AddAiSkills(merged, payload.SuggestedCompetencies, ResumeSkillCategories.Competency, raw);
            foreach (var skill in local.Skills)
            {
                if (merged.Skills.Any(item => string.Equals(item.Name, skill.Name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                merged.Skills.Add(skill);
            }

            merged.Experience.AddRange(payload.Experience?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()) ?? local.Experience);
            merged.Education.AddRange(payload.Education?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()) ?? local.Education);
            merged.Certifications.AddRange(payload.Certifications?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()) ?? local.Certifications);
            if (merged.Experience.Count == 0)
                merged.Experience.AddRange(local.Experience);
            if (merged.Education.Count == 0)
                merged.Education.AddRange(local.Education);
            if (merged.Certifications.Count == 0)
                merged.Certifications.AddRange(local.Certifications);

            LocalResumeParser.MapCatalog(merged, catalog);
            if (merged.HasGroundingWarnings)
                merged.Warning = "برخی نقل‌قول‌ها در متن رزومه پیدا نشد یا کد شایستگی ناشناخته است. تأیید خودکار مسدود است تا بازبینی انسانی انجام شود.";
            return merged;
        }

        private async Task<IReadOnlyList<CompetencyRecord>> LoadCatalogAsync(CancellationToken cancellationToken)
        {
            var service = new CompetencyService(_factory);
            return await service.ListAsync(includeInactive: false).ConfigureAwait(false);
        }

        private async Task EnsureEmployeeExistsAsync(Guid employeeId, CancellationToken cancellationToken)
        {
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);
            if (!await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException(MissingEmployeeMessage);
        }

        private static void AddAiSkills(ResumeExtractionResult result, List<AiResumeSkillPayload>? items, string category, string raw)
        {
            if (items == null)
                return;

            foreach (var item in items)
            {
                var name = (item.Name ?? item.Title ?? string.Empty).Trim();
                if (name.Length == 0)
                    continue;
                var level = item.Level ?? item.Proficiency ?? 3;
                var quote = FirstNonEmpty(item.EvidenceQuote, item.Quote);
                var skill = new ResumeSkillItem
                {
                    Selected = true,
                    Name = name,
                    Category = category,
                    ProficiencyLevel = Math.Clamp(level, 1, 5),
                    OriginalAiLevel = Math.Clamp(level, 1, 5),
                    CompetencyCode = string.IsNullOrWhiteSpace(item.Code) ? null : item.Code.Trim(),
                    Source = ResumeSkillSources.Ai,
                    EvidenceQuote = quote,
                    SourceSection = FirstNonEmpty(item.SourceSection, item.Section),
                    EvidenceType = EvidenceTypes.IsDefined(item.EvidenceType) ? item.EvidenceType : null,
                    ReferencePathOrUrl = FirstNonEmpty(item.ReferencePathOrUrl, item.Reference),
                    ConfidenceLevel = MapAiConfidence(item),
                    VerificationStatus = SkillVerificationStatuses.Claimed
                };
                ResumeGroundingCheck.Apply(skill, raw);
                if (!skill.QuoteVerified)
                    skill.ConfidenceLevel = SkillConfidenceLevels.Low;
                result.Skills.Add(skill);
            }
        }

        private static string MapAiConfidence(AiResumeSkillPayload item)
        {
            if (!string.IsNullOrWhiteSpace(item.ConfidenceLevel))
                return SkillConfidenceLevels.Normalize(item.ConfidenceLevel);
            if (!string.IsNullOrWhiteSpace(item.Confidence))
                return SkillConfidenceLevels.Normalize(item.Confidence);
            if (item.ConfidenceScore is int score)
                return SkillConfidenceLevels.FromLegacyNumber(score);
            return SkillConfidenceLevels.Medium;
        }

        private static ResumeSkillItem NormalizeSkill(ResumeSkillItem item)
            => new()
            {
                Selected = true,
                Name = item.Name.Trim(),
                Category = string.IsNullOrWhiteSpace(item.Category) ? ResumeSkillCategories.Technical : item.Category.Trim(),
                ProficiencyLevel = Math.Clamp(item.ProficiencyLevel, 1, 5),
                CompetencyCode = string.IsNullOrWhiteSpace(item.CompetencyCode) ? null : item.CompetencyCode.Trim(),
                CompetencyId = item.CompetencyId,
                Source = ResumeSkillSources.Normalize(item.Source),
                EvidenceType = string.IsNullOrWhiteSpace(item.EvidenceType) ? null : item.EvidenceType.Trim(),
                EvidenceQuote = string.IsNullOrWhiteSpace(item.EvidenceQuote) ? null : item.EvidenceQuote.Trim(),
                SourceSection = string.IsNullOrWhiteSpace(item.SourceSection) ? null : item.SourceSection.Trim(),
                ReferencePathOrUrl = string.IsNullOrWhiteSpace(item.ReferencePathOrUrl) ? null : item.ReferencePathOrUrl.Trim(),
                ConfidenceLevel = SkillConfidenceLevels.Normalize(item.ConfidenceLevel),
                QuoteVerified = item.QuoteVerified,
                VerificationStatus = SkillVerificationStatuses.Normalize(item.VerificationStatus),
                OriginalAiLevel = item.OriginalAiLevel,
                ReviewNote = string.IsNullOrWhiteSpace(item.ReviewNote) ? null : item.ReviewNote.Trim(),
                RejectReason = string.IsNullOrWhiteSpace(item.RejectReason) ? null : item.RejectReason.Trim(),
                UnknownCompetency = item.UnknownCompetency,
                HumanOverride = item.HumanOverride
            };

        private static byte MapSkillLevel(int proficiency, IReadOnlyList<SkillLevel> levels)
        {
            byte desired = proficiency switch
            {
                <= 2 => 1,
                3 => 2,
                4 => 3,
                _ => 4
            };

            if (levels.Any(item => item.SkillLevelId == desired))
                return desired;
            return levels.OrderBy(item => item.SkillLevelId).Select(item => item.SkillLevelId).FirstOrDefault();
        }

        private static string BuildEvidenceDescription(ResumeSkillItem skill)
        {
            var parts = new List<string> { "تأیید مهارت " + skill.Name };
            if (!string.IsNullOrWhiteSpace(skill.EvidenceQuote))
                parts.Add("نقل‌قول: " + skill.EvidenceQuote);
            if (!string.IsNullOrWhiteSpace(skill.ReviewNote))
                parts.Add("یادداشت: " + skill.ReviewNote);
            if (!string.IsNullOrWhiteSpace(skill.SourceSection))
                parts.Add("بخش: " + skill.SourceSection);
            var text = string.Join(" | ", parts);
            return text.Length <= 2000 ? text : text[..2000];
        }

        private static string TrimTitle(string name)
        {
            var title = name.Trim();
            return title.Length <= 100 ? title : title[..100];
        }

        private static string TrimEvidenceTitle(string name)
        {
            var title = "مهارت: " + name.Trim();
            return title.Length <= 200 ? title : title[..200];
        }

        private static string? TrimReference(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var trimmed = value.Trim();
            return trimmed.Length <= 500 ? trimmed : trimmed[..500];
        }

        private static string TrimDescription(string value)
            => value.Length <= 500 ? value : value[..500];

        private static string Truncate(string value, int max)
            => value.Length <= max ? value : value[..max];

        private static string? FirstNonEmpty(params string?[] values)
            => values.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item))?.Trim();
    }
}
