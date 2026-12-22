using HR.Data.Entities;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Borrowed tracker isolation for Modified/Deleted pending work, later
/// SaveChanges, same-row conflicts, and unique-code checks aligned with indexes.
/// </summary>
[Collection("AuthSession")]
public class BorrowedTrackerAndUniquenessTests : IAsyncLifetime
{
    private readonly OfflineFilesystemFixture _fx = new();

    public Task InitializeAsync() => _fx.InitializeAsync();

    public Task DisposeAsync() => _fx.DisposeAsync();

    [Fact]
    public async Task BorrowedSuccess_RestoresUnrelatedModifiedPending_AndLaterSaveChangesPersistsIt()
    {
        var existing = OfflineFilesystemFixture.NewEmployee("modified-pending");
        await using (var seed = _fx.CreateWriterContext())
            await new EmployeeService(seed, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(existing));

        var created = OfflineFilesystemFixture.NewEmployee("modified-op");
        await using var db = _fx.CreateTrackingContext();
        var tracked = await db.Employees.SingleAsync(item => item.EmployeeId == existing.EmployeeId);
        tracked.FirstName = "معلق";
        Assert.Equal(EntityState.Modified, db.Entry(tracked).State);

        await new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
            .CreateAsync(OfflineFilesystemFixture.Clone(created));

        Assert.Equal(EntityState.Modified, db.Entry(tracked).State);
        Assert.Equal("معلق", tracked.FirstName);
        await db.SaveChangesAsync();

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal("معلق", (await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == existing.EmployeeId)).FirstName);
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == created.EmployeeId));
    }

    [Fact]
    public async Task BorrowedFailure_RestoresUnrelatedDeletedPending()
    {
        var existing = OfflineFilesystemFixture.NewEmployee("deleted-pending");
        await using (var seed = _fx.CreateWriterContext())
            await new EmployeeService(seed, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(existing));

        var failed = OfflineFilesystemFixture.NewEmployee("deleted-fail");
        await using var db = _fx.CreateTrackingContext();
        var tracked = await db.Employees.Include(item => item.Supplement)
            .SingleAsync(item => item.EmployeeId == existing.EmployeeId);
        db.Employees.Remove(tracked);
        Assert.Equal(EntityState.Deleted, db.Entry(tracked).State);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
                .CreateAsync(OfflineFilesystemFixture.Clone(failed), new[] { OfflineFilesystemFixture.NewDraft(" ", "شکست") }));

        Assert.Equal(EntityState.Deleted, db.Entry(tracked).State);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == existing.EmployeeId));
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == failed.EmployeeId));
    }

    [Fact]
    public async Task BorrowedSuccess_SameRowModifiedConflict_KeepsOperationValues()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("same-row");
        await new EmployeeInterviewAtomicService(_fx.CreateFactory(), _fx.Storage)
            .CreateAsync(OfflineFilesystemFixture.Clone(employee));

        await using var db = _fx.CreateTrackingContext();
        var tracked = await db.Employees
            .Include(item => item.Supplement)
            .Include(item => item.PersonFiles)
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        tracked.FirstName = "فراخوان";
        Assert.Equal(EntityState.Modified, db.Entry(tracked).State);

        var update = OfflineFilesystemFixture.Clone(employee);
        update.FirstName = "عملیات";
        update.Supplement = tracked.Supplement == null ? employee.Supplement : new EmployeeSupplement
        {
            EmployeeSupplementId = tracked.Supplement.EmployeeSupplementId,
            EmployeeId = employee.EmployeeId,
            PositionTitle = tracked.Supplement.PositionTitle,
            PersonnelCode = tracked.Supplement.PersonnelCode,
            InsuranceTypeId = tracked.Supplement.InsuranceTypeId,
            CooperationTypeId = tracked.Supplement.CooperationTypeId,
            StartDate = tracked.Supplement.StartDate,
            Salary = tracked.Supplement.Salary
        };
        await new EmployeeService(db, ownsContext: false, storage: _fx.Storage).UpdateAsync(update);

        Assert.Equal("عملیات", tracked.FirstName);
        await db.SaveChangesAsync();

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal("عملیات", (await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FirstName);
    }

    [Fact]
    public async Task ExistsNationalCodeAsync_IncludesSoftDeletedRows_MatchingTheUniqueIndex()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("unique-deleted");
        await using (var db = _fx.CreateWriterContext())
        {
            await new EmployeeService(db, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(employee));
            Assert.True(await new EmployeeService(db, storage: _fx.Storage).SoftDeleteAsync(employee.EmployeeId));
        }

        await using var check = _fx.CreateWriterContext();
        Assert.True(await new EmployeeService(check, storage: _fx.Storage)
            .ExistsNationalCodeAsync(employee.NationalCode));
    }

    [Fact]
    public async Task CreateAsync_RechecksNationalCodeInsideTheWriteTransaction()
    {
        var first = OfflineFilesystemFixture.NewEmployee("unique-race-a");
        var second = OfflineFilesystemFixture.NewEmployee("unique-race-b");
        second.NationalCode = first.NationalCode;

        await using (var db = _fx.CreateWriterContext())
            await new EmployeeService(db, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(first));

        await using (var db = _fx.CreateWriterContext())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(db, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(second)));
            Assert.Contains("کد ملی", error.Message, StringComparison.Ordinal);
        }

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal(1, await fresh.Db.Employees.CountAsync(item => item.NationalCode == first.NationalCode));
    }

    [Fact]
    public async Task UniqueIndex_RemainsFailClosedBackstop_WhenTwoCreatesRace()
    {
        var first = OfflineFilesystemFixture.NewEmployee("unique-index-a");
        var second = OfflineFilesystemFixture.NewEmployee("unique-index-b");
        second.NationalCode = first.NationalCode;
        second.Supplement!.PersonnelCode = "PX-" + Guid.NewGuid().ToString("N")[..8];

        await using var left = _fx.CreateWriterContext();
        await using var right = _fx.CreateWriterContext();
        left.Employees.Add(OfflineFilesystemFixture.Clone(first));
        right.Employees.Add(OfflineFilesystemFixture.Clone(second));
        await left.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => right.SaveChangesAsync());

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal(1, await fresh.Db.Employees.CountAsync(item => item.NationalCode == first.NationalCode));
    }
}
