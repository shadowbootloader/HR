namespace HR.Services.Org
{
    /// <summary>نسخهٔ قابل ویرایش یک پست. فیلدهای متصدی فقط برای نمایش‌اند.</summary>
    public sealed class ApprovedChartSeatDraft
    {
        public Guid SeatId { get; set; }
        public string Title { get; set; } = string.Empty;
        public Guid? ReportsToSeatId { get; set; }
        public Guid? JobProfileId { get; set; }
        public string? JobProfileTitle { get; set; }
        public string? Description { get; set; }
        public int SortOrder { get; set; }
        public Guid? OccupantEmployeeId { get; set; }
        public string? OccupantName { get; set; }

        public bool IsVacant => OccupantEmployeeId == null;

        public ApprovedChartSeatDraft Clone() => new()
        {
            SeatId = SeatId,
            Title = Title,
            ReportsToSeatId = ReportsToSeatId,
            JobProfileId = JobProfileId,
            JobProfileTitle = JobProfileTitle,
            Description = Description,
            SortOrder = SortOrder,
            OccupantEmployeeId = OccupantEmployeeId,
            OccupantName = OccupantName
        };

        public OrgChartSeat ToContract() => new()
        {
            SeatId = SeatId,
            Title = Title,
            ReportsToSeatId = ReportsToSeatId,
            JobProfileId = JobProfileId,
            JobProfileTitle = JobProfileTitle,
            Description = Description,
            SortOrder = SortOrder,
            OccupantEmployeeId = OccupantEmployeeId,
            OccupantName = OccupantName
        };

        public static ApprovedChartSeatDraft From(OrgChartSeat seat) => new()
        {
            SeatId = seat.SeatId,
            Title = seat.Title ?? string.Empty,
            ReportsToSeatId = seat.ReportsToSeatId,
            JobProfileId = seat.JobProfileId,
            JobProfileTitle = seat.JobProfileTitle,
            Description = seat.Description,
            SortOrder = seat.SortOrder,
            OccupantEmployeeId = seat.OccupantEmployeeId,
            OccupantName = seat.OccupantName
        };

        public static List<ApprovedChartSeatDraft> CloneAll(IEnumerable<ApprovedChartSeatDraft> seats)
            => seats.Select(item => item.Clone()).ToList();
    }
}
