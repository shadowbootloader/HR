using HR.Data.Entities;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Borrowed-context updates must persist mutations made on an already-tracked
/// instance. The tracker parks caller pending work before the write copies values.
/// </summary>
[Collection("AuthSession")]
public class BorrowedDepartmentUpdateTests : IAsyncLifetime
{
    private readonly OfflineFilesystemFixture _fx = new();

    public Task InitializeAsync() => _fx.InitializeAsync();

    public Task DisposeAsync() => _fx.DisposeAsync();

    [Fact]
    public async Task UpdateAsync_PersistsTitleMutatedOnTrackedDepartment_AndKeepsUnrelatedPendingChange()
    {
        Department created;
        Department other;
        await using (var seed = _fx.CreateWriterContext())
        {
            var departments = new DepartmentService(seed, storage: _fx.Storage);
            created = await departments.CreateAsync(new Department
            {
                Title = "منابع انسانی",
                IsActive = true,
                LogoPath = _fx.Stage("logo.png", new byte[] { 1, 2, 3 }, HR.Services.Files.FileKind.Image)
            });
            other = await departments.CreateAsync(new Department
            {
                Title = "مالی",
                IsActive = true
            });
        }

        await using var db = _fx.CreateTrackingContext();
        var tracked = await db.Departments.SingleAsync(item => item.DepartmentId == created.DepartmentId);
        var unrelated = await db.Departments.SingleAsync(item => item.DepartmentId == other.DepartmentId);
        unrelated.Title = "مالی معلق";
        Assert.Equal(EntityState.Modified, db.Entry(unrelated).State);

        tracked.Title = "منابع انسانی مرکزی";
        tracked.Description = "شرح به‌روز";
        var replacementLogo = _fx.Stage("logo2.png", new byte[] { 4, 5, 6 }, HR.Services.Files.FileKind.Image);
        tracked.LogoPath = replacementLogo;

        var updated = await new DepartmentService(db, ownsContext: false, storage: _fx.Storage)
            .UpdateAsync(tracked);

        Assert.Equal("منابع انسانی مرکزی", updated.Title);
        Assert.Equal("منابع انسانی مرکزی", (await new DepartmentService(db, storage: _fx.Storage)
            .GetByIdAsync(created.DepartmentId))!.Title);
        Assert.Equal(EntityState.Modified, db.Entry(unrelated).State);
        Assert.Equal("مالی معلق", unrelated.Title);

        await using var fresh = _fx.CreateReadDb();
        var stored = await fresh.Db.Departments.AsNoTracking()
            .SingleAsync(item => item.DepartmentId == created.DepartmentId);
        Assert.Equal("منابع انسانی مرکزی", stored.Title);
        Assert.Equal("شرح به‌روز", stored.Description);
        Assert.StartsWith($"departments/{created.DepartmentId}/", stored.LogoPath!.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("مالی", (await fresh.Db.Departments.AsNoTracking()
            .SingleAsync(item => item.DepartmentId == other.DepartmentId)).Title);
    }

    [Fact]
    public async Task UpdateAsync_FailureOnBorrowedContext_RestoresTrackerWithoutPollution()
    {
        Department created;
        Department other;
        await using (var seed = _fx.CreateWriterContext())
        {
            var departments = new DepartmentService(seed, storage: _fx.Storage);
            created = await departments.CreateAsync(new Department
            {
                Title = "منابع انسانی",
                IsActive = true
            });
            other = await departments.CreateAsync(new Department
            {
                Title = "مالی",
                IsActive = true
            });
        }

        var interceptor = new FailOnSqlSubstringInterceptor(
            "UPDATE",
            "forced department update failure",
            alsoContains: "Department");

        await using var db = _fx.CreateTrackingContext(interceptor);
        var tracked = await db.Departments.SingleAsync(item => item.DepartmentId == created.DepartmentId);
        var unrelated = await db.Departments.SingleAsync(item => item.DepartmentId == other.DepartmentId);
        unrelated.Description = "یادداشت معلق";
        tracked.Title = "منابع انسانی مرکزی";

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new DepartmentService(db, ownsContext: false, storage: _fx.Storage).UpdateAsync(tracked));

        Assert.True(interceptor.SawMatch);
        Assert.Equal(EntityState.Modified, db.Entry(tracked).State);
        Assert.Equal("منابع انسانی مرکزی", tracked.Title);
        Assert.Equal(EntityState.Modified, db.Entry(unrelated).State);
        Assert.Equal("یادداشت معلق", unrelated.Description);
        Assert.DoesNotContain(
            db.ChangeTracker.Entries<Department>(),
            entry => entry.State == EntityState.Modified &&
                     entry.Entity.DepartmentId != tracked.DepartmentId &&
                     entry.Entity.DepartmentId != unrelated.DepartmentId);

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal("منابع انسانی", (await fresh.Db.Departments.AsNoTracking()
            .SingleAsync(item => item.DepartmentId == created.DepartmentId)).Title);
        Assert.Null((await fresh.Db.Departments.AsNoTracking()
            .SingleAsync(item => item.DepartmentId == other.DepartmentId)).Description);
    }

    [Fact]
    public async Task EmployeeUpdateAsync_PersistsFirstNameMutatedOnTrackedEmployee()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("tracked-update");
        await using (var seed = _fx.CreateWriterContext())
            await new EmployeeService(seed, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(employee));

        await using var db = _fx.CreateTrackingContext();
        var tracked = await db.Employees
            .Include(item => item.Supplement)
            .Include(item => item.PersonFiles)
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        tracked.FirstName = "نرگس";

        await new EmployeeService(db, ownsContext: false, storage: _fx.Storage).UpdateAsync(tracked);

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal("نرگس", (await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FirstName);
    }

    [Fact]
    public async Task AtomicUpdateAsync_PersistsFirstNameMutatedOnTrackedEmployee()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("atomic-tracked-update");
        await using (var seed = _fx.CreateWriterContext())
            await new EmployeeService(seed, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(employee));

        await using var db = _fx.CreateTrackingContext();
        var tracked = await db.Employees
            .Include(item => item.Supplement)
            .Include(item => item.PersonFiles)
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        tracked.FirstName = "نرگس";

        await new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
            .UpdateAsync(tracked);

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal("نرگس", (await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FirstName);
    }
}
