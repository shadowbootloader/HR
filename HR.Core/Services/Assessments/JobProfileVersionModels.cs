namespace HR.Services.Assessments
{
    /// <summary>
    /// نتیجه انتشار یک نسخه شناسنامه شغل. <see cref="Created"/> وقتی درست است که ردیف تازه اضافه شده باشد.
    /// </summary>
    public sealed class JobProfileVersionRecord
    {
        public Guid Id { get; set; }
        public Guid JobProfileId { get; set; }
        public int VersionNumber { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string JobFamily { get; set; } = string.Empty;
        public string CareerTrack { get; set; } = string.Empty;
        public int Level { get; set; }
        public string? Purpose { get; set; }
        public string? Responsibilities { get; set; }
        public string? AuthorityLimits { get; set; }
        public short? DepartmentId { get; set; }
        public DateTime? PublishedAt { get; set; }
        public string? PublishedBy { get; set; }
        public string? ContentHash { get; set; }
        public bool Created { get; set; }
    }

    /// <summary>
    /// خروجی نویسنده نسخه برای یک شناسنامه. فراخوان بعدی با این مقدار نسخه ساخته‌شده را ثبت می‌کند.
    /// </summary>
    public sealed class JobProfileVersionPublishResult
    {
        public Guid JobProfileId { get; init; }
        public Guid VersionId { get; init; }
        public int VersionNumber { get; init; }
        public bool Created { get; init; }
    }
}
