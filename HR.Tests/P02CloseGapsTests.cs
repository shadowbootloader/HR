using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Org;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class P02CloseGapsTests
{
    private const string NationalCode = "0499370899";
    private const string OtherNationalCode = "0013542419";
    private const string Phone = "09120000000";
    private const string AddressText = "تهران، خیابان آزادی";
    private const string Email = "ava@example.com";
    private const string PortraitPath = "files/photo.jpg";

    [Fact]
    public async Task SelfScoped_CanReadOwnFile_AndCannotReadAnotherEmployee()
    {
        await using var store = await SeedAsync();
        SignInSelf(store.EmployeeUserId, store.EmployeeId);
        try
        {
            var service = new EmployeeService(store.Db);
            var own = await service.GetByIdAsync(store.EmployeeId);
            Assert.NotNull(own);
            Assert.Equal(NationalCode, own!.NationalCode);
            Assert.Equal(Email, own.Email);
            Assert.Equal(Phone, Assert.Single(own.PhoneNumbers).Number);
            Assert.Equal(AddressText, Assert.Single(own.Addresses).AddressText);
            Assert.Contains(own.PersonFiles, file => file.FileAddress == PortraitPath);

            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetByIdAsync(store.ManagerId));
            Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);

            var listed = await service.GetAllAsync();
            Assert.Equal(store.EmployeeId, Assert.Single(listed).EmployeeId);
            Assert.Equal(NationalCode, listed[0].NationalCode);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_CanReadAnotherEmployeeFullFile(string role)
    {
        await using var store = await SeedAsync();
        SignInRole(role, store.HrUserId);
        try
        {
            var loaded = await new EmployeeService(store.Db).GetByIdAsync(store.EmployeeId);
            Assert.NotNull(loaded);
            Assert.Equal(NationalCode, loaded!.NationalCode);
            Assert.Equal(Email, loaded.Email);
            Assert.Equal(new DateTime(1992, 3, 4), loaded.BirthDate);
            Assert.Single(loaded.PhoneNumbers);
            Assert.Single(loaded.Addresses);
            Assert.Contains(loaded.PersonFiles, file => file.FileAddress == PortraitPath);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Fact]
    public async Task Viewer_DirectoryRead_HidesSensitiveFields_AndKeepsOtherEmployeesVisible()
    {
        await using var store = await SeedAsync();
        SignInRole(AppRoles.Viewer, store.ViewerUserId);
        try
        {
            var service = new EmployeeService(store.Db);
            var loaded = await service.GetByIdAsync(store.EmployeeId);
            Assert.NotNull(loaded);
            Assert.Equal("آوا", loaded!.FirstName);
            Assert.Equal("کارشناس", loaded.Supplement?.PositionTitle);
            Assert.Equal(string.Empty, loaded.NationalCode);
            Assert.Equal(string.Empty, loaded.Email);
            Assert.Equal(default, loaded.BirthDate);
            Assert.Empty(loaded.PhoneNumbers);
            Assert.Empty(loaded.Addresses);
            Assert.Empty(loaded.PersonFiles);

            var listed = await service.GetAllAsync();
            Assert.Contains(listed, item => item.EmployeeId == store.EmployeeId);
            Assert.Contains(listed, item => item.EmployeeId == store.ManagerId);

            var snapshot = await new OrgChartService(store.Db).LoadAsync();
            var person = Assert.Single(snapshot.People, item => item.EmployeeId == store.EmployeeId);
            Assert.Equal("آوا تست", person.Name);
            Assert.Equal("کارشناس", person.Position);
            Assert.True(string.IsNullOrEmpty(person.PhotoPath));
            Assert.Contains(snapshot.Departments, item => item.Title == "منابع انسانی" && item.ManagerName == "رضا مدیری");
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Fact]
    public async Task GetByIdAsync_ExcludesSoftDeletedEmployees_UnlessHrRequestsThem()
    {
        await using var store = await SeedAsync();
        SignInRole(AppRoles.Viewer, store.ViewerUserId);
        try
        {
            var hidden = await new EmployeeService(store.Db).GetByIdAsync(store.DeletedEmployeeId);
            Assert.Null(hidden);
            var hiddenEvenIfAsked = await new EmployeeService(store.Db).GetByIdAsync(store.DeletedEmployeeId, includeDeleted: true);
            Assert.Null(hiddenEvenIfAsked);
        }
        finally
        {
            AuthSession.ResetForTests();
        }

        SignInRole(AppRoles.Hr, store.HrUserId);
        try
        {
            var stillHidden = await new EmployeeService(store.Db).GetByIdAsync(store.DeletedEmployeeId);
            Assert.Null(stillHidden);

            var recovered = await new EmployeeService(store.Db).GetByIdAsync(store.DeletedEmployeeId, includeDeleted: true);
            Assert.NotNull(recovered);
            Assert.True(recovered!.IsDeleted);
            Assert.Equal("حذف", recovered.FirstName);

            var listed = await new EmployeeService(store.Db).GetAllAsync(includeDeleted: true);
            Assert.Contains(listed, item => item.EmployeeId == store.DeletedEmployeeId);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Fact]
    public async Task ExpiredSession_IsRejected_AndSignedOut()
    {
        await using var store = await SeedAsync();
        var now = new DateTime(2026, 12, 22, 8, 0, 0, DateTimeKind.Utc);
        AuthSession.UtcNow = () => now;
        AuthSession.IdleTimeout = TimeSpan.FromMinutes(10);
        SignInRole(AppRoles.Hr, store.HrUserId);
        try
        {
            var live = await new EmployeeService(store.Db).GetByIdAsync(store.EmployeeId);
            Assert.NotNull(live);

            now = now.AddMinutes(11);
            var expired = await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => new EmployeeService(store.Db).GetByIdAsync(store.EmployeeId));
            Assert.Equal(EmployeeReadAccess.SessionExpiredMessage, expired.Message);
            Assert.Null(AuthSession.Current);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Fact]
    public async Task RoleRefresh_DowngradeAndDeactivation_RejectStalePrivileges()
    {
        await using var store = await SeedAsync();
        SignInRole(AppRoles.Hr, store.HrUserId);
        AuthSession.EnableStoreRefresh();
        try
        {
            var full = await new EmployeeService(store.Db).GetByIdAsync(store.EmployeeId);
            Assert.Equal(NationalCode, full!.NationalCode);

            var hr = await store.Db.AppUsers.Include(user => user.Roles).SingleAsync(user => user.AppUserId == store.HrUserId);
            store.Db.UserRoles.RemoveRange(hr.Roles);
            store.Db.UserRoles.Add(new UserRole { AppUserId = hr.AppUserId, RoleId = store.ViewerRoleId });
            await store.Db.SaveChangesAsync();
            store.Db.ChangeTracker.Clear();

            var redacted = await new EmployeeService(store.Db).GetByIdAsync(store.EmployeeId);
            Assert.Equal(string.Empty, redacted!.NationalCode);
            Assert.False(EmployeeReadAccess.CanReadFullEmployeeFile);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => new EmployeeService(store.Db).SoftDeleteAsync(store.EmployeeId));

            var viewer = await store.Db.AppUsers.SingleAsync(user => user.AppUserId == store.HrUserId);
            viewer.IsActive = false;
            await store.Db.SaveChangesAsync();
            store.Db.ChangeTracker.Clear();

            var revoked = await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => new EmployeeService(store.Db).GetByIdAsync(store.EmployeeId));
            Assert.Equal(EmployeeReadAccess.SessionRevokedMessage, revoked.Message);
            Assert.Null(AuthSession.Current);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    [Fact]
    public async Task EnsureHeadquartersAsync_RequiresASignedInSession()
    {
        AuthSession.ResetForTests();
        var factory = new RejectingFactory();
        var signedOut = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => new DepartmentService(factory).EnsureHeadquartersAsync());
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, signedOut.Message);
        Assert.Equal(0, factory.CreateCalls);

        await using var store = await SeedAsync();
        SignInRole(AppRoles.Hr, store.HrUserId);
        try
        {
            var created = await new DepartmentService(store.Db).EnsureHeadquartersAsync();
            Assert.Equal(OrgChartLayout.HeadquartersTitle, created.Title);
            var again = await new DepartmentService(store.Db).EnsureHeadquartersAsync();
            Assert.Equal(created.DepartmentId, again.DepartmentId);
        }
        finally
        {
            AuthSession.ResetForTests();
        }
    }

    private static void SignInRole(string role, Guid userId)
        => AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private static void SignInSelf(Guid userId, Guid employeeId)
        => AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "self",
            DisplayName = "کارمند",
            EmployeeId = employeeId,
            Roles = new[] { "Employee" }
        });

    private static async Task<SqliteSeedStore> SeedAsync()
    {
        var store = SqliteSeedStore.Create();
        var db = store.Db;

        db.Genders.Add(new Gender { GenderId = 1, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        db.FileTypes.Add(new FileType { FileTypeId = 1, Title = "عکس پرسنلی" });
        db.PhoneTypes.Add(new PhoneType { PhoneTypeId = 1, Title = "همراه" });
        db.PhoneStatuses.Add(new PhoneStatus { PhoneStatusId = 1, Title = "فعال" });
        db.Roles.AddRange(
            new Role { RoleId = 1, Name = AppRoles.Admin },
            new Role { RoleId = 2, Name = AppRoles.Hr },
            new Role { RoleId = 3, Name = AppRoles.Viewer });
        await db.SaveChangesAsync();

        var department = new Department { Title = "منابع انسانی", IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();

        var manager = NewEmployee("رضا", "مدیری", OtherNationalCode, "boss@example.com");
        var employee = NewEmployee("آوا", "تست", NationalCode, Email);
        var deleted = NewEmployee("حذف", "شده", "0012345678", "gone@example.com");
        deleted.IsDeleted = true;
        db.Employees.AddRange(manager, employee, deleted);
        await db.SaveChangesAsync();

        db.PersonFiles.Add(new PersonFile
        {
            PersonFileId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            FileTypeId = 1,
            FileAddress = PortraitPath,
            FileSize = 8
        });
        db.PhoneNumbers.Add(new PhoneNumber
        {
            PhoneNumberId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            Number = Phone,
            OwnerFirstName = "آوا",
            OwnerLastName = "تست",
            PhoneNumberType = 1,
            PhoneNumberStatus = 1
        });
        db.Addresses.Add(new Address
        {
            AddressId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            Title = "منزل",
            AddressText = AddressText,
            PostalCode = "1234567890"
        });
        db.EmployeeSupplements.AddRange(
            new EmployeeSupplement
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
            },
            new EmployeeSupplement
            {
                EmployeeSupplementId = Guid.NewGuid(),
                EmployeeId = employee.EmployeeId,
                PositionTitle = "کارشناس",
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2020, 3, 21),
                Salary = 85000000m,
                PersonnelCode = "P-1001",
                DepartmentId = department.DepartmentId,
                DirectManagerEmployeeId = manager.EmployeeId
            },
            new EmployeeSupplement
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
        department.ManagerEmployeeId = manager.EmployeeId;

        var hrUserId = Guid.NewGuid();
        var viewerUserId = Guid.NewGuid();
        var employeeUserId = Guid.NewGuid();
        db.AppUsers.AddRange(
            NewUser(hrUserId, "hr-user", employeeId: null),
            NewUser(viewerUserId, "viewer-user", employeeId: null),
            NewUser(employeeUserId, "self-user", employee.EmployeeId));
        db.UserRoles.AddRange(
            new UserRole { AppUserId = hrUserId, RoleId = 2 },
            new UserRole { AppUserId = viewerUserId, RoleId = 3 },
            new UserRole { AppUserId = employeeUserId, RoleId = 3 });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        store.DepartmentId = department.DepartmentId;
        store.EmployeeId = employee.EmployeeId;
        store.ManagerId = manager.EmployeeId;
        store.DeletedEmployeeId = deleted.EmployeeId;
        store.HrUserId = hrUserId;
        store.ViewerUserId = viewerUserId;
        store.EmployeeUserId = employeeUserId;
        store.ViewerRoleId = 3;
        return store;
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

    private static AppUser NewUser(Guid id, string username, Guid? employeeId)
        => new()
        {
            AppUserId = id,
            Username = username,
            DisplayName = username,
            PasswordHash = new byte[] { 1 },
            PasswordSalt = new byte[] { 1 },
            Iterations = 1,
            EmployeeId = employeeId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

    private sealed class SqliteSeedStore : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private SqliteSeedStore(SqliteConnection connection, OfflinePersonnelDbContext db)
        {
            _connection = connection;
            Db = db;
        }

        public OfflinePersonnelDbContext Db { get; }
        public short DepartmentId { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid ManagerId { get; set; }
        public Guid DeletedEmployeeId { get; set; }
        public Guid HrUserId { get; set; }
        public Guid ViewerUserId { get; set; }
        public Guid EmployeeUserId { get; set; }
        public byte ViewerRoleId { get; set; }

        public static SqliteSeedStore Create()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            var options = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlite(connection)
                .Options;
            var db = new OfflinePersonnelDbContext(options);
            db.Database.EnsureCreated();
            return new SqliteSeedStore(connection, db);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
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
