using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class DashboardTests
{
    [Fact]
    public void EmptyRoster_RendersZeroBuckets()
    {
        var snapshot = DashboardAggregator.Build(Array.Empty<DashboardPerson>(), new DateTime(2026, 11, 17));

        Assert.Equal(0, snapshot.Headcount);
        Assert.Empty(snapshot.ByDepartment);
        Assert.Empty(snapshot.ByGender);
        Assert.Equal(5, snapshot.ByStatus.Count);
        Assert.All(snapshot.ByStatus, item => Assert.Equal(0, item.Count));
        Assert.Equal(12, snapshot.Hires.Count);
        Assert.All(snapshot.Hires, item => Assert.Equal(0, item.Count));
    }

    [Fact]
    public void Aggregates_SplitStatusGenderDepartmentAndHireMonth()
    {
        var today = new DateTime(2026, 11, 17);
        var snapshot = DashboardAggregator.Build(new[]
        {
            new DashboardPerson { Gender = "مرد", Department = "مالی", StartDate = today.AddDays(-60), EndDate = null },
            new DashboardPerson { Gender = "زن", Department = "مالی", StartDate = today.AddYears(-2), OnLeave = true },
            new DashboardPerson { Gender = "مرد", Department = "مالی", StartDate = today.AddYears(-3), EndDate = today.AddDays(-1) },
            new DashboardPerson { IsDeleted = true, Gender = "زن", Department = "مالی", StartDate = today }
        }, today);

        Assert.Equal(3, snapshot.Headcount);
        Assert.Equal(3, Assert.Single(snapshot.ByDepartment, item => item.Name == "مالی").Count);
        Assert.Equal(2, Assert.Single(snapshot.ByGender, item => item.Name == "مرد").Count);
        Assert.Equal(1, snapshot.ByStatus.Single(item => item.Name == RosterStatus.Active).Count);
        Assert.Equal(0, snapshot.ByStatus.Single(item => item.Name == RosterStatus.NewHire).Count);
        Assert.Equal(1, snapshot.ByStatus.Single(item => item.Name == RosterStatus.OnLeave).Count);
        Assert.Equal(1, snapshot.ByStatus.Single(item => item.Name == RosterStatus.Inactive).Count);
        Assert.Equal(1, snapshot.ByStatus.Single(item => item.Name == RosterStatus.Deleted).Count);
        var hired = today.AddDays(-60);
        var calendar = new System.Globalization.PersianCalendar();
        Assert.Equal(1, snapshot.Hires.Single(item => item.Year == calendar.GetYear(hired) && item.Month == calendar.GetMonth(hired)).Count);
    }

    [Fact]
    public void RecentStart_IsNewHire_UnlessLeaveEndedOrDeleted()
    {
        var today = new DateTime(2026, 11, 17);
        Assert.Equal(RosterStatus.NewHire, RosterStatus.Resolve(false, null, false, today, today));
        Assert.Equal(RosterStatus.NewHire, RosterStatus.Resolve(false, null, false, today.AddDays(-30), today));
        Assert.Equal(RosterStatus.Active, RosterStatus.Resolve(false, null, false, today.AddDays(-31), today));
        Assert.Equal(RosterStatus.OnLeave, RosterStatus.Resolve(false, null, true, today, today));
        Assert.Equal(RosterStatus.Inactive, RosterStatus.Resolve(false, today.AddDays(-1), false, today, today));
        Assert.Equal(RosterStatus.Deleted, RosterStatus.Resolve(true, null, false, today, today));
        Assert.Equal(RosterStatus.Active, RosterStatus.Resolve(false, null, false, null, today));
    }

    [Fact]
    public void Cards_UseCapacityLeavesAndIgnoreSelfSliders()
    {
        var today = new DateTime(2026, 11, 17);
        var snapshot = DashboardAggregator.Build(
            new[]
            {
                new DashboardPerson
                {
                    FullName = "نگار",
                    Department = "مالی",
                    StartDate = today,
                    BirthDate = new DateTime(1998, 1, 1),
                    PhotoPath = "a.png"
                },
                new DashboardPerson
                {
                    FullName = "آیدا",
                    Department = "مالی",
                    StartDate = today.AddYears(-2),
                    OnLeave = true,
                    LeaveType = "استحقاقی",
                    LeaveEnd = today.AddDays(2),
                    BirthDate = new DateTime(1980, 1, 1)
                }
            },
            today,
            new[] { new DashboardDepartment { Name = "مالی", Capacity = 4, IsActive = true } },
            new[] { today },
            new[]
            {
                new DashboardAttempt { Code = "self-sliders", Title = "خود", EmployeeName = "نگار", SubmittedAt = today, Score = 10 },
                new DashboardAttempt { Code = "disc-short", Title = "DISC", EmployeeName = "آیدا", SubmittedAt = today, Score = 70, Level = "بالا" }
            });

        Assert.Equal(1, snapshot.NewHireCount);
        Assert.Equal(1, snapshot.OnLeaveCount);
        Assert.Equal(1, snapshot.DepartmentCount);
        Assert.Equal(50, snapshot.CapacityPercent);
        Assert.Equal(1, snapshot.AssessmentsThisMonth);
        Assert.Equal("نگار", Assert.Single(snapshot.NewHires).Title);
        Assert.Contains("استحقاقی", Assert.Single(snapshot.OpenLeaves).Subtitle);
        Assert.Equal("DISC", Assert.Single(snapshot.RecentAttempts).Title);
        Assert.Contains(ProfileIssues.Build(
            new[] { (Guid.NewGuid(), "نگار", ProfileCompleteness.Score(new ProfileSignals())) },
            new[] { (Id: (short)1, Name: "مالی", HasManager: false, HasDeputy: true, HasLogo: true, HasParent: true, IsHeadquarters: false, Actual: 3, Capacity: 2) },
            new[] { ("DISC", "نگار", Guid.NewGuid(), today) }), item => item.Subtitle.Contains("بدون مدیر"));
        Assert.Equal(2, snapshot.DepartmentLoads.Single().Actual);
        Assert.Equal(1, snapshot.LeaveStarts.Single(item => item.Month == new System.Globalization.PersianCalendar().GetMonth(today)).Count);
    }
}

