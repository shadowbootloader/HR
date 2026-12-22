using HR.Data.Entities;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Department create/update/delete keep logo files consistent with one SQL
/// transaction. Temporary directories are cleaned up in Dispose.
/// </summary>
[Collection("AuthSession")]
public class DepartmentFilesystemConsistencyTests : IAsyncLifetime
{
    private readonly OfflineFilesystemFixture _fx = new();

    public Task InitializeAsync() => _fx.InitializeAsync();

    public Task DisposeAsync() => _fx.DisposeAsync();

    [Fact]
    public async Task Create_LogoFailureAfterDepartmentInsert_RollsBackDepartmentRow_AndKeepsStaging()
    {
        var logoBytes = new byte[] { 10, 20, 30 };
        var staged = _fx.Stage("logo.png", logoBytes, FileKind.Image);
        var title = "دپارتمان-" + Guid.NewGuid().ToString("N")[..8];
        var interceptor = new FailOnSqlSubstringInterceptor("INSERT", "forced department logo insert failure", alsoContains: "Document");

        await using (var db = _fx.CreateWriterContext(interceptor))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new DepartmentService(db, storage: _fx.Storage).CreateAsync(new Department
                {
                    Title = title,
                    IsActive = true,
                    LogoPath = staged
                }));
            Assert.Contains("department logo insert", error.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.True(interceptor.SawMatch);
        _fx.AssertReadable(staged, logoBytes);
        await using var fresh = _fx.CreateReadDb();
        Assert.False(await fresh.Db.Departments.AnyAsync(item => item.Title == title));
        Assert.Equal(0, await fresh.Db.Documents.CountAsync(item => item.DepartmentId != null));
    }

    [Fact]
    public async Task Create_Success_PromotesLogo_AndDeletesStagingAfterCommit()
    {
        var logoBytes = new byte[] { 11, 22, 33 };
        var staged = _fx.Stage("logo.png", logoBytes, FileKind.Image);
        var title = "دپارتمان-" + Guid.NewGuid().ToString("N")[..8];

        Department created;
        await using (var db = _fx.CreateWriterContext())
        {
            created = await new DepartmentService(db, storage: _fx.Storage).CreateAsync(new Department
            {
                Title = title,
                IsActive = true,
                LogoPath = staged
            });
        }

        Assert.False(string.IsNullOrWhiteSpace(created.LogoPath));
        _fx.AssertReadable(created.LogoPath!, logoBytes);
        Assert.False(File.Exists(_fx.Storage.FullPath(staged)));
        await using var fresh = _fx.CreateReadDb();
        var stored = await fresh.Db.Departments.AsNoTracking().SingleAsync(item => item.DepartmentId == created.DepartmentId);
        Assert.Equal(created.LogoPath, stored.LogoPath);
        Assert.Equal(1, await fresh.Db.Documents.CountAsync(item => item.DepartmentId == created.DepartmentId && !item.IsDeleted));
    }

