using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HR.Tests;

/// <summary>
/// Offline relational proofs that employee create/update and interview writes
/// share one SQLite transaction. SQL Server / LocalDB are not used.
/// </summary>
[Collection("AuthSession")]
public class EmployeeInterviewAtomicityTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private string _connectionString = null!;
    private FileStorageService _storage = null!;

    public async Task InitializeAsync()
    {
        _connectionString = "Data Source=file:hratom" + Guid.NewGuid().ToString("N") + "?mode=memory&cache=shared";
        _connection = new SqliteConnection(_connectionString);
        await _connection.OpenAsync();
        var storageRoot = Path.Combine(Path.GetTempPath(), "hr-atom-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, storageRoot);
        _storage = new FileStorageService(storageRoot);

        await using var db = CreateWriterContext();
        await db.Database.EnsureCreatedAsync();
        await SeedLookupsAsync(db);
        DiLifetimeSupport.SignInHr();
        await AssessmentCatalogBootstrap.RunAsync(db);
    }

    public async Task DisposeAsync()
    {
        AuthSession.SignOut();
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Create_WithInterviews_CommitsEmployeeAndInterviewRowsTogether()
    {
        var employee = NewEmployee("create-ok");
        var draft = NewDraft("سارا", "نوبت اول");

        using (var writes = CreateAtomic())
        {
            var saved = await writes.CreateAsync(employee, new[] { draft });
            Assert.Equal(employee.EmployeeId, saved.EmployeeId);
        }

        await using var fresh = CreateReadDb();
        var stored = await fresh.Db.Employees.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal(employee.FirstName, stored.FirstName);
        var interviews = await fresh.Db.InterviewRecords.AsNoTracking()
            .Where(item => item.EmployeeId == employee.EmployeeId)
            .ToListAsync();
        var row = Assert.Single(interviews);
        Assert.Equal("سارا", row.Interviewer);
        Assert.Equal("نوبت اول", row.Notes);
    }

    [Fact]
    public async Task Update_WithInterviewReplace_CommitsEmployeeFieldsAndNewInterviewRowsTogether()
    {
        var employee = NewEmployee("update-ok");
        await new EmployeeInterviewAtomicService(CreateFactory(), _storage)
            .CreateAsync(Clone(employee), new[] { NewDraft("اول", "قدیمی") });

        employee.FirstName = "ویرایش";
        employee.LastName = "شده";
        var replacement = NewDraft("دوم", "جدید");

        await new EmployeeInterviewAtomicService(CreateFactory(), _storage)
            .UpdateAsync(Clone(employee), new[] { replacement });

        await using var fresh = CreateReadDb();
        var stored = await fresh.Db.Employees.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("ویرایش", stored.FirstName);
        Assert.Equal("شده", stored.LastName);
        var interviews = await fresh.Db.InterviewRecords.AsNoTracking()
            .Where(item => item.EmployeeId == employee.EmployeeId)
            .OrderBy(item => item.Interviewer)
            .ToListAsync();
        Assert.Equal(2, interviews.Count);
        Assert.Contains(interviews, item => item.Interviewer == "اول" && item.Notes == "قدیمی");
        Assert.Contains(interviews, item => item.Interviewer == "دوم" && item.Notes == "جدید");
    }

    [Fact]
    public async Task Create_EmployeeValidationFailure_PersistsNeitherEmployeeNorInterview()
    {
        var employee = NewEmployee("create-invalid");
        employee.FirstName = " ";
        var draft = NewDraft("مصاحب", "نباید ذخیره شود");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(), _storage)
                .CreateAsync(employee, new[] { draft }));
        Assert.Equal("نام الزامی است.", error.Message);

        await AssertNoEmployeeOrInterviewAsync(employee.EmployeeId);
    }

    [Fact]
    public async Task Create_WithDocumentAssessmentAndInterview_CommitsAllSqlRowsTogether()
    {
        var employee = NewEmployee("create-all");
        AttachResume(employee);
        employee.SelfAssessment = NewSelfAssessment();

        await new EmployeeInterviewAtomicService(CreateFactory(), _storage)
            .CreateAsync(employee, new[] { NewDraft("کامل", "با سند و ارزیابی") });

        await using var fresh = CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(1, await fresh.Db.PersonFiles.CountAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(1, await fresh.Db.Documents.CountAsync(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted));
        Assert.Equal(1, await fresh.Db.EmployeeSelfAssessments.CountAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(1, await fresh.Db.AssessmentAttempts.CountAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(1, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task Create_DocumentLinkFailureAfterEmployeeInsert_RollsBackEmployeeDocumentAndInterviewRows()
    {
        var employee = NewEmployee("create-doc-fail");
        AttachResume(employee);
        var interceptor = new FailOnTableInsertInterceptor("Document", "forced document-link insert failure");
        var factory = CreateFactory(interceptor);

        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(factory, _storage)
                .CreateAsync(employee, new[] { NewDraft("سند", "نباید بماند") }));
        Assert.Contains("document-link insert", error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(interceptor.SawInsert);
        Assert.Contains(interceptor.CommandTexts, sql =>
            sql.Contains("INSERT", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("Employee", StringComparison.OrdinalIgnoreCase) &&
            !sql.Contains("EmployeeSupplement", StringComparison.OrdinalIgnoreCase) &&
            !sql.Contains("EmployeeSelfAssessment", StringComparison.OrdinalIgnoreCase));

        await AssertNoPartialEmployeeGraphAsync(employee.EmployeeId);
    }

    [Fact]
    public async Task Create_AssessmentFailureAfterEmployeeInsert_RollsBackEmployeeAssessmentAndInterviewRows()
    {
        var employee = NewEmployee("create-assess-fail");
        employee.SelfAssessment = NewSelfAssessment();
        var interceptor = new FailOnTableInsertInterceptor("AssessmentAttempt", "forced assessment insert failure");
        var factory = CreateFactory(interceptor);

        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(factory, _storage)
                .CreateAsync(employee, new[] { NewDraft("ارزیابی", "نباید بماند") }));
        Assert.Contains("assessment insert", error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(interceptor.SawInsert);

        await AssertNoPartialEmployeeGraphAsync(employee.EmployeeId);
        await using var fresh = CreateReadDb();
        Assert.True(await fresh.Db.Assessments.AnyAsync(item => item.Code == SelfAssessmentCatalog.Code && item.IsActive));
        Assert.Equal(0, await fresh.Db.AssessmentAttempts.CountAsync());
        Assert.Equal(0, await fresh.Db.EmployeeSelfAssessments.CountAsync());
    }

    [Fact]
    public async Task Update_DocumentLinkFailure_RestoresOriginalEmployeeDocumentAndInterviewRows()
    {
        var employee = NewEmployee("update-doc-fail");
        AttachResume(employee);
        await new EmployeeInterviewAtomicService(CreateFactory(), _storage)
            .CreateAsync(Clone(employee), new[] { NewDraft("اصلی", "سند اصلی") });

        string livePath;
        await using (var liveRead = CreateReadDb())
        {
            var live = await liveRead.Db.PersonFiles.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            livePath = live.FileAddress;
            Assert.True(File.Exists(_storage.FullPath(livePath)));
            employee.PersonFiles.Clear();
            employee.PersonFiles.Add(new PersonFile
            {
                PersonFileId = live.PersonFileId,
                EmployeeId = employee.EmployeeId,
                FileTypeId = live.FileTypeId,
                FileAddress = live.FileAddress,
                FileSize = live.FileSize
            });
        }

        employee.FirstName = "نباید";
        AttachResume(employee, "resume-2.pdf", new byte[] { 7, 7, 7, 7 });
        var interceptor = new FailOnTableInsertInterceptor("Document", "forced document-link insert failure");

        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(interceptor), _storage)
                .UpdateAsync(Clone(employee), new[] { NewDraft("جدید", "نباید بنشیند") }));
        Assert.Contains("document-link insert", error.ToString(), StringComparison.OrdinalIgnoreCase);

        await using var fresh = CreateReadDb();
        var stored = await fresh.Db.Employees.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("آوا", stored.FirstName);
        Assert.Equal(1, await fresh.Db.Documents.CountAsync(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted));
        Assert.Equal(1, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employee.EmployeeId));
        var interview = await fresh.Db.InterviewRecords.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("اصلی", interview.Interviewer);
        var restored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal(livePath, restored.FileAddress);
        Assert.True(File.Exists(_storage.FullPath(restored.FileAddress)));
    }

    [Fact]
    public async Task Update_AssessmentFailure_RestoresOriginalEmployeeAssessmentAndInterviewRows()
    {
        var employee = NewEmployee("update-assess-fail");
        employee.SelfAssessment = NewSelfAssessment();
        await new EmployeeInterviewAtomicService(CreateFactory(), _storage)
            .CreateAsync(Clone(employee), new[] { NewDraft("اصلی", "ارزیابی اصلی") });

        employee.FirstName = "نباید";
        employee.SelfAssessment = NewSelfAssessment(score: 90);
        var interceptor = new FailOnTableInsertInterceptor("AssessmentAttempt", "forced assessment insert failure");

        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(interceptor), _storage)
                .UpdateAsync(Clone(employee), new[] { NewDraft("جدید", "نباید بنشیند") }));
        Assert.Contains("assessment insert", error.ToString(), StringComparison.OrdinalIgnoreCase);

        await using var fresh = CreateReadDb();
        var stored = await fresh.Db.Employees.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("آوا", stored.FirstName);
        var self = await fresh.Db.EmployeeSelfAssessments.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal((byte)40, self.Discipline);
        Assert.Equal(1, await fresh.Db.AssessmentAttempts.CountAsync(item => item.EmployeeId == employee.EmployeeId));
        var interview = await fresh.Db.InterviewRecords.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("اصلی", interview.Interviewer);
    }

    [Fact]
    public async Task Create_InterviewFailureAfterEmployeeInsert_RollsBackEmployeeAndInterviewRows()
    {
        var employee = NewEmployee("create-int-fail");
        var invalid = NewDraft(" ", "مصاحبه نامعتبر");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(), _storage)
                .CreateAsync(employee, new[] { invalid }));
        Assert.Contains("مصاحبه‌کننده", error.Message);

        await AssertNoEmployeeOrInterviewAsync(employee.EmployeeId);
    }

    [Fact]
    public async Task Update_InterviewFailureAfterEmployeeMutation_RollsBackEmployeeAndInterviewRows()
    {
        var employee = NewEmployee("update-int-fail");
        await new EmployeeInterviewAtomicService(CreateFactory(), _storage)
            .CreateAsync(Clone(employee), new[] { NewDraft("اصلی", "باید بماند") });

        employee.FirstName = "نباید";
        var invalid = NewDraft("", "شکست");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(), _storage)
                .UpdateAsync(Clone(employee), new[] { invalid }));

        await using var fresh = CreateReadDb();
        var stored = await fresh.Db.Employees.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("آوا", stored.FirstName);
        var interviews = await fresh.Db.InterviewRecords.AsNoTracking()
            .Where(item => item.EmployeeId == employee.EmployeeId)
            .ToListAsync();
        var row = Assert.Single(interviews);
        Assert.Equal("اصلی", row.Interviewer);
        Assert.Equal("باید بماند", row.Notes);
    }

    [Fact]
    public async Task Update_FailureAfterInterviewDeleteBeforeInsert_RestoresOriginalEmployeeAndInterviews()
    {
        var employee = NewEmployee("mid-replace");
        await new EmployeeInterviewAtomicService(CreateFactory(), _storage)
            .CreateAsync(Clone(employee), new[] { NewDraft("قدیمی", "ردیف اصلی") });

        employee.FirstName = "نیمه";
        var interceptor = new FailOnInterviewInsertInterceptor();
        var factory = CreateFactory(interceptor);

        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(factory, _storage)
                .UpdateAsync(Clone(employee), new[] { NewDraft("جدید", "نباید بنشیند") }));
        Assert.Contains("interview insert", error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(interceptor.SawInsert);
        Assert.Contains(interceptor.CommandTexts, sql =>
            sql.Contains("InterviewRecord", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("DELETE", StringComparison.OrdinalIgnoreCase));

        await using var fresh = CreateReadDb();
        var stored = await fresh.Db.Employees.AsNoTracking().SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("آوا", stored.FirstName);
        var interviews = await fresh.Db.InterviewRecords.AsNoTracking()
            .Where(item => item.EmployeeId == employee.EmployeeId)
            .ToListAsync();
        var row = Assert.Single(interviews);
        Assert.Equal("قدیمی", row.Interviewer);
        Assert.Equal("ردیف اصلی", row.Notes);
    }

    [Fact]
    public async Task InnerEmployeeAndInterviewServices_JoinAmbientTransaction_WithoutCommittingOrDisposingCallerContext()
    {
        var employee = NewEmployee("join-ambient");
        await using var db = CreateTrackingContext();
        await using var tx = await db.Database.BeginTransactionAsync();

        var employees = new EmployeeService(db);
        await employees.CreateAsync(Clone(employee));
        employees.Dispose();

        Assert.NotNull(db.Database.CurrentTransaction);
        Assert.Equal(0, db.DisposeCalls);

        var interviews = new InterviewService(db, _storage);
        await interviews.ReplaceAsync(employee.EmployeeId, new[] { NewDraft("پیوسته", "همان تراکنش") });
        interviews.Dispose();

        Assert.NotNull(db.Database.CurrentTransaction);
        Assert.Equal(0, db.DisposeCalls);

        Assert.NotNull(FileConsistencyScope.PeekCallerOwned(db));
        await tx.CommitAsync();
        FileConsistencyScope.CompleteCallerOwned(db, committed: true);

        await using var fresh = CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(1, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(0, db.DisposeCalls);
    }

    [Fact]
    public async Task InnerServices_JoinAmbientTransaction_AndOuterRollbackUndoesUncommittedWrites()
    {
        var employee = NewEmployee("join-rollback");
        await using var db = CreateTrackingContext();
        await using var tx = await db.Database.BeginTransactionAsync();

        await new EmployeeService(db).CreateAsync(Clone(employee));
        await new InterviewService(db, _storage).ReplaceAsync(
            employee.EmployeeId,
            new[] { NewDraft("پیوسته", "باید برگردد") });

        Assert.NotNull(db.Database.CurrentTransaction);
        Assert.Equal(0, db.DisposeCalls);

        Assert.NotNull(FileConsistencyScope.PeekCallerOwned(db));
        await tx.RollbackAsync();
        FileConsistencyScope.CompleteCallerOwned(db, committed: false);
        await AssertNoEmployeeOrInterviewAsync(employee.EmployeeId);
        Assert.Equal(0, db.DisposeCalls);
    }

    [Fact]
    public async Task AtomicService_JoinsAmbientTransaction_AndLeavesCommitToTheCaller()
    {
        var employee = NewEmployee("atomic-join");
        await using var db = CreateTrackingContext();
        await using var tx = await db.Database.BeginTransactionAsync();

        var writes = new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _storage);
        await writes.CreateAsync(Clone(employee), new[] { NewDraft("بیرونی", "commit با فراخوان") });
        writes.Dispose();

        Assert.NotNull(db.Database.CurrentTransaction);
        Assert.Equal(0, db.DisposeCalls);

        Assert.NotNull(FileConsistencyScope.PeekCallerOwned(db));
        await tx.RollbackAsync();
        FileConsistencyScope.CompleteCallerOwned(db, committed: false);
        await AssertNoEmployeeOrInterviewAsync(employee.EmployeeId);
        Assert.Equal(0, db.DisposeCalls);
    }

    [Fact]
    public async Task StandaloneAtomicCreate_OwnsTransactionAndDisposesFactoryContext_OnSuccess()
    {
        var factory = new SqliteTrackingFactory(_connection);
        var employee = NewEmployee("standalone-ok");

        var writes = new EmployeeInterviewAtomicService(factory, _storage);
        await writes.CreateAsync(employee, new[] { NewDraft("مستقل", "commit داخلی") });
        writes.Dispose();

        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeCalls);
        Assert.True(factory.Created[0].IsDisposed);

        await using var fresh = CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(1, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task StandaloneAtomicCreate_DisposesFactoryContextAndLeavesZeroRows_OnFailure()
    {
        var factory = new SqliteTrackingFactory(_connection);
        var employee = NewEmployee("standalone-fail");

        var writes = new EmployeeInterviewAtomicService(factory, _storage);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writes.CreateAsync(employee, new[] { NewDraft(" ", "شکست") }));
        writes.Dispose();

        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeCalls);
        Assert.True(factory.Created[0].IsDisposed);
        await AssertNoEmployeeOrInterviewAsync(employee.EmployeeId);
    }

    [Fact]
    public async Task StandaloneEmployeeCreate_StillCommitsWithoutInterviewRows()
    {
        var employee = NewEmployee("employee-only");
        await using var db = CreateWriterContext();
        await new EmployeeService(db).CreateAsync(Clone(employee));

        await using var fresh = CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(0, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task InterviewAppend_UsesOneContext_AndRollsBackWhenReplaceFails()
    {
        var employee = NewEmployee("append-one-ctx");
        await using (var db = CreateWriterContext())
            await new EmployeeService(db).CreateAsync(Clone(employee));

        var factory = new SqliteTrackingFactory(_connection);
        var interviews = new InterviewService(factory, _storage);
        await interviews.AppendAsync(employee.EmployeeId, new[] { NewDraft("اول", "ثبت") });
        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeCalls);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            interviews.AppendAsync(employee.EmployeeId, new[] { NewDraft(" ", "خراب") }));
        Assert.Equal(2, factory.CreateCalls);
        Assert.Equal(1, factory.Created[1].DisposeCalls);

        await using var fresh = CreateReadDb();
        var rows = await fresh.Db.InterviewRecords.AsNoTracking()
            .Where(item => item.EmployeeId == employee.EmployeeId)
            .ToListAsync();
        var row = Assert.Single(rows);
        Assert.Equal("اول", row.Interviewer);
    }

    [Fact]
    public async Task FailedBorrowedWrite_DoesNotLeaveTrackedStateVisibleToAFreshContext()
    {
        var employee = NewEmployee("tracker-fresh");
        await using var db = CreateTrackingContext();
        var writes = new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _storage);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writes.CreateAsync(Clone(employee), new[] { NewDraft(" ", "مسموم") }));
        writes.Dispose();

        Assert.Equal(0, db.DisposeCalls);
        await AssertNoEmployeeOrInterviewAsync(employee.EmployeeId);

        await writes.CreateAsync(Clone(employee), new[] { NewDraft("پاک", "بعد از شکست") });

        await using var fresh = CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        var row = Assert.Single(await fresh.Db.InterviewRecords.Where(item => item.EmployeeId == employee.EmployeeId).ToListAsync());
        Assert.Equal("پاک", row.Interviewer);
    }

    private EmployeeInterviewAtomicService CreateAtomic()
        => new(CreateFactory(), _storage);

    private SqliteTrackingFactory CreateFactory(params IInterceptor[] interceptors)
        => new(_connection, interceptors);

    private SqlitePersonnelDbContext CreateWriterContext()
        => new(BuildOptions());

    private SqliteReadDb CreateReadDb()
        => new(_connectionString);

    private SqliteTrackingContext CreateTrackingContext()
        => new(BuildOptions());

    private DbContextOptions<PersonnelDbContext> BuildOptions(params IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(_connection);
        if (interceptors.Length > 0)
            builder.AddInterceptors(interceptors);
        return builder.Options;
    }

    private async Task AssertNoEmployeeOrInterviewAsync(Guid employeeId)
    {
        await using var fresh = CreateReadDb();
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(0, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(0, await fresh.Db.EmployeeSupplements.CountAsync(item => item.EmployeeId == employeeId));
    }

    private async Task AssertNoPartialEmployeeGraphAsync(Guid employeeId)
    {
        await AssertNoEmployeeOrInterviewAsync(employeeId);
        await using var fresh = CreateReadDb();
        Assert.Equal(0, await fresh.Db.PersonFiles.CountAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(0, await fresh.Db.Documents.CountAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(0, await fresh.Db.EmployeeSelfAssessments.CountAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(0, await fresh.Db.AssessmentAttempts.CountAsync(item => item.EmployeeId == employeeId));
    }

    private void AttachResume(Employee employee, string fileName = "resume.pdf", byte[]? bytes = null)
    {
        var staged = Stage(fileName, bytes ?? new byte[] { 9, 9, 9 });
        employee.PersonFiles.Add(new PersonFile
        {
            PersonFileId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            FileTypeId = 1,
            FileAddress = staged
        });
    }

    private string Stage(string name, byte[] bytes)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hr-atom-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, name);
        File.WriteAllBytes(source, bytes);
        return _storage.Stage(source, FileKind.Document).RelativePath;
    }

    private static EmployeeSelfAssessment NewSelfAssessment(byte score = 40) => new()
    {
        EmployeeSelfAssessmentId = Guid.NewGuid(),
        Discipline = score,
        Speed = score,
        Effort = score,
        Negotiation = score,
        Patience = score,
        Creativity = score,
        Punctuality = score,
        Teamwork = score,
        Accuracy = score,
        Planning = score
    };

    private static async Task SeedLookupsAsync(PersonnelDbContext db)
    {
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        db.FileTypes.Add(new FileType { FileTypeId = 1, Title = "رزومه" });
        db.DocumentTypes.Add(new DocumentType { DocumentTypeId = 1, Title = "رزومه" });
        await db.SaveChangesAsync();
    }

    private static Employee NewEmployee(string tag)
    {
        var id = Guid.NewGuid();
        var national = DiLifetimeSupport.NextNationalCode();
        return new Employee
        {
            EmployeeId = id,
            FirstName = "آوا",
            LastName = "اتمی",
            FatherName = "رضا",
            NationalCode = national,
            BirthCertificateNumber = "12",
            BirthDate = new DateTime(1992, 3, 4),
            IssueDate = new DateTime(1992, 3, 5),
            Email = tag + "-" + id.ToString("N")[..8] + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1,
            Supplement = new EmployeeSupplement
            {
                EmployeeSupplementId = Guid.NewGuid(),
                PositionTitle = "کارشناس",
                PersonnelCode = "AT-" + id.ToString("N")[..8],
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2020, 1, 1),
                Salary = 0
            }
        };
    }

    private static Employee Clone(Employee source) => new()
    {
        EmployeeId = source.EmployeeId,
        FirstName = source.FirstName,
        LastName = source.LastName,
        FatherName = source.FatherName,
        NationalCode = source.NationalCode,
        BirthCertificateNumber = source.BirthCertificateNumber,
        BirthDate = source.BirthDate,
        IssueDate = source.IssueDate,
        Email = source.Email,
        InsuranceNumber = source.InsuranceNumber,
        GenderId = source.GenderId,
        MaritalStatusId = source.MaritalStatusId,
        Supplement = source.Supplement == null ? null : new EmployeeSupplement
        {
            EmployeeSupplementId = source.Supplement.EmployeeSupplementId,
            EmployeeId = source.EmployeeId,
            PositionTitle = source.Supplement.PositionTitle,
            PersonnelCode = source.Supplement.PersonnelCode,
            InsuranceTypeId = source.Supplement.InsuranceTypeId,
            CooperationTypeId = source.Supplement.CooperationTypeId,
            StartDate = source.Supplement.StartDate,
            Salary = source.Supplement.Salary
        },
        PersonFiles = source.PersonFiles.Select(file => new PersonFile
        {
            PersonFileId = file.PersonFileId,
            EmployeeId = source.EmployeeId,
            FileTypeId = file.FileTypeId,
            FileAddress = file.FileAddress,
            FileSize = file.FileSize
        }).ToList(),
        SelfAssessment = source.SelfAssessment == null ? null : new EmployeeSelfAssessment
        {
            EmployeeSelfAssessmentId = source.SelfAssessment.EmployeeSelfAssessmentId,
            EmployeeId = source.EmployeeId,
            Discipline = source.SelfAssessment.Discipline,
            Speed = source.SelfAssessment.Speed,
            Effort = source.SelfAssessment.Effort,
            Negotiation = source.SelfAssessment.Negotiation,
            Patience = source.SelfAssessment.Patience,
            Creativity = source.SelfAssessment.Creativity,
            Punctuality = source.SelfAssessment.Punctuality,
            Teamwork = source.SelfAssessment.Teamwork,
            Accuracy = source.SelfAssessment.Accuracy,
            Planning = source.SelfAssessment.Planning,
            Description = source.SelfAssessment.Description
        }
    };

    private static InterviewDraft NewDraft(string interviewer, string notes) => new()
    {
        HeldOn = new DateTime(2026, 11, 1),
        Interviewer = interviewer,
        Notes = notes
    };
}

