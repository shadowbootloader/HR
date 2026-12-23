using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Org
{
    public sealed class OrgPositionRecord
    {
        public Guid Id { get; set; }
        public short DepartmentId { get; set; }
        public string Title { get; set; } = string.Empty;
        public Guid? JobProfileId { get; set; }
        public string? JobProfileTitle { get; set; }
        public Guid? ReportsToPositionId { get; set; }
        public Guid? OccupantEmployeeId { get; set; }
        public string? OccupantName { get; set; }
        public int SortOrder { get; set; }
        public bool IsActive { get; set; } = true;
        public string? Description { get; set; }
        public bool IsVacant => OccupantEmployeeId == null;
    }

    /// <summary>
    /// جایگاه‌های سازمانی هر واحد: ایجاد، ویرایش، حذف، انتصاب و خالی‌کردن.
    /// نوشتن به نقش منابع انسانی یا مدیر نیاز دارد. خواندن نشست معتبر می‌خواهد.
    /// </summary>
    public sealed class OrgPositionService
    {
        public const string MissingTitleMessage = "عنوان جایگاه الزامی است.";
        public const string TitleTooLongMessage = "عنوان جایگاه نباید بیش از ۱۰۰ نویسه باشد.";
        public const string DescriptionTooLongMessage = "توضیح جایگاه نباید بیش از ۵۰۰ نویسه باشد.";
        public const string MissingDepartmentMessage = "واحد سازمانی یافت نشد.";
        public const string MissingPositionMessage = "جایگاه سازمانی یافت نشد.";
        public const string MissingJobProfileMessage = "شناسنامه شغل یافت نشد.";
        public const string InactiveJobProfileMessage = "شناسنامه شغل غیرفعال قابل اتصال نیست.";
        public const string MissingReportsToMessage = "جایگاه بالادستی یافت نشد.";
        public const string SelfReportMessage = "جایگاه نمی‌تواند به خودش گزارش دهد.";
        public const string ReportCycleMessage = "نمی‌توان جایگاه زیرمجموعه را به‌عنوان بالادستی انتخاب کرد.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string DeletedEmployeeMessage = "کارمند حذف‌شده را نمی‌توان به جایگاه گماشت.";
        public const string EmployeeDepartmentMessage = "کارمند باید عضو همین واحد سازمانی باشد.";
        public const string OccupiedDeleteMessage = "این جایگاه متصدی دارد. ابتدا فرد را از جایگاه خارج کنید.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public OrgPositionService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<IReadOnlyList<OrgPositionRecord>> ListAsync(
            short? departmentId = null,
            bool includeInactive = false,
            CancellationToken ct = default)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var query = db.OrgPositions
                .AsNoTracking()
                .Include(item => item.JobProfile)
                .Include(item => item.Occupant)
                .AsQueryable();
            if (departmentId is short id)
                query = query.Where(item => item.DepartmentId == id);
            if (!includeInactive)
                query = query.Where(item => item.IsActive);

            var rows = await query
                .OrderBy(item => item.DepartmentId)
                .ThenBy(item => item.SortOrder)
                .ThenBy(item => item.Title)
                .ToListAsync(ct);
            EmployeeReadAccess.Apply(rows.Select(item => item.Occupant).OfType<Employee>());
            return rows.Select(ToRecord).ToList();
        }

        public Task<OrgPositionRecord> CreateAsync(OrgPositionRecord draft, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.Position", "Create", "OrgPosition", () => CreateCoreAsync(draft, ct));

        private async Task<OrgPositionRecord> CreateCoreAsync(OrgPositionRecord draft, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            ArgumentNullException.ThrowIfNull(draft);
            var prepared = Normalize(draft);
            Validate(prepared);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            await EnsureDepartmentAsync(db, prepared.DepartmentId, ct);
            await EnsureJobProfileAsync(db, prepared.JobProfileId, ct);
            await EnsureReportsToAsync(db, prepared.Id, prepared.DepartmentId, prepared.ReportsToPositionId, ct);

            var entity = new OrgPosition
            {
                Id = prepared.Id == Guid.Empty ? Guid.NewGuid() : prepared.Id,
                DepartmentId = prepared.DepartmentId,
                Title = prepared.Title,
                JobProfileId = prepared.JobProfileId,
                ReportsToPositionId = prepared.ReportsToPositionId,
                SortOrder = prepared.SortOrder,
                IsActive = prepared.IsActive,
                Description = prepared.Description
            };
            db.OrgPositions.Add(entity);
            await db.SaveChangesAsync(ct);

            if (prepared.OccupantEmployeeId is Guid occupantId)
                return await AssignCoreAsync(db, entity.Id, occupantId, ct);

            return await LoadRecordAsync(db, entity.Id, ct);
        }

        public Task<OrgPositionRecord> UpdateAsync(OrgPositionRecord draft, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.Position", "Update", "OrgPosition", () => UpdateCoreAsync(draft, ct), draft?.Id.ToString());

        private async Task<OrgPositionRecord> UpdateCoreAsync(OrgPositionRecord draft, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.Id == Guid.Empty)
                throw new InvalidOperationException(MissingPositionMessage);

            var prepared = Normalize(draft);
            Validate(prepared);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);

            var entity = await db.OrgPositions.FirstOrDefaultAsync(item => item.Id == prepared.Id, ct)
                ?? throw new InvalidOperationException(MissingPositionMessage);
            await EnsureDepartmentAsync(db, prepared.DepartmentId, ct);
            await EnsureJobProfileAsync(db, prepared.JobProfileId, ct);
            await EnsureReportsToAsync(db, entity.Id, prepared.DepartmentId, prepared.ReportsToPositionId, ct);

            if (entity.DepartmentId != prepared.DepartmentId && entity.OccupantEmployeeId is Guid occupantId)
            {
                var occupantDepartment = await db.EmployeeSupplements
                    .Where(item => item.EmployeeId == occupantId)
                    .Select(item => item.DepartmentId)
                    .FirstOrDefaultAsync(ct);
                if (occupantDepartment != prepared.DepartmentId)
                    throw new InvalidOperationException(EmployeeDepartmentMessage);
            }

            entity.DepartmentId = prepared.DepartmentId;
            entity.Title = prepared.Title;
            entity.JobProfileId = prepared.JobProfileId;
            entity.ReportsToPositionId = prepared.ReportsToPositionId;
            entity.SortOrder = prepared.SortOrder;
            entity.IsActive = prepared.IsActive;
            entity.Description = prepared.Description;
            var occupantAfterUpdate = entity.OccupantEmployeeId;
            var compensationReady = occupantAfterUpdate != null && await CompensationAutoRecalc.IsSchemaReadyAsync(db, ct);
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                await db.SaveChangesAsync(ct);
                if (compensationReady && occupantAfterUpdate is Guid occupantIdAfterUpdate)
                    await CompensationAutoRecalc.AfterEmployeeChangeAsync(db, occupantIdAfterUpdate, CompensationTriggerReasons.PositionUpdated, ct);
                await tx.CommitAsync(ct);
            }
            return await LoadRecordAsync(db, entity.Id, ct);
        }

        public Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.Position", "Delete", "OrgPosition", () => DeleteCoreAsync(id, ct), id.ToString());

        private async Task<bool> DeleteCoreAsync(Guid id, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            if (id == Guid.Empty)
                return false;

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);

            var entity = await db.OrgPositions
                .Include(item => item.DirectReports)
                .FirstOrDefaultAsync(item => item.Id == id, ct);
            if (entity == null)
                return false;
            if (entity.OccupantEmployeeId != null)
                throw new InvalidOperationException(OccupiedDeleteMessage);

            var onApprovedChart = await db.OrgChartVersionSeats
                .AnyAsync(seat => seat.SeatId == entity.Id
                    && seat.Version.DepartmentId == entity.DepartmentId
                    && seat.Version.Status == (byte)OrgChartVersionStatus.Approved, ct);
            if (onApprovedChart)
                throw new InvalidOperationException(ApprovedOrgChartService.ApprovedSeatDeleteMessage);

            foreach (var report in entity.DirectReports)
                report.ReportsToPositionId = entity.ReportsToPositionId;

            db.OrgPositions.Remove(entity);
            await db.SaveChangesAsync(ct);
            return true;
        }

        public Task<OrgPositionRecord> AssignAsync(Guid positionId, Guid employeeId, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.Position", "Assign", "OrgPosition", () => AssignPublicCoreAsync(positionId, employeeId, ct), positionId.ToString());

        private async Task<OrgPositionRecord> AssignPublicCoreAsync(Guid positionId, Guid employeeId, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            return await AssignCoreAsync(db, positionId, employeeId, ct);
        }

        public Task<OrgPositionRecord> UnassignAsync(Guid positionId, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.Position", "Unassign", "OrgPosition", () => UnassignCoreAsync(positionId, ct), positionId.ToString());

        private async Task<OrgPositionRecord> UnassignCoreAsync(Guid positionId, CancellationToken ct = default)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);

            var entity = await db.OrgPositions.FirstOrDefaultAsync(item => item.Id == positionId, ct)
                ?? throw new InvalidOperationException(MissingPositionMessage);
            var previousOccupant = entity.OccupantEmployeeId;
            entity.OccupantEmployeeId = null;
            var compensationReady = previousOccupant != null && await CompensationAutoRecalc.IsSchemaReadyAsync(db, ct);
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                await db.SaveChangesAsync(ct);
                if (compensationReady && previousOccupant is Guid clearedId)
                    await CompensationAutoRecalc.AfterEmployeeChangeAsync(db, clearedId, CompensationTriggerReasons.PositionCleared, ct);
                await tx.CommitAsync(ct);
            }
            return await LoadRecordAsync(db, entity.Id, ct);
        }

        private static async Task<OrgPositionRecord> AssignCoreAsync(
            PersonnelDbContext db,
            Guid positionId,
            Guid employeeId,
            CancellationToken ct)
        {
            var entity = await db.OrgPositions.FirstOrDefaultAsync(item => item.Id == positionId, ct)
                ?? throw new InvalidOperationException(MissingPositionMessage);

            var employee = await db.Employees
                .Include(item => item.Supplement)
                .FirstOrDefaultAsync(item => item.EmployeeId == employeeId, ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);
            if (employee.IsDeleted)
                throw new InvalidOperationException(DeletedEmployeeMessage);
            if (employee.Supplement?.DepartmentId != entity.DepartmentId)
                throw new InvalidOperationException(EmployeeDepartmentMessage);

            var previous = await db.OrgPositions
                .Where(item => item.OccupantEmployeeId == employeeId && item.Id != entity.Id)
                .ToListAsync(ct);
            foreach (var occupied in previous)
                occupied.OccupantEmployeeId = null;

            var displacedId = entity.OccupantEmployeeId;
            entity.OccupantEmployeeId = employeeId;
            var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(db, ct);
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                await db.SaveChangesAsync(ct);
                if (compensationReady)
                {
                    await CompensationAutoRecalc.AfterEmployeeChangeAsync(db, employeeId, CompensationTriggerReasons.NewPositionAssignment, ct);
                    if (displacedId is Guid displaced && displaced != employeeId)
                        await CompensationAutoRecalc.AfterEmployeeChangeAsync(db, displaced, CompensationTriggerReasons.PositionCleared, ct);
                }
                await tx.CommitAsync(ct);
            }
            return await LoadRecordAsync(db, entity.Id, ct);
        }

        private static async Task EnsureDepartmentAsync(PersonnelDbContext db, short departmentId, CancellationToken ct)
        {
            if (!await db.Departments.AnyAsync(item => item.DepartmentId == departmentId, ct))
                throw new InvalidOperationException(MissingDepartmentMessage);
        }

        private static async Task EnsureJobProfileAsync(PersonnelDbContext db, Guid? jobProfileId, CancellationToken ct)
        {
            if (jobProfileId is not Guid id)
                return;
            var profile = await db.JobProfiles.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, ct)
                ?? throw new InvalidOperationException(MissingJobProfileMessage);
            if (!profile.IsActive)
                throw new InvalidOperationException(InactiveJobProfileMessage);
        }

        private static async Task EnsureReportsToAsync(
            PersonnelDbContext db,
            Guid positionId,
            short departmentId,
            Guid? reportsToId,
            CancellationToken ct)
        {
            if (reportsToId is not Guid parentId)
                return;
            if (positionId != Guid.Empty && parentId == positionId)
                throw new InvalidOperationException(SelfReportMessage);

            var parent = await db.OrgPositions.AsNoTracking().FirstOrDefaultAsync(item => item.Id == parentId, ct)
                ?? throw new InvalidOperationException(MissingReportsToMessage);

            var departmentParents = await db.Departments
                .AsNoTracking()
                .ToDictionaryAsync(item => item.DepartmentId, item => item.ParentDepartmentId, ct);
            var ancestors = new HashSet<short>();
            short? cursor = departmentId;
            while (cursor is short current && ancestors.Add(current))
            {
                if (!departmentParents.TryGetValue(current, out var next))
                    break;
                cursor = next;
            }

            if (!ancestors.Contains(parent.DepartmentId))
                throw new InvalidOperationException("جایگاه بالادستی باید در همین واحد یا واحد والد باشد.");

            if (positionId == Guid.Empty)
                return;

            var reports = await db.OrgPositions
                .AsNoTracking()
                .Select(item => new { item.Id, item.ReportsToPositionId })
                .ToListAsync(ct);
            var byId = reports.ToDictionary(item => item.Id, item => item.ReportsToPositionId);
            var seen = new HashSet<Guid> { positionId };
            Guid? walk = parentId;
            while (walk is Guid current)
            {
                if (!seen.Add(current))
                    throw new InvalidOperationException(ReportCycleMessage);
                if (!byId.TryGetValue(current, out var next))
                    break;
                walk = next;
            }
        }

        private static OrgPositionRecord Normalize(OrgPositionRecord draft)
            => new()
            {
                Id = draft.Id,
                DepartmentId = draft.DepartmentId,
                Title = (draft.Title ?? string.Empty).Trim(),
                JobProfileId = draft.JobProfileId == Guid.Empty ? null : draft.JobProfileId,
                ReportsToPositionId = draft.ReportsToPositionId == Guid.Empty ? null : draft.ReportsToPositionId,
                OccupantEmployeeId = draft.OccupantEmployeeId == Guid.Empty ? null : draft.OccupantEmployeeId,
                SortOrder = draft.SortOrder,
                IsActive = draft.IsActive,
                Description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim()
            };

        private static void Validate(OrgPositionRecord draft)
        {
            if (string.IsNullOrWhiteSpace(draft.Title))
                throw new InvalidOperationException(MissingTitleMessage);
            if (draft.Title.Length > 100)
                throw new InvalidOperationException(TitleTooLongMessage);
            if (draft.Description?.Length > 500)
                throw new InvalidOperationException(DescriptionTooLongMessage);
            if (draft.DepartmentId <= 0)
                throw new InvalidOperationException(MissingDepartmentMessage);
        }

        private static async Task<OrgPositionRecord> LoadRecordAsync(PersonnelDbContext db, Guid id, CancellationToken ct)
        {
            var entity = await db.OrgPositions
                .AsNoTracking()
                .Include(item => item.JobProfile)
                .Include(item => item.Occupant)
                .FirstAsync(item => item.Id == id, ct);
            return ToRecord(entity);
        }

        private static OrgPositionRecord ToRecord(OrgPosition entity)
            => new()
            {
                Id = entity.Id,
                DepartmentId = entity.DepartmentId,
                Title = entity.Title,
                JobProfileId = entity.JobProfileId,
                JobProfileTitle = entity.JobProfile?.Title,
                ReportsToPositionId = entity.ReportsToPositionId,
                OccupantEmployeeId = entity.OccupantEmployeeId,
                OccupantName = entity.Occupant == null
                    ? null
                    : (entity.Occupant.FirstName + " " + entity.Occupant.LastName).Trim(),
                SortOrder = entity.SortOrder,
                IsActive = entity.IsActive,
                Description = entity.Description
            };
    }
}
