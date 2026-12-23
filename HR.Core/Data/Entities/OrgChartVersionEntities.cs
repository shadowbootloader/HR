using System;
using System.Collections.Generic;

namespace HR.Data.Entities
{
    /// <summary>
    /// نسخهٔ چارت مصوب یک دپارتمان. پیش‌نویس قابل ویرایش است؛ مصوب و جایگزین‌شده هرگز ویرایش یا حذف نمی‌شوند.
    /// متصدی در این جدول ذخیره نمی‌شود و همیشه از OrgPosition خوانده می‌شود.
    /// </summary>
    public class OrgChartVersion
    {
        public Guid VersionId { get; set; }
        public short DepartmentId { get; set; }
        public int VersionNumber { get; set; }
        public byte Status { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? ApprovedAtUtc { get; set; }
        public string? ApprovedBy { get; set; }
        public string? ApprovalNote { get; set; }
        public Guid ConcurrencyToken { get; set; }

        public Department Department { get; set; } = null!;
        public ICollection<OrgChartVersionSeat> Seats { get; set; } = new List<OrgChartVersionSeat>();
    }

    /// <summary>
    /// یک پست داخل نسخهٔ چارت. SeatId همان OrgPosition.Id است و عمداً کلید خارجی به جایگاه زنده ندارد
    /// تا حذف جایگاه، تاریخچهٔ نسخه‌ها را نشکند.
    /// </summary>
    public class OrgChartVersionSeat
    {
        public Guid VersionId { get; set; }
        public Guid SeatId { get; set; }
        public string Title { get; set; } = string.Empty;
        public Guid? ReportsToSeatId { get; set; }
        public Guid? JobProfileId { get; set; }
        public string? Description { get; set; }
        public int SortOrder { get; set; }

        public OrgChartVersion Version { get; set; } = null!;
    }
}
