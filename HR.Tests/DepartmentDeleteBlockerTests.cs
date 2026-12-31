using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HR.Tests;

/// <summary>
/// Department delete refuses blocking history with a Persian reason.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class DepartmentDeleteBlockerTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task Delete_ExistingChecks_KeepOrderAndTexts()
    {
        short parentId;
        await using (var seed = _store.Open())
        {
            var parent = new Department { Title = "والد حذف", IsActive = true };
            seed.Departments.Add(parent);
            await seed.SaveChangesAsync();
            seed.Departments.Add(new Department { Title = "فرزند حذف", ParentDepartmentId = parent.DepartmentId, IsActive = true });
            await seed.SaveChangesAsync();
            parentId = parent.DepartmentId;
        }

        await using var db = _store.Open();
        var childError = await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, parentId));
        Assert.Equal("این دپارتمان زیرمجموعه دارد و قابل حذف نیست. ابتدا دپارتمان‌های فرزند را جابه‌جا یا حذف کنید.", childError.Message);
    }

    [Fact]
    public async Task Delete_JobProfile_RefusesInPersian_AndKeepsHistory()
    {
        var departmentId = await SeedDepartmentAsync("با شناسنامه");
        await using (var db = _store.Open())
        {
            db.JobProfiles.Add(new JobProfile
            {
                Id = Guid.NewGuid(),
                Code = "JP-DEPT",
                Title = "وابسته",
                JobFamily = JobFamilies.Technical,
                CareerTrack = CareerTracks.Specialist,
                Level = 1,
                DepartmentId = departmentId,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using (var db = _store.Open())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, departmentId));
            Assert.Contains("شناسنامه شغل", error.Message);
            Assert.DoesNotContain("FOREIGN KEY", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        await using (var db = _store.Open())
        {
            Assert.True(await db.Departments.AnyAsync(item => item.DepartmentId == departmentId));
            Assert.Equal(1, await db.JobProfiles.CountAsync(item => item.DepartmentId == departmentId));
        }
    }

    [Fact]
    public async Task Delete_VersionSnapshotChartRuleAndShadow_RefuseWithoutDeletingHistory()
    {
        await AssertBlocksAsync("نسخه شناسنامه شغل", async (db, departmentId) =>
        {
            var profileId = Guid.NewGuid();
            db.JobProfiles.Add(new JobProfile
            {
                Id = profileId,
                Code = "JP-VER",
                Title = "نسخه",
                JobFamily = JobFamilies.Technical,
                CareerTrack = CareerTracks.Specialist,
                Level = 1,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            db.JobProfileVersions.Add(new JobProfileVersion
            {
                Id = Guid.NewGuid(),
                JobProfileId = profileId,
                VersionNumber = 1,
                Code = "JP-VER",
                Title = "نسخه",
                JobFamily = JobFamilies.Technical,
                CareerTrack = CareerTracks.Specialist,
                Level = 1,
                DepartmentId = departmentId
            });
            await db.SaveChangesAsync();
        });

        await AssertBlocksAsync("نسخه چارت سازمانی", async (db, departmentId) =>
        {
            db.OrgChartVersions.Add(new OrgChartVersion
            {
                VersionId = Guid.NewGuid(),
                DepartmentId = departmentId,
                VersionNumber = 1,
                Status = 0,
                CreatedAtUtc = DateTime.UtcNow,
                ConcurrencyToken = Guid.NewGuid()
            });
            await db.SaveChangesAsync();
        });

        await AssertBlocksAsync("قاعده حقوق و مزایا", async (db, departmentId) =>
        {
            db.CompensationPolicyRules.Add(new CompensationPolicyRule
            {
                Id = Guid.NewGuid(),
                Name = "قاعده دپارتمان",
                FilterDepartmentId = departmentId,
                EffectiveFrom = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });

        await AssertBlocksAsync("سناریوی حقوق سایه", async (db, departmentId) =>
        {
            db.ShadowPayScenarios.Add(new ShadowPayScenario
            {
                Id = Guid.NewGuid(),
                Code = "SH-" + Guid.NewGuid().ToString("N")[..6],
                Title = "سایه",
                TargetDepartmentId = departmentId,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task Delete_SnapshotRow_RefusesAndKeepsSnapshot()
    {
        await SeedLookupsAsync();
        var departmentId = await SeedDepartmentAsync("تصویر");
        var employee = SqlitePersonnelStore.NewEmployee("1999999999", "snap-dept@example.com");
        var cycleId = Guid.NewGuid();
        var snapshotId = Guid.NewGuid();
        await using (var db = _store.Open())
        {
            db.Employees.Add(employee);
            db.EvaluationCycles.Add(new EvaluationCycle
            {
                Id = cycleId,
                Code = "CYC-DEPT",
                Title = "چرخه",
                StartDate = new DateTime(2026, 1, 1),
                EndDate = new DateTime(2026, 2, 1),
                Status = EvaluationCycleStatuses.Active,
                CreatedAt = DateTime.UtcNow
            });
            db.EvaluationCycleSnapshots.Add(new EvaluationCycleSnapshot
            {
                Id = snapshotId,
                EvaluationCycleId = cycleId,
                TakenAt = DateTime.UtcNow
            });
            db.EvaluationCycleEmployeeSnapshots.Add(new EvaluationCycleEmployeeSnapshot
            {
                Id = Guid.NewGuid(),
                CycleSnapshotId = snapshotId,
                EmployeeId = employee.EmployeeId,
                DepartmentId = departmentId
            });
            await db.SaveChangesAsync();
        }

        await using (var db = _store.Open())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, departmentId));
            Assert.Contains("سابقه کارکنان در تصویر چرخه ارزیابی", error.Message);
        }

        await using (var db = _store.Open())
        {
            Assert.True(await db.Departments.AnyAsync(item => item.DepartmentId == departmentId));
            Assert.Equal(1, await db.EvaluationCycleEmployeeSnapshots.CountAsync(item => item.DepartmentId == departmentId));
        }
    }

    [Fact]
    public void Model_BlockingDepartmentForeignKeys_AreHandledOrCovered()
    {
        using var db = new OfflinePersonnelDbContext(
            new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlite("Data Source=:memory:")
                .Options);

        var blocking = new List<string>();
        foreach (var entity in db.Model.GetEntityTypes())
        {
            foreach (var fk in entity.GetForeignKeys())
            {
                if (fk.PrincipalEntityType.ClrType != typeof(Department))
                    continue;
                if (!BlocksDelete(fk))
                    continue;
                blocking.Add(entity.ClrType.Name + "." + string.Join(",", fk.Properties.Select(property => property.Name)));
            }
        }

        var covered = DepartmentDeleteBlockers.CoveredForeignKeys
            .Concat(DepartmentDeleteBlockers.HandledForeignKeys)
            .ToHashSet(StringComparer.Ordinal);
        var missing = blocking.Where(key => !covered.Contains(key)).OrderBy(key => key).ToList();
        Assert.True(missing.Count == 0, "Unhandled non-cascading keys: " + string.Join(", ", missing));
        var extra = covered.Where(key => !blocking.Contains(key)).OrderBy(key => key).ToList();
        Assert.True(extra.Count == 0, "Listed keys that are not blocking model FKs: " + string.Join(", ", extra));
    }

    private async Task AssertBlocksAsync(string kind, Func<PersonnelDbContext, short, Task> seed)
    {
        var departmentId = await SeedDepartmentAsync(kind);
        await using (var db = _store.Open())
            await seed(db, departmentId);

        await using (var db = _store.Open())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, departmentId));
            Assert.Contains(kind, error.Message);
        }

        await using (var db = _store.Open())
            Assert.True(await db.Departments.AnyAsync(item => item.DepartmentId == departmentId));
    }

    private static async Task<bool> DeleteAsync(PersonnelDbContext db, short departmentId)
    {
        var storageRoot = Path.Combine(Path.GetTempPath(), "hr-dept-del-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        try
        {
            return await new DepartmentService(db, storage: new FileStorageService(storageRoot)).DeleteAsync(departmentId);
        }
        finally
        {
            try { Directory.Delete(storageRoot, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = title + "-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        await db.SaveChangesAsync();
    }

    private static bool BlocksDelete(IForeignKey fk)
        => fk.DeleteBehavior is not DeleteBehavior.Cascade
            and not DeleteBehavior.ClientCascade
            and not DeleteBehavior.SetNull
            and not DeleteBehavior.ClientSetNull;

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "HR",
            Roles = new[] { AppRoles.Hr }
        });
}