internal sealed class SqliteReadDb : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    public SqliteReadDb(string connectionString)
    {
        _connection = new SqliteConnection(connectionString);
        _connection.Open();
        Db = new SqlitePersonnelDbContext(
            new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(_connection).Options);
    }

    public SqlitePersonnelDbContext Db { get; }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _connection.DisposeAsync();
    }
}

internal class SqlitePersonnelDbContext : PersonnelDbContext
{
    public SqlitePersonnelDbContext(DbContextOptions<PersonnelDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Employee>().Ignore(e => e.IssueNode);
        modelBuilder.Entity<Employee>().Ignore(e => e.BirthNode);
        modelBuilder.Entity<Employee>().Ignore(e => e.ResidenceNode);
        modelBuilder.Entity<Education>().Ignore(e => e.EducationLocationNode);
        modelBuilder.Entity<RelatedPerson>().Ignore(e => e.IssueCity);
        modelBuilder.Entity<RelatedPerson>().Ignore(e => e.BirthCity);
        modelBuilder.Entity<ForeignTravel>().Ignore(e => e.GeoOrigin);
        modelBuilder.Entity<ForeignTravel>().Ignore(e => e.GeoDestination);
        modelBuilder.Entity<ForeignRelative>().Ignore(e => e.GeoLocation);
        modelBuilder.Entity<Geo>().Ignore(e => e.Node);

        var geoLevel = modelBuilder.Model.FindEntityType(typeof(Geo))?.FindProperty(nameof(Geo.Level));
        geoLevel?.SetComputedColumnSql(null);
        SqliteJournalModel.Adapt(modelBuilder);
    }
}

