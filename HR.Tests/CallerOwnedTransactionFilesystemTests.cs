using HR.Data.Entities;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Caller-owned SQL transactions must not complete filesystem actions until
/// the caller signals commit or rollback. Unknown disposal preserves data.
/// </summary>
[Collection("AuthSession")]
public class CallerOwnedTransactionFilesystemTests : IAsyncLifetime
{
    private readonly OfflineFilesystemFixture _fx = new();

    public Task InitializeAsync() => _fx.InitializeAsync();

    public Task DisposeAsync() => _fx.DisposeAsync();

    [Fact]
    public async Task CallerOwnedCommit_AfterSuccessfulJoinedCreate_CleansStagingAndKeepsPromotedFile()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        var employee = OfflineFilesystemFixture.NewEmployee("caller-commit");
        var staged = _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);

        await using var db = _fx.CreateTrackingContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        await new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
            .CreateAsync(OfflineFilesystemFixture.Clone(employee), new[] { OfflineFilesystemFixture.NewDraft("فراخوان", "commit") });

        var pending = FileConsistencyScope.PeekCallerOwned(db);
        Assert.NotNull(pending);
        Assert.Equal(FileConsistencyOutcome.Pending, pending!.Outcome);
        Assert.NotEmpty(pending.PromotedDestinations);
        _fx.AssertReadable(staged, bytes);
        foreach (var promoted in pending.PromotedDestinations)
            _fx.AssertReadable(promoted, bytes);

        await tx.CommitAsync();
        FileConsistencyScope.CompleteCallerOwned(db, committed: true);

        await using var fresh = _fx.CreateReadDb();
        var stored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        _fx.AssertReadable(stored.FileAddress, bytes);
        Assert.False(File.Exists(_fx.Storage.FullPath(staged)));
        Assert.Null(FileConsistencyScope.PeekCallerOwned(db));
    }

    [Fact]
    public async Task CallerOwnedRollback_AfterSuccessfulJoinedCreate_CompensatesPromotedCopy_AndKeepsStaging()
    {
        var bytes = new byte[] { 5, 6, 7 };
        var employee = OfflineFilesystemFixture.NewEmployee("caller-rollback");
        var staged = _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);

        await using var db = _fx.CreateTrackingContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        await new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
            .CreateAsync(OfflineFilesystemFixture.Clone(employee));

        var pending = FileConsistencyScope.PeekCallerOwned(db);
        Assert.NotNull(pending);
        var promoted = Assert.Single(pending!.PromotedDestinations);
        _fx.AssertReadable(promoted, bytes);

        await tx.RollbackAsync();
        FileConsistencyScope.CompleteCallerOwned(db, committed: false);

        _fx.AssertReadable(staged, bytes);
        Assert.False(File.Exists(_fx.Storage.FullPath(promoted)));
        await using var fresh = _fx.CreateReadDb();
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task CallerOwnedCommit_AfterJoinedRetire_DeletesOldFileOnlyAfterCommit()
    {
        var originalBytes = new byte[] { 1, 1, 1 };
        var replacementBytes = new byte[] { 2, 2, 2 };
        var employee = OfflineFilesystemFixture.NewEmployee("caller-retire");
        _fx.AttachFile(employee, "resume.pdf", originalBytes, fileTypeId: 1);
        await new EmployeeInterviewAtomicService(_fx.CreateFactory(), _fx.Storage)
            .CreateAsync(OfflineFilesystemFixture.Clone(employee));

        string originalPath;
        await using (var read = _fx.CreateReadDb())
        {
            originalPath = (await read.Db.PersonFiles.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FileAddress;
        }

        var replacement = _fx.Stage("resume2.pdf", replacementBytes, FileKind.Document);
        employee.PersonFiles.Clear();
        employee.PersonFiles.Add(new PersonFile
        {
            PersonFileId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            FileTypeId = 1,
            FileAddress = replacement
        });

        await using var db = _fx.CreateTrackingContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        await new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
            .UpdateAsync(OfflineFilesystemFixture.Clone(employee));

        _fx.AssertReadable(originalPath, originalBytes);
        var pending = FileConsistencyScope.PeekCallerOwned(db);
        Assert.NotNull(pending);
        Assert.Contains(pending!.DeferredDeletes, path =>
            string.Equals(path.Replace('\\', '/'), originalPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));

        await tx.CommitAsync();
        FileConsistencyScope.CompleteCallerOwned(db, committed: true);

        await using var fresh = _fx.CreateReadDb();
        var live = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        _fx.AssertReadable(live.FileAddress, replacementBytes);
        Assert.False(File.Exists(_fx.Storage.FullPath(originalPath)));
        Assert.False(File.Exists(_fx.Storage.FullPath(replacement)));
    }

    [Fact]
    public async Task JoinedFailure_ThenCallerCommit_NeverCommitsSqlReferenceToADeletedFile()
    {
        var bytes = new byte[] { 8, 8, 8, 8 };
        var employee = OfflineFilesystemFixture.NewEmployee("fail-then-commit");
        var staged = _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);

        await using var db = _fx.CreateTrackingContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        var writes = new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writes.CreateAsync(
                OfflineFilesystemFixture.Clone(employee),
                new[] { OfflineFilesystemFixture.NewDraft(" ", "شکست داخلی") }));

        var pending = FileConsistencyScope.PeekCallerOwned(db);
        Assert.NotNull(pending);
        Assert.True(pending!.InnerWriteFailed);
        Assert.NotEmpty(pending.PromotedDestinations);
        foreach (var promoted in pending.PromotedDestinations)
            _fx.AssertReadable(promoted, bytes);
        _fx.AssertReadable(staged, bytes);

        await tx.CommitAsync();
        FileConsistencyScope.CompleteCallerOwned(db, committed: true);

        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        var stored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        _fx.AssertReadable(stored.FileAddress, bytes);
        Assert.Contains(pending.PromotedDestinations, path =>
            string.Equals(path.Replace('\\', '/'), stored.FileAddress.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task JoinedFailure_ThenCallerRollback_CompensatesPromotedCopy_AndKeepsStaging()
    {
        var bytes = new byte[] { 3, 1, 4 };
        var employee = OfflineFilesystemFixture.NewEmployee("fail-then-rollback");
        var staged = _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);

        await using var db = _fx.CreateTrackingContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
                .CreateAsync(
                    OfflineFilesystemFixture.Clone(employee),
                    new[] { OfflineFilesystemFixture.NewDraft(" ", "شکست") }));

        var pending = FileConsistencyScope.PeekCallerOwned(db);
        Assert.NotNull(pending);
        var promoted = Assert.Single(pending!.PromotedDestinations);
        _fx.AssertReadable(promoted, bytes);

        await tx.RollbackAsync();
        FileConsistencyScope.CompleteCallerOwned(db, committed: false);

        _fx.AssertReadable(staged, bytes);
        Assert.False(File.Exists(_fx.Storage.FullPath(promoted)));
        await using var fresh = _fx.CreateReadDb();
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(0, await fresh.Db.PersonFiles.CountAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task CallerOwnedUnknownDisposal_PreservesPromotedAndOriginalFiles_AndSurfacesPendingState()
    {
        var bytes = new byte[] { 4, 2 };
        var employee = OfflineFilesystemFixture.NewEmployee("unknown-dispose");
        var staged = _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);

        string promoted;
        await using (var db = _fx.CreateTrackingContext())
        {
            var tx = await db.Database.BeginTransactionAsync();
            await new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
                .CreateAsync(OfflineFilesystemFixture.Clone(employee));

            var pending = FileConsistencyScope.PeekCallerOwned(db);
            Assert.NotNull(pending);
            promoted = Assert.Single(pending!.PromotedDestinations);
            _fx.AssertReadable(promoted, bytes);

            await tx.DisposeAsync();
            var abandoned = FileConsistencyScope.AbandonCallerOwned(db);
            Assert.Equal(FileConsistencyOutcome.UnknownPreserved, abandoned.Outcome);
            Assert.Contains(promoted, abandoned.PromotedDestinations);
        }

        _fx.AssertReadable(staged, bytes);
        _fx.AssertReadable(promoted, bytes);
        Assert.Contains(
            FileConsistencyScope.AbandonedPendingStates,
            state => state.Outcome == FileConsistencyOutcome.UnknownPreserved &&
                     state.PromotedDestinations.Contains(promoted));
    }

    [Fact]
    public async Task OwnedTransactionPath_StillCompletesFilesWithoutCallerHandoff()
    {
        var bytes = new byte[] { 7, 7 };
        var employee = OfflineFilesystemFixture.NewEmployee("owned-path");
        var staged = _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);

        await new EmployeeInterviewAtomicService(_fx.CreateFactory(), _fx.Storage)
            .CreateAsync(OfflineFilesystemFixture.Clone(employee));

        await using var fresh = _fx.CreateReadDb();
        var stored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        _fx.AssertReadable(stored.FileAddress, bytes);
        Assert.False(File.Exists(_fx.Storage.FullPath(staged)));
    }

    [Fact]
    public async Task BorrowedOwnedTransaction_WhenNoAmbientSql_CommitsAndCleansWithoutCallerSignal()
    {
        var bytes = new byte[] { 6, 6, 6 };
        var employee = OfflineFilesystemFixture.NewEmployee("borrowed-owned");
        var staged = _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);

        await using var db = _fx.CreateTrackingContext();
        Assert.Null(db.Database.CurrentTransaction);
        await new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _fx.Storage)
            .CreateAsync(OfflineFilesystemFixture.Clone(employee));

        Assert.Null(FileConsistencyScope.PeekCallerOwned(db));
        await using var fresh = _fx.CreateReadDb();
        var stored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        _fx.AssertReadable(stored.FileAddress, bytes);
        Assert.False(File.Exists(_fx.Storage.FullPath(staged)));
        Assert.Equal(0, db.DisposeCalls);
    }
}
