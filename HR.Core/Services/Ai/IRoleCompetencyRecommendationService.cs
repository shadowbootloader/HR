namespace HR.Services.Ai
{
    public interface IRoleCompetencyRecommendationService
    {
        Task<RoleCompetencyInferenceResult> InferForJobProfileAsync(
            Guid jobProfileId,
            bool includeAiSuggestions = true,
            CancellationToken cancellationToken = default);

        Task<RoleCompetencyInferenceResult> InferForOrgPositionAsync(
            Guid orgPositionId,
            bool includeAiSuggestions = true,
            CancellationToken cancellationToken = default);

        Task<RoleFitRankingResult> RankCandidatesAsync(
            Guid jobProfileId,
            int topN = 10,
            bool includeAiNarrative = true,
            CancellationToken cancellationToken = default);

        Task ApplySuggestionsToJobProfileAsync(
            Guid jobProfileId,
            IReadOnlyList<InferredCompetencyRequirement> suggestions,
            CancellationToken cancellationToken = default);
    }
}
