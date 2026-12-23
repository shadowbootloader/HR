namespace HR.Services.Org
{
    /// <summary>عکس متصدی را پس از بارگذاری سند چارت مصوب روی پیش‌نویس نمایش می‌گذارد.</summary>
    public static class ApprovedChartVisualBinder
    {
        public static IReadOnlyDictionary<Guid, string?> PhotosByEmployee(OrgChartSnapshot snapshot)
        {
            if (snapshot == null)
                return new Dictionary<Guid, string?>();

            return snapshot.People
                .Where(person => !person.IsDeleted)
                .GroupBy(person => person.EmployeeId)
                .ToDictionary(group => group.Key, group => NullIfBlank(group.First().PhotoPath));
        }

        public static string? DepartmentLogo(OrgChartSnapshot snapshot, short departmentId)
            => snapshot?.Departments.FirstOrDefault(item => item.Id == departmentId)?.LogoPath;

        public static void AttachOccupantPhotos(
            IEnumerable<ApprovedChartSeatDraft> seats,
            IReadOnlyDictionary<Guid, string?> photosByEmployee)
        {
            if (seats == null)
                return;

            photosByEmployee ??= new Dictionary<Guid, string?>();
            foreach (var seat in seats)
            {
                if (seat.OccupantEmployeeId is Guid employeeId
                    && photosByEmployee.TryGetValue(employeeId, out var path))
                {
                    seat.OccupantPhotoPath = NullIfBlank(path);
                }
                else
                {
                    seat.OccupantPhotoPath = null;
                }
            }
        }

        private static string? NullIfBlank(string? value)
            => string.IsNullOrWhiteSpace(value) || value.Trim() == "—" ? null : value.Trim();
    }
}
