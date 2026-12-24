using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HR.Tests;

/// <summary>
/// Permanent employee deletion refuses blocking history with a Persian reason.
/// SQLite is not SQL Server and does not prove SQL Server lock or FK behavior.
/// </summary>
[Collection("AuthSession")]
public class EmployeeHardDeleteBlockerTests : IAsyncLifetime
{
    private readonly OfflineFilesystemFixture _fx = new();

    public async Task InitializeAsync()
    {
        await _fx.InitializeAsync();
        await EnableAndAssertForeignKeysAsync();
    }

    public Task DisposeAsync() => _fx.DisposeAsync();

    [Fact]
    public async Task HardDelete_WithEvidence_RefusesInPersian_AndLeavesRowsDocumentsAndFiles()
    {
        var seeded = await SeedEmployeeWithFileAsync("hd-block-ev", new byte[] { 51, 52, 53 });
        await using (var db = _fx.CreateWriterContext())
        {
            db.AssessmentEvidences.Add(NewEvidence(seeded.Employee.EmployeeId, "شاهد مسدودکننده"));
            await db.SaveChangesAsync();
        }

        var error = await HardDeleteExpectingRefusalAsync(seeded.Employee.EmployeeId);
        Assert.Contains("حذف دائمی", error.Message);
        Assert.Contains("شواهد ارزیابی", error.Message);
        Assert.DoesNotContain("FOREIGN KEY", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(seeded.Employee.EmployeeId.ToString(), error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(EmployeeServiceRetryLooksRetryable(error));

        await AssertUnchangedAsync(seeded);
        await using var fresh = _fx.CreateReadDb();
        Assert.Equal(1, await fresh.Db.AssessmentEvidences.CountAsync(item => item.EmployeeId == seeded.Employee.EmployeeId));
    }

    [Fact]
    public async Task HardDelete_RepresentativeBlockers_RefuseWithoutChangingRows()
    {
        var target = await SeedBareEmployeeAsync("hd-target");
        var other = await SeedBareEmployeeAsync("hd-other");

        await AssertBlocksAsync(target, "اعتراضات ارزیابی", async db =>
        {
            var attemptId = await AddAttemptAsync(db, other.EmployeeId);
            db.AssessmentAppeals.Add(new AssessmentAppeal
            {
                EmployeeId = other.EmployeeId,
                AttemptId = attemptId,
                Reason = "بازبینی",
                Status = AppealStatuses.Submitted,
                SubmittedAt = DateTime.UtcNow,
                ReviewerEmployeeId = target.EmployeeId
            });
            await db.SaveChangesAsync();
        });

        await AssertBlocksAsync(target, "ارزیابی‌هایی که این فرد برای دیگران ثبت کرده", async db =>
        {
            db.AssessmentAttempts.Add(await NewAttemptAsync(db, other.EmployeeId, target.EmployeeId));
            await db.SaveChangesAsync();
        });

        await AssertBlocksAsync(target, "شواهد ارزیابی", async db =>
        {
            var attemptId = await AddAttemptAsync(db, target.EmployeeId);
            db.AssessmentEvidences.Add(new AssessmentEvidence
            {
                EmployeeId = other.EmployeeId,
                AttemptId = attemptId,
                EvidenceType = EvidenceTypes.Document,
                Title = "شاهد روی تلاش",
                RecordedAt = DateTime.UtcNow,
                VerificationStatus = EvidenceVerificationStatuses.Pending
            });
            await db.SaveChangesAsync();
        });

        await AssertBlocksAsync(target, "کارکنانی که این فرد مدیر ماتریسی آن‌هاست", async db =>
        {
            var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == other.EmployeeId);
            supplement.MatrixManagerEmployeeId = target.EmployeeId;
            await db.SaveChangesAsync();
        });

        await AssertBlocksAsync(target, "سابقهٔ فرد یا زیردستان او در چرخهٔ ارزیابی", async db =>
        {
            var cycleId = Guid.NewGuid();
            var snapshotId = Guid.NewGuid();
            db.EvaluationCycles.Add(new EvaluationCycle
            {
                Id = cycleId,
                Code = "HD-" + cycleId.ToString("N")[..8],
                Title = "چرخه حذف",
                StartDate = DateTime.Today,
                EndDate = DateTime.Today.AddMonths(1),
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
                EmployeeId = other.EmployeeId,
                DirectManagerEmployeeId = target.EmployeeId
            });
            await db.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task HardDelete_OwnSelfAssessment_IsDeleted()
    {
        var employee = await SeedBareEmployeeAsync("hd-self-eval");
        await using (var db = _fx.CreateWriterContext())
        {
            db.AssessmentAttempts.Add(await NewAttemptAsync(db, employee.EmployeeId, employee.EmployeeId));
            await db.SaveChangesAsync();
        }

        await using (var db = _fx.CreateWriterContext())
            Assert.True(await new EmployeeService(db, storage: _fx.Storage).HardDeleteAsync(employee.EmployeeId));

        await using var fresh = _fx.CreateReadDb();
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.False(await fresh.Db.AssessmentAttempts.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task HardDelete_OwnMatrixManager_IsDeleted()
    {
        var employee = await SeedBareEmployeeAsync("hd-self-matrix");
        await using (var db = _fx.CreateWriterContext())
        {
            var supplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            supplement.MatrixManagerEmployeeId = employee.EmployeeId;
            await db.SaveChangesAsync();
        }

        await using (var db = _fx.CreateWriterContext())
            Assert.True(await new EmployeeService(db, storage: _fx.Storage).HardDeleteAsync(employee.EmployeeId));

        await using var fresh = _fx.CreateReadDb();
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task HardDelete_AttemptOfSomeoneElseThatTheyEvaluated_StillBlocks()
    {
        var evaluator = await SeedBareEmployeeAsync("hd-eval-other");
        var subject = await SeedBareEmployeeAsync("hd-eval-subject");
        await using (var db = _fx.CreateWriterContext())
        {
            db.AssessmentAttempts.Add(await NewAttemptAsync(db, subject.EmployeeId, evaluator.EmployeeId));
            await db.SaveChangesAsync();
        }

        var error = await HardDeleteExpectingRefusalAsync(evaluator.EmployeeId);
        Assert.Contains("ارزیابی‌هایی که این فرد برای دیگران ثبت کرده", error.Message);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == evaluator.EmployeeId));
        Assert.True(await fresh.Db.AssessmentAttempts.AnyAsync(item => item.EmployeeId == subject.EmployeeId));
    }

    [Fact]
    public async Task HardDelete_OwnUnfinishedSelfAssignment_ShowsGeneralPersianRefusalOnSqlite()
    {
        var employee = await SeedBareEmployeeAsync("hd-self-assign");
        await using (var db = _fx.CreateWriterContext())
        {
            var attempt = await NewAttemptAsync(db, employee.EmployeeId, evaluatorId: null);
            db.AssessmentAssignments.Add(new AssessmentAssignment
            {
                AssignmentId = Guid.NewGuid(),
                EmployeeId = employee.EmployeeId,
                AssessmentId = attempt.AssessmentId,
                DueDate = DateTime.Today.AddDays(7),
                AssignedAt = DateTime.UtcNow,
                AssignedBy = "seed",
                EvaluatorEmployeeId = employee.EmployeeId,
                EvaluationType = EvaluationTypes.Self,
                Status = AssignmentStatuses.Assigned
            });
            await db.SaveChangesAsync();
        }

        var error = await HardDeleteExpectingRefusalAsync(employee.EmployeeId);
        Assert.Equal(EmployeeHardDeleteBlockers.RaceRefusalMessage, error.Message);
        Assert.DoesNotContain("ارزیابی‌های دیگران که به این فرد سپرده شده", error.Message);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(1, await fresh.Db.AssessmentAssignments.CountAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task HardDelete_OwnCompletedAssignment_StillBlocksThroughCompletedAttempt()
    {
        var employee = await SeedBareEmployeeAsync("hd-own-complete");
        await using (var db = _fx.CreateWriterContext())
        {
            var attempt = await NewAttemptAsync(db, employee.EmployeeId, employee.EmployeeId);
            db.AssessmentAttempts.Add(attempt);
            db.AssessmentAssignments.Add(new AssessmentAssignment
            {
                AssignmentId = Guid.NewGuid(),
                EmployeeId = employee.EmployeeId,
                AssessmentId = attempt.AssessmentId,
                DueDate = DateTime.Today.AddDays(7),
                AssignedAt = DateTime.UtcNow,
                AssignedBy = "seed",
                EvaluatorEmployeeId = employee.EmployeeId,
                EvaluationType = EvaluationTypes.Self,
                Status = AssignmentStatuses.Submitted,
                CompletedAttemptId = attempt.AttemptId
            });
            await db.SaveChangesAsync();
        }

        var error = await HardDeleteExpectingRefusalAsync(employee.EmployeeId);
        Assert.Contains("ارزیابی‌های تخصیص‌یافتهٔ تکمیل‌شده", error.Message);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task HardDelete_WithoutBlockers_StillDeletesUnreferencedAttemptAndClearsManagers()
    {
        var manager = await SeedBareEmployeeAsync("hd-free-mgr");
        var report = await SeedBareEmployeeAsync("hd-free-rep");
        await using (var db = _fx.CreateWriterContext())
        {
            var department = new Department { Title = "حذف آزاد", IsActive = true, ManagerEmployeeId = manager.EmployeeId };
            db.Departments.Add(department);
            var reportSupplement = await db.EmployeeSupplements.SingleAsync(item => item.EmployeeId == report.EmployeeId);
            reportSupplement.DirectManagerEmployeeId = manager.EmployeeId;
            db.AssessmentAttempts.Add(await NewAttemptAsync(db, manager.EmployeeId, evaluatorId: null));
            await db.SaveChangesAsync();
        }

        await using (var db = _fx.CreateWriterContext())
            Assert.True(await new EmployeeService(db, storage: _fx.Storage).HardDeleteAsync(manager.EmployeeId));

        await using var fresh = _fx.CreateReadDb();
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == manager.EmployeeId));
        Assert.False(await fresh.Db.AssessmentAttempts.AnyAsync(item => item.EmployeeId == manager.EmployeeId));
        Assert.Null(await fresh.Db.Departments.Where(item => item.Title == "حذف آزاد").Select(item => item.ManagerEmployeeId).SingleAsync());
        Assert.Null(await fresh.Db.EmployeeSupplements.Where(item => item.EmployeeId == report.EmployeeId)
            .Select(item => item.DirectManagerEmployeeId).SingleAsync());
    }

    [Fact]
    public async Task HardDelete_BorrowedContextAndCallerTransaction_StayUsableAfterRefusal()
    {
        var seeded = await SeedEmployeeWithFileAsync("hd-borrow", new byte[] { 61, 62 });
        await using (var seed = _fx.CreateWriterContext())
        {
            seed.AssessmentEvidences.Add(NewEvidence(seeded.Employee.EmployeeId, "شاهد قرضی"));
            await seed.SaveChangesAsync();
        }

        await using var borrowed = _fx.CreateTrackingContext();
        var tracked = await borrowed.Employees.SingleAsync(item => item.EmployeeId == seeded.Employee.EmployeeId);
        tracked.FirstName = "پیش‌نویس";
        await using var tx = await borrowed.Database.BeginTransactionAsync();

        var error = await Assert.ThrowsAsync<EmployeeHardDeleteBlockedException>(() =>
            new EmployeeService(borrowed, ownsContext: false, storage: _fx.Storage)
                .HardDeleteAsync(seeded.Employee.EmployeeId));
        Assert.Contains("شواهد ارزیابی", error.Message);
        Assert.Equal(0, borrowed.DisposeCalls);
        Assert.NotNull(borrowed.Database.CurrentTransaction);
        Assert.Equal("پیش‌نویس", tracked.FirstName);
        Assert.Equal(EntityState.Modified, borrowed.Entry(tracked).State);

        await tx.RollbackAsync();
        await AssertUnchangedAsync(seeded);
    }

    [Fact]
    public async Task HardDelete_ForeignKeyRace_BecomesPersianRefusal_AndKeepsInnerException()
    {
        var seeded = await SeedBareEmployeeAsync("hd-race");
        var interceptor = new InsertEvidenceOnEmployeeDeleteInterceptor(seeded.EmployeeId);
        await using (var db = _fx.CreateWriterContext(interceptor))
        {
            var error = await Assert.ThrowsAsync<EmployeeHardDeleteBlockedException>(() =>
                new EmployeeService(db, storage: _fx.Storage).HardDeleteAsync(seeded.EmployeeId));
            Assert.Equal(EmployeeHardDeleteBlockers.RaceRefusalMessage, error.Message);
            Assert.NotNull(error.InnerException);
            Assert.True(EmployeeHardDeleteBlockers.IsForeignKeyFailure(error.InnerException!));
        }

        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == seeded.EmployeeId));
    }

    [Fact]
    public async Task HardDelete_NonForeignKeyFailure_IsNotHidden()
    {
        var seeded = await SeedBareEmployeeAsync("hd-other-fail");
        var interceptor = new FailOnSqlSubstringInterceptor("DELETE", "forced non-fk hard-delete failure", alsoContains: "Employee");
        await using var db = _fx.CreateWriterContext(interceptor);
        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeService(db, storage: _fx.Storage).HardDeleteAsync(seeded.EmployeeId));
        Assert.IsNotType<EmployeeHardDeleteBlockedException>(error);
        Assert.DoesNotContain("حذف دائمی این کارمند ممکن نیست", error.Message);
    }

    [Fact]
    public void Model_NonCascadingEmployeeAndAttemptForeignKeys_AreHandledOrBlocked()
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
                var principal = fk.PrincipalEntityType.ClrType;
                if (principal != typeof(Employee) && principal != typeof(AssessmentAttempt))
                    continue;
                if (!BlocksDelete(fk))
                    continue;

                var key = entity.ClrType.Name + "." + string.Join(",", fk.Properties.Select(property => property.Name));
                blocking.Add(key);
            }
        }

        var covered = EmployeeHardDeleteBlockers.CoveredForeignKeys
            .Concat(EmployeeHardDeleteBlockers.HandledForeignKeys)
            .ToHashSet(StringComparer.Ordinal);
        var missing = blocking.Where(key => !covered.Contains(key)).OrderBy(key => key).ToList();
        Assert.True(missing.Count == 0, "Unhandled non-cascading keys: " + string.Join(", ", missing));

        var extra = covered.Where(key => !blocking.Contains(key)).OrderBy(key => key).ToList();
        Assert.True(extra.Count == 0, "Listed keys that are not blocking model FKs: " + string.Join(", ", extra));
    }

