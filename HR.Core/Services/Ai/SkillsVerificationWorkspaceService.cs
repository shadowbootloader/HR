using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Ai
{
    /// <summary>
    /// منطق قابل تست فرم بازبینی و راستی‌آزمایی مهارت با شاهد.
    /// گواهی اختیاری است؛ مهارت خودآموخته با نمونه کار، خروجی پروژه یا تأیید سرپرست ارتقا می‌یابد.
    /// </summary>
    public sealed class SkillsVerificationWorkspaceService
    {
        public const string MissingEmployeeMessage = "انتخاب کارمند الزامی است.";
        public const string MissingSkillNameMessage = "نام مهارت الزامی است.";
        public const string MissingRejectReasonMessage = "دلیل رد الزامی است.";
        public const string MissingEvidenceMessage = ResumeExtractionService.VerifiedWithoutEvidenceMessage;
        public const string InvalidLevelMessage = "سطح مهارت باید بین ۱ تا ۵ باشد.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly ResumeExtractionService _resume;

        public SkillsVerificationWorkspaceService(
            IDbContextFactory<PersonnelDbContext> factory,
            AiOrchestratorService? orchestrator = null,
            AiLocalStore? store = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            var localStore = store ?? orchestrator?.Store ?? new AiLocalStore();
            var ai = orchestrator ?? new AiOrchestratorService(localStore);
            _resume = new ResumeExtractionService(_factory, ai, localStore);
        }

        public static bool CanManage => AuthSession.Current?.CanManagePeople == true;

        public async Task<IReadOnlyList<EmployeeLookupOption>> ListEmployeesAsync(CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);

            var rows = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted)
                .OrderBy(item => item.LastName)
                .ThenBy(item => item.FirstName)
                .Select(item => new { item.EmployeeId, item.FirstName, item.LastName })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return rows.Select(item => new EmployeeLookupOption
            {
                Id = item.EmployeeId,
                Label = (item.FirstName + " " + item.LastName).Trim()
            }).ToList();
        }

        public async Task<ResumeExtractionResult> ExtractDraftAsync(
            Guid employeeId,
            string filePath,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            var result = await _resume.ExtractFromFileAsync(employeeId, filePath, cancellationToken).ConfigureAwait(false);
            AppLog.Info("skills.draft.extract", "پیش‌نویس مهارت برای بازبینی ساخته شد.", new Dictionary<string, string?>
            {
                ["employeeId"] = employeeId.ToString("D"),
                ["draftSource"] = result.DraftSource,
                ["warnings"] = result.HasGroundingWarnings.ToString()
            });
            return result;
        }

        public async Task<ResumeExtractionResult> CreateManualDraftAsync(
            Guid employeeId,
            string? reviewContext = null,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            await using var db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db).ConfigureAwait(false);
            var employee = await db.Employees.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && !item.IsDeleted)
                .Select(item => new { item.FirstName, item.LastName })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException(ResumeExtractionService.MissingEmployeeMessage);

            return new ResumeExtractionResult
            {
                EmployeeId = employeeId,
                UsedAi = false,
                DraftSource = ResumeSkillSources.Manual,
                SourceLabel = ResumeSkillSources.ToPersian(ResumeSkillSources.Manual),
                Summary = "ورود دستی مهارت برای " + (employee.FirstName + " " + employee.LastName).Trim()
                    + " · " + SkillsReviewContexts.ToPersian(reviewContext),
                RawText = string.Empty
            };
        }

        public ResumeSkillItem AddManualSkill(
            string name,
            string? category,
            int level,
            string? competencyCode = null)
        {
            AccessGuard.RequireAuthenticated();
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException(MissingSkillNameMessage);
            if (level < 1 || level > 5)
                throw new InvalidOperationException(InvalidLevelMessage);

            return new ResumeSkillItem
            {
                Selected = true,
                Name = name.Trim(),
                Category = string.IsNullOrWhiteSpace(category) ? ResumeSkillCategories.Technical : category.Trim(),
                ProficiencyLevel = level,
                CompetencyCode = string.IsNullOrWhiteSpace(competencyCode) ? null : competencyCode.Trim(),
                Source = ResumeSkillSources.Manual,
                ConfidenceLevel = SkillConfidenceLevels.Medium,
                VerificationStatus = SkillVerificationStatuses.Claimed,
                QuoteVerified = true
            };
        }

        public ResumeSkillItem VerifyWithEvidence(
            ResumeSkillItem skill,
            string evidenceType,
            string? evidenceQuote,
            string? referencePathOrUrl,
            string? reviewNote,
            string? rawText)
        {
            AccessGuard.RequirePeopleManagement();
            ArgumentNullException.ThrowIfNull(skill);
            if (string.IsNullOrWhiteSpace(evidenceType) || !ResumeGroundingCheck.IsSelfTaughtUpgradeType(evidenceType))
                throw new InvalidOperationException(AssessmentEvidenceService.InvalidEvidenceTypeMessage);

            if (skill.OriginalAiLevel == null
                && string.Equals(skill.Source, ResumeSkillSources.Ai, StringComparison.Ordinal))
                skill.OriginalAiLevel = skill.ProficiencyLevel;

            if (string.Equals(skill.Source, ResumeSkillSources.Ai, StringComparison.Ordinal)
                && skill.ProficiencyLevel != skill.OriginalAiLevel)
                skill.Source = ResumeSkillSources.AiEditedBySpecialist;

            skill.EvidenceType = evidenceType.Trim();
            if (!string.IsNullOrWhiteSpace(evidenceQuote))
                skill.EvidenceQuote = evidenceQuote.Trim();
            if (!string.IsNullOrWhiteSpace(referencePathOrUrl))
                skill.ReferencePathOrUrl = referencePathOrUrl.Trim();
            if (!string.IsNullOrWhiteSpace(reviewNote))
                skill.ReviewNote = reviewNote.Trim();

            ResumeGroundingCheck.Apply(skill, rawText);
            if (!skill.QuoteVerified && !string.IsNullOrWhiteSpace(skill.ReviewNote))
                skill.HumanOverride = true;

            var previous = skill.VerificationStatus;
            skill.VerificationStatus = SkillVerificationStatuses.Verified;
            try
            {
                ResumeExtractionService.EnsurePersistable(skill);
            }
            catch
            {
                skill.VerificationStatus = previous;
                throw;
            }
            AppLog.Info("skills.verify", "مهارت با شاهد تأیید شد.", new Dictionary<string, string?>
            {
                ["skill"] = skill.Name,
                ["evidenceType"] = skill.EvidenceType,
                ["source"] = skill.Source
            });
            return skill;
        }

        public ResumeSkillItem RejectWithReason(ResumeSkillItem skill, string reason)
        {
            AccessGuard.RequirePeopleManagement();
            ArgumentNullException.ThrowIfNull(skill);
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException(MissingRejectReasonMessage);

            skill.VerificationStatus = SkillVerificationStatuses.Rejected;
            skill.RejectReason = reason.Trim();
            skill.Selected = false;
            AppLog.Info("skills.reject", "مهارت رد شد.", new Dictionary<string, string?>
            {
                ["skill"] = skill.Name
            });
            return skill;
        }

        public void RefreshGrounding(ResumeExtractionResult draft)
        {
            ArgumentNullException.ThrowIfNull(draft);
            ResumeGroundingCheck.ApplyAll(draft);
        }

        public Task<ResumeApplyResult> ApplyToFileAsync(
            Guid employeeId,
            IReadOnlyList<ResumeSkillItem> skills,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequirePeopleManagement();
            ResumeExtractionService.EnsureAutoApprovalAllowed(skills);
            return _resume.ApplyApprovedAsync(employeeId, skills, cancellationToken);
        }
    }
}
