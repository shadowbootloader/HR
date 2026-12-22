using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Nested department managers, cycle-safe reparent/delete, position assignment, and org-chart snapshots.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class OrgChartHierarchyTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private string _storage = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _storage = Path.Combine(Path.GetTempPath(), "hr-orgchart-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_storage);
        Environment.SetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable, _storage);
        SignIn(AppRoles.Hr);
        await SeedLookupsAsync();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        Environment.SetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable, null);
        await _store.DisposeAsync();
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
    }

    [Fact]
    public void Hierarchy_ZeroTwoAndThreeLayers_HaveIndependentManagers_AndRejectCycles()
    {
        var parents = new Dictionary<short, short?>
        {
            [1] = null,
            [2] = 1,
            [3] = 2,
            [4] = 3,
            [5] = null
        };

        Assert.Empty(DepartmentHierarchy.CollectDescendants(parents, 5));
        Assert.Equal(new HashSet<short> { 3, 4 }, DepartmentHierarchy.CollectDescendants(parents, 2));
        Assert.Equal(new HashSet<short> { 2, 3, 4 }, DepartmentHierarchy.CollectDescendants(parents, 1));
        Assert.True(DepartmentHierarchy.WouldCreateCycle(parents, 2, 2));
        Assert.True(DepartmentHierarchy.WouldCreateCycle(parents, 2, 4));
        Assert.False(DepartmentHierarchy.WouldCreateCycle(parents, 4, 1));
        Assert.False(DepartmentHierarchy.IsEligibleParent(parents, 2, 3));
        Assert.True(DepartmentHierarchy.IsEligibleParent(parents, 2, 5));
    }

    [Fact]
    public async Task NestedUnits_KeepIndependentManagers_AndSafeReparentDelete()
    {
        await using var db = _store.Open();
        var departments = new DepartmentService(db);

        var leaf = await departments.CreateAsync(new Department { Title = "برگ-" + Next(), IsActive = true });
        Assert.Null(leaf.ParentDepartmentId);
        Assert.Empty((await departments.GetByIdAsync(leaf.DepartmentId))!.Children);

        var finance = await departments.CreateAsync(new Department { Title = "مالی-" + Next(), IsActive = true });
        var payroll = await departments.CreateAsync(new Department
        {
            Title = "حقوق-" + Next(),
            ParentDepartmentId = finance.DepartmentId,
            IsActive = true
        });
        var tax = await departments.CreateAsync(new Department
        {
            Title = "مالیات-" + Next(),
            ParentDepartmentId = payroll.DepartmentId,
            IsActive = true
        });

        var financeManager = await SeedEmployeeAsync(db, "مدیر", "مالی", finance.DepartmentId);
        var payrollManager = await SeedEmployeeAsync(db, "مدیر", "حقوق", payroll.DepartmentId);
        var taxManager = await SeedEmployeeAsync(db, "مدیر", "مالیات", tax.DepartmentId);

        finance.ManagerEmployeeId = financeManager;
        payroll.ManagerEmployeeId = payrollManager;
        tax.ManagerEmployeeId = taxManager;
        await departments.UpdateAsync(finance);
        await departments.UpdateAsync(payroll);
        await departments.UpdateAsync(tax);

        var loadedFinance = await departments.GetByIdAsync(finance.DepartmentId);
        var loadedPayroll = await departments.GetByIdAsync(payroll.DepartmentId);
        var loadedTax = await departments.GetByIdAsync(tax.DepartmentId);
        Assert.Equal(financeManager, loadedFinance!.ManagerEmployeeId);
        Assert.Equal(payrollManager, loadedPayroll!.ManagerEmployeeId);
        Assert.Equal(taxManager, loadedTax!.ManagerEmployeeId);
        Assert.Equal("مدیر", loadedFinance.Manager!.FirstName);
        Assert.Equal("حقوق", loadedPayroll.Manager!.LastName);
        Assert.Equal("مالیات", loadedTax.Manager!.LastName);

        var self = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            departments.ReparentAsync(finance.DepartmentId, finance.DepartmentId));
        Assert.Equal(DepartmentHierarchy.SelfParentMessage, self.Message);

        var cycle = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            departments.ReparentAsync(finance.DepartmentId, tax.DepartmentId));
        Assert.Equal(DepartmentHierarchy.CycleMessage, cycle.Message);

        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            departments.DeleteAsync(finance.DepartmentId));
        Assert.Contains("زیرمجموعه", blocked.Message);

        var eligible = await departments.GetEligibleParentsAsync(finance.DepartmentId);
        Assert.DoesNotContain(eligible, item => item.DepartmentId == finance.DepartmentId);
        Assert.DoesNotContain(eligible, item => item.DepartmentId == payroll.DepartmentId);
        Assert.DoesNotContain(eligible, item => item.DepartmentId == tax.DepartmentId);

        await departments.ReparentAsync(tax.DepartmentId, finance.DepartmentId);
        Assert.Equal(finance.DepartmentId, (await departments.GetByIdAsync(tax.DepartmentId))!.ParentDepartmentId);

        await departments.ReparentAsync(payroll.DepartmentId, null);
        Assert.Null((await departments.GetByIdAsync(payroll.DepartmentId))!.ParentDepartmentId);

        var staffBlock = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            departments.DeleteAsync(payroll.DepartmentId));
        Assert.Contains("کارمند", staffBlock.Message);
    }

    [Fact]
    public async Task Positions_SupportVacancyAssignmentUnassignmentAndJobProfileLink()
    {
        await using var db = _store.Open();
        var departments = new DepartmentService(db);
        var unit = await departments.CreateAsync(new Department { Title = "فناوری-" + Next(), IsActive = true });
        var occupant = await SeedEmployeeAsync(db, "آوا", "کارشناس", unit.DepartmentId);
        var outsider = await SeedEmployeeAsync(db, "بیرون", "واحد", departmentId: null);

        var profile = await new JobProfileService(_store.Factory()).CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-" + Next(),
            Title = "مهندس نرم‌افزار",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            DepartmentId = unit.DepartmentId,
            IsActive = true
        });

        var positions = new OrgPositionService(_store.Factory());
        var lead = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = unit.DepartmentId,
            Title = "سرپرست فنی",
            JobProfileId = profile.Id,
            IsActive = true
        });
        var vacant = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = unit.DepartmentId,
            Title = "کارشناس ارشد",
            ReportsToPositionId = lead.Id,
            IsActive = true
        });

        Assert.True(lead.IsVacant);
        Assert.True(vacant.IsVacant);
        Assert.Equal(profile.Id, lead.JobProfileId);
        Assert.Equal("مهندس نرم‌افزار", lead.JobProfileTitle);
        Assert.Equal(lead.Id, vacant.ReportsToPositionId);

        var assigned = await positions.AssignAsync(lead.Id, occupant);
        Assert.False(assigned.IsVacant);
        Assert.Equal(occupant, assigned.OccupantEmployeeId);
        Assert.Equal("آوا کارشناس", assigned.OccupantName);

        var wrongUnit = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            positions.AssignAsync(vacant.Id, outsider));
        Assert.Equal(OrgPositionService.EmployeeDepartmentMessage, wrongUnit.Message);

        var occupiedDelete = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            positions.DeleteAsync(lead.Id));
        Assert.Equal(OrgPositionService.OccupiedDeleteMessage, occupiedDelete.Message);

        var cleared = await positions.UnassignAsync(lead.Id);
        Assert.True(cleared.IsVacant);

        Assert.True(await positions.DeleteAsync(vacant.Id));
        Assert.True(await positions.DeleteAsync(lead.Id));
    }

    [Fact]
    public async Task OrgWideAndDepartmentCharts_ReturnPositionsPeopleAndNestedManagers()
    {
        await using var db = _store.Open();
        var departments = new DepartmentService(db);
        var hq = await departments.CreateAsync(new Department
        {
            Title = OrgChartLayout.HeadquartersTitle,
            IsActive = true
        });
        var finance = await departments.CreateAsync(new Department
        {
            Title = "مالی-" + Next(),
            ParentDepartmentId = hq.DepartmentId,
            IsActive = true
        });
        var payroll = await departments.CreateAsync(new Department
        {
            Title = "حقوق-" + Next(),
            ParentDepartmentId = finance.DepartmentId,
            IsActive = true
        });
        var audit = await departments.CreateAsync(new Department
        {
            Title = "حسابرسی-" + Next(),
            ParentDepartmentId = payroll.DepartmentId,
            IsActive = true
        });
        var lone = await departments.CreateAsync(new Department
        {
            Title = "حقوقی-" + Next(),
            ParentDepartmentId = hq.DepartmentId,
            IsActive = true
        });

        var hqManager = await SeedEmployeeAsync(db, "ستاد", "مدیر", hq.DepartmentId);
        var financeManager = await SeedEmployeeAsync(db, "مالی", "مدیر", finance.DepartmentId);
        var payrollManager = await SeedEmployeeAsync(db, "حقوق", "مدیر", payroll.DepartmentId);
        var auditManager = await SeedEmployeeAsync(db, "حسابرس", "مدیر", audit.DepartmentId);
        var specialist = await SeedEmployeeAsync(db, "کارشناس", "آزاد", finance.DepartmentId);
        hq.ManagerEmployeeId = hqManager;
        finance.ManagerEmployeeId = financeManager;
        payroll.ManagerEmployeeId = payrollManager;
        audit.ManagerEmployeeId = auditManager;
        await departments.UpdateAsync(hq);
        await departments.UpdateAsync(finance);
        await departments.UpdateAsync(payroll);
        await departments.UpdateAsync(audit);

        var positions = new OrgPositionService(_store.Factory());
        var financeLead = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = finance.DepartmentId,
            Title = "مدیر مالی",
            IsActive = true
        });
        await positions.AssignAsync(financeLead.Id, financeManager);
        var vacantSeat = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = finance.DepartmentId,
            Title = "کارشناس بودجه",
            ReportsToPositionId = financeLead.Id,
            IsActive = true
        });
        var payrollSeat = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = payroll.DepartmentId,
            Title = "کارشناس حقوق",
            IsActive = true
        });
        await positions.AssignAsync(payrollSeat.Id, payrollManager);

        var chart = new OrgChartService(_store.Factory());
        var orgWide = await chart.LoadAsync();
        Assert.Contains(orgWide.Departments, item => item.Id == lone.DepartmentId && item.ParentId == hq.DepartmentId);
        Assert.Contains(orgWide.Departments, item => item.Id == finance.DepartmentId && item.ManagerId == financeManager);
        Assert.Contains(orgWide.Departments, item => item.Id == payroll.DepartmentId && item.ManagerId == payrollManager);
        Assert.Contains(orgWide.Departments, item => item.Id == audit.DepartmentId && item.ManagerId == auditManager);
        Assert.Contains(orgWide.People, item => item.EmployeeId == specialist && item.DepartmentId == finance.DepartmentId);
        Assert.Contains(orgWide.Positions, item => item.Id == vacantSeat.Id && item.IsVacant);
        Assert.Contains(orgWide.Positions, item => item.Id == financeLead.Id && item.OccupantEmployeeId == financeManager);
        Assert.Contains(orgWide.Positions, item => item.Id == payrollSeat.Id && item.DepartmentId == payroll.DepartmentId);

        var orgTree = OrgChartLayout.Build(orgWide.Departments, orgWide.People, null, orgWide.Positions, OrgChartViewMode.Both);
        var financeBox = Flatten(orgTree).Single(box => box.DepartmentId == finance.DepartmentId);
        Assert.Contains(financeBox.Children, box => box.Kind == "person" && box.EmployeeId == financeManager);
        Assert.Contains(Flatten(financeBox), box => box.PositionId == vacantSeat.Id && box.Kind == "vacant");
        Assert.Contains(Flatten(financeBox), box => box.EmployeeId == specialist && box.Subtitle.Contains(OrgChartLayout.UnassignedLabel));
        Assert.Contains(Flatten(orgTree), box => box.DepartmentId == audit.DepartmentId);

        var subtree = await chart.LoadDepartmentAsync(finance.DepartmentId);
        Assert.DoesNotContain(subtree.Departments, item => item.Id == hq.DepartmentId);
        Assert.DoesNotContain(subtree.Departments, item => item.Id == lone.DepartmentId);
        Assert.Contains(subtree.Departments, item => item.Id == finance.DepartmentId);
        Assert.Contains(subtree.Departments, item => item.Id == payroll.DepartmentId);
        Assert.Contains(subtree.Departments, item => item.Id == audit.DepartmentId);
        Assert.All(subtree.People, person => Assert.Contains(subtree.Departments, dept => dept.Id == person.DepartmentId));
        Assert.Contains(subtree.Positions, item => item.Id == vacantSeat.Id && item.IsVacant);
        Assert.Contains(subtree.Positions, item => item.Id == payrollSeat.Id);
        Assert.DoesNotContain(subtree.People, item => item.EmployeeId == hqManager);

        var focused = OrgChartLayout.Build(subtree.Departments, subtree.People, finance.DepartmentId, subtree.Positions, OrgChartViewMode.Both);
        Assert.Equal(finance.Title, focused.Title);
        Assert.Contains(Flatten(focused), box => box.DepartmentId == audit.DepartmentId);
        Assert.Contains(Flatten(focused), box => box.PositionId == financeLead.Id);

        var positionsOnly = OrgChartLayout.Build(subtree.Departments, subtree.People, finance.DepartmentId, subtree.Positions, OrgChartViewMode.Positions);
        Assert.Contains(Flatten(positionsOnly), box => box.PositionId == vacantSeat.Id);
        Assert.DoesNotContain(Flatten(positionsOnly), box => box.EmployeeId == specialist);

        var peopleOnly = OrgChartLayout.Build(subtree.Departments, subtree.People, finance.DepartmentId, subtree.Positions, OrgChartViewMode.People);
        Assert.Contains(Flatten(peopleOnly), box => box.EmployeeId == specialist);
        Assert.DoesNotContain(Flatten(peopleOnly), box => box.PositionId == vacantSeat.Id);
    }

    [Fact]
    public async Task Delete_BlocksWhenPositionsRemain()
    {
        await using var db = _store.Open();
        var departments = new DepartmentService(db);
        var unit = await departments.CreateAsync(new Department { Title = "حذف-" + Next(), IsActive = true });
        await new OrgPositionService(_store.Factory()).CreateAsync(new OrgPositionRecord
        {
            DepartmentId = unit.DepartmentId,
            Title = "جایگاه باقی",
            IsActive = true
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => departments.DeleteAsync(unit.DepartmentId));
        Assert.Contains("جایگاه", error.Message);
    }

    [Fact]
    public void DbScript_ContainsIdempotentOrgPositionSchema()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        Assert.Contains("IF OBJECT_ID(N'dbo.OrgPosition', N'U') IS NULL", script, StringComparison.Ordinal);
        Assert.Contains("CK_OrgPosition_NotSelfReport", script, StringComparison.Ordinal);
        Assert.Contains("UX_OrgPosition_OccupantEmployeeId", script, StringComparison.Ordinal);
        Assert.Contains("CK_Department_NotSelfParent", script, StringComparison.Ordinal);
        Assert.Contains("FK_OrgPosition_JobProfile_JobProfileId", script, StringComparison.Ordinal);

        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        foreach (var batch in SqlFixtureSafety.SplitSqlBatches(script))
        {
            if (SqlFixtureSafety.ShouldSkipSchemaBatch(batch))
                continue;
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, owned, SqlFixtureSafety.LegacyDatabasePrefix);
        }
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedEmployeeAsync(OfflinePersonnelDbContext db, string firstName, string lastName, short? departmentId)
    {
        var seq = Next();
        var employee = SqlitePersonnelStore.NewEmployee($"410000{seq:D4}", $"orgchart-{seq}@example.com");
        employee.FirstName = firstName;
        employee.LastName = lastName;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارمند",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            Salary = 0,
            PersonnelCode = "O-" + seq,
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return employee.EmployeeId;
    }

    private int Next() => ++_seq;

    private static IEnumerable<OrgBox> Flatten(OrgBox box)
    {
        yield return box;
        foreach (var child in box.Children)
        {
            foreach (var nested in Flatten(child))
                yield return nested;
        }
    }

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
