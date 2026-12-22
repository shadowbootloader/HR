using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class EmployeeReadAuthorizationTests
{
    private const string NationalCode = "0499370899";
    private const string ManagerNationalCode = "0013542419";
    private const string PersonnelCode = "P-1001";

    [Theory]
    [InlineData(AppRoles.Viewer, false)]
    [InlineData(AppRoles.Hr, true)]
    [InlineData(AppRoles.Admin, true)]
    public void FullFileAccess_FollowsTheSignedInRole(string role, bool allowed)
    {
        SignIn(role);
        try
        {
            Assert.Equal(allowed, EmployeeReadAccess.CanReadFullEmployeeFile);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void FullFileAccess_DeniesASignedOutSession()
    {
        AuthSession.SignOut();
        Assert.False(EmployeeReadAccess.CanReadFullEmployeeFile);
    }

    [Fact]
    public async Task SignedOut_EmployeeReads_ThrowUnauthorized_BeforeAContextIsCreated()
    {
        AuthSession.SignOut();
        var factory = new TrackingFactory();
        var service = new EmployeeService(factory);

        var all = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetAllAsync());
        var byId = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetByIdAsync(Guid.NewGuid()));
        var search = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SearchAsync("آوا"));
        var byPersonnel = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetByPersonnelCodeAsync(PersonnelCode));
        var byNational = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetByNationalCodeAsync(NationalCode));

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, all.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, byId.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, search.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, byPersonnel.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, byNational.Message);
        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public async Task Viewer_GetByIdAsync_ReturnsARedactedFile_WithoutRestrictedFields()
    {
        await using var db = await SeedAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            var loaded = await new EmployeeService(db).GetByIdAsync(EmployeeId(db));
            Assert.NotNull(loaded);
            AssertDirectoryFieldsRemain(loaded!);
            AssertRestrictedFieldsAreHidden(loaded!);
            Assert.NotNull(loaded!.Supplement?.DirectManager);
            Assert.Equal(string.Empty, loaded.Supplement!.DirectManager!.NationalCode);
            Assert.Empty(loaded.Supplement.DirectManager.BankAccounts);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_GetByIdAsync_KeepTheFullFile(string role)
    {
        await using var db = await SeedAsync();
        SignIn(role);
        try
        {
            var loaded = await new EmployeeService(db).GetByIdAsync(EmployeeId(db));
            Assert.NotNull(loaded);
            Assert.Equal(NationalCode, loaded!.NationalCode);
            Assert.Equal("123", loaded.BirthCertificateNumber);
            Assert.Equal("1234567890", loaded.InsuranceNumber);
            Assert.Equal(85000000m, loaded.Supplement!.Salary);
            Assert.Single(loaded.BankAccounts);
            Assert.Equal("6037990000000006", loaded.BankAccounts.Single().CardNumber);
            Assert.Single(loaded.BackgroundRecords);
            Assert.Single(loaded.RelatedPersons);
            Assert.Contains(loaded.PersonFiles, file => file.FileType.Title.Contains("رزومه"));
            Assert.Contains(loaded.PersonFiles, file => file.FileType.Title.Contains("عکس"));
            Assert.Equal(ManagerNationalCode, loaded.Supplement.DirectManager!.NationalCode);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_ListSearchAndPersonnelLookup_DoNotExposeRestrictedFields()
    {
        await using var db = await SeedAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            var service = new EmployeeService(db);
            var listed = await service.GetAllAsync();
            var searched = await service.SearchAsync("آوا");
            var byPersonnel = await service.GetByPersonnelCodeAsync(PersonnelCode);
            var nationalSearch = await service.SearchAsync(NationalCode);

            Assert.Contains(listed, item => item.FirstName == "آوا");
            Assert.All(listed, item =>
            {
                Assert.Equal(string.Empty, item.NationalCode);
                Assert.Equal(0, item.Supplement?.Salary ?? 0);
            });
            Assert.All(searched, item => Assert.Equal(string.Empty, item.NationalCode));
            Assert.NotNull(byPersonnel);
            Assert.Equal(string.Empty, byPersonnel!.NationalCode);
            Assert.Equal(0, byPersonnel.Supplement?.Salary ?? 0);
            Assert.DoesNotContain(nationalSearch, item => item.FirstName == "آوا");
            Assert.All(listed, item => Assert.Empty(item.PersonFiles));
            Assert.All(listed, item => Assert.Equal(string.Empty, item.Email));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_SearchByNationalCode_StillFindsTheEmployee(string role)
    {
        await using var db = await SeedAsync();
        SignIn(role);
        try
        {
            var found = await new EmployeeService(db).SearchAsync(NationalCode);
            Assert.Contains(found, item => item.NationalCode == NationalCode);
            var detailed = await new EmployeeService(db).GetByNationalCodeAsync(NationalCode);
            Assert.NotNull(detailed);
            Assert.Equal(NationalCode, detailed!.NationalCode);
            Assert.Equal(85000000m, detailed.Supplement!.Salary);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_NationalCodeLookupAndExistenceCheck_AreDenied()
    {
        await using var db = await SeedAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            var service = new EmployeeService(db);
            var lookup = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetByNationalCodeAsync(NationalCode));
            var exists = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ExistsNationalCodeAsync(NationalCode));
            Assert.Equal(EmployeeReadAccess.FullFileRequiredMessage, lookup.Message);
            Assert.Contains("نقش منابع انسانی", exists.Message);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_DepartmentManagerNavigation_DoesNotLeakNationalCode()
    {
        await using var db = await SeedAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            var departmentId = db.Departments.Select(item => item.DepartmentId).Single();
            var loaded = await new DepartmentService(db).GetByIdAsync(departmentId);
            Assert.NotNull(loaded?.Manager);
            Assert.Equal("رضا", loaded!.Manager!.FirstName);
            Assert.Equal(string.Empty, loaded.Manager.NationalCode);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_DepartmentManagerNavigation_KeepNationalCode(string role)
    {
        await using var db = await SeedAsync();
        SignIn(role);
        try
        {
            var departmentId = db.Departments.Select(item => item.DepartmentId).Single();
            var loaded = await new DepartmentService(db).GetByIdAsync(departmentId);
            Assert.Equal(ManagerNationalCode, loaded!.Manager!.NationalCode);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_InterviewList_HidesNotesAndDocumentPaths()
    {
        await using var db = await SeedAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            var rows = await new InterviewService(db, TempStorage()).ListAsync(EmployeeId(db));
            var interview = Assert.Single(rows);
            Assert.Equal("مصاحبه‌گر", interview.Interviewer);
            Assert.Null(interview.Notes);
            Assert.Null(interview.AudioPath);
            Assert.Null(interview.TranscriptPath);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_InterviewList_KeepNotesAndDocumentPaths(string role)
    {
        await using var db = await SeedAsync();
        SignIn(role);
        try
        {
            var interview = Assert.Single(await new InterviewService(db, TempStorage()).ListAsync(EmployeeId(db)));
            Assert.Equal("یادداشت محرمانه", interview.Notes);
            Assert.Equal("interviews/audio.wav", interview.AudioPath);
            Assert.Equal("interviews/transcript.txt", interview.TranscriptPath);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_DashboardAndCompleteness_RemainReadable_WithoutThrowing()
    {
        await using var db = await SeedAsync();
        SignIn(AppRoles.Viewer);
        try
        {
            var snapshot = await new DashboardService(db).GetAsync(new DateTime(2026, 11, 17));
            Assert.True(snapshot.Headcount >= 1);

            using var reader = new ProfileCompletenessReader(db);
            var reports = await reader.ReadAllAsync();
            Assert.Contains(EmployeeId(db), reports.Keys);
            Assert.InRange(reports[EmployeeId(db)].Percent, 0, 100);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task SignedOut_DashboardAndInterviewReads_ThrowUnauthorized()
    {
        await using var db = await SeedAsync();
        AuthSession.SignOut();

        var dashboard = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new DashboardService(db).GetAsync());
        var interviews = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new InterviewService(db, TempStorage()).ListAsync(EmployeeId(db)));
        using var reader = new ProfileCompletenessReader(db);
        var completeness = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAllAsync());
        var departments = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new DepartmentService(db).GetAllAsync());

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, dashboard.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, interviews.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, completeness.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, departments.Message);
    }

    [Fact]
    public void EmployeeUiPages_KeepServiceReadsAndDoNotReintroduceNationalCodeForViewer()
    {
        var root = FindRepoRoot();
        var list = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeListPage.xaml.cs"));
        var overview = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeOverview.xaml.cs"));

        Assert.Contains("EmployeeReadAccess.CanReadFullEmployeeFile ? e.NationalCode", list);
        Assert.Contains("EmployeeReadAccess.CanReadFullEmployeeFile && x.NationalCode.Contains", list);
        Assert.Contains("ReadCompletenessAsync", overview);
        Assert.Contains("people.GetByIdAsync(", overview);
        Assert.Contains("includeDeleted: Employee.IsDeleted && EmployeeReadAccess.CanReadFullEmployeeFile", overview);
    }

    private static void AssertDirectoryFieldsRemain(Employee employee)
    {
        Assert.Equal("آوا", employee.FirstName);
        Assert.Equal("تست", employee.LastName);
        Assert.Equal(string.Empty, employee.Email);
        Assert.Equal(default, employee.BirthDate);
        Assert.Empty(employee.PhoneNumbers);
        Assert.Empty(employee.Addresses);
        Assert.Empty(employee.PersonFiles);
        Assert.Equal(PersonnelCode, employee.Supplement?.PersonnelCode);
        Assert.Equal("کارشناس", employee.Supplement?.PositionTitle);
    }

    private static void AssertRestrictedFieldsAreHidden(Employee employee)
    {
        Assert.Equal(string.Empty, employee.NationalCode);
        Assert.Equal(string.Empty, employee.BirthCertificateNumber);
        Assert.Equal(string.Empty, employee.InsuranceNumber);
        Assert.Equal(string.Empty, employee.Email);
        Assert.Empty(employee.PhoneNumbers);
        Assert.Empty(employee.Addresses);
        Assert.Empty(employee.PersonFiles);
        Assert.Empty(employee.BankAccounts);
        Assert.Empty(employee.BackgroundRecords);
        Assert.Empty(employee.RelatedPersons);
        Assert.Empty(employee.ForeignRelatives);
        if (employee.Supplement != null)
        {
            Assert.Equal(0, employee.Supplement.Salary);
            Assert.Null(employee.Supplement.BankAccountId);
            Assert.Null(employee.Supplement.ResumeFileId);
        }
    }

    private static Guid EmployeeId(OfflinePersonnelDbContext db)
        => db.Employees.Where(item => item.FirstName == "آوا").Select(item => item.EmployeeId).Single();

    private static async Task<OfflinePersonnelDbContext> SeedAsync()
    {
        var db = OfflinePersonnelStore.Create();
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

        var department = new Department { Title = "منابع انسانی", IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();

        var manager = NewEmployee("رضا", "مدیری", ManagerNationalCode, "boss@example.com");
        var employee = NewEmployee("آوا", "تست", NationalCode, "ava@example.com");
        db.Employees.AddRange(manager, employee);
        await db.SaveChangesAsync();

        var resume = new PersonFile
        {
            PersonFileId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            FileTypeId = 2,
            FileAddress = "files/resume.pdf",
            FileSize = 12
        };
        var photo = new PersonFile
        {
            PersonFileId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            FileTypeId = 1,
            FileAddress = "files/photo.jpg",
            FileSize = 8
        };
        db.PersonFiles.AddRange(photo, resume);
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
        db.InterviewRecords.Add(new InterviewRecord
        {
            InterviewId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            HeldOn = new DateTime(2024, 1, 2),
            Interviewer = "مصاحبه‌گر",
            Notes = "یادداشت محرمانه",
            AudioPath = "interviews/audio.wav",
            TranscriptPath = "interviews/transcript.txt"
        });
        department.ManagerEmployeeId = manager.EmployeeId;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return db;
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

    private static FileStorageService TempStorage()
        => new(Path.Combine(Path.GetTempPath(), "hr-read-auth-" + Guid.NewGuid().ToString("N")));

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

    private sealed class TrackingFactory : IDbContextFactory<HR.Data.PersonnelDbContext>
    {
        public int CreateCalls { get; private set; }

        public HR.Data.PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            throw new InvalidOperationException("زمینه نباید برای خواندن بدون ورود ساخته شود.");
        }
    }
}
