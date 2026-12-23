using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Data;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Org
{
    /// <summary>
    /// چارت مصوب هر دپارتمان: پیش‌نویس، تصویب، تاریخچه و پست‌های خالی.
    /// خواندن نشست معتبر می‌خواهد. پیش‌نویس با مجوز ویرایش دپارتمان و تصویب با مجوز جداگانه انجام می‌شود.
    /// متصدی همیشه از جایگاه زنده خوانده می‌شود و در نسخه ذخیره نمی‌گردد.
    /// </summary>
    public sealed class ApprovedOrgChartService : IApprovedOrgChartService
    {
        public const string MissingDepartmentMessage = "واحد سازمانی یافت نشد.";
        public const string MissingVersionMessage = "نسخهٔ چارت یافت نشد.";
        public const string MissingDraftMessage = "پیش‌نویس چارت یافت نشد.";
        public const string NotDraftMessage = "فقط پیش‌نویس باز قابل تغییر است.";
        public const string StaleTokenMessage = "این نسخه هم‌زمان تغییر کرده است. صفحه را دوباره بارگذاری کنید.";
        public const string DuplicateSeatMessage = "شناسهٔ پست در چارت تکراری است.";
        public const string ReportsOutsideChartMessage = "خط گزارش باید داخل همین چارت باشد.";
        public const string ReportCycleMessage = "چارت نباید حلقهٔ گزارش داشته باشد.";
        public const string EmptyChartMessage = "چارت خالی قابل تصویب نیست.";
        public const string OtherDepartmentSeatMessage = "این شناسهٔ پست متعلق به واحد دیگری است.";
        public const string ApprovedSeatDeleteMessage = "این جایگاه در چارت مصوب جاری است و حذف مستقیم آن مجاز نیست. آن را از پیش‌نویس چارت بردارید و چارت را دوباره تصویب کنید.";
        public const string ApprovalNoteTooLongMessage = "یادداشت تصویب نباید بیش از ۵۰۰ نویسه باشد.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public ApprovedOrgChartService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<OrgChartDocument?> GetApprovedAsync(short departmentId, CancellationToken ct = default)
        {
            await using var db = await OpenReadAsync(ct);
            return await LoadDocumentAsync(db, departmentId, OrgChartVersionStatus.Approved, ct);
        }

        public async Task<OrgChartDocument?> GetDraftAsync(short departmentId, CancellationToken ct = default)
        {
            await using var db = await OpenReadAsync(ct);
            return await LoadDocumentAsync(db, departmentId, OrgChartVersionStatus.Draft, ct);
        }

        public async Task<OrgChartDocument?> GetVersionAsync(Guid versionId, CancellationToken ct = default)
        {
            await using var db = await OpenReadAsync(ct);
            var version = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Department)
                .Include(item => item.Seats)
                .FirstOrDefaultAsync(item => item.VersionId == versionId, ct);
            return version == null ? null : await ToDocumentAsync(db, version, ct);
        }

        public async Task<IReadOnlyList<OrgChartVersionInfo>> ListVersionsAsync(short departmentId, CancellationToken ct = default)
        {
            await using var db = await OpenReadAsync(ct);
            await EnsureDepartmentAsync(db, departmentId, ct);
            var rows = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Department)
                .Where(item => item.DepartmentId == departmentId)
                .OrderByDescending(item => item.VersionNumber)
                .ToListAsync(ct);
            return rows.Select(ToInfo).ToList();
        }

        public Task<OrgChartDocument> OpenDraftAsync(short departmentId, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.ApprovedChart", "OpenDraft", "OrgChartVersion", () => OpenDraftCoreAsync(departmentId, ct), departmentId.ToString());

        public Task<OrgChartDocument> SaveDraftAsync(Guid versionId, Guid concurrencyToken, IReadOnlyList<OrgChartSeat> seats, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.ApprovedChart", "SaveDraft", "OrgChartVersion", () => SaveDraftCoreAsync(versionId, concurrencyToken, seats, ct), versionId.ToString());

        public Task DiscardDraftAsync(Guid versionId, Guid concurrencyToken, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.ApprovedChart", "DiscardDraft", "OrgChartVersion", () => DiscardDraftCoreAsync(versionId, concurrencyToken, ct), versionId.ToString());

        public Task<OrgChartDocument> ApproveAsync(Guid versionId, Guid concurrencyToken, string? note, CancellationToken ct = default)
            => EncryptedAudit.WatchAsync("Org.ApprovedChart", "Approve", "OrgChartVersion", () => ApproveCoreAsync(versionId, concurrencyToken, note, ct), versionId.ToString());

        public async Task<IReadOnlyList<VacantSeatRow>> ListVacanciesAsync(short? departmentId = null, bool includeSubDepartments = true, CancellationToken ct = default)
        {
            await using var db = await OpenReadAsync(ct);
            var departmentIds = await ResolveDepartmentScopeAsync(db, departmentId, includeSubDepartments, ct);
            var approved = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Department)
                .Include(item => item.Seats)
                .Where(item => item.Status == (byte)OrgChartVersionStatus.Approved
                    && (departmentIds == null || departmentIds.Contains(item.DepartmentId)))
                .ToListAsync(ct);

            var seatIds = approved.SelectMany(item => item.Seats).Select(item => item.SeatId).Distinct().ToList();
            var live = await LoadLivePositionsAsync(db, seatIds, ct);
            var profileTitles = await LoadJobProfileTitlesAsync(db, approved.SelectMany(item => item.Seats).Select(item => item.JobProfileId), ct);

            var rows = new List<VacantSeatRow>();
            foreach (var version in approved.OrderBy(item => item.Department.Title).ThenBy(item => item.DepartmentId))
            {
                var titles = version.Seats.ToDictionary(item => item.SeatId, item => item.Title);
                foreach (var seat in version.Seats.OrderBy(item => item.SortOrder).ThenBy(item => item.Title))
                {
                    if (!IsVacant(live, seat.SeatId))
                        continue;

                    rows.Add(new VacantSeatRow
                    {
                        SeatId = seat.SeatId,
                        DepartmentId = version.DepartmentId,
                        DepartmentTitle = version.Department.Title,
                        Title = seat.Title,
                        ReportsToTitle = seat.ReportsToSeatId is Guid parent && titles.TryGetValue(parent, out var parentTitle)
                            ? parentTitle
                            : null,
                        JobProfileTitle = TitleOf(profileTitles, seat.JobProfileId)
                    });
                }
            }

            return rows;
        }

        public async Task<IReadOnlyList<VacancySummaryRow>> GetVacancySummaryAsync(CancellationToken ct = default)
        {
            await using var db = await OpenReadAsync(ct);
            var departments = await db.Departments.AsNoTracking().OrderBy(item => item.Title).ThenBy(item => item.DepartmentId).ToListAsync(ct);
            var approved = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Seats)
                .Where(item => item.Status == (byte)OrgChartVersionStatus.Approved)
                .ToListAsync(ct);
            var byDepartment = approved.ToDictionary(item => item.DepartmentId);
            var seatIds = approved.SelectMany(item => item.Seats).Select(item => item.SeatId).Distinct().ToList();
            var live = await LoadLivePositionsAsync(db, seatIds, ct);

            return departments.Select(department =>
            {
                byDepartment.TryGetValue(department.DepartmentId, out var version);
                var seats = version?.Seats ?? Array.Empty<OrgChartVersionSeat>();
                return new VacancySummaryRow
                {
                    DepartmentId = department.DepartmentId,
                    DepartmentTitle = department.Title,
                    HasApprovedChart = version != null,
                    ApprovedSeats = seats.Count,
                    VacantSeats = seats.Count(seat => IsVacant(live, seat.SeatId))
                };
            }).ToList();
        }

        private async Task<OrgChartDocument> OpenDraftCoreAsync(short departmentId, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            await EnsureDepartmentAsync(db, departmentId, ct);

            var existing = await db.OrgChartVersions
                .Include(item => item.Department)
                .Include(item => item.Seats)
                .FirstOrDefaultAsync(item => item.DepartmentId == departmentId && item.Status == (byte)OrgChartVersionStatus.Draft, ct);
            if (existing != null)
                return await ToDocumentAsync(db, existing, ct);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            existing = await db.OrgChartVersions
                .Include(item => item.Department)
                .Include(item => item.Seats)
                .FirstOrDefaultAsync(item => item.DepartmentId == departmentId && item.Status == (byte)OrgChartVersionStatus.Draft, ct);
            if (existing != null)
            {
                await tx.CommitAsync(ct);
                return await ToDocumentAsync(db, existing, ct);
            }

            var nextNumber = await db.OrgChartVersions
                .Where(item => item.DepartmentId == departmentId)
                .Select(item => (int?)item.VersionNumber)
                .MaxAsync(ct) ?? 0;

            var version = new OrgChartVersion
            {
                VersionId = Guid.NewGuid(),
                DepartmentId = departmentId,
                VersionNumber = nextNumber + 1,
                Status = (byte)OrgChartVersionStatus.Draft,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedBy = AuthSession.ActorName,
                ConcurrencyToken = Guid.NewGuid()
            };

            var approved = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Seats)
                .FirstOrDefaultAsync(item => item.DepartmentId == departmentId && item.Status == (byte)OrgChartVersionStatus.Approved, ct);
            if (approved != null)
            {
                foreach (var seat in approved.Seats)
                    version.Seats.Add(CloneSeat(version.VersionId, seat));
            }
            else
            {
                var live = await db.OrgPositions
                    .AsNoTracking()
                    .Where(item => item.DepartmentId == departmentId && item.IsActive)
                    .ToListAsync(ct);
                var liveIds = live.Select(item => item.Id).ToHashSet();
                foreach (var position in live)
                {
                    version.Seats.Add(new OrgChartVersionSeat
                    {
                        VersionId = version.VersionId,
                        SeatId = position.Id,
                        Title = position.Title,
                        ReportsToSeatId = position.ReportsToPositionId is Guid parent && liveIds.Contains(parent) ? parent : null,
                        JobProfileId = position.JobProfileId,
                        Description = position.Description,
                        SortOrder = position.SortOrder
                    });
                }
            }

            // درج پیش‌نویس تازه است. ایندکس یکتای فیلترشده دو پیش‌نویس باز را رد می‌کند.
            // اینجا دو ردیف وضعیت عوض نمی‌کنند؛ ترتیب UPDATE مثل تصویب لازم نیست.
            db.OrgChartVersions.Add(version);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var created = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Department)
                .Include(item => item.Seats)
                .FirstAsync(item => item.VersionId == version.VersionId, ct);
            return await ToDocumentAsync(db, created, ct);
        }

        private async Task<OrgChartDocument> SaveDraftCoreAsync(
            Guid versionId,
            Guid concurrencyToken,
            IReadOnlyList<OrgChartSeat> seats,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            ArgumentNullException.ThrowIfNull(seats);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var version = await LoadDraftForWriteAsync(db, versionId, concurrencyToken, ct);
            var prepared = NormalizeSeats(seats);
            await ValidateSeatsAsync(db, version.DepartmentId, prepared, requireSeats: false, ct);

            db.OrgChartVersionSeats.RemoveRange(version.Seats);
            version.Seats.Clear();
            foreach (var seat in prepared)
            {
                version.Seats.Add(new OrgChartVersionSeat
                {
                    VersionId = version.VersionId,
                    SeatId = seat.SeatId,
                    Title = seat.Title,
                    ReportsToSeatId = seat.ReportsToSeatId,
                    JobProfileId = seat.JobProfileId,
                    Description = seat.Description,
                    SortOrder = seat.SortOrder
                });
            }

            version.ConcurrencyToken = Guid.NewGuid();
            await SaveOrStaleAsync(db, ct);
            await tx.CommitAsync(ct);

            var saved = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Department)
                .Include(item => item.Seats)
                .FirstAsync(item => item.VersionId == version.VersionId, ct);
            return await ToDocumentAsync(db, saved, ct);
        }

        private async Task DiscardDraftCoreAsync(Guid versionId, Guid concurrencyToken, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var version = await LoadDraftForWriteAsync(db, versionId, concurrencyToken, ct);
            // حذف پیش‌نویس ایندکس Status=0 را خالی می‌کند و ردیف دیگری را به پیش‌نویس تبدیل نمی‌کند.
            db.OrgChartVersions.Remove(version);
            await SaveOrStaleAsync(db, ct);
            await tx.CommitAsync(ct);
        }

        private async Task<OrgChartDocument> ApproveCoreAsync(Guid versionId, Guid concurrencyToken, string? note, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsApproveChart);
            var approvalNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            if (approvalNote?.Length > 500)
                throw new InvalidOperationException(ApprovalNoteTooLongMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsApproveChart);
            var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(db, ct);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var version = await LoadDraftForWriteAsync(db, versionId, concurrencyToken, ct);
            await ApprovedChartApprovalScope.EnsureCanApproveAsync(db, version.DepartmentId, ct);
            var prepared = version.Seats.Select(seat => new PreparedSeat
            {
                SeatId = seat.SeatId,
                Title = seat.Title,
                ReportsToSeatId = seat.ReportsToSeatId,
                JobProfileId = seat.JobProfileId,
                Description = seat.Description,
                SortOrder = seat.SortOrder
            }).ToList();
            await ValidateSeatsAsync(db, version.DepartmentId, prepared, requireSeats: true, ct);

            var chartIds = prepared.Select(item => item.SeatId).ToHashSet();
            var liveInDepartment = await db.OrgPositions
                .Where(item => item.DepartmentId == version.DepartmentId)
                .ToListAsync(ct);
            var liveById = liveInDepartment.ToDictionary(item => item.Id);

            var removing = liveInDepartment
                .Where(item => item.IsActive && !chartIds.Contains(item.Id))
                .ToList();
            var occupied = removing.Where(item => item.OccupantEmployeeId != null).ToList();
            if (occupied.Count > 0)
            {
                var names = string.Join("، ", occupied.Select(item => item.Title));
                throw new InvalidOperationException(
                    "این جایگاه‌ها متصدی دارند و نمی‌توان آن‌ها را از چارت مصوب حذف کرد: " + names);
            }

            var occupantsToRecalculate = new HashSet<Guid>();
            foreach (var seat in prepared)
            {
                if (liveById.TryGetValue(seat.SeatId, out var live))
                {
                    if (live.OccupantEmployeeId is Guid occupant
                        && (live.JobProfileId != seat.JobProfileId
                            || !string.Equals(live.Title, seat.Title, StringComparison.Ordinal)))
                    {
                        occupantsToRecalculate.Add(occupant);
                    }

                    live.Title = seat.Title;
                    live.JobProfileId = seat.JobProfileId;
                    live.ReportsToPositionId = seat.ReportsToSeatId;
                    live.SortOrder = seat.SortOrder;
                    live.Description = seat.Description;
                    live.IsActive = true;
                    continue;
                }

                var created = new OrgPosition
                {
                    Id = seat.SeatId,
                    DepartmentId = version.DepartmentId,
                    Title = seat.Title,
                    JobProfileId = seat.JobProfileId,
                    ReportsToPositionId = seat.ReportsToSeatId,
                    SortOrder = seat.SortOrder,
                    Description = seat.Description,
                    IsActive = true
                };
                db.OrgPositions.Add(created);
                liveById[created.Id] = created;
            }

            foreach (var position in removing)
                position.IsActive = false;

            await SaveOrStaleAsync(db, ct);

            if (compensationReady && occupantsToRecalculate.Count > 0)
            {
                foreach (var employeeId in occupantsToRecalculate)
                {
                    await CompensationAutoRecalc.AfterEmployeeChangeAsync(
                        db,
                        employeeId,
                        CompensationTriggerReasons.PositionUpdated,
                        ct);
                }
            }

            var previous = await db.OrgChartVersions
                .Where(item => item.DepartmentId == version.DepartmentId && item.Status == (byte)OrgChartVersionStatus.Approved)
                .ToListAsync(ct);
            foreach (var current in previous)
            {
                current.Status = (byte)OrgChartVersionStatus.Superseded;
                current.ConcurrencyToken = Guid.NewGuid();
            }

            // ایندکس یکتای فیلترشده Status=1 در SQL Server به‌ازای هر دستور چک می‌شود.
            // ردیف قبلی باید اول جایگزین شود؛ وگرنه تصویب دوم بسته به ترتیب GUID شکست می‌خورد.
            if (previous.Count > 0)
                await SaveOrStaleAsync(db, ct);

            version.Status = (byte)OrgChartVersionStatus.Approved;
            version.ApprovedAtUtc = DateTime.UtcNow;
            version.ApprovedBy = AuthSession.ActorName;
            version.ApprovalNote = approvalNote;
            version.ConcurrencyToken = Guid.NewGuid();

            await SaveOrStaleAsync(db, ct);
            await tx.CommitAsync(ct);

            var approved = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Department)
                .Include(item => item.Seats)
                .FirstAsync(item => item.VersionId == version.VersionId, ct);
            return await ToDocumentAsync(db, approved, ct);
        }

        private async Task<PersonnelDbContext> OpenReadAsync(CancellationToken ct)
        {
            EmployeeReadAccess.RequireAuthenticated();
            var db = await _factory.CreateDbContextAsync(ct);
            try
            {
                await EmployeeReadAccess.EnsureLiveSessionAsync(db);
                return db;
            }
            catch
            {
                await db.DisposeAsync();
                throw;
            }
        }

        private static async Task<OrgChartVersion> LoadDraftForWriteAsync(
            PersonnelDbContext db,
            Guid versionId,
            Guid concurrencyToken,
            CancellationToken ct)
        {
            var version = await db.OrgChartVersions
                .Include(item => item.Seats)
                .FirstOrDefaultAsync(item => item.VersionId == versionId, ct)
                ?? throw new InvalidOperationException(MissingVersionMessage);
            if (version.Status != (byte)OrgChartVersionStatus.Draft)
                throw new InvalidOperationException(NotDraftMessage);
            if (version.ConcurrencyToken != concurrencyToken)
                throw new InvalidOperationException(StaleTokenMessage);
            return version;
        }

        private static async Task EnsureDepartmentAsync(PersonnelDbContext db, short departmentId, CancellationToken ct)
        {
            if (!await db.Departments.AnyAsync(item => item.DepartmentId == departmentId, ct))
                throw new InvalidOperationException(MissingDepartmentMessage);
        }

        private static async Task<OrgChartDocument?> LoadDocumentAsync(
            PersonnelDbContext db,
            short departmentId,
            OrgChartVersionStatus status,
            CancellationToken ct)
        {
            await EnsureDepartmentAsync(db, departmentId, ct);
            var version = await db.OrgChartVersions
                .AsNoTracking()
                .Include(item => item.Department)
                .Include(item => item.Seats)
                .FirstOrDefaultAsync(item => item.DepartmentId == departmentId && item.Status == (byte)status, ct);
            return version == null ? null : await ToDocumentAsync(db, version, ct);
        }

        private static async Task<OrgChartDocument> ToDocumentAsync(PersonnelDbContext db, OrgChartVersion version, CancellationToken ct)
        {
            var seats = version.Seats
                .OrderBy(item => item.SortOrder)
                .ThenBy(item => item.Title)
                .ToList();
            var live = await LoadLivePositionsAsync(db, seats.Select(item => item.SeatId).ToList(), ct);
            var profileTitles = await LoadJobProfileTitlesAsync(db, seats.Select(item => item.JobProfileId), ct);
            EmployeeReadAccess.Apply(live.Values.Select(item => item.Occupant).OfType<Employee>());

            return new OrgChartDocument
            {
                Version = ToInfo(version),
                Seats = seats.Select(seat =>
                {
                    live.TryGetValue(seat.SeatId, out var position);
                    var occupant = LiveOccupant(position);
                    return new OrgChartSeat
                    {
                        SeatId = seat.SeatId,
                        Title = seat.Title,
                        ReportsToSeatId = seat.ReportsToSeatId,
                        JobProfileId = seat.JobProfileId,
                        JobProfileTitle = TitleOf(profileTitles, seat.JobProfileId) ?? position?.JobProfile?.Title,
                        Description = seat.Description,
                        SortOrder = seat.SortOrder,
                        OccupantEmployeeId = occupant?.EmployeeId,
                        OccupantName = occupant == null
                            ? null
                            : (occupant.FirstName + " " + occupant.LastName).Trim()
                    };
                }).ToList()
            };
        }

        private static OrgChartVersionInfo ToInfo(OrgChartVersion version)
            => new()
            {
                VersionId = version.VersionId,
                DepartmentId = version.DepartmentId,
                DepartmentTitle = version.Department?.Title ?? string.Empty,
                VersionNumber = version.VersionNumber,
                Status = (OrgChartVersionStatus)version.Status,
                CreatedAtUtc = version.CreatedAtUtc,
                CreatedBy = version.CreatedBy,
                ApprovedAtUtc = version.ApprovedAtUtc,
                ApprovedBy = version.ApprovedBy,
                ApprovalNote = version.ApprovalNote,
                ConcurrencyToken = version.ConcurrencyToken
            };

        private static List<PreparedSeat> NormalizeSeats(IReadOnlyList<OrgChartSeat> seats)
        {
            var prepared = new List<PreparedSeat>(seats.Count);
            foreach (var seat in seats)
            {
                prepared.Add(new PreparedSeat
                {
                    SeatId = seat.SeatId == Guid.Empty ? Guid.NewGuid() : seat.SeatId,
                    Title = (seat.Title ?? string.Empty).Trim(),
                    ReportsToSeatId = seat.ReportsToSeatId == Guid.Empty ? null : seat.ReportsToSeatId,
                    JobProfileId = seat.JobProfileId == Guid.Empty ? null : seat.JobProfileId,
                    Description = string.IsNullOrWhiteSpace(seat.Description) ? null : seat.Description.Trim(),
                    SortOrder = seat.SortOrder
                });
            }

            return prepared;
        }

        private static async Task ValidateSeatsAsync(
            PersonnelDbContext db,
            short departmentId,
            IReadOnlyList<PreparedSeat> seats,
            bool requireSeats,
            CancellationToken ct)
        {
            if (requireSeats && seats.Count == 0)
                throw new InvalidOperationException(EmptyChartMessage);

            var ids = new HashSet<Guid>();
            foreach (var seat in seats)
            {
                if (string.IsNullOrWhiteSpace(seat.Title))
                    throw new InvalidOperationException(OrgPositionService.MissingTitleMessage);
                if (seat.Title.Length > 100)
                    throw new InvalidOperationException(OrgPositionService.TitleTooLongMessage);
                if (seat.Description?.Length > 500)
                    throw new InvalidOperationException(OrgPositionService.DescriptionTooLongMessage);
                if (!ids.Add(seat.SeatId))
                    throw new InvalidOperationException(DuplicateSeatMessage);
            }

            foreach (var seat in seats)
            {
                if (seat.ReportsToSeatId is not Guid parentId)
                    continue;
                if (parentId == seat.SeatId)
                    throw new InvalidOperationException(OrgPositionService.SelfReportMessage);
                if (!ids.Contains(parentId))
                    throw new InvalidOperationException(ReportsOutsideChartMessage);
            }

            foreach (var seat in seats)
            {
                var seen = new HashSet<Guid> { seat.SeatId };
                var walk = seat.ReportsToSeatId;
                while (walk is Guid current)
                {
                    if (!seen.Add(current))
                        throw new InvalidOperationException(ReportCycleMessage);
                    walk = seats.First(item => item.SeatId == current).ReportsToSeatId;
                }
            }

            var profileIds = seats.Where(item => item.JobProfileId != null).Select(item => item.JobProfileId!.Value).Distinct().ToList();
            if (profileIds.Count > 0)
            {
                var profiles = await db.JobProfiles.AsNoTracking()
                    .Where(item => profileIds.Contains(item.Id))
                    .ToListAsync(ct);
                var byId = profiles.ToDictionary(item => item.Id);
                foreach (var profileId in profileIds)
                {
                    if (!byId.TryGetValue(profileId, out var profile))
                        throw new InvalidOperationException(OrgPositionService.MissingJobProfileMessage);
                    if (!profile.IsActive)
                        throw new InvalidOperationException(OrgPositionService.InactiveJobProfileMessage);
                }
            }

            var seatIds = seats.Select(item => item.SeatId).ToList();
            if (seatIds.Count == 0)
                return;

            var foreignLive = await db.OrgPositions.AsNoTracking()
                .Where(item => seatIds.Contains(item.Id) && item.DepartmentId != departmentId)
                .Select(item => item.Id)
                .ToListAsync(ct);
            if (foreignLive.Count > 0)
                throw new InvalidOperationException(OtherDepartmentSeatMessage);

            var foreignHistory = await db.OrgChartVersionSeats.AsNoTracking()
                .Where(item => seatIds.Contains(item.SeatId) && item.Version.DepartmentId != departmentId)
                .Select(item => item.SeatId)
                .ToListAsync(ct);
            if (foreignHistory.Count > 0)
                throw new InvalidOperationException(OtherDepartmentSeatMessage);
        }

        private static async Task<Dictionary<Guid, OrgPosition>> LoadLivePositionsAsync(
            PersonnelDbContext db,
            IReadOnlyCollection<Guid> seatIds,
            CancellationToken ct)
        {
            if (seatIds.Count == 0)
                return new Dictionary<Guid, OrgPosition>();

            var rows = await db.OrgPositions
                .AsNoTracking()
                .Include(item => item.JobProfile)
                .Include(item => item.Occupant)
                .Where(item => seatIds.Contains(item.Id))
                .ToListAsync(ct);
            return rows.ToDictionary(item => item.Id);
        }

        private static async Task<Dictionary<Guid, string>> LoadJobProfileTitlesAsync(
            PersonnelDbContext db,
            IEnumerable<Guid?> profileIds,
            CancellationToken ct)
        {
            var ids = profileIds.Where(item => item != null).Select(item => item!.Value).Distinct().ToList();
            if (ids.Count == 0)
                return new Dictionary<Guid, string>();

            return await db.JobProfiles.AsNoTracking()
                .Where(item => ids.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, item => item.Title, ct);
        }

        private static async Task<HashSet<short>?> ResolveDepartmentScopeAsync(
            PersonnelDbContext db,
            short? departmentId,
            bool includeSubDepartments,
            CancellationToken ct)
        {
            if (departmentId is not short id)
                return null;

            await EnsureDepartmentAsync(db, id, ct);
            var scope = new HashSet<short> { id };
            if (!includeSubDepartments)
                return scope;

            var parents = await db.Departments.AsNoTracking()
                .ToDictionaryAsync(item => item.DepartmentId, item => item.ParentDepartmentId, ct);
            foreach (var child in DepartmentHierarchy.CollectDescendants(parents, id))
                scope.Add(child);
            return scope;
        }

        private static bool IsVacant(IReadOnlyDictionary<Guid, OrgPosition> live, Guid seatId)
        {
            if (!live.TryGetValue(seatId, out var position))
                return true;
            return LiveOccupant(position) == null;
        }

        private static async Task SaveOrStaleAsync(PersonnelDbContext db, CancellationToken ct)
        {
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new InvalidOperationException(StaleTokenMessage);
            }
        }

        private static Employee? LiveOccupant(OrgPosition? position)
        {
            var occupant = position?.Occupant;
            if (occupant == null || occupant.IsDeleted)
                return null;
            return occupant;
        }

        private static string? TitleOf(IReadOnlyDictionary<Guid, string> titles, Guid? id)
            => id is Guid value && titles.TryGetValue(value, out var title) ? title : null;

        private static OrgChartVersionSeat CloneSeat(Guid versionId, OrgChartVersionSeat seat)
            => new()
            {
                VersionId = versionId,
                SeatId = seat.SeatId,
                Title = seat.Title,
                ReportsToSeatId = seat.ReportsToSeatId,
                JobProfileId = seat.JobProfileId,
                Description = seat.Description,
                SortOrder = seat.SortOrder
            };

        private sealed class PreparedSeat
        {
            public Guid SeatId { get; init; }
            public string Title { get; init; } = string.Empty;
            public Guid? ReportsToSeatId { get; init; }
            public Guid? JobProfileId { get; init; }
            public string? Description { get; init; }
            public int SortOrder { get; init; }
        }
    }
}
