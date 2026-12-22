using System.Text.Json;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class OrgChartAuthorizationTests
{
    private const string NationalCode = "0499370899";
    private const string ManagerNationalCode = "0013542419";
    private const string PersonnelCode = "P-1001";
    private const string PortraitPath = "files/photo.jpg";
    private const string ResumePath = "files/resume.pdf";
    private const string ManagerPortraitPath = "files/manager.jpg";

    [Fact]
    public async Task SignedOut_OrgChartReads_ThrowUnauthorized_BeforeAContextIsCreated()
    {
        AuthSession.SignOut();
        var factory = new RejectingFactory();
        var service = new OrgChartService(factory);

        var load = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.LoadAsync());
        var withHeadquarters = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.LoadAsync(ensureHeadquarters: true));
        var department = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.LoadDepartmentAsync(1));
        var graphs = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.LoadRedactedGraphsAsync());

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, load.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, withHeadquarters.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, department.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, graphs.Message);
        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public async Task Viewer_LoadAsync_PreservesChartFieldsAndHidesRestrictedData()
    {
        await using var store = await SeedAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            var snapshot = await new OrgChartService(store.Db).LoadAsync();
            AssertPermittedChartFields(snapshot, store, portraitsVisible: false);

            var payload = JsonSerializer.Serialize(snapshot);
            Assert.DoesNotContain(NationalCode, payload);
            Assert.DoesNotContain(ManagerNationalCode, payload);
            Assert.DoesNotContain("85000000", payload);
            Assert.DoesNotContain("6037990000000006", payload);
            Assert.DoesNotContain(ResumePath, payload);
            Assert.DoesNotContain("IR120170000000123456789001", payload);

            var graphs = await new OrgChartService(store.Db).LoadRedactedGraphsAsync();
            AssertViewerGraphsAreRedacted(graphs, store);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_LoadAsync_PreserveChartFieldsAndFullAuthorizedGraphs(string role)
    {
        await using var store = await SeedAsync();
        SignIn(role);
        try
        {
            var snapshot = await new OrgChartService(store.Db).LoadAsync();
            AssertPermittedChartFields(snapshot, store, portraitsVisible: true);

            var graphs = await new OrgChartService(store.Db).LoadRedactedGraphsAsync();
            var employee = Assert.Single(graphs.People, item => item.Employee.FirstName == "آوا").Employee;
            var manager = Assert.Single(graphs.Departments, item => item.DepartmentId == store.DepartmentId).Manager;

            Assert.Equal(NationalCode, employee.NationalCode);
            Assert.Equal("123", employee.BirthCertificateNumber);
            Assert.Equal("1234567890", employee.InsuranceNumber);
            Assert.Equal(85000000m, employee.Supplement!.Salary);
            Assert.Single(employee.BankAccounts);
            Assert.Equal("6037990000000006", employee.BankAccounts.Single().CardNumber);
            Assert.Single(employee.BackgroundRecords);
            Assert.Single(employee.RelatedPersons);
            Assert.Contains(employee.PersonFiles, file => file.FileAddress == ResumePath);
            Assert.Contains(employee.PersonFiles, file => file.FileAddress == PortraitPath);
            Assert.NotNull(employee.Supplement.DirectManager);
            Assert.Equal(ManagerNationalCode, employee.Supplement.DirectManager!.NationalCode);

            Assert.NotNull(manager);
            Assert.Equal("رضا", manager!.FirstName);
            Assert.Equal(ManagerNationalCode, manager.NationalCode);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_FactoryLoad_CreatesAndDisposesOneContext()
    {
        await using var store = await SeedAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            var factory = new OfflineFactory(store.Options);
            using var service = new OrgChartService(factory);
            Assert.Equal(0, factory.CreateCalls);

            var snapshot = await service.LoadAsync();
            AssertPermittedChartFields(snapshot, store, portraitsVisible: false);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.DisposeCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task LoadAsync_EnsureHeadquarters_CreatesTheRootDepartmentOnce()
    {
        await using var store = await SeedAsync();
        SignIn(AppRoles.Hr);
        try
        {
            var service = new OrgChartService(store.Db);
            var first = await service.LoadAsync(ensureHeadquarters: true);
            var second = await service.LoadAsync(ensureHeadquarters: true);

            Assert.Contains(first.Departments, item => item.Title == OrgChartLayout.HeadquartersTitle);
            Assert.Equal(
                first.Departments.Count(item => item.Title == OrgChartLayout.HeadquartersTitle),
                second.Departments.Count(item => item.Title == OrgChartLayout.HeadquartersTitle));
            Assert.Equal(1, second.Departments.Count(item => item.Title == OrgChartLayout.HeadquartersTitle));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void OrgChartPages_DoNotQueryPersonnelDbContextForEmployees()
    {
        var root = FindRepoRoot();
        var orgChart = File.ReadAllText(Path.Combine(root, "HR", "Pages", "OrgChartPage.xaml.cs"));
        var departmentDetail = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DepartmentDetailPage.xaml.cs"));

        Assert.DoesNotContain("EmployeeSupplements", orgChart);
        Assert.DoesNotContain("db.Employees", orgChart);
        Assert.DoesNotContain("LoadPeopleAsync", orgChart);
        Assert.DoesNotContain("LoadDepartmentsAsync", orgChart);
        Assert.DoesNotContain("CreateDbContext()", orgChart);
        Assert.DoesNotContain("new DepartmentService(", orgChart);
        Assert.Contains("new OrgChartService(_dbContextFactory)", orgChart);
        Assert.Contains("orgChart.LoadAsync(ensureHeadquarters: true)", orgChart);
        Assert.Contains("snapshot.Positions", orgChart);
        Assert.Contains("OrgChartViewMode", orgChart);

        Assert.DoesNotContain("OrgChartPage.LoadPeopleAsync", departmentDetail);
        Assert.DoesNotContain("OrgChartPage.LoadDepartmentsAsync", departmentDetail);
        Assert.Contains("new OrgChartService(_dbContextFactory)", departmentDetail);
        Assert.Contains("orgChart.LoadDepartmentAsync(_department.Id)", departmentDetail);
        Assert.Contains("snapshot.Positions", departmentDetail);
        Assert.Contains("OrgChartViewMode", departmentDetail);
    }

    [Fact]
    public void FactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory()
    {
        var factory = new RejectingFactory();
        var service = new OrgChartService(factory);

        Assert.Equal(0, factory.CreateCalls);
        service.Dispose();

        Assert.Equal(0, factory.CreateCalls);
        Assert.Throws<ArgumentNullException>(() => new OrgChartService((IDbContextFactory<PersonnelDbContext>)null!));
    }

    private static void AssertPermittedChartFields(OrgChartSnapshot snapshot, SeedStore store, bool portraitsVisible)
    {
        var department = Assert.Single(snapshot.Departments, item => item.Id == store.DepartmentId);
        Assert.Equal("منابع انسانی", department.Title);
        Assert.Equal(store.ManagerId, department.ManagerId);
        Assert.Equal("رضا مدیری", department.ManagerName);
        Assert.Equal("files/hr-logo.png", department.LogoPath);

        var employee = Assert.Single(snapshot.People, item => item.EmployeeId == store.EmployeeId);
        Assert.Equal("آوا تست", employee.Name);
        Assert.Equal("کارشناس", employee.Position);
        Assert.Equal(store.DepartmentId, employee.DepartmentId);
        Assert.Equal(portraitsVisible ? PortraitPath : null, employee.PhotoPath);
        Assert.False(employee.IsDeleted);

        var manager = Assert.Single(snapshot.People, item => item.EmployeeId == store.ManagerId);
        Assert.Equal("رضا مدیری", manager.Name);
        Assert.Equal("مدیر", manager.Position);
        Assert.Equal(portraitsVisible ? ManagerPortraitPath : null, manager.PhotoPath);

        var deleted = Assert.Single(snapshot.People, item => item.EmployeeId == store.DeletedEmployeeId);
        Assert.True(deleted.IsDeleted);

        var tree = OrgChartLayout.Build(snapshot.Departments, snapshot.People);
        if (portraitsVisible)
            Assert.Contains(Flatten(tree), box => box.EmployeeId == store.EmployeeId && box.LogoPath == PortraitPath);
        else
            Assert.Contains(Flatten(tree), box => box.EmployeeId == store.EmployeeId && string.IsNullOrEmpty(box.LogoPath));
        Assert.Contains(Flatten(tree), box => box.EmployeeId == store.ManagerId && box.Subtitle == "مدیر");
        Assert.DoesNotContain(Flatten(tree), box => box.EmployeeId == store.DeletedEmployeeId);
        Assert.Contains(Flatten(tree), box => box.DepartmentId == store.DepartmentId && box.Title == "منابع انسانی");
    }

    private static void AssertViewerGraphsAreRedacted(OrgChartRedactedGraphs graphs, SeedStore store)
    {
        var employee = Assert.Single(graphs.People, item => item.EmployeeId == store.EmployeeId).Employee;
        Assert.Equal("آوا", employee.FirstName);
        Assert.Equal("تست", employee.LastName);
        Assert.Equal(string.Empty, employee.NationalCode);
        Assert.Equal(string.Empty, employee.BirthCertificateNumber);
        Assert.Equal(string.Empty, employee.InsuranceNumber);
        Assert.Empty(employee.BankAccounts);
        Assert.Empty(employee.BackgroundRecords);
        Assert.Empty(employee.RelatedPersons);
        Assert.Empty(employee.ForeignRelatives);
        Assert.Equal(0, employee.Supplement!.Salary);
        Assert.Null(employee.Supplement.ResumeFileId);
        Assert.DoesNotContain(employee.PersonFiles, file => file.FileAddress == ResumePath);
        Assert.DoesNotContain(employee.PersonFiles, file => file.FileAddress == PortraitPath);
        Assert.Empty(employee.PersonFiles);
        Assert.Equal(string.Empty, employee.Email);
        Assert.Empty(employee.PhoneNumbers);
        Assert.Empty(employee.Addresses);

        Assert.NotNull(employee.Supplement.DirectManager);
        Assert.Equal("رضا", employee.Supplement.DirectManager!.FirstName);
        Assert.Equal(string.Empty, employee.Supplement.DirectManager.NationalCode);
        Assert.Empty(employee.Supplement.DirectManager.BankAccounts);

        var department = Assert.Single(graphs.Departments, item => item.DepartmentId == store.DepartmentId);
        Assert.NotNull(department.Manager);
        Assert.Equal("رضا", department.Manager!.FirstName);
        Assert.Equal("مدیری", department.Manager.LastName);
        Assert.Equal(string.Empty, department.Manager.NationalCode);
        Assert.Empty(department.Manager.BankAccounts);
        Assert.DoesNotContain(department.Manager.PersonFiles, file => file.FileType.Title.Contains("رزومه"));
    }

    private static IEnumerable<OrgBox> Flatten(OrgBox box)
    {
        yield return box;
        foreach (var child in box.Children)
        {
            foreach (var nested in Flatten(child))
                yield return nested;
        }
    }

    private static async Task<SeedStore> SeedAsync()
    {
        var databaseName = "orgchart-read-" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        var db = new OfflinePersonnelDbContext(options);

        db.Genders.Add(new Gender { GenderId = 1, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        db.Banks.Add(new Bank { BankId = 1, Title = "ملی" });
        db.AccountTypeBanks.Add(new AccountTypeBank { AccountTypeId = 1, Title = "جاری" });
        db.FileTypes.Add(new FileType { FileTypeId = 1, Title = "عکس پرسنلی" });
        db.FileTypes.Add(new FileType { FileTypeId = 2, Title = "رزومه" });
        db.RecordTypes.Add(new RecordType { RecordTypeId = 1, Title = "کیفری" });
        await db.SaveChangesAsync();

        var department = new Department
        {
            Title = "منابع انسانی",
            IsActive = true,
            LogoPath = "files/hr-logo.png"
        };
        db.Departments.Add(department);
        await db.SaveChangesAsync();

        var manager = NewEmployee("رضا", "مدیری", ManagerNationalCode, "boss@example.com");
        var employee = NewEmployee("آوا", "تست", NationalCode, "ava@example.com");
        var deleted = NewEmployee("حذف", "شده", "0012345678", "gone@example.com");
        deleted.IsDeleted = true;
        db.Employees.AddRange(manager, employee, deleted);
        await db.SaveChangesAsync();

        var resume = new PersonFile
        {
            PersonFileId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            FileTypeId = 2,
            FileAddress = ResumePath,
            FileSize = 12
        };
        db.PersonFiles.AddRange(
            new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = employee.EmployeeId,
                FileTypeId = 1,
                FileAddress = PortraitPath,
                FileSize = 8
            },
            resume,
            new PersonFile
            {
                PersonFileId = Guid.NewGuid(),
                EmployeeId = manager.EmployeeId,
                FileTypeId = 1,
                FileAddress = ManagerPortraitPath,
                FileSize = 8
            });
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = manager.EmployeeId,
            PositionTitle = "مدیر",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2018, 1, 1),
            Salary = 120000000m,
            PersonnelCode = "P-9000",
            DepartmentId = department.DepartmentId
        });
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 3, 21),
            Salary = 85000000m,
            PersonnelCode = PersonnelCode,
            DepartmentId = department.DepartmentId,
            DirectManagerEmployeeId = manager.EmployeeId,
            ResumeFileId = resume.PersonFileId
        });
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = deleted.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2019, 1, 1),
            Salary = 1000m,
            PersonnelCode = "P-0000",
            DepartmentId = department.DepartmentId
        });
        db.BankAccounts.Add(new BankAccount
        {
            BankAccountId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            BankId = 1,
            AccountTypeId = 1,
            AccountNumber = "1234567890",
            Sheba = "IR120170000000123456789001",
            CardNumber = "6037990000000006"
        });
        db.BankAccounts.Add(new BankAccount
        {
            BankAccountId = Guid.NewGuid(),
            EmployeeId = manager.EmployeeId,
            BankId = 1,
            AccountTypeId = 1,
            AccountNumber = "9999999999",
            Sheba = "IR120170000000999999999901",
            CardNumber = "6037990000000007"
        });
        db.BackgroundRecords.Add(new BackgroundRecord
        {
            BackgroundRecordId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            RecordTypeId = 1,
            Title = "سابقه",
            Description = "محرمانه"
        });
        db.RelatedPersons.Add(new RelatedPerson
        {
            RelatedPersonId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            FirstName = "مینا",
            LastName = "تست",
            FatherName = "حسن",
            BirthCertificateNumber = "321",
            JobTitle = "خانه‌دار",
            Relationship = "همسر",
            NationalCode = "0012345678"
        });
        department.ManagerEmployeeId = manager.EmployeeId;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        return new SeedStore(db, options, department.DepartmentId, employee.EmployeeId, manager.EmployeeId, deleted.EmployeeId);
    }

    private static Employee NewEmployee(string firstName, string lastName, string nationalCode, string email)
        => new()
        {
            EmployeeId = Guid.NewGuid(),
            FirstName = firstName,
            LastName = lastName,
            FatherName = "حسن",
            NationalCode = nationalCode,
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = email,
            InsuranceNumber = "1234567890",
            GenderId = 1,
            MaritalStatusId = 1
        };

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed class SeedStore : IAsyncDisposable
    {
        public SeedStore(
            OfflinePersonnelDbContext db,
            DbContextOptions<PersonnelDbContext> options,
            short departmentId,
            Guid employeeId,
            Guid managerId,
            Guid deletedEmployeeId)
        {
            Db = db;
            Options = options;
            DepartmentId = departmentId;
            EmployeeId = employeeId;
            ManagerId = managerId;
            DeletedEmployeeId = deletedEmployeeId;
        }

        public OfflinePersonnelDbContext Db { get; }
        public DbContextOptions<PersonnelDbContext> Options { get; }
        public short DepartmentId { get; }
        public Guid EmployeeId { get; }
        public Guid ManagerId { get; }
        public Guid DeletedEmployeeId { get; }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class OfflineFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly DbContextOptions<PersonnelDbContext> _options;

        public OfflineFactory(DbContextOptions<PersonnelDbContext> options) => _options = options;

        public int CreateCalls { get; private set; }
        public int DisposeCalls { get; private set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            return new TrackingOfflineContext(_options, () => DisposeCalls++);
        }
    }

    private sealed class TrackingOfflineContext : OfflinePersonnelDbContext
    {
        private readonly Action _onDispose;
        private bool _disposed;

        public TrackingOfflineContext(DbContextOptions<PersonnelDbContext> options, Action onDispose)
            : base(options)
        {
            _onDispose = onDispose;
        }

        public override void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                _onDispose();
            }

            base.Dispose();
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _onDispose();
            }

            await base.DisposeAsync();
        }
    }

    private sealed class RejectingFactory : IDbContextFactory<PersonnelDbContext>
    {
        public int CreateCalls { get; private set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            throw new InvalidOperationException("زمینه نباید برای خواندن بدون ورود ساخته شود.");
        }
    }
}