    [Fact]
    public async Task Update_LogoReplaceFailure_KeepsOriginalLogo_AndStaging()
    {
        var originalBytes = new byte[] { 1, 2, 3 };
        var replacementBytes = new byte[] { 4, 5, 6 };
        var originalStage = _fx.Stage("logo.png", originalBytes, FileKind.Image);
        Department created;
        await using (var db = _fx.CreateWriterContext())
        {
            created = await new DepartmentService(db, storage: _fx.Storage).CreateAsync(new Department
            {
                Title = "لوگو-" + Guid.NewGuid().ToString("N")[..8],
                IsActive = true,
                LogoPath = originalStage
            });
        }

        var originalPath = created.LogoPath!;
        _fx.AssertReadable(originalPath, originalBytes);
        var replacement = _fx.Stage("logo2.png", replacementBytes, FileKind.Image);
        var interceptor = new FailOnSqlSubstringInterceptor("INSERT", "forced department logo replace failure", alsoContains: "Document");

        await using (var db = _fx.CreateWriterContext(interceptor))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new DepartmentService(db, storage: _fx.Storage).UpdateAsync(new Department
                {
                    DepartmentId = created.DepartmentId,
                    Title = created.Title,
                    IsActive = true,
                    LogoPath = replacement
                }));
        }

        _fx.AssertReadable(originalPath, originalBytes);
        _fx.AssertReadable(replacement, replacementBytes);
        await using var fresh = _fx.CreateReadDb();
        var stored = await fresh.Db.Departments.AsNoTracking().SingleAsync(item => item.DepartmentId == created.DepartmentId);
        Assert.Equal(originalPath, stored.LogoPath);
    }

    [Fact]
    public async Task Update_LogoReplaceSuccess_DeletesOldLogoOnlyAfterCommit()
    {
        var originalBytes = new byte[] { 7, 7, 7 };
        var replacementBytes = new byte[] { 8, 8, 8 };
        Department created;
        await using (var db = _fx.CreateWriterContext())
        {
            created = await new DepartmentService(db, storage: _fx.Storage).CreateAsync(new Department
            {
                Title = "تعویض-" + Guid.NewGuid().ToString("N")[..8],
                IsActive = true,
                LogoPath = _fx.Stage("logo.png", originalBytes, FileKind.Image)
            });
        }

        var originalPath = created.LogoPath!;
        var replacement = _fx.Stage("logo2.png", replacementBytes, FileKind.Image);
        Department updated;
        await using (var db = _fx.CreateWriterContext())
        {
            updated = await new DepartmentService(db, storage: _fx.Storage).UpdateAsync(new Department
            {
                DepartmentId = created.DepartmentId,
                Title = created.Title,
                IsActive = true,
                LogoPath = replacement
            });
        }

        _fx.AssertReadable(updated.LogoPath!, replacementBytes);
        Assert.False(File.Exists(_fx.Storage.FullPath(originalPath)));
        Assert.False(File.Exists(_fx.Storage.FullPath(replacement)));
    }

    [Fact]
    public async Task Delete_Failure_KeepsDepartmentRowAndLogo()
    {
        var logoBytes = new byte[] { 9, 9, 9 };
        Department created;
        await using (var db = _fx.CreateWriterContext())
        {
            created = await new DepartmentService(db, storage: _fx.Storage).CreateAsync(new Department
            {
                Title = "حذف-" + Guid.NewGuid().ToString("N")[..8],
                IsActive = true,
                LogoPath = _fx.Stage("logo.png", logoBytes, FileKind.Image)
            });
        }

        var logoPath = created.LogoPath!;
        var interceptor = new FailOnSqlSubstringInterceptor("DELETE", "forced department delete failure", alsoContains: "Department");
        await using (var db = _fx.CreateWriterContext(interceptor))
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                new DepartmentService(db, storage: _fx.Storage).DeleteAsync(created.DepartmentId));
        }

        _fx.AssertReadable(logoPath, logoBytes);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Departments.AnyAsync(item => item.DepartmentId == created.DepartmentId));
    }

    [Fact]
    public async Task Delete_Success_RemovesLogoOnlyAfterCommit()
    {
        var logoBytes = new byte[] { 12, 12 };
        Department created;
        await using (var db = _fx.CreateWriterContext())
        {
            created = await new DepartmentService(db, storage: _fx.Storage).CreateAsync(new Department
            {
                Title = "پاک-" + Guid.NewGuid().ToString("N")[..8],
                IsActive = true,
                LogoPath = _fx.Stage("logo.png", logoBytes, FileKind.Image)
            });
        }

        var logoPath = created.LogoPath!;
        _fx.AssertReadable(logoPath, logoBytes);
        await using (var db = _fx.CreateWriterContext())
            Assert.True(await new DepartmentService(db, storage: _fx.Storage).DeleteAsync(created.DepartmentId));

        Assert.False(File.Exists(_fx.Storage.FullPath(logoPath)));
        await using var fresh = _fx.CreateReadDb();
        Assert.False(await fresh.Db.Departments.AnyAsync(item => item.DepartmentId == created.DepartmentId));
    }

    [Fact]
    public async Task InjectedStorage_IsUsedForDepartmentLogoPromotion()
    {
        var logoBytes = new byte[] { 13, 14 };
        var staged = _fx.Stage("injected.png", logoBytes, FileKind.Image);
        await using var db = _fx.CreateWriterContext();
        var created = await new DepartmentService(db, storage: _fx.Storage).CreateAsync(new Department
        {
            Title = "تزریق-" + Guid.NewGuid().ToString("N")[..8],
            IsActive = true,
            LogoPath = staged
        });

        Assert.StartsWith("departments/", created.LogoPath!.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
        _fx.AssertReadable(created.LogoPath, logoBytes);
        Assert.True(File.Exists(Path.Combine(_fx.StorageRoot, created.LogoPath.Replace('/', Path.DirectorySeparatorChar))));
    }
}
