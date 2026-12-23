using System;
using System.Collections.Generic;

namespace HR.Data.Entities
{
    /// <summary>
    /// جایگاه سازمانی داخل یک دپارتمان یا زیرواحد.
    /// می‌تواند به شناسنامه شغل وصل شود، خالی بماند، و به جایگاه دیگری گزارش دهد.
    /// </summary>
    public class OrgPosition
    {
        public Guid Id { get; set; }
        public short DepartmentId { get; set; }
        public string Title { get; set; } = string.Empty;
        public Guid? JobProfileId { get; set; }
        public Guid? ReportsToPositionId { get; set; }
        public Guid? OccupantEmployeeId { get; set; }
        public int SortOrder { get; set; }
        public bool IsActive { get; set; } = true;
        public string? Description { get; set; }

        public Department Department { get; set; } = null!;
        public JobProfile? JobProfile { get; set; }
        public OrgPosition? ReportsTo { get; set; }
        public ICollection<OrgPosition> DirectReports { get; set; } = new List<OrgPosition>();
        public Employee? Occupant { get; set; }
    }
}
