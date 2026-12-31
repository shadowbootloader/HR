using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Files;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace HR.Services.Data
{
    public sealed class DepartmentMemberRow
    {
        public string FullName { get; init; } = string.Empty;
        public string PersonnelCode { get; init; } = string.Empty;
        public string Position { get; init; } = string.Empty;
        public DateTime? StartDate { get; init; }
    }

    public class DepartmentService : IDepartmentService, IDisposable
    {
        private readonly PersonnelDbContext? _owned;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;
        private readonly FileStorageService? _storage;
        private readonly AsyncLocal<PersonnelDbContext?> _operation = new();

        private PersonnelDbContext Db => _operation.Value ?? _owned
            ?? throw new InvalidOperationException("زمینه دپارتمان در دسترس نیست.");

        private bool IsolateBorrowedTracker => _factory == null && !_ownsContext;

        private DocumentLinkService Documents => new(_storage);

        public DepartmentService(PersonnelDbContext db, bool ownsContext = false, FileStorageService? storage = null)
        {
            _owned = db;
            _ownsContext = ownsContext;
            _storage = storage;
        }

        public DepartmentService() : this(new PersonnelDbContext(), ownsContext: true)
        {
        }

        public DepartmentService(IDbContextFactory<PersonnelDbContext> factory, FileStorageService? storage = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _storage = storage;
        }

        public async Task<Department> EnsureHeadquartersAsync()
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var existing = await Db.Departments
                .FirstOrDefaultAsync(item => item.Title == OrgChartLayout.HeadquartersTitle && item.ParentDepartmentId == null);
            if (existing != null) return existing;

            existing = await Db.Departments.FirstOrDefaultAsync(item => item.Title == OrgChartLayout.HeadquartersTitle);
            if (existing != null) return existing;

            var created = new Department { Title = OrgChartLayout.HeadquartersTitle, IsActive = true };
            Db.Departments.Add(created);
            await Db.SaveChangesAsync();
            return created;
        }

        public async Task<List<Department>> GetAllAsync(bool onlyActive = false)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var query = Db.Departments
                .Include(d => d.Parent)
                .Include(d => d.Manager)
                .AsQueryable();

            if (onlyActive)
                query = query.Where(d => d.IsActive);

            var rows = await query
                .OrderBy(d => d.Title)
                .AsNoTracking()
                .ToListAsync();
            EmployeeReadAccess.Apply(rows);
            return rows;
        }

        public async Task<Department?> GetByIdAsync(short id)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var department = await Db.Departments
                .Include(d => d.Parent)
                .Include(d => d.Children)
                .Include(d => d.Offices)
                .Include(d => d.Manager)
                .Include(d => d.Deputy)
                .Include(d => d.CashCustodian)
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.DepartmentId == id);
            EmployeeReadAccess.Apply(department);
            return department;
        }

        public async Task<List<Department>> GetTreeAsync()
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var all = await Db.Departments.AsNoTracking().ToListAsync();
            var lookup = all.ToLookup(d => d.ParentDepartmentId);

            foreach (var dept in all)
                dept.Children = lookup[dept.DepartmentId].ToList();

            return all.Where(d => d.ParentDepartmentId == null).OrderBy(d => d.Title).ToList();
        }

        public async Task<bool> ExistsTitleAsync(string title, short? parentId = null, short? excludeId = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            title = title.Trim();
            var query = Db.Departments.Where(d => d.Title == title && d.ParentDepartmentId == parentId);
            if (excludeId.HasValue)
                query = query.Where(d => d.DepartmentId != excludeId.Value);
            return await query.AnyAsync();
        }

        public async Task<Department> CreateAsync(Department department)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            if (department == null) throw new ArgumentNullException(nameof(department));
            if (string.IsNullOrWhiteSpace(department.Title))
                throw new InvalidOperationException("نام دپارتمان الزامی است.");

            department.Title = department.Title.Trim();
            ValidateFields(department);

            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            if (await ExistsTitleAsync(department.Title, department.ParentDepartmentId))
                throw new InvalidOperationException("دپارتمان هم‌نام در همین سطح والد وجود دارد.");

            if (department.ParentDepartmentId.HasValue)
            {
                var parentExists = await Db.Departments.AnyAsync(d => d.DepartmentId == department.ParentDepartmentId.Value);
                if (!parentExists)
                    throw new InvalidOperationException("دپارتمان والد یافت نشد.");
            }

            if (department.DepartmentId > 0 && department.ParentDepartmentId == department.DepartmentId)
                throw new InvalidOperationException(DepartmentHierarchy.SelfParentMessage);

            foreach (var office in department.Offices)
            {
                if (office.OfficeId == Guid.Empty)
                    office.OfficeId = Guid.NewGuid();
            }

            return await BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, async () =>
            {
                var ownsTransaction = Db.Database.CurrentTransaction == null;
                using var files = FileConsistencyScope.EnterFor(Db, ownsTransaction);
                await using var tx = ownsTransaction
                    ? await Db.Database.BeginTransactionAsync()
                    : null;
                try
                {
                    if (await ExistsTitleAsync(department.Title, department.ParentDepartmentId))
                        throw new InvalidOperationException("دپارتمان هم‌نام در همین سطح والد وجود دارد.");

                    Db.Departments.Add(department);
                    await Db.SaveChangesAsync();
                    await Documents.SyncDepartmentLogoAsync(Db, department);
                    await Db.SaveChangesAsync();
                    if (tx != null)
                        await tx.CommitAsync();
                    files.Succeed();
                    return department;
                }
                catch (DbUpdateException ex)
                {
                    if (tx != null)
                        await tx.RollbackAsync();
                    files.Fail();
                    throw new InvalidOperationException(
                        "خطا در ذخیره دپارتمان: " + (ex.GetBaseException()?.Message ?? ex.Message), ex);
                }
                catch
                {
                    if (tx != null)
                        await tx.RollbackAsync();
                    files.Fail();
                    throw;
                }
            });
        }

        public async Task<Department> UpdateAsync(Department department)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            if (department == null) throw new ArgumentNullException(nameof(department));
            if (department.DepartmentId <= 0)
                throw new InvalidOperationException("شناسه دپارتمان نامعتبر است.");
            if (string.IsNullOrWhiteSpace(department.Title))
                throw new InvalidOperationException("نام دپارتمان الزامی است.");

            department.Title = department.Title.Trim();
            ValidateFields(department);

            if (department.ParentDepartmentId == department.DepartmentId)
                throw new InvalidOperationException(DepartmentHierarchy.SelfParentMessage);

            // Snapshot before borrowed-context isolation parks and reverts a tracked
            // Department. UpdateAsync copies from this payload, not from the parked instance.
            var payload = SnapshotUpdatePayload(department);

            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            return await BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, async () =>
            {
                if (await ExistsTitleAsync(payload.Title, payload.ParentDepartmentId, payload.DepartmentId))
                    throw new InvalidOperationException("دپارتمان هم‌نام در همین سطح والد وجود دارد.");

                var existing = await Db.Departments
                    .Include(d => d.Offices)
                    .FirstOrDefaultAsync(d => d.DepartmentId == payload.DepartmentId);

                if (existing == null)
                    throw new InvalidOperationException("دپارتمان یافت نشد.");

                await EnsureParentDoesNotCycleAsync(payload.DepartmentId, payload.ParentDepartmentId);

                existing.Title = payload.Title;
                existing.ParentDepartmentId = payload.ParentDepartmentId;
                existing.IsActive = payload.IsActive;
                existing.SecurityLevel = payload.SecurityLevel;
                existing.EstablishedDate = payload.EstablishedDate;
                existing.ApprovedCapacity = payload.ApprovedCapacity;
                existing.LogoPath = payload.LogoPath;
                existing.ManagerEmployeeId = payload.ManagerEmployeeId;
                existing.DeputyEmployeeId = payload.DeputyEmployeeId;
                existing.CashCustodianEmployeeId = payload.CashCustodianEmployeeId;
                existing.CostCenterCode = payload.CostCenterCode;
                existing.AnnualBudget = payload.AnnualBudget;
                existing.PettyCashLimit = payload.PettyCashLimit;
                existing.Description = payload.Description;

                // ادغام دفاتر: ردیف‌های موجود به‌روز می‌شوند، تازه‌ها اضافه و حذف‌شده‌ها پاک می‌شوند.
                // (پاک‌کردن همه و افزودن دوباره با همان OfficeId، دو نمونه با یک کلید در ردیابی EF می‌سازد.)
                var incomingOffices = payload.Offices.ToList();
                var incomingOfficeIds = incomingOffices
                    .Where(o => o.OfficeId != Guid.Empty)
                    .Select(o => o.OfficeId)
                    .ToHashSet();

                foreach (var removed in existing.Offices.Where(o => !incomingOfficeIds.Contains(o.OfficeId)).ToList())
                {
                    existing.Offices.Remove(removed);
                    Db.DepartmentOffices.Remove(removed);
                }

                foreach (var office in incomingOffices)
                {
                    var officeName = string.IsNullOrWhiteSpace(office.Name) ? "—" : office.Name.Trim();
                    var current = office.OfficeId == Guid.Empty
                        ? null
                        : existing.Offices.FirstOrDefault(o => o.OfficeId == office.OfficeId);

                    if (current != null)
                    {
                        current.Name = officeName;
                        current.City = office.City;
                        current.Address = office.Address;
                    }
                    else
                    {
                        var createdOffice = new DepartmentOffice
                        {
                            OfficeId = office.OfficeId == Guid.Empty ? Guid.NewGuid() : office.OfficeId,
                            DepartmentId = existing.DepartmentId,
                            Name = officeName,
                            City = office.City,
                            Address = office.Address
                        };
                        existing.Offices.Add(createdOffice);
                        // افزودن به مجموعهٔ والد ردیابی‌شده به‌تنهایی ردیف را Modified می‌کند؛ درج صریح لازم است.
                        Db.DepartmentOffices.Add(createdOffice);
                    }
                }

                var ownsTransaction = Db.Database.CurrentTransaction == null;
                using var files = FileConsistencyScope.EnterFor(Db, ownsTransaction);
                await using var tx = ownsTransaction
                    ? await Db.Database.BeginTransactionAsync()
                    : null;
                try
                {
                    await Documents.SyncDepartmentLogoAsync(Db, existing);
                    await Db.SaveChangesAsync();
                    if (tx != null)
                        await tx.CommitAsync();
                    files.Succeed();
                    return existing;
                }
                catch (DbUpdateException ex)
                {
                    if (tx != null)
                        await tx.RollbackAsync();
                    files.Fail();
                    throw new InvalidOperationException(
                        "خطا در به‌روزرسانی دپارتمان: " + (ex.GetBaseException()?.Message ?? ex.Message), ex);
                }
                catch
                {
                    if (tx != null)
                        await tx.RollbackAsync();
                    files.Fail();
                    throw;
                }
            });
        }

        public async Task<List<DepartmentMemberRow>> ListMembersAsync(short departmentId)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            return await Db.EmployeeSupplements.AsNoTracking()
                .Where(item => item.DepartmentId == departmentId && !item.Employee.IsDeleted)
                .OrderBy(item => item.Employee.LastName)
                .ThenBy(item => item.Employee.FirstName)
                .Select(item => new DepartmentMemberRow
                {
                    FullName = (item.Employee.FirstName + " " + item.Employee.LastName).Trim(),
                    PersonnelCode = item.PersonnelCode,
                    Position = item.PositionTitle,
                    StartDate = item.StartDate
                })
                .ToListAsync();
        }

        public async Task<Dictionary<short, int>> CountMembersAsync()
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var rows = await Db.EmployeeSupplements
                .Where(s => s.DepartmentId != null && !s.Employee.IsDeleted)
                .GroupBy(s => s.DepartmentId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync();

            return rows.Where(x => x.Key != null).ToDictionary(x => x.Key!.Value, x => x.Count);
        }

        public async Task<List<Department>> GetEligibleParentsAsync(short? editingId = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var all = await Db.Departments.AsNoTracking().OrderBy(item => item.Title).ToListAsync();
            var parentById = all.ToDictionary(item => item.DepartmentId, item => item.ParentDepartmentId);
            return all
                .Where(item => DepartmentHierarchy.IsEligibleParent(parentById, editingId, item.DepartmentId))
                .ToList();
        }

        public async Task<Department> ReparentAsync(short id, short? newParentId)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            if (id <= 0)
                throw new InvalidOperationException("شناسه دپارتمان نامعتبر است.");
            if (newParentId == id)
                throw new InvalidOperationException(DepartmentHierarchy.SelfParentMessage);

            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            return await BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, async () =>
            {
                var existing = await Db.Departments.FirstOrDefaultAsync(item => item.DepartmentId == id)
                    ?? throw new InvalidOperationException("دپارتمان یافت نشد.");

                if (newParentId.HasValue)
                {
                    var parentExists = await Db.Departments.AnyAsync(item => item.DepartmentId == newParentId.Value);
                    if (!parentExists)
                        throw new InvalidOperationException("دپارتمان والد یافت نشد.");
                }

                await EnsureParentDoesNotCycleAsync(id, newParentId);
                if (await ExistsTitleAsync(existing.Title, newParentId, existing.DepartmentId))
                    throw new InvalidOperationException("دپارتمان هم‌نام در همین سطح والد وجود دارد.");

                existing.ParentDepartmentId = newParentId;
                await Db.SaveChangesAsync();
                return existing;
            });
        }

        public async Task<bool> DeleteAsync(short id)
        {
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.DepartmentsWrite);
            return await BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, async () =>
            {
            var dept = await Db.Departments
                .Include(d => d.Children)
                .Include(d => d.Employees).ThenInclude(employee => employee.Employee)
                .Include(d => d.Offices)
                .Include(d => d.Positions)
                .FirstOrDefaultAsync(d => d.DepartmentId == id);

            if (dept == null) return false;

            if (dept.Title == OrgChartLayout.HeadquartersTitle)
                throw new InvalidOperationException("ستاد مرکزی ریشه چارت است و قابل حذف نیست.");

            if (dept.Children.Any())
                throw new InvalidOperationException("این دپارتمان زیرمجموعه دارد و قابل حذف نیست. ابتدا دپارتمان‌های فرزند را جابه‌جا یا حذف کنید.");

            if (dept.Positions.Any())
                throw new InvalidOperationException("این دپارتمان جایگاه سازمانی دارد و قابل حذف نیست. ابتدا جایگاه‌ها را حذف کنید.");

            if (dept.Employees.Any(row => row.Employee != null && !row.Employee.IsDeleted))
                throw new InvalidOperationException("این دپارتمان کارمند فعال دارد و قابل حذف نیست. ابتدا کارکنان را به دپارتمان دیگری منتقل کنید.");

            if (dept.Employees.Any())
                throw new InvalidOperationException("پرونده کارمند حذف‌شده هنوز به این دپارتمان وصل است و قابل حذف نیست.");

            await DepartmentDeleteBlockers.ThrowIfBlockedAsync(Db, id);

                var ownsTransaction = Db.Database.CurrentTransaction == null;
                using var files = FileConsistencyScope.EnterFor(Db, ownsTransaction);
                await using var tx = ownsTransaction
                    ? await Db.Database.BeginTransactionAsync()
                    : null;
                try
                {
                    await Documents.RemoveDepartmentAsync(Db, id);
                    Db.Departments.Remove(dept);
                    await Db.SaveChangesAsync();
                    if (tx != null)
                        await tx.CommitAsync();
                    files.Succeed();
                    return true;
                }
                catch (Exception ex) when (DepartmentDeleteBlockers.IsForeignKeyFailure(ex))
                {
                    if (tx != null)
                        await tx.RollbackAsync();
                    files.Fail();
                    throw new InvalidOperationException(DepartmentDeleteBlockers.RaceRefusalMessage, ex);
                }
                catch
                {
                    if (tx != null)
                        await tx.RollbackAsync();
                    files.Fail();
                    throw;
                }
            });
        }

        private static Department SnapshotUpdatePayload(Department department) => new()
        {
            DepartmentId = department.DepartmentId,
            Title = department.Title,
            ParentDepartmentId = department.ParentDepartmentId,
            IsActive = department.IsActive,
            SecurityLevel = department.SecurityLevel,
            EstablishedDate = department.EstablishedDate,
            ApprovedCapacity = department.ApprovedCapacity,
            LogoPath = department.LogoPath,
            ManagerEmployeeId = department.ManagerEmployeeId,
            DeputyEmployeeId = department.DeputyEmployeeId,
            CashCustodianEmployeeId = department.CashCustodianEmployeeId,
            CostCenterCode = department.CostCenterCode,
            AnnualBudget = department.AnnualBudget,
            PettyCashLimit = department.PettyCashLimit,
            Description = department.Description,
            Offices = department.Offices.Select(office => new DepartmentOffice
            {
                OfficeId = office.OfficeId,
                DepartmentId = department.DepartmentId,
                Name = office.Name,
                City = office.City,
                Address = office.Address
            }).ToList()
        };

        /// <summary>حدود طول و مقادیر منفی را قبل از رسیدن به SQL بررسی می‌کند (پیام فارسی به‌جای خطای مبهم).</summary>
        private static void ValidateFields(Department department)
        {
            if (department.Title.Length > 100)
                throw new InvalidOperationException("نام دپارتمان نباید بیش از ۱۰۰ نویسه باشد.");
            if (department.SecurityLevel?.Length > 50)
                throw new InvalidOperationException("سطح حفاظتی نباید بیش از ۵۰ نویسه باشد.");
            if (department.CostCenterCode?.Length > 50)
                throw new InvalidOperationException("کد مرکز هزینه نباید بیش از ۵۰ نویسه باشد.");
            if (department.Description?.Length > 500)
                throw new InvalidOperationException("توضیحات نباید بیش از ۵۰۰ نویسه باشد.");
            if (department.ApprovedCapacity < 0)
                throw new InvalidOperationException("ظرفیت مصوب نمی‌تواند منفی باشد.");
            if (department.AnnualBudget < 0)
                throw new InvalidOperationException("بودجه سالانه نمی‌تواند منفی باشد.");
            if (department.PettyCashLimit < 0)
                throw new InvalidOperationException("سقف تنخواه نمی‌تواند منفی باشد.");

            var roles = new[] { department.ManagerEmployeeId, department.DeputyEmployeeId, department.CashCustodianEmployeeId }
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .ToList();
            if (roles.Count != roles.Distinct().Count())
                throw new InvalidOperationException("یک نفر نمی‌تواند هم‌زمان بیش از یک نقش (مدیر، جانشین یا تنخواه‌دار) داشته باشد.");

            foreach (var office in department.Offices)
            {
                if (office.Name?.Trim().Length > 100)
                    throw new InvalidOperationException("نام دفتر نباید بیش از ۱۰۰ نویسه باشد.");
                if (office.City?.Length > 100)
                    throw new InvalidOperationException("نام شهر دفتر نباید بیش از ۱۰۰ نویسه باشد.");
                if (office.Address?.Length > 500)
                    throw new InvalidOperationException("نشانی دفتر نباید بیش از ۵۰۰ نویسه باشد.");
            }
        }

        private async Task EnsureParentDoesNotCycleAsync(short departmentId, short? parentId)
        {
            if (parentId is not short candidate)
                return;
            if (candidate == departmentId)
                throw new InvalidOperationException(DepartmentHierarchy.SelfParentMessage);

            var parentById = await Db.Departments
                .AsNoTracking()
                .ToDictionaryAsync(item => item.DepartmentId, item => item.ParentDepartmentId);
            if (DepartmentHierarchy.WouldCreateCycle(parentById, departmentId, candidate))
                throw new InvalidOperationException(DepartmentHierarchy.CycleMessage);
        }

        public void Dispose()
        {
            if (_ownsContext) _owned?.Dispose();
        }

        private OperationScope Enter()
        {
            if (_operation.Value != null || _factory == null)
                return OperationScope.None;

            var db = _factory.CreateDbContext();
            _operation.Value = db;
            return new OperationScope(this, db);
        }

        private sealed class OperationScope : IAsyncDisposable
        {
            private readonly DepartmentService? _owner;
            private readonly PersonnelDbContext? _db;

            private OperationScope()
            {
            }

            public OperationScope(DepartmentService owner, PersonnelDbContext db)
            {
                _owner = owner;
                _db = db;
            }

            public static OperationScope None { get; } = new();

            public async ValueTask DisposeAsync()
            {
                if (_owner == null || _db == null)
                    return;

                _owner._operation.Value = null;
                await _db.DisposeAsync();
            }
        }
    }
}
