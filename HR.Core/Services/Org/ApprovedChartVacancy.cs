namespace HR.Services.Org
{
    public sealed class VacancyDepartmentCard
    {
        public short DepartmentId { get; init; }
        public string DepartmentTitle { get; init; } = string.Empty;
        public bool HasApprovedChart { get; init; }
        public int ApprovedSeats { get; init; }
        public int VacantSeats { get; init; }
        public string CountLabel { get; init; } = string.Empty;
    }

    public sealed class VacancyBoardModel
    {
        public IReadOnlyList<VacancyDepartmentCard> Departments { get; init; } = Array.Empty<VacancyDepartmentCard>();
        public IReadOnlyList<VacantSeatRow> Vacancies { get; init; } = Array.Empty<VacantSeatRow>();
        public int OrganizationVacantSeats { get; init; }
        public int DepartmentsWithoutApprovedChart { get; init; }
        public string OrganizationLabel { get; init; } = string.Empty;
    }

    /// <summary>فیلتر فقط‌خالی و برچسب شمارش؛ واحد بدون چارت مصوب صفر نشان داده نمی‌شود.</summary>
    public static class ApprovedChartVacancy
    {
        public const string MissingApprovedChartLabel = "چارت مصوب ندارد";
        public const string VacantBadge = "خالی";
        public const string VacantMark = "▢ خالی";

        public static OrgBox FilterVacantOnly(OrgBox root)
        {
            var filtered = FilterNode(root);
            return filtered ?? new OrgBox
            {
                Title = root.Title,
                Subtitle = "جایگاه خالی در این نما نیست",
                Kind = "empty"
            };
        }

        public static IReadOnlyList<ApprovedChartSeatDraft> FilterSeatsVacantOnly(IReadOnlyList<ApprovedChartSeatDraft> seats)
        {
            var byId = seats.ToDictionary(item => item.SeatId);
            var keep = new HashSet<Guid>();
            foreach (var seat in seats.Where(item => item.IsVacant))
            {
                var current = seat;
                var guard = new HashSet<Guid>();
                while (guard.Add(current.SeatId))
                {
                    keep.Add(current.SeatId);
                    if (current.ReportsToSeatId is not Guid parentId || !byId.TryGetValue(parentId, out var parent))
                        break;
                    current = parent;
                }
            }

            return seats.Where(item => keep.Contains(item.SeatId)).Select(item => item.Clone()).ToList();
        }

        public static VacancyBoardModel BuildBoard(
            IReadOnlyList<VacancySummaryRow> summary,
            IReadOnlyList<VacantSeatRow> vacancies)
        {
            var cards = summary
                .OrderBy(item => item.DepartmentTitle, StringComparer.CurrentCulture)
                .Select(item => new VacancyDepartmentCard
                {
                    DepartmentId = item.DepartmentId,
                    DepartmentTitle = item.DepartmentTitle,
                    HasApprovedChart = item.HasApprovedChart,
                    ApprovedSeats = item.ApprovedSeats,
                    VacantSeats = item.HasApprovedChart ? item.VacantSeats : 0,
                    CountLabel = item.HasApprovedChart
                        ? item.VacantSeats + " خالی از " + item.ApprovedSeats
                        : MissingApprovedChartLabel
                })
                .ToList();

            var vacant = cards.Where(item => item.HasApprovedChart).Sum(item => item.VacantSeats);
            var missing = cards.Count(item => !item.HasApprovedChart);
            var orgLabel = "کل سازمان: " + vacant + " جایگاه خالی";
            if (missing > 0)
                orgLabel += " · " + missing + " واحد بدون چارت مصوب";

            return new VacancyBoardModel
            {
                Departments = cards,
                Vacancies = vacancies,
                OrganizationVacantSeats = vacant,
                DepartmentsWithoutApprovedChart = missing,
                OrganizationLabel = orgLabel
            };
        }

        public static string SeatCaption(ApprovedChartSeatDraft seat)
        {
            if (!seat.IsVacant)
                return string.IsNullOrWhiteSpace(seat.OccupantName) ? "متصدی" : seat.OccupantName.Trim();
            return VacantMark;
        }

        private static OrgBox? FilterNode(OrgBox node)
        {
            var keptChildren = new List<OrgBox>();
            foreach (var child in node.Children)
            {
                var filtered = FilterNode(child);
                if (filtered != null)
                    keptChildren.Add(filtered);
            }

            var selfVacant = node.Kind == "vacant" || (node.PositionId != null && node.Kind == "vacant");
            if (!selfVacant && keptChildren.Count == 0)
                return null;

            var copy = new OrgBox
            {
                Title = node.Title,
                Subtitle = node.Subtitle,
                Kind = node.Kind,
                LogoPath = node.LogoPath,
                DepartmentId = node.DepartmentId,
                EmployeeId = node.EmployeeId,
                PositionId = node.PositionId
            };
            foreach (var child in keptChildren)
                copy.Children.Add(child);
            return copy;
        }
    }
}
