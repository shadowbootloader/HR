using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Org
{
    public sealed class OrgChartSnapshot
    {
        public IReadOnlyList<OrgDepartmentInput> Departments { get; init; } = Array.Empty<OrgDepartmentInput>();
        public IReadOnlyList<OrgPersonInput> People { get; init; } = Array.Empty<OrgPersonInput>();
        public IReadOnlyList<OrgPositionInput> Positions { get; init; } = Array.Empty<OrgPositionInput>();
    }

    /// <summary>
    /// Authorized org-chart reads. Signed-out callers are rejected before a context is created.
    /// Viewer receives the same chart projection after <see cref="EmployeeReadAccess"/> redaction.
    /// </summary>
    public sealed class OrgChartService : IDisposable
    {
        private readonly PersonnelDbContext? _owned;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;
        private readonly AsyncLocal<PersonnelDbContext?> _operation = new();

        private PersonnelDbContext Db => _operation.Value ?? _owned
            ?? throw new InvalidOperationException("زمینه چارت سازمانی در دسترس نیست.");

        public OrgChartService(PersonnelDbContext db, bool ownsContext = false)
        {
            _owned = db ?? throw new ArgumentNullException(nameof(db));
            _ownsContext = ownsContext;
        }

        public OrgChartService() : this(new PersonnelDbContext(), ownsContext: true)
        {
        }

        public OrgChartService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<OrgChartSnapshot> LoadAsync(bool ensureHeadquarters = false)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            if (ensureHeadquarters)
                await new DepartmentService(Db).EnsureHeadquartersAsync();

            var graphs = await LoadChartGraphsAsync();
            ApplyReadPolicy(graphs);
            return Map(graphs);
        }

        public async Task<OrgChartSnapshot> LoadDepartmentAsync(short departmentId)
        {
            var snapshot = await LoadAsync();
            return OrgChartLayout.ForSubtree(snapshot, departmentId);
        }

        internal async Task<OrgChartRedactedGraphs> LoadRedactedGraphsAsync()
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var graphs = await LoadGraphsAsync();
            ApplyReadPolicy(graphs);
            return graphs;
        }

        public void Dispose()
        {
            if (_ownsContext)
                _owned?.Dispose();
        }

        private async Task<OrgChartRedactedGraphs> LoadChartGraphsAsync()
        {
            var departments = await Db.Departments
                .Include(department => department.Manager)
                .AsNoTracking()
                .ToListAsync();

            var people = await Db.EmployeeSupplements
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.PersonFiles)
                        .ThenInclude(file => file.FileType)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync();

            foreach (var person in people)
                person.Employee.Supplement ??= person;

            var positions = await Db.OrgPositions
                .Include(item => item.JobProfile)
                .Include(item => item.Occupant)
                    .ThenInclude(occupant => occupant!.PersonFiles)
                        .ThenInclude(file => file.FileType)
                .Where(item => item.IsActive)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync();

            return new OrgChartRedactedGraphs
            {
                Departments = departments,
                People = people,
                Positions = positions
            };
        }

        private async Task<OrgChartRedactedGraphs> LoadGraphsAsync()
        {
            var departments = await Db.Departments
                .Include(department => department.Manager)
                    .ThenInclude(manager => manager!.PersonFiles)
                        .ThenInclude(file => file.FileType)
                .Include(department => department.Manager)
                    .ThenInclude(manager => manager!.BankAccounts)
                .Include(department => department.Manager)
                    .ThenInclude(manager => manager!.BackgroundRecords)
                .Include(department => department.Manager)
                    .ThenInclude(manager => manager!.RelatedPersons)
                .Include(department => department.Manager)
                    .ThenInclude(manager => manager!.ForeignRelatives)
                .Include(department => department.Manager)
                    .ThenInclude(manager => manager!.Supplement)
                .Include(department => department.Deputy)
                .Include(department => department.CashCustodian)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync();

            var people = await Db.EmployeeSupplements
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.PersonFiles)
                        .ThenInclude(file => file.FileType)
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.BankAccounts)
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.BackgroundRecords)
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.RelatedPersons)
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.ForeignRelatives)
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.Courses)
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.Educations)
                .Include(item => item.Employee)
                    .ThenInclude(employee => employee.Languages)
                .Include(item => item.DirectManager)
                    .ThenInclude(manager => manager!.PersonFiles)
                        .ThenInclude(file => file.FileType)
                .Include(item => item.DirectManager)
                    .ThenInclude(manager => manager!.BankAccounts)
                .Include(item => item.DirectManager)
                    .ThenInclude(manager => manager!.BackgroundRecords)
                .Include(item => item.DirectManager)
                    .ThenInclude(manager => manager!.RelatedPersons)
                .Include(item => item.DirectManager)
                    .ThenInclude(manager => manager!.ForeignRelatives)
                .Include(item => item.DirectManager)
                    .ThenInclude(manager => manager!.Supplement)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync();

            foreach (var person in people)
                person.Employee.Supplement ??= person;

            var positions = await Db.OrgPositions
                .Include(item => item.JobProfile)
                .Include(item => item.Occupant)
                    .ThenInclude(occupant => occupant!.PersonFiles)
                        .ThenInclude(file => file.FileType)
                .Where(item => item.IsActive)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync();

            return new OrgChartRedactedGraphs
            {
                Departments = departments,
                People = people,
                Positions = positions
            };
        }

        private static void ApplyReadPolicy(OrgChartRedactedGraphs graphs)
        {
            EmployeeReadAccess.Apply(graphs.Departments);
            EmployeeReadAccess.Apply(graphs.People.Select(item => item.Employee));
            EmployeeReadAccess.Apply(graphs.People
                .Select(item => item.DirectManager)
                .OfType<Employee>());
            EmployeeReadAccess.Apply(graphs.Positions
                .Select(item => item.Occupant)
                .OfType<Employee>());
        }

        private static OrgChartSnapshot Map(OrgChartRedactedGraphs graphs)
        {
            var departments = graphs.Departments
                .Select(department => new OrgDepartmentInput
                {
                    Id = department.DepartmentId,
                    Title = department.Title,
                    ParentId = department.ParentDepartmentId,
                    LogoPath = department.LogoPath,
                    ManagerId = department.ManagerEmployeeId,
                    ManagerName = department.Manager == null
                        ? null
                        : (department.Manager.FirstName + " " + department.Manager.LastName).Trim()
                })
                .ToList();

            var people = graphs.People
                .Select(item => new OrgPersonInput
                {
                    EmployeeId = item.EmployeeId,
                    DepartmentId = item.DepartmentId,
                    Name = (item.Employee.FirstName + " " + item.Employee.LastName).Trim(),
                    Position = item.PositionTitle,
                    IsDeleted = item.Employee.IsDeleted,
                    PhotoPath = PortraitPath(item.Employee)
                })
                .ToList();

            var photos = graphs.People.ToDictionary(item => item.EmployeeId, item => PortraitPath(item.Employee));
            var positions = graphs.Positions
                .Select(item =>
                {
                    var occupant = item.Occupant;
                    var occupantLive = occupant != null && !occupant.IsDeleted;
                    string? photo = null;
                    if (occupantLive && occupant != null)
                    {
                        photo = photos.TryGetValue(occupant.EmployeeId, out var fromPeople)
                            ? fromPeople
                            : PortraitPath(occupant);
                    }

                    return new OrgPositionInput
                    {
                        Id = item.Id,
                        DepartmentId = item.DepartmentId,
                        Title = item.Title,
                        JobProfileId = item.JobProfileId,
                        JobProfileTitle = item.JobProfile?.Title,
                        ReportsToPositionId = item.ReportsToPositionId,
                        OccupantEmployeeId = occupantLive ? item.OccupantEmployeeId : null,
                        OccupantName = occupantLive && occupant != null
                            ? (occupant.FirstName + " " + occupant.LastName).Trim()
                            : null,
                        OccupantPhotoPath = photo,
                        SortOrder = item.SortOrder
                    };
                })
                .ToList();

            return new OrgChartSnapshot
            {
                Departments = departments,
                People = people,
                Positions = positions
            };
        }

        private static string? PortraitPath(Employee employee)
            => EmployeePhotos.PortraitPath(employee.PersonFiles);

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
            private readonly OrgChartService? _owner;
            private readonly PersonnelDbContext? _db;

            private OperationScope()
            {
            }

            public OperationScope(OrgChartService owner, PersonnelDbContext db)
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

    internal sealed class OrgChartRedactedGraphs
    {
        public List<Department> Departments { get; init; } = new();
        public List<EmployeeSupplement> People { get; init; } = new();
        public List<OrgPosition> Positions { get; init; } = new();
    }
}
