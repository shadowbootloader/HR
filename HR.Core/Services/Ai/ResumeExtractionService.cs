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

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly AiOrchestratorService _orchestrator;
        private readonly AiLocalStore _store;

        public ResumeExtractionService(
            IDbContextFactory<PersonnelDbContext> factory,
            AiOrchestratorService? orchestrator = null,
            AiLocalStore? store = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _store = store ?? orchestrator?.Store ?? new AiLocalStore();
            _orchestrator = orchestrator ?? new AiOrchestratorService(_store);
        }

        public Task<ResumeExtractionResult> ExtractFromFileAsync(
            Guid employeeId,
            string filePath,
            CancellationToken cancellationToken = default)
            => EncryptedAudit.WatchAsync(
                "Ai.Resume",
                "ExtractFromFile",
                "Employee",
                () => ExtractFromFileCoreAsync(employeeId, filePath, cancellationToken),
                employeeId.ToString(),
                new Dictionary<string, string> { ["hasFile"] = string.IsNullOrWhiteSpace(filePath) ? "false" : "true" });

        private async Task<ResumeExtractionResult> ExtractFromFileCoreAsync(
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
            AccessGuard.RequirePermission(PermissionKeys.AiWorkspaceUse);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            ArgumentNullException.ThrowIfNull(approved);

            var selected = approved
                .Where(item => item.Selected && !string.IsNullOrWhiteSpace(item.Name))
                .Select(NormalizeSkill)
                .ToList();
            if (selected.Count == 0)
                throw new InvalidOperationException(NothingSelectedMessage);

            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);
            AccessGuard.RequirePermission(PermissionKeys.AiWorkspaceUse);

            var employee = await db.Employees
                .Include(item => item.Abilities)
                .FirstOrDefaultAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);

            var levels = await db.SkillLevels.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
            if (levels.Count == 0)
                throw new InvalidOperationException("سطح مهارت در سامانه تعریف نشده است.");

            var savedAbilities = 0;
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
                var existing = employee.Abilities.FirstOrDefault(item => item.AbilityId == ability.AbilityId);
                if (existing == null)
                {
                    db.EmployeeAbilities.Add(new EmployeeAbility
                    {
                        EmployeeAbilityId = Guid.NewGuid(),
                        EmployeeId = employeeId,
                        AbilityId = ability.AbilityId,
                        SkillLevelId = skillLevelId,
                        Description = TrimDescription("رزومه · " + skill.Category)
                    });
                    savedAbilities++;
                }
                else
                {
                    existing.SkillLevelId = skillLevelId;
                    existing.Description = TrimDescription("رزومه · " + skill.Category);
                    savedAbilities++;
                }
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            var cache = selected.Select(item => new ResumeApprovedSkillRecord
            {
                EmployeeId = employeeId,
                Name = item.Name,
                Category = item.Category,
                ProficiencyLevel = item.ProficiencyLevel,
                CompetencyCode = item.CompetencyCode,
                ApprovedAtUtc = DateTime.UtcNow
            }).ToList();
            _store.SaveApprovedSkills(employeeId, cache);

            return new ResumeApplyResult
            {
                SavedAbilities = savedAbilities,
                SavedCompetencyLinks = selected.Count(item => !string.IsNullOrWhiteSpace(item.CompetencyCode)),
                Message = "مهارت‌های تأییدشده در پرونده کارمند ثبت شد."
            };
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
                "از متن رزومه زیر مهارت‌ها را استخراج کن و فقط JSON معتبر برگردان. کلیدها: " +
                "technicalSkills, softSkills, suggestedCompetencies, experience, education, certifications, summary. " +
                "هر مهارت name و level بین ۱ تا ۵ دارد. suggestedCompetencies باید با این کاتالوگ سازمان نگاشت شود: " +
                catalogText + "\n\nرزومه:\n" + Truncate(raw, 8000);

            var ai = await _orchestrator.TryCompleteAsync(
                new AiChatRequest
                {
                    Messages = new[]
                    {
                        new AiChatMessage { Role = "system", Content = "You extract HR resume skills. Reply with JSON only. Persian or English is accepted." },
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
                Summary = string.IsNullOrWhiteSpace(payload.Summary) ? local.Summary : payload.Summary.Trim()
            };

            AddAiSkills(merged, payload.TechnicalSkills, ResumeSkillCategories.Technical);
            AddAiSkills(merged, payload.SoftSkills, ResumeSkillCategories.Soft);
            AddAiSkills(merged, payload.SuggestedCompetencies, ResumeSkillCategories.Competency);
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

        private static void AddAiSkills(ResumeExtractionResult result, List<AiResumeSkillPayload>? items, string category)
        {
            if (items == null)
                return;

            foreach (var item in items)
            {
                var name = (item.Name ?? item.Title ?? string.Empty).Trim();
                if (name.Length == 0)
                    continue;
                var level = item.Level ?? item.Proficiency ?? 3;
                result.Skills.Add(new ResumeSkillItem
                {
                    Selected = true,
                    Name = name,
                    Category = category,
                    ProficiencyLevel = Math.Clamp(level, 1, 5),
                    CompetencyCode = string.IsNullOrWhiteSpace(item.Code) ? null : item.Code.Trim()
                });
            }
        }

        private static ResumeSkillItem NormalizeSkill(ResumeSkillItem item)
            => new()
            {
                Selected = true,
                Name = item.Name.Trim(),
                Category = string.IsNullOrWhiteSpace(item.Category) ? ResumeSkillCategories.Technical : item.Category.Trim(),
                ProficiencyLevel = Math.Clamp(item.ProficiencyLevel, 1, 5),
                CompetencyCode = string.IsNullOrWhiteSpace(item.CompetencyCode) ? null : item.CompetencyCode.Trim(),
                CompetencyId = item.CompetencyId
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

        private static string TrimTitle(string name)
        {
            var title = name.Trim();
            return title.Length <= 100 ? title : title[..100];
        }

        private static string TrimDescription(string value)
            => value.Length <= 500 ? value : value[..500];

        private static string Truncate(string value, int max)
            => value.Length <= max ? value : value[..max];
    }
}
