namespace HR.Services.Org
{
    public static class ApprovedChartExport
    {
        public const string NoApprovedChartMessage = "چارت مصوبی برای خروجی وجود ندارد.";

        public static async Task<IReadOnlyList<OrgChartDocument>> LoadAllApprovedAsync(
            IApprovedOrgChartService service,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(service);
            var summary = await service.GetVacancySummaryAsync(ct);
            var charts = new List<OrgChartDocument>();
            foreach (var row in summary.Where(item => item.HasApprovedChart).OrderBy(item => item.DepartmentTitle, StringComparer.CurrentCulture))
            {
                var document = await service.GetApprovedAsync(row.DepartmentId, ct);
                if (document != null)
                    charts.Add(document);
            }

            return charts;
        }
    }
}