    [Fact]
    public void RefusalText_NamesKinds_WithoutCountsIdsOrTitles()
    {
        var text = EmployeeHardDeleteBlockers.FormatRefusal(
        [
            "شواهد ارزیابی",
            "اعتراضات ارزیابی",
            "مانع عملکردی",
            "برنامه توسعه فردی",
            "عضویت پروژه",
            "کارکنانی که این فرد مدیر ماتریسی آن‌هاست",
            "پرونده تصمیم"
        ]);
        Assert.StartsWith("حذف دائمی این کارمند ممکن نیست، چون این سوابق به او وابسته‌اند: ", text);
        Assert.Contains("و سوابق دیگر", text);
        Assert.DoesNotContain("7", text);
        Assert.DoesNotContain("۷", text);
    }

    private async Task AssertBlocksAsync(SeededEmployee target, string kind, Func<OfflinePersonnelDbContext, Task> arrange)
    {
        await using (var db = OpenOffline())
            await arrange(db);

        var error = await HardDeleteExpectingRefusalAsync(target.EmployeeId);
        Assert.Contains(kind, error.Message);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == target.EmployeeId));
    }

    private async Task<Exception> HardDeleteExpectingRefusalAsync(Guid employeeId)
    {
        await using var db = _fx.CreateWriterContext();
        return await Assert.ThrowsAsync<EmployeeHardDeleteBlockedException>(() =>
            new EmployeeService(db, storage: _fx.Storage).HardDeleteAsync(employeeId));
    }

    private async Task AssertUnchangedAsync(SeededFileEmployee seeded)
    {
        _fx.AssertReadable(seeded.LivePath, seeded.Bytes);
        await using var fresh = _fx.CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == seeded.Employee.EmployeeId));
        Assert.True(await fresh.Db.Documents.AnyAsync(item => item.EmployeeId == seeded.Employee.EmployeeId && !item.IsDeleted));
        var restored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == seeded.Employee.EmployeeId);
        Assert.Equal(seeded.LivePath, restored.FileAddress);
    }

    private async Task<SeededFileEmployee> SeedEmployeeWithFileAsync(string tag, byte[] bytes)
    {
        var employee = OfflineFilesystemFixture.NewEmployee(tag);
        _fx.AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);
        await using (var db = _fx.CreateWriterContext())
            await new EmployeeService(db, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(employee));

        await using var read = _fx.CreateReadDb();
        var livePath = (await read.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FileAddress;
        return new SeededFileEmployee(employee, livePath, bytes);
    }

    private async Task<SeededEmployee> SeedBareEmployeeAsync(string tag)
    {
        var employee = OfflineFilesystemFixture.NewEmployee(tag);
        await using (var db = _fx.CreateWriterContext())
            await new EmployeeService(db, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(employee));
        return new SeededEmployee(employee.EmployeeId);
    }

    private OfflinePersonnelDbContext OpenOffline()
        => new(new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(_fx.ConnectionString).Options);

    private static AssessmentEvidence NewEvidence(Guid employeeId, string title)
        => new()
        {
            EmployeeId = employeeId,
            EvidenceType = EvidenceTypes.Document,
            Title = title,
            RecordedAt = DateTime.UtcNow,
            VerificationStatus = EvidenceVerificationStatuses.Pending
        };

    private static async Task<Guid> AddAttemptAsync(PersonnelDbContext db, Guid employeeId)
    {
        var attempt = await NewAttemptAsync(db, employeeId, evaluatorId: null);
        db.AssessmentAttempts.Add(attempt);
        await db.SaveChangesAsync();
        return attempt.AttemptId;
    }

    private static async Task<AssessmentAttempt> NewAttemptAsync(
        PersonnelDbContext db,
        Guid employeeId,
        Guid? evaluatorId)
    {
        var assessment = await db.Assessments.FirstOrDefaultAsync();
        if (assessment == null)
        {
            assessment = new Assessment
            {
                AssessmentId = Guid.NewGuid(),
                Code = "hd-" + Guid.NewGuid().ToString("N")[..8],
                Title = "آزمون حذف",
                Category = "عمومی",
                CreatedAt = DateTime.UtcNow
            };
            db.Assessments.Add(assessment);
            await db.SaveChangesAsync();
        }

        return new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessment.AssessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = evaluatorId,
            StartedAt = DateTime.UtcNow,
            SubmittedAt = DateTime.UtcNow,
            TotalScore = 10
        };
    }

    private async Task EnableAndAssertForeignKeysAsync()
    {
        await using var db = _fx.CreateWriterContext();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA foreign_keys;";
        var value = Convert.ToInt32(await command.ExecuteScalarAsync());
        Assert.Equal(1, value);
        Assert.IsType<SqliteConnection>(db.Database.GetDbConnection());
    }

    private static bool BlocksDelete(IForeignKey fk)
        => fk.DeleteBehavior is not DeleteBehavior.Cascade
            and not DeleteBehavior.ClientCascade
            and not DeleteBehavior.SetNull
            and not DeleteBehavior.ClientSetNull;

    private static bool EmployeeServiceRetryLooksRetryable(Exception error)
        => HR.Services.Auth.AuthConcurrency.IsRetryableOwnedFailure(error);

    private sealed record SeededEmployee(Guid EmployeeId);

    private sealed record SeededFileEmployee(Employee Employee, string LivePath, byte[] Bytes);

    private sealed class InsertEvidenceOnEmployeeDeleteInterceptor : SaveChangesInterceptor
    {
        private readonly Guid _employeeId;
        private bool _inserted;

        public InsertEvidenceOnEmployeeDeleteInterceptor(Guid employeeId) => _employeeId = employeeId;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            InsertIfDeleting(eventData.Context);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            InsertIfDeleting(eventData.Context);
            return ValueTask.FromResult(result);
        }

        private void InsertIfDeleting(DbContext? context)
        {
            if (_inserted || context is not PersonnelDbContext db)
                return;
            if (!db.ChangeTracker.Entries<Employee>().Any(entry => entry.State == EntityState.Deleted))
                return;

            _inserted = true;
            db.Database.ExecuteSqlRaw(
                "INSERT INTO AssessmentEvidence (EmployeeId, EvidenceType, Title, RecordedAt, VerificationStatus) VALUES ({0}, {1}, {2}, {3}, {4})",
                _employeeId,
                EvidenceTypes.Document,
                "شاهد همزمان",
                DateTime.UtcNow,
                EvidenceVerificationStatuses.Pending);
        }
    }
}
