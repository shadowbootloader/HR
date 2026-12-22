using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Employee hard delete keeps live files until SQL commit and restores them
/// on rollback. Temporary directories are cleaned up in Dispose.
/// </summary>
[Collection("AuthSession")]
public class HardDeleteFilesystemConsistencyTests : IAsyncLifetime
{
    private readonly OfflineFilesystemFixture _fx = new();

    public Task InitializeAsync() => _fx.InitializeAsync();

    public Task DisposeAsync() => _fx.DisposeAsync();

    [Fact]
    public async Task HardDelete_SaveChangesFailure_KeepsEmployeeRowAndLiveFile()
    {
        var bytes = new byte[] { 21, 22, 23 };
        var employee = OfflineFilesystemFixture.NewEmployee("hard-fail");
        _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);
        await using (var db = _fx.CreateWriterContext())
            await new EmployeeService(db, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(employee));

        string livePath;
        await using (var read = _fx.CreateReadDb())
        {
            livePath = (await read.Db.PersonFiles.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FileAddress;
        }

        _fx.AssertReadable(livePath, bytes);
        var interceptor = new FailOnSqlSubstringInterceptor("DELETE", "forced hard-delete save failure", alsoContains: "Employee");
        await using (var db = _fx.CreateWriterContext(interceptor))
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                new EmployeeService(db, storage: _fx.Storage).HardDeleteAsync(employee.EmployeeId));
        }

        Assert.True(interceptor.SawMatch);
        _fx.AssertReadable(livePath, bytes);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.True(await fresh.Db.Documents.AnyAsync(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted));
        var restored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal(livePath, restored.FileAddress);
        _fx.AssertReadable(restored.FileAddress, bytes);
    }

    [Fact]
    public async Task HardDelete_Success_RemovesLiveFileOnlyAfterCommit()
    {
        var bytes = new byte[] { 31, 32 };
        var employee = OfflineFilesystemFixture.NewEmployee("hard-ok");
        _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);
        await using (var db = _fx.CreateWriterContext())
            await new EmployeeService(db, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(employee));

        string livePath;
        await using (var read = _fx.CreateReadDb())
        {
            livePath = (await read.Db.PersonFiles.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FileAddress;
        }

        _fx.AssertReadable(livePath, bytes);
        await using (var db = _fx.CreateWriterContext())
            Assert.True(await new EmployeeService(db, storage: _fx.Storage).HardDeleteAsync(employee.EmployeeId));

        Assert.False(File.Exists(_fx.Storage.FullPath(livePath)));
        await using var fresh = _fx.CreateReadDb();
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(0, await fresh.Db.Documents.CountAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task HardDelete_BorrowedContext_FailureDoesNotDisposeCaller_AndKeepsFile()
    {
        var bytes = new byte[] { 41, 42, 43 };
        var employee = OfflineFilesystemFixture.NewEmployee("hard-borrowed");
        _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);
        await using (var db = _fx.CreateWriterContext())
            await new EmployeeService(db, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(employee));

        string livePath;
        await using (var read = _fx.CreateReadDb())
        {
            livePath = (await read.Db.PersonFiles.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FileAddress;
        }

        var interceptor = new FailOnSqlSubstringInterceptor("DELETE", "forced borrowed hard-delete failure", alsoContains: "Employee");
        await using var borrowed = _fx.CreateTrackingContext(interceptor);
        await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeService(borrowed, ownsContext: false, storage: _fx.Storage).HardDeleteAsync(employee.EmployeeId));

        Assert.Equal(0, borrowed.DisposeCalls);
        _fx.AssertReadable(livePath, bytes);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
    }
}