internal sealed class SqliteTrackingContext : SqlitePersonnelDbContext
{
    public SqliteTrackingContext(DbContextOptions<PersonnelDbContext> options) : base(options)
    {
    }

    public int DisposeCalls { get; private set; }

    public override void Dispose()
    {
        DisposeCalls++;
        base.Dispose();
    }

    public override ValueTask DisposeAsync()
    {
        DisposeCalls++;
        return base.DisposeAsync();
    }

    public bool IsDisposed
    {
        get
        {
            try
            {
                _ = Database.GetDbConnection();
                return false;
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
        }
    }
}

internal sealed class SqliteTrackingFactory : IDbContextFactory<PersonnelDbContext>
{
    private readonly SqliteConnection _connection;
    private readonly IInterceptor[] _interceptors;
    private int _createCalls;

    public SqliteTrackingFactory(SqliteConnection connection, params IInterceptor[] interceptors)
    {
        _connection = connection;
        _interceptors = interceptors;
    }

    public int CreateCalls => _createCalls;
    public List<SqliteTrackingContext> Created { get; } = new();

    public PersonnelDbContext CreateDbContext()
    {
        Interlocked.Increment(ref _createCalls);
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(_connection);
        if (_interceptors.Length > 0)
            builder.AddInterceptors(_interceptors);
        var context = new SqliteTrackingContext(builder.Options);
        Created.Add(context);
        return context;
    }
}

internal sealed class FailOnTableInsertInterceptor : DbCommandInterceptor
{
    private readonly string _table;
    private readonly string _message;

