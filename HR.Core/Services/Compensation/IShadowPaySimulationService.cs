namespace HR.Services.Compensation
{
    /// <summary>
    /// شبیه‌سازی سایه حقوق. هیچ روشی روی این قرارداد حقوق، تصویر حقوق یا تاریخچه تعدیل را نمی‌نویسد.
    /// </summary>
    public interface IShadowPaySimulationService
    {
        Task<ShadowPayScenarioRecord> RunAsync(ShadowPayScenarioDraft draft, CancellationToken ct = default);

        Task<ShadowPayScenarioRecord> GetAsync(Guid scenarioId, CancellationToken ct = default);

        Task<IReadOnlyList<ShadowPayScenarioSummary>> ListAsync(
            Guid? evaluationCycleId = null,
            short? targetDepartmentId = null,
            CancellationToken ct = default);

        Task<ShadowPayScenarioComparison> CompareAsync(
            Guid baseScenarioId,
            Guid compareScenarioId,
            CancellationToken ct = default);

        Task<ShadowPayLookups> LoadLookupsAsync(CancellationToken ct = default);
    }
}