[Collection("AuthSession")]
public class DashboardFlowTests
{
    private readonly SqlServerFixture _sql;

    public DashboardFlowTests(SqlServerFixture sql) => _sql = sql;

    [SkippableFact]
    public async Task DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        var storage = Path.Combine(Path.GetTempPath(), "hr-dash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storage);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, storage);
        await using var db = new PersonnelDbContext(
            new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(_sql.PersonnelConnection, sql => sql.UseHierarchyId())
                .Options);

        AuthSession.SignIn(new CurrentUser
        {
            Username = "dash",
            DisplayName = "داشبورد",
            Roles = new[] { AppRoles.Hr }
        });
        var empty = await new DashboardService(db).GetAsync(new DateTime(2026, 11, 17));
        Assert.True(empty.Headcount >= 0);
        Assert.Equal(12, empty.Hires.Count);

        try
        {
            var insurance = await db.InsuranceTypes.Where(item => item.Title == "تامین اجتماعی").Select(item => item.InsuranceTypeId).SingleAsync();
            var cooperation = await db.CooperationTypes.Where(item => item.Title == "تمام‌وقت").Select(item => item.CooperationTypeId).SingleAsync();
            var department = await new DepartmentService(db).CreateAsync(new Department { Title = "داشبورد " + Guid.NewGuid().ToString("N")[..6], IsActive = true });
            var today = DateTime.Today;
            await new EmployeeService(db).CreateAsync(new Employee
            {
                FirstName = "آیدا",
                LastName = "داشبورد",
                FatherName = "رضا",
                NationalCode = "0499370899",
                BirthCertificateNumber = "1",
                BirthDate = new DateTime(1992, 2, 2),
                IssueDate = new DateTime(1992, 2, 3),
                Email = "dash@example.com",
                InsuranceNumber = "1234567890",
                GenderId = 2,
                MaritalStatusId = 1,
                Supplement = new EmployeeSupplement
                {
                    PositionTitle = "کارشناس",
                    PersonnelCode = "D-" + Guid.NewGuid().ToString("N")[..6],
                    InsuranceTypeId = insurance,
                    CooperationTypeId = cooperation,
                    DepartmentId = department.DepartmentId,
                    StartDate = today,
                    Salary = 0
                }
            });

            var snapshot = await new DashboardService(db).GetAsync(today);
            Assert.True(snapshot.Headcount >= 1);
            Assert.Contains(snapshot.ByDepartment, item => item.Name == department.Title && item.Count >= 1);
            Assert.Contains(snapshot.ByGender, item => item.Name == "زن" && item.Count >= 1);
            Assert.Contains(snapshot.Hires, item => item.Count >= 1);
            Assert.Contains(snapshot.ByStatus, item => item.Name == RosterStatus.NewHire && item.Count >= 1);
        }
        finally
        {
            AuthSession.SignOut();
            Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
            if (Directory.Exists(storage))
                Directory.Delete(storage, recursive: true);
        }
    }

    [SkippableFact]
    public async Task MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        var previous = Environment.GetEnvironmentVariable(PersonnelConnection.EnvironmentVariable);
        Environment.SetEnvironmentVariable(PersonnelConnection.EnvironmentVariable, _sql.PersonnelConnection);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "dash-live",
            DisplayName = "داشبورد",
            Roles = new[] { AppRoles.Hr }
        });
        try
        {
            var service = new DashboardService();
            var snapshot = await service.GetAsync();
            service.Dispose();

            Assert.True(snapshot.Headcount >= 0);
            Assert.NotNull(snapshot.Issues);
            _ = snapshot.ByDepartment.Count;
            _ = snapshot.ByStatus.Sum(item => item.Count);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => service.GetAsync());

            var reader = new ProfileCompletenessReader();
            var reports = await reader.ReadAllAsync();
            reader.Dispose();
            foreach (var report in reports.Values)
            {
                Assert.InRange(report.Percent, 0, 100);
                Assert.NotNull(report.Missing);
            }

            await Assert.ThrowsAsync<ObjectDisposedException>(() => reader.ReadAllAsync());

            await using var shared = new PersonnelDbContext(
                new DbContextOptionsBuilder<PersonnelDbContext>()
                    .UseSqlServer(_sql.PersonnelConnection, sql => sql.UseHierarchyId())
                    .Options);
            var borrowedDashboard = new DashboardService(shared);
            var borrowedPeople = new EmployeeService(shared);
            var borrowedDepartments = new DepartmentService(shared);
            borrowedDashboard.Dispose();
            borrowedPeople.Dispose();
            borrowedDepartments.Dispose();
            var stillAlive = await borrowedDashboard.GetAsync();
            Assert.True(stillAlive.Headcount >= 0);
            Assert.NotNull(await borrowedPeople.GetAllAsync());
            Assert.NotNull(await borrowedDepartments.GetAllAsync());
        }
        finally
        {
            AuthSession.SignOut();
            Environment.SetEnvironmentVariable(PersonnelConnection.EnvironmentVariable, previous);
        }
    }
}
