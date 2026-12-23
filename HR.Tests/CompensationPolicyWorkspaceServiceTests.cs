using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class CompensationPolicyWorkspaceServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private CompensationPolicyWorkspaceService _workspace = null!;
    private CompensationPolicyService _policies = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new CompensationPolicyWorkspaceService(_store.Factory());
        _policies = new CompensationPolicyService(_store.Factory());
        SignIn(AppRoles.Hr);
        await SeedLookupsAsync();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void ValidateDraft_RejectsInvalidNumericInput()
    {
        Assert.Equal(CompensationPolicyWorkspaceService.MissingNameMessage, CompensationPolicyWorkspaceService.ValidateDraft(null));
        Assert.Equal(CompensationPolicyWorkspaceService.InvalidAmountMessage, CompensationPolicyWorkspaceService.ValidateDraft(new CompensationPolicyFormDraft
        {
            Name = "قانون",
            AmountText = "-1",
            PercentageText = "0",
            MultiplierText = "1",
            PriorityText = "1"
        }));
        Assert.Null(CompensationPolicyWorkspaceService.ValidateDraft(new CompensationPolicyFormDraft
        {
            Name = "حق مسکن",
            AmountText = "9000000",
            PercentageText = "0",
            MultiplierText = "1",
            PriorityText = "60"
        }));
    }

    [Fact]
    public async Task Load_SeedsDefaultPersianRules_AndAllowsEditToggleDelete()
    {
        var snapshot = await _workspace.LoadAsync();
        Assert.True(snapshot.Rules.Count >= 7);
        Assert.Contains(snapshot.Rules, item => item.Name.Contains("حقوق پایه"));
        Assert.Contains(snapshot.Rules, item => item.Name.Contains("سنوات"));

        var created = await _workspace.SaveAsync(new CompensationPolicyFormDraft
        {
            Name = "فوق‌العاده پروژه",
            RuleType = CompensationRuleTypes.CustomFormula,
            CalculationMode = CompensationCalculationModes.FixedAmount,
            ElementTitle = "فوق‌العاده پروژه",
            AmountText = "3000000",
            PercentageText = "0",
            MultiplierText = "1",
            PriorityText = "80",
            Formula = "3000000",
            IsActive = true
        });
        Assert.Equal("فوق‌العاده پروژه", created.Name);

        var toggled = await _workspace.SetActiveAsync(created.Id, false);
        Assert.False(toggled.IsActive);
        Assert.True(await _workspace.DeleteAsync(created.Id));
    }

    [Fact]
    public async Task PositionAssignment_RecalculatesCompensation_AndWritesAuditDelta()
    {
        var departmentId = await SeedDepartmentAsync("فناوری");
        var employeeId = await SeedEmployeeAsync("سارا", "محمدی", departmentId, salary: 0, start: new DateTime(2020, 1, 1));
        var profile = await new JobProfileService(_store.Factory()).CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-COMP-" + (++_seq),
            Title = "مهندس ارشد",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 5,
            IsActive = true
        });

        var positions = new OrgPositionService(_store.Factory());
        var seat = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = departmentId,
            Title = "مهندس ارشد",
            JobProfileId = profile.Id,
            IsActive = true
        });

        await positions.AssignAsync(seat.Id, employeeId);

        await using var db = _store.Open();
        var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
        var snapshot = await db.EmployeeCompensationSnapshots.SingleAsync(item => item.EmployeeId == employeeId);
        var log = await db.CompensationAdjustmentLogs
            .Where(item => item.EmployeeId == employeeId)
            .OrderByDescending(item => item.OccurredAt)
            .FirstAsync();

        Assert.True(snapshot.TotalPackage > 0m);
        Assert.Equal(snapshot.TotalPackage, supplement.Salary);
        Assert.Equal(CompensationTriggerReasons.NewPositionAssignment, log.TriggerReason);
        Assert.Equal(snapshot.TotalPackage - log.PreviousTotal, log.Delta);
        Assert.Contains("حقوق پایه", log.NewBreakdownJson);
        Assert.False(string.IsNullOrWhiteSpace(log.Actor));
    }

    [Fact]
    public async Task ConditionChange_AndIdempotentRecalc_TrackHistory()
    {
        var departmentId = await SeedDepartmentAsync("مالی");
        var employeeId = await SeedEmployeeAsync("رضا", "کریمی", departmentId, salary: 1000, start: new DateTime(2018, 1, 1));

        var first = await _policies.RecalculateEmployeeAsync(employeeId, CompensationTriggerReasons.ConditionChanged);
        var second = await _policies.RecalculateEmployeeAsync(employeeId, CompensationTriggerReasons.ConditionChanged);
        Assert.Equal(first.TotalPackage, second.TotalPackage);

        await using var db = _store.Open();
        var logs = await db.CompensationAdjustmentLogs.Where(item => item.EmployeeId == employeeId).ToListAsync();
        Assert.True(logs.Count >= 2);
        Assert.All(logs, item => Assert.Equal(item.NewTotal - item.PreviousTotal, item.Delta));

        var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employeeId);
        supplement.StartDate = new DateTime(2010, 1, 1);
        await db.SaveChangesAsync();

        var afterTenure = await _policies.RecalculateEmployeeAsync(employeeId, CompensationTriggerReasons.ConditionChanged);
        Assert.True(afterTenure.TotalPackage >= first.TotalPackage);
    }

    [Fact]
    public async Task SimulateAndReevaluate_UseWorkspaceAndPersistLogs()
    {
        var departmentId = await SeedDepartmentAsync("عملیات");
        var employeeId = await SeedEmployeeAsync("مینا", "نوری", departmentId, salary: 0, start: new DateTime(2022, 3, 1));
        await _workspace.LoadAsync();

        var preview = await _workspace.SimulateAsync(employeeId, new CompensationEmployeeState { Grade = 6 });
        Assert.True(preview.TotalPackage > 0m);
        Assert.Contains(preview.Lines, line => line.Explanation.Contains("قانون"));

        var count = await _workspace.ReevaluateAsync();
        Assert.True(count >= 1);
        var logs = await _workspace.LoadLogsAsync(employeeId);
        Assert.Contains(logs, item => item.TriggerReason == CompensationTriggerReasons.ManualReevaluation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task WorkspaceAndService_EnforceAccessGuard(string? role)
    {
        await _workspace.LoadAsync();
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var load = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadAsync());
        var save = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.SaveAsync(new CompensationPolicyFormDraft
        {
            Name = "ممنوع",
            AmountText = "1",
            PercentageText = "0",
            MultiplierText = "1",
            PriorityText = "1"
        }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _policies.ReevaluateAffectedAsync());

        if (role == null)
            Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, load.Message);
        else
            Assert.Equal(CompensationPolicyService.CompensationDeniedMessage, load.Message);

        Assert.False(string.IsNullOrWhiteSpace(save.Message));
    }

    [Fact]
    public void PageAndWorkspace_FollowFactoryAccessGuardAndTheme()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CompensationPoliciesPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CompensationPoliciesPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Compensation", "CompensationPolicyWorkspaceService.cs"));
        var mainXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var mainCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));

        Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
        Assert.Contains("#0B1120", xaml);
        Assert.Contains("#0F172A", xaml);
        Assert.Contains("#1E293B", xaml);
        Assert.Contains("#3B82F6", xaml);
        Assert.Contains("#00E5D4", xaml);
        Assert.Contains("B Nazanin", xaml);
        Assert.Contains("شبیه‌سازی و پیش‌نمایش محاسبه", xaml);
        Assert.Contains("تاریخچه تغییرات خودکار حقوق و مزایا", xaml);
        Assert.Contains("اعمال مجدد قوانین شرکت", xaml);
        Assert.Contains("new CompensationPolicyWorkspaceService(", code);
        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("AccessGuard.RequirePermission(PermissionKeys.CompensationWrite)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
        Assert.Contains("CompensationBtn", mainXaml);
        Assert.Contains("new CompensationPoliciesPage(_dbContextFactory)", mainCode);
        Assert.Contains("حقوق و مزایا", mainXaml);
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

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = title + "-" + (++_seq), IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(string first, string last, short departmentId, decimal salary, DateTime start)
    {
        await using var db = _store.Open();
        var seq = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee($"510000{seq:D4}", $"comp-{seq}@example.com");
        employee.FirstName = first;
        employee.LastName = last;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = start,
            Salary = salary,
            PersonnelCode = "C-" + seq,
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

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
}