    public FailOnTableInsertInterceptor(string table, string message)
    {
        _table = table;
        _message = message;
    }

    public bool SawInsert { get; private set; }
    public List<string> CommandTexts { get; } = new();

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    private void Inspect(DbCommand command)
    {
        var sql = command.CommandText;
        CommandTexts.Add(sql);
        if (!sql.Contains("INSERT", StringComparison.OrdinalIgnoreCase))
            return;

        var quoted = "\"" + _table + "\"";
        if (sql.Contains("INTO " + quoted, StringComparison.OrdinalIgnoreCase) ||
            sql.Contains("INTO " + _table, StringComparison.OrdinalIgnoreCase))
        {
            SawInsert = true;
            throw new InvalidOperationException(_message);
        }
    }
}

internal sealed class FailOnInterviewInsertInterceptor : DbCommandInterceptor
{
    public bool SawInsert { get; private set; }
    public List<string> CommandTexts { get; } = new();

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Inspect(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Inspect(command);
        return ValueTask.FromResult(result);
    }

    private void Inspect(DbCommand command)
    {
        var sql = command.CommandText;
        CommandTexts.Add(sql);
        if (sql.Contains("InterviewRecord", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("INSERT", StringComparison.OrdinalIgnoreCase))
        {
            SawInsert = true;
            throw new InvalidOperationException("forced interview insert failure");
        }
    }
}
