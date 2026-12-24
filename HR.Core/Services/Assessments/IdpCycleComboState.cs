namespace HR.Services.Assessments
{
    /// <summary>
    /// حفظ انتخاب چرخه ارزیابی فرم برنامه توسعه، بدون وابستگی به WPF.
    /// </summary>
    public static class IdpCycleComboState
    {
        public static IdpCycleComboBind PreserveSelection(
            IReadOnlyList<CareerLookupOption>? newCycles,
            CareerLookupOption? selected)
        {
            var options = newCycles ?? Array.Empty<CareerLookupOption>();
            if (selected == null)
                return new IdpCycleComboBind(options, null);

            var match = options.FirstOrDefault(item => item.Id == selected.Id);
            if (match != null)
                return new IdpCycleComboBind(options, match);

            var kept = options.Concat(new[] { selected }).ToList();
            return new IdpCycleComboBind(kept, selected);
        }

        public static CareerLookupOption? SelectForPlan(
            IReadOnlyList<CareerLookupOption>? boundCycles,
            Guid? evaluationCycleId)
        {
            var options = boundCycles ?? Array.Empty<CareerLookupOption>();
            return options.FirstOrDefault(item => item.Id == evaluationCycleId)
                ?? options.FirstOrDefault();
        }
    }

    public sealed class IdpCycleComboBind
    {
        public IdpCycleComboBind(IReadOnlyList<CareerLookupOption> options, CareerLookupOption? selected)
        {
            Options = options;
            Selected = selected;
        }

        public IReadOnlyList<CareerLookupOption> Options { get; }
        public CareerLookupOption? Selected { get; }
    }
}
