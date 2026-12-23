using HR.Data;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Ai
{
    /// <summary>
    /// منطق صفحه هوش مصنوعی: تنظیمات اتصال، استخراج رزومه و تطبیق نقش.
    /// هر عملیات زمینه را از factory می‌سازد و در نبود مدل به منطق داخلی برمی‌گردد.
    /// </summary>
    public sealed class AiWorkspaceService
    {
        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly AiOrchestratorService _orchestrator;
        private readonly ResumeExtractionService _resume;
        private readonly RoleFitWorkspaceService _roleFit;

        public AiWorkspaceService(
            IDbContextFactory<PersonnelDbContext> factory,
            AiOrchestratorService? orchestrator = null,
            AiLocalStore? store = null,
            IAiProvider? provider = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            var localStore = store ?? orchestrator?.Store ?? new AiLocalStore();
            _orchestrator = orchestrator ?? new AiOrchestratorService(localStore, provider);
            _resume = new ResumeExtractionService(_factory, _orchestrator, localStore);
            _roleFit = new RoleFitWorkspaceService(_factory, _orchestrator, localStore);
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.AiWorkspaceConfigure);

        public AiConnectionSettings LoadSettings()
        {
            AccessGuard.RequireAuthenticated();
            return _orchestrator.LoadSettings();
        }

        public void SaveSettings(AiConnectionSettings settings)
        {
            AccessGuard.RequirePermission(PermissionKeys.AiWorkspaceConfigure);
            _orchestrator.SaveSettings(settings);
        }

        public Task<AiConnectionStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            return _orchestrator.GetStatusAsync(cancellationToken);
        }

        public Task<AiConnectionStatus> TestConnectionAsync(
            AiConnectionSettings settings,
            CancellationToken cancellationToken = default)
        {
            AccessGuard.RequireAuthenticated();
            return _orchestrator.TestConnectionAsync(settings, cancellationToken);
        }

        public Task<IReadOnlyList<EmployeeLookupOption>> ListEmployeesAsync(CancellationToken cancellationToken = default)
            => _roleFit.ListEmployeesAsync(cancellationToken);

        public Task<IReadOnlyList<RoleFitLookupOption>> ListJobProfilesAsync(CancellationToken cancellationToken = default)
            => _roleFit.ListJobProfilesAsync(cancellationToken);

        public Task<IReadOnlyList<RoleFitLookupOption>> ListOrgPositionsAsync(CancellationToken cancellationToken = default)
            => _roleFit.ListOrgPositionsAsync(cancellationToken);

        public Task<ResumeExtractionResult> ExtractResumeAsync(
            Guid employeeId,
            string filePath,
            CancellationToken cancellationToken = default)
            => _resume.ExtractFromFileAsync(employeeId, filePath, cancellationToken);

        public Task<ResumeApplyResult> ApplyResumeSkillsAsync(
            Guid employeeId,
            IReadOnlyList<ResumeSkillItem> approved,
            CancellationToken cancellationToken = default)
            => _resume.ApplyApprovedAsync(employeeId, approved, cancellationToken);

        public Task<RoleCompetencyInferenceResult> InferJobProfileAsync(
            Guid jobProfileId,
            CancellationToken cancellationToken = default)
            => _roleFit.InferForJobProfileAsync(jobProfileId, includeAiSuggestions: true, cancellationToken);

        public Task<RoleCompetencyInferenceResult> InferOrgPositionAsync(
            Guid orgPositionId,
            CancellationToken cancellationToken = default)
            => _roleFit.InferForOrgPositionAsync(orgPositionId, includeAiSuggestions: true, cancellationToken);

        public Task<RoleFitRankingResult> RankCandidatesAsync(
            Guid jobProfileId,
            CancellationToken cancellationToken = default)
            => _roleFit.RankCandidatesAsync(jobProfileId, topN: 10, includeAiNarrative: true, cancellationToken);

        public Task ApplyRoleSuggestionsAsync(
            Guid jobProfileId,
            IReadOnlyList<InferredCompetencyRequirement> suggestions,
            CancellationToken cancellationToken = default)
            => _roleFit.ApplySuggestionsToJobProfileAsync(jobProfileId, suggestions, cancellationToken);
    }
}
