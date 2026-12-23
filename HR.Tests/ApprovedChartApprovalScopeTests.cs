using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ApprovedChartApprovalScopeTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        await SeedLookupsAsync();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task DepartmentManager_CanApproveOwnDepartment()
    {
        var tree = await SeedTreeAsync();
        var draft = await OpenDraftAsHrAsync(tree.FinanceId);
        await SignInManagerAsync(tree.FinanceManagerUserId, tree.FinanceManagerEmployeeId);

        Assert.True(await ApprovedChartApprovalScope.CanCurrentUserApproveAsync(_store.Factory(), tree.FinanceId));
        var approved = await Charts().ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, "خود واحد");
        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);
    }

    [Fact]
    public async Task DepartmentManager_CanApproveChildDepartment()
    {
        var tree = await SeedTreeAsync();
        var draft = await OpenDraftAsHrAsync(tree.PayrollId);
        await SignInManagerAsync(tree.FinanceManagerUserId, tree.FinanceManagerEmployeeId);

        var approved = await Charts().ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, "زیرمجموعه");
        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);
        Assert.Equal(tree.PayrollId, approved.Version.DepartmentId);
    }

    [Fact]
    public async Task DepartmentManager_SiblingDepartment_IsRefused()
    {
        var tree = await SeedTreeAsync();
        var draft = await OpenDraftAsHrAsync(tree.SalesId);
        await SignInManagerAsync(tree.FinanceManagerUserId, tree.FinanceManagerEmployeeId);

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Charts().ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null));
        Assert.Equal(ApprovedChartApprovalScope.OutOfScopeMessage, error.Message);
        Assert.False(await ApprovedChartApprovalScope.CanCurrentUserApproveAsync(_store.Factory(), tree.SalesId));
        Assert.NotNull(await Charts().GetDraftAsync(tree.SalesId));
    }

    [Fact]
    public async Task DepartmentManager_ParentDepartment_IsRefused()
    {
        var tree = await SeedTreeAsync();
        var draft = await OpenDraftAsHrAsync(tree.HqId);
        await SignInManagerAsync(tree.FinanceManagerUserId, tree.FinanceManagerEmployeeId);

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Charts().ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null));
        Assert.Equal(ApprovedChartApprovalScope.OutOfScopeMessage, error.Message);
        Assert.False(await ApprovedChartApprovalScope.CanCurrentUserApproveAsync(_store.Factory(), tree.HqId));
    }

    [Fact]
    public async Task DepartmentManager_UnlinkedUser_IsRefused()
    {
        var tree = await SeedTreeAsync();
        var draft = await OpenDraftAsHrAsync(tree.FinanceId);
        var userId = Guid.NewGuid();
        await using (var db = _store.Open())
        {
            db.AppUsers.Add(new AppUser
            {
                AppUserId = userId,
                Username = "unlinked-" + Next(),
                DisplayName = "بدون کارمند",
                EmployeeId = null,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "unlinked",
            DisplayName = "بدون کارمند",
            Roles = new[] { AppRoles.DepartmentManager }
        });
        PermissionRuntime.Clear();

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Charts().ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null));
        Assert.Equal(ApprovedChartApprovalScope.UnlinkedEmployeeMessage, error.Message);
        Assert.False(await ApprovedChartApprovalScope.CanCurrentUserApproveAsync(_store.Factory(), tree.FinanceId));
    }

    [Fact]
    public async Task Admin_CanApproveAnyDepartment()
    {
        var tree = await SeedTreeAsync();
        var draft = await OpenDraftAsHrAsync(tree.SalesId);
        SignIn(AppRoles.Admin);

        var approved = await Charts().ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, "مدیر سامانه");
        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);
        Assert.True(ApprovedChartApprovalScope.IsUnrestrictedApprover());
    }

    private ApprovedOrgChartService Charts() => new(_store.Factory());

    private async Task<OrgChartDocument> OpenDraftAsHrAsync(short departmentId)
    {
        SignIn(AppRoles.Hr);
        var service = Charts();
        var draft = await service.OpenDraftAsync(departmentId);
        return await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = Guid.NewGuid(), Title = "کارشناس" }
        });
    }

    private async Task SignInManagerAsync(Guid userId, Guid employeeId)
    {
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "finance-manager",
            DisplayName = "مدیر مالی",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.DepartmentManager }
        });
        PermissionRuntime.Clear();
        await Task.CompletedTask;
    }

    private async Task<TreeSeed> SeedTreeAsync()
    {
        SignIn(AppRoles.Admin);
        await using var db = _store.Open();
        var hq = NewDepartment("ستاد");
        db.Departments.Add(hq);
        await db.SaveChangesAsync();
        var finance = NewDepartment("مالی", hq.DepartmentId);
        var sales = NewDepartment("فروش", hq.DepartmentId);
        db.Departments.AddRange(finance, sales);
        await db.SaveChangesAsync();
        var payroll = NewDepartment("حقوق", finance.DepartmentId);
        db.Departments.Add(payroll);
        await db.SaveChangesAsync();

        var financeManager = await SeedEmployeeAsync(db, "نگار", "مالی", finance.DepartmentId);
        finance.ManagerEmployeeId = financeManager;
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = "finance-manager-" + Next(),
            DisplayName = "مدیر مالی",
            EmployeeId = financeManager,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        return new TreeSeed(hq.DepartmentId, finance.DepartmentId, payroll.DepartmentId, sales.DepartmentId, userId, financeManager);
    }

    private Department NewDepartment(string title, short? parentId = null) => new()
    {
        Title = title + "-" + Next(),
        ParentDepartmentId = parentId,
        IsActive = true
    };

    private async Task<Guid> SeedEmployeeAsync(OfflinePersonnelDbContext db, string first, string last, short departmentId)
    {
        var seq = Next();
        var employee = SqlitePersonnelStore.NewEmployee($"430000{seq:D4}", $"scope-{seq}@example.com");
        employee.FirstName = first;
        employee.LastName = last;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "مدیر",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            Salary = 0,
            PersonnelCode = "S-" + seq,
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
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

    private int Next() => ++_seq;

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
        PermissionRuntime.Clear();
    }

    private sealed record TreeSeed(
        short HqId,
        short FinanceId,
        short PayrollId,
        short SalesId,
        Guid FinanceManagerUserId,
        Guid FinanceManagerEmployeeId);
}
