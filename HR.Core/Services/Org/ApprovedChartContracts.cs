namespace HR.Services.Org
{
    public enum OrgChartVersionStatus
    {
        Draft = 0,
        Approved = 1,
        Superseded = 2
    }

    /// <summary>یک پست در نسخهٔ چارت. SeatId در همهٔ نسخه‌ها ثابت می‌ماند و همان OrgPosition.Id است.</summary>
    public sealed class OrgChartSeat
    {
        public Guid SeatId { get; init; }
        public string Title { get; init; } = string.Empty;
        public Guid? ReportsToSeatId { get; init; }
        public Guid? JobProfileId { get; init; }
        public string? JobProfileTitle { get; init; }
        public string? Description { get; init; }
        public int SortOrder { get; init; }

        /// <summary>متصدی زنده از OrgPosition؛ فقط خواندنی است و در ذخیرهٔ پیش‌نویس نادیده گرفته می‌شود.</summary>
        public Guid? OccupantEmployeeId { get; init; }
        public string? OccupantName { get; init; }
        /// <summary>مسیر عکس متصدی فقط برای نمایش است و در ذخیره پیش‌نویس نادیده گرفته می‌شود.</summary>
        public string? OccupantPhotoPath { get; init; }
        public bool IsVacant => OccupantEmployeeId == null;
    }

    public sealed class OrgChartVersionInfo
    {
        public Guid VersionId { get; init; }
        public short DepartmentId { get; init; }
        public string DepartmentTitle { get; init; } = string.Empty;
        public int VersionNumber { get; init; }
        public OrgChartVersionStatus Status { get; init; }
        public DateTime CreatedAtUtc { get; init; }
        public string? CreatedBy { get; init; }
        public DateTime? ApprovedAtUtc { get; init; }
        public string? ApprovedBy { get; init; }
        public string? ApprovalNote { get; init; }

        /// <summary>با هر ذخیرهٔ پیش‌نویس عوض می‌شود و جلوی بازنویسی تغییر دیگران را می‌گیرد.</summary>
        public Guid ConcurrencyToken { get; init; }
    }

    public sealed class OrgChartDocument
    {
        public OrgChartVersionInfo Version { get; init; } = new();
        public IReadOnlyList<OrgChartSeat> Seats { get; init; } = Array.Empty<OrgChartSeat>();
    }

    public sealed class VacantSeatRow
    {
        public Guid SeatId { get; init; }
        public short DepartmentId { get; init; }
        public string DepartmentTitle { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string? ReportsToTitle { get; init; }
        public string? JobProfileTitle { get; init; }
    }

    public sealed class VacancySummaryRow
    {
        public short DepartmentId { get; init; }
        public string DepartmentTitle { get; init; } = string.Empty;
        public bool HasApprovedChart { get; init; }
        public int ApprovedSeats { get; init; }
        public int VacantSeats { get; init; }
    }

    public interface IApprovedOrgChartService
    {
        /// <summary>نسخهٔ مصوب جاری دپارتمان، یا null.</summary>
        Task<OrgChartDocument?> GetApprovedAsync(short departmentId, CancellationToken ct = default);

        /// <summary>پیش‌نویس باز دپارتمان، یا null.</summary>
        Task<OrgChartDocument?> GetDraftAsync(short departmentId, CancellationToken ct = default);

        Task<OrgChartDocument?> GetVersionAsync(Guid versionId, CancellationToken ct = default);

        /// <summary>همهٔ نسخه‌ها، جدیدترین اول.</summary>
        Task<IReadOnlyList<OrgChartVersionInfo>> ListVersionsAsync(short departmentId, CancellationToken ct = default);

        /// <summary>پیش‌نویس باز را برمی‌گرداند یا از نسخهٔ مصوب، و اگر نبود از پست‌های فعلی، یکی می‌سازد.</summary>
        Task<OrgChartDocument> OpenDraftAsync(short departmentId, CancellationToken ct = default);

        /// <summary>همهٔ پست‌های پیش‌نویس را یک‌جا جایگزین می‌کند.</summary>
        Task<OrgChartDocument> SaveDraftAsync(Guid versionId, Guid concurrencyToken, IReadOnlyList<OrgChartSeat> seats, CancellationToken ct = default);

        Task DiscardDraftAsync(Guid versionId, Guid concurrencyToken, CancellationToken ct = default);

        Task<OrgChartDocument> ApproveAsync(Guid versionId, Guid concurrencyToken, string? note, CancellationToken ct = default);

        /// <summary>پست‌های خالی چارت‌های مصوب. null یعنی کل سازمان.</summary>
        Task<IReadOnlyList<VacantSeatRow>> ListVacanciesAsync(short? departmentId = null, bool includeSubDepartments = true, CancellationToken ct = default);

        Task<IReadOnlyList<VacancySummaryRow>> GetVacancySummaryAsync(CancellationToken ct = default);
    }

    public interface IVisioOrgChartExporter
    {
        /// <summary>هر چارت در یک صفحهٔ فایل vsdx نوشته می‌شود. جریان مقصد باز می‌ماند.</summary>
        void Write(IReadOnlyList<OrgChartDocument> charts, Stream destination);
    }
}
