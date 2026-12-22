using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Real temporary-filesystem proofs that employee documents/photos and interview
/// transcript/audio files stay consistent with SQL commit and rollback.
/// SQL Server / LocalDB are not used.
/// </summary>
[Collection("AuthSession")]
public class FilesystemConsistencyTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private string _connectionString = null!;
    private string _storageRoot = null!;
    private FileStorageService _storage = null!;
    private readonly List<string> _scratch = new();

    public async Task InitializeAsync()
    {
        _connectionString = "Data Source=file:hrfs" + Guid.NewGuid().ToString("N") + "?mode=memory&cache=shared";
        _connection = new SqliteConnection(_connectionString);
        await _connection.OpenAsync();
        _storageRoot = Path.Combine(Path.GetTempPath(), "hr-fs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_storageRoot);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, _storageRoot);
        _storage = new FileStorageService(_storageRoot);
        FileStorageService.TestBeforeDelete = null;

        await using var db = CreateWriterContext();
        await db.Database.EnsureCreatedAsync();
        await SeedLookupsAsync(db);
        DiLifetimeSupport.SignInHr();
    }

    public async Task DisposeAsync()
    {
        FileStorageService.TestBeforeDelete = null;
        FileConsistencyScope.ClearAbandonedPendingStates();
        AuthSession.SignOut();
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
        await _connection.DisposeAsync();
        TryDeleteDirectory(_storageRoot);
        foreach (var folder in _scratch)
            TryDeleteDirectory(folder);
    }

    [Fact]
    public async Task Update_InterviewFailureAfterDocumentRetire_KeepsOriginalEmployeeFileReadable()
    {
        var originalBytes = new byte[] { 1, 2, 3, 4, 5 };
        var employee = NewEmployee("retire-keep");
        var staged = AttachFile(employee, "resume.pdf", originalBytes, fileTypeId: 1);
        await CreateAtomic().CreateAsync(Clone(employee), new[] { NewDraft("اصلی", "با سند") });

        await using (var read = CreateReadDb())
        {
            var storedPath = (await read.Db.PersonFiles.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FileAddress;
            AssertReadable(storedPath, originalBytes);
            Assert.False(File.Exists(_storage.FullPath(staged)));
        }

        var originalPath = await CurrentPersonFilePathAsync(employee.EmployeeId);
        employee.PersonFiles.Clear();
        var interceptor = new FailOnInterviewInsertInterceptor();

        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(interceptor), _storage)
                .UpdateAsync(Clone(employee), new[] { NewDraft("جدید", "نباید بنشیند") }));
        Assert.Contains("interview insert", error.ToString(), StringComparison.OrdinalIgnoreCase);

        AssertReadable(originalPath, originalBytes);
        await using var fresh = CreateReadDb();
        var restored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal(originalPath, restored.FileAddress);
        AssertReadable(restored.FileAddress, originalBytes);
        Assert.Equal("آوا", (await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FirstName);
    }

    [Fact]
    public async Task Update_InterviewFailureAfterPhotoRetire_KeepsOriginalPhotoReadable()
    {
        var photoBytes = new byte[] { 11, 22, 33, 44 };
        var employee = NewEmployee("photo-keep");
        AttachFile(employee, "face.png", photoBytes, fileTypeId: 2);
        await CreateAtomic().CreateAsync(Clone(employee));

        var originalPath = await CurrentPersonFilePathAsync(employee.EmployeeId);
        AssertReadable(originalPath, photoBytes);

        employee.PersonFiles.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateAtomic().UpdateAsync(Clone(employee), new[] { NewDraft(" ", "شکست") }));

        AssertReadable(originalPath, photoBytes);
        await using var fresh = CreateReadDb();
        var restored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal(originalPath, restored.FileAddress);
        AssertReadable(restored.FileAddress, photoBytes);
    }

    [Fact]
    public async Task Create_InterviewFailure_CompensatesPromotedCopies_AndKeepsStagingForRetry()
    {
        var resumeBytes = new byte[] { 9, 8, 7 };
        var photoBytes = new byte[] { 6, 5, 4 };
        var transcriptBytes = "متن مصاحبه"u8.ToArray();
        var audioBytes = new byte[] { 1, 2, 3, 4 };
        var employee = NewEmployee("create-compensate");
        var resume = AttachFile(employee, "resume.pdf", resumeBytes, fileTypeId: 1);
        var photo = AttachFile(employee, "face.png", photoBytes, fileTypeId: 2);
        var transcript = Stage("talk.txt", transcriptBytes, FileKind.Document);
        var audio = Stage("talk.wav", audioBytes, FileKind.Audio);
        var interceptor = new FailOnInterviewInsertInterceptor();
        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(interceptor), _storage)
                .CreateAsync(Clone(employee), new[] { NewDraft("سارا", "شکست", transcript, audio) }));
        Assert.Contains("interview insert", error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(interceptor.SawInsert);

        AssertReadable(resume, resumeBytes);
        AssertReadable(photo, photoBytes);
        AssertReadable(transcript, transcriptBytes);
        AssertReadable(audio, audioBytes);
        Assert.Empty(PromotedEmployeeFiles(employee.EmployeeId));
        await AssertNoEmployeeGraphAsync(employee.EmployeeId);

        var retry = Clone(employee);
        retry.PersonFiles.Clear();
        retry.PersonFiles.Add(PersonFileOf(employee.EmployeeId, 1, resume));
        retry.PersonFiles.Add(PersonFileOf(employee.EmployeeId, 2, photo));
        await CreateAtomic().CreateAsync(retry, new[] { NewDraft("سارا", "تلاش دوباره", transcript, audio) });

        await using var fresh = CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(2, await fresh.Db.PersonFiles.CountAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.Equal(2, await fresh.Db.Documents.CountAsync(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted));
        var interview = await fresh.Db.InterviewRecords.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        AssertReadable(interview.TranscriptPath!, transcriptBytes);
        AssertReadable(interview.AudioPath!, audioBytes);
        foreach (var file in await fresh.Db.PersonFiles.AsNoTracking()
                     .Where(item => item.EmployeeId == employee.EmployeeId).ToListAsync())
        {
            Assert.True(File.Exists(_storage.FullPath(file.FileAddress)));
        }
    }

    [Fact]
    public async Task Update_InterviewFailureAfterPromote_KeepsOriginalAndStaging_ThenRetrySucceeds()
    {
        var originalBytes = new byte[] { 3, 3, 3 };
        var replacementBytes = new byte[] { 4, 4, 4, 4 };
        var transcriptBytes = "رونوشت"u8.ToArray();
        var audioBytes = new byte[] { 8, 8 };
        var employee = NewEmployee("update-retry");
        AttachFile(employee, "resume.pdf", originalBytes, fileTypeId: 1);
        await CreateAtomic().CreateAsync(Clone(employee), new[] { NewDraft("اصلی", "اول") });
        var originalPath = await CurrentPersonFilePathAsync(employee.EmployeeId);

        var replacement = Stage("resume2.pdf", replacementBytes, FileKind.Document);
        var transcript = Stage("talk.txt", transcriptBytes, FileKind.Document);
        var audio = Stage("talk.wav", audioBytes, FileKind.Audio);
        employee.FirstName = "نباید";
        employee.PersonFiles.Clear();
        employee.PersonFiles.Add(PersonFileOf(employee.EmployeeId, 1, replacement));

        var interceptor = new FailOnInterviewInsertInterceptor();
        await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(interceptor), _storage)
                .UpdateAsync(Clone(employee), new[] { NewDraft("جدید", "شکست", transcript, audio) }));

        AssertReadable(originalPath, originalBytes);
        AssertReadable(replacement, replacementBytes);
        AssertReadable(transcript, transcriptBytes);
        AssertReadable(audio, audioBytes);
        await using (var rolled = CreateReadDb())
        {
            var stored = await rolled.Db.Employees.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            Assert.Equal("آوا", stored.FirstName);
            var file = await rolled.Db.PersonFiles.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            Assert.Equal(originalPath, file.FileAddress);
            Assert.Equal(1, await rolled.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employee.EmployeeId));
        }

        var retry = Clone(employee);
        retry.FirstName = "ویرایش";
        retry.PersonFiles.Clear();
        retry.PersonFiles.Add(PersonFileOf(employee.EmployeeId, 1, replacement));
        await CreateAtomic().UpdateAsync(retry, new[] { NewDraft("دوم", "موفق", transcript, audio) });

        await using var fresh = CreateReadDb();
        var updated = await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("ویرایش", updated.FirstName);
        var live = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        AssertReadable(live.FileAddress, replacementBytes);
        Assert.False(File.Exists(_storage.FullPath(originalPath)));
        var interviews = await fresh.Db.InterviewRecords.AsNoTracking()
            .Where(item => item.EmployeeId == employee.EmployeeId)
            .ToListAsync();
        Assert.Equal(2, interviews.Count);
        var added = Assert.Single(interviews, item => item.Interviewer == "دوم");
        AssertReadable(added.TranscriptPath!, transcriptBytes);
        AssertReadable(added.AudioPath!, audioBytes);
        Assert.Equal(1, await fresh.Db.Documents.CountAsync(item =>
            item.EmployeeId == employee.EmployeeId && !item.IsDeleted));
    }

    [Fact]
    public async Task SuccessfulReplace_DeletesOldFileOnlyAfterCommit()
    {
        var originalBytes = new byte[] { 1, 1, 1 };
        var replacementBytes = new byte[] { 2, 2, 2 };
        var employee = NewEmployee("post-commit-delete");
        AttachFile(employee, "resume.pdf", originalBytes, fileTypeId: 1);
        await CreateAtomic().CreateAsync(Clone(employee));
        var originalPath = await CurrentPersonFilePathAsync(employee.EmployeeId);
        AssertReadable(originalPath, originalBytes);

        var replacement = Stage("resume2.pdf", replacementBytes, FileKind.Document);
        employee.PersonFiles.Clear();
        employee.PersonFiles.Add(PersonFileOf(employee.EmployeeId, 1, replacement));
        await CreateAtomic().UpdateAsync(Clone(employee));

        await using var fresh = CreateReadDb();
        var live = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        AssertReadable(live.FileAddress, replacementBytes);
        Assert.False(File.Exists(_storage.FullPath(originalPath)));
        Assert.False(File.Exists(_storage.FullPath(replacement)));
    }

    [Fact]
    public async Task DuplicateCleanup_RunsOnlyAfterCommit_AndKeepsTheLiveFile()
    {
        var bytes = new byte[] { 5, 5, 5, 5 };
        var employee = NewEmployee("dup-cleanup");
        AttachFile(employee, "resume.pdf", bytes, fileTypeId: 1);
        await CreateAtomic().CreateAsync(Clone(employee));
        var livePath = await CurrentPersonFilePathAsync(employee.EmployeeId);

        var duplicate = Stage("resume-copy.pdf", bytes, FileKind.Document);
        employee.PersonFiles.Clear();
        employee.PersonFiles.Add(PersonFileOf(employee.EmployeeId, 1, duplicate));
        var interceptor = new FailOnInterviewInsertInterceptor();
        await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeInterviewAtomicService(CreateFactory(interceptor), _storage)
                .UpdateAsync(Clone(employee), new[] { NewDraft("جدید", "شکست") }));

        AssertReadable(livePath, bytes);
        AssertReadable(duplicate, bytes);

        await CreateAtomic().UpdateAsync(Clone(employee));
        AssertReadable(livePath, bytes);
        Assert.False(File.Exists(_storage.FullPath(duplicate)));
        await using var fresh = CreateReadDb();
        var stored = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal(livePath, stored.FileAddress);
    }

    [Fact]
    public async Task PostCommitCleanupFailure_DoesNotLoseCommittedFilesOrRows()
    {
        var originalBytes = new byte[] { 7, 7 };
        var replacementBytes = new byte[] { 8, 8, 8 };
        var employee = NewEmployee("cleanup-fail");
        AttachFile(employee, "resume.pdf", originalBytes, fileTypeId: 1);
        await CreateAtomic().CreateAsync(Clone(employee));
        var originalPath = await CurrentPersonFilePathAsync(employee.EmployeeId);

        FileStorageService.TestBeforeDelete = path =>
        {
            if (string.Equals(path.Replace('\\', '/'), originalPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
                throw new IOException("forced post-commit cleanup failure");
        };

        var replacement = Stage("resume2.pdf", replacementBytes, FileKind.Document);
        employee.PersonFiles.Clear();
        employee.PersonFiles.Add(PersonFileOf(employee.EmployeeId, 1, replacement));
        await CreateAtomic().UpdateAsync(Clone(employee));

        await using var fresh = CreateReadDb();
        Assert.True(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        var live = await fresh.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        AssertReadable(live.FileAddress, replacementBytes);
        Assert.Equal(1, await fresh.Db.Documents.CountAsync(item =>
            item.EmployeeId == employee.EmployeeId && !item.IsDeleted));
    }

    [Fact]
    public async Task StandaloneInterviewReplaceFailure_KeepsExistingTranscriptAndAudio_AndStagingForRetry()
    {
        var employee = NewEmployee("interview-files");
        await using (var db = CreateWriterContext())
            await new EmployeeService(db, storage: _storage).CreateAsync(Clone(employee));

        var firstTranscript = Stage("first.txt", "اول"u8.ToArray(), FileKind.Document);
        var firstAudio = Stage("first.wav", new byte[] { 1, 1, 1 }, FileKind.Audio);
        await using (var db = CreateWriterContext())
        {
            await new InterviewService(db, _storage).ReplaceAsync(employee.EmployeeId, new[]
            {
                NewDraft("اول", "ثبت", firstTranscript, firstAudio)
            });
        }

        string storedTranscript;
        string storedAudio;
        await using (var read = CreateReadDb())
        {
            var row = await read.Db.InterviewRecords.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            storedTranscript = row.TranscriptPath!;
            storedAudio = row.AudioPath!;
            AssertReadable(storedTranscript, "اول"u8.ToArray());
            AssertReadable(storedAudio, new byte[] { 1, 1, 1 });
        }

        var nextTranscript = Stage("second.txt", "دوم"u8.ToArray(), FileKind.Document);
        var nextAudio = Stage("second.wav", new byte[] { 2, 2 }, FileKind.Audio);
        var interceptor = new FailOnInterviewInsertInterceptor();
        await using (var db = new SqlitePersonnelDbContext(BuildOptions(interceptor)))
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                new InterviewService(db, _storage).ReplaceAsync(employee.EmployeeId, new[]
                {
                    NewDraft("دوم", "شکست", nextTranscript, nextAudio)
                }));
        }

        AssertReadable(storedTranscript, "اول"u8.ToArray());
        AssertReadable(storedAudio, new byte[] { 1, 1, 1 });
        AssertReadable(nextTranscript, "دوم"u8.ToArray());
        AssertReadable(nextAudio, new byte[] { 2, 2 });

        await using (var db = CreateWriterContext())
        {
            await new InterviewService(db, _storage).ReplaceAsync(employee.EmployeeId, new[]
            {
                NewDraft("دوم", "موفق", nextTranscript, nextAudio)
            });
        }

        await using var fresh = CreateReadDb();
        var replaced = await fresh.Db.InterviewRecords.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        Assert.Equal("دوم", replaced.Interviewer);
        AssertReadable(replaced.TranscriptPath!, "دوم"u8.ToArray());
        AssertReadable(replaced.AudioPath!, new byte[] { 2, 2 });
    }

    [Fact]
    public async Task AppendAsync_PreservesExistingTranscriptAndAudio_WhenANewDraftIsAdded()
    {
        var employee = NewEmployee("append-keep-files");
        await using (var db = CreateWriterContext())
            await new EmployeeService(db, storage: _storage).CreateAsync(Clone(employee));

        var transcriptBytes = "پیوست"u8.ToArray();
        var audioBytes = new byte[] { 9, 9, 9 };
        var transcript = Stage("keep.txt", transcriptBytes, FileKind.Document);
        var audio = Stage("keep.wav", audioBytes, FileKind.Audio);
        await using (var db = CreateWriterContext())
        {
            await new InterviewService(db, _storage).ReplaceAsync(employee.EmployeeId, new[]
            {
                NewDraft("اول", "با فایل", transcript, audio)
            });
        }

        string storedTranscript;
        string storedAudio;
        await using (var read = CreateReadDb())
        {
            var row = await read.Db.InterviewRecords.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            storedTranscript = row.TranscriptPath!;
            storedAudio = row.AudioPath!;
        }

        await using (var db = CreateWriterContext())
        {
            await new InterviewService(db, _storage).AppendAsync(employee.EmployeeId, new[]
            {
                NewDraft("دوم", "بدون فایل")
            });
        }

        AssertReadable(storedTranscript, transcriptBytes);
        AssertReadable(storedAudio, audioBytes);
        await using var fresh = CreateReadDb();
        var rows = await fresh.Db.InterviewRecords.AsNoTracking()
            .Where(item => item.EmployeeId == employee.EmployeeId)
            .ToListAsync();
        Assert.Equal(2, rows.Count);
        var original = Assert.Single(rows, item => item.Interviewer == "اول");
        Assert.Equal(storedTranscript, original.TranscriptPath);
        Assert.Equal(storedAudio, original.AudioPath);
        AssertReadable(original.TranscriptPath!, transcriptBytes);
        AssertReadable(original.AudioPath!, audioBytes);
    }

    [Fact]
    public async Task AppendAsync_MissingHistoricalInterviewFile_KeepsStoredPath_AndDoesNotBlockUnrelatedEdit()
    {
        var employee = NewEmployee("append-missing-historical");
        await using (var db = CreateWriterContext())
            await new EmployeeService(db, storage: _storage).CreateAsync(Clone(employee));

        var transcript = Stage("gone.txt", "تاریخی"u8.ToArray(), FileKind.Document);
        await using (var db = CreateWriterContext())
        {
            await new InterviewService(db, _storage).ReplaceAsync(employee.EmployeeId, new[]
            {
                NewDraft("اول", "فایل بعداً گم می‌شود", transcript)
            });
        }

        string storedTranscript;
        await using (var read = CreateReadDb())
        {
            storedTranscript = (await read.Db.InterviewRecords.AsNoTracking()
                .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).TranscriptPath!;
        }

        File.Delete(_storage.FullPath(storedTranscript));
        Assert.False(File.Exists(_storage.FullPath(storedTranscript)));

        employee.FirstName = "ویرایش";
        await CreateAtomic().UpdateAsync(Clone(employee), new[] { NewDraft("دوم", "ویرایش نامرتبط") });

        await using var fresh = CreateReadDb();
        Assert.Equal("ویرایش", (await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FirstName);
        var original = await fresh.Db.InterviewRecords.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId && item.Interviewer == "اول");
        Assert.Equal(storedTranscript, original.TranscriptPath);
        Assert.Equal(2, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task AppendAsync_MissingStagingFile_FailsClosed()
    {
        var employee = NewEmployee("append-missing-staging");
        await using (var db = CreateWriterContext())
            await new EmployeeService(db, storage: _storage).CreateAsync(Clone(employee));

        var missing = Stage("missing.txt", "مرحله"u8.ToArray(), FileKind.Document);
        File.Delete(_storage.FullPath(missing));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateAtomic().UpdateAsync(Clone(employee), new[] { NewDraft("دوم", "مرحله گم", missing) }));
        Assert.Contains("مرحله", error.Message, StringComparison.Ordinal);
        await using var fresh = CreateReadDb();
        Assert.Equal(0, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employee.EmployeeId));
    }

    [Fact]
    public async Task BorrowedFailure_RestoresUnrelatedPendingChanges_AndClearsFailedMutations()
    {
        var employee = NewEmployee("borrowed-isolate");
        var pending = NewEmployee("caller-pending");
        await using var db = CreateTrackingContext();
        db.Employees.Add(pending);
        Assert.Equal(EntityState.Added, db.Entry(pending).State);

        var writes = new EmployeeInterviewAtomicService(db, ownsContext: false, storage: _storage);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writes.CreateAsync(Clone(employee), new[] { NewDraft(" ", "مسموم") }));
        writes.Dispose();

        Assert.Equal(0, db.DisposeCalls);
        Assert.Equal(EntityState.Added, db.Entry(pending).State);
        Assert.DoesNotContain(db.ChangeTracker.Entries<Employee>(), entry =>
            entry.Entity.EmployeeId == employee.EmployeeId);
        Assert.DoesNotContain(db.ChangeTracker.Entries<EmployeeSupplement>(), entry =>
            entry.Entity.EmployeeId == employee.EmployeeId);
        await AssertNoEmployeeGraphAsync(employee.EmployeeId);
        await using (var fresh = CreateReadDb())
            Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == pending.EmployeeId));

        await writes.CreateAsync(Clone(employee), new[] { NewDraft("پاک", "بعد از شکست") });
        Assert.Equal(EntityState.Added, db.Entry(pending).State);

        await using var committed = CreateReadDb();
        Assert.True(await committed.Db.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        Assert.False(await committed.Db.Employees.AnyAsync(item => item.EmployeeId == pending.EmployeeId));
    }

    private EmployeeInterviewAtomicService CreateAtomic()
        => new(CreateFactory(), _storage);

    private SqliteTrackingFactory CreateFactory(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
        => new(_connection, interceptors);

    private SqlitePersonnelDbContext CreateWriterContext()
        => new(BuildOptions());

    private SqliteReadDb CreateReadDb()
        => new(_connectionString);

    private SqliteTrackingContext CreateTrackingContext()
        => new(BuildOptions());

    private DbContextOptions<PersonnelDbContext> BuildOptions(
        params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<PersonnelDbContext>().UseSqlite(_connection);
        if (interceptors.Length > 0)
            builder.AddInterceptors(interceptors);
        return builder.Options;
    }

    private async Task<string> CurrentPersonFilePathAsync(Guid employeeId)
    {
        await using var read = CreateReadDb();
        return (await read.Db.PersonFiles.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employeeId)).FileAddress;
    }

    private async Task AssertNoEmployeeGraphAsync(Guid employeeId)
    {
        await using var fresh = CreateReadDb();
        Assert.False(await fresh.Db.Employees.AnyAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(0, await fresh.Db.PersonFiles.CountAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(0, await fresh.Db.Documents.CountAsync(item => item.EmployeeId == employeeId));
        Assert.Equal(0, await fresh.Db.InterviewRecords.CountAsync(item => item.EmployeeId == employeeId));
    }

    private void AssertReadable(string relativePath, byte[] expected)
    {
        var full = _storage.FullPath(relativePath);
        Assert.True(File.Exists(full), "Expected file to exist: " + relativePath);
        Assert.Equal(expected, File.ReadAllBytes(full));
    }

    private string[] PromotedEmployeeFiles(Guid employeeId)
    {
        var folder = Path.Combine(_storageRoot, "employees", employeeId.ToString("N"));
        if (!Directory.Exists(folder))
            return Array.Empty<string>();
        return Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    private string AttachFile(Employee employee, string fileName, byte[] bytes, byte fileTypeId)
    {
        var kind = fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? FileKind.Image : FileKind.Document;
        var staged = Stage(fileName, bytes, kind);
        employee.PersonFiles.Add(PersonFileOf(employee.EmployeeId, fileTypeId, staged));
        return staged;
    }

    private static PersonFile PersonFileOf(Guid employeeId, byte fileTypeId, string address) => new()
    {
        PersonFileId = Guid.NewGuid(),
        EmployeeId = employeeId,
        FileTypeId = fileTypeId,
        FileAddress = address
    };

    private string Stage(string name, byte[] bytes, FileKind kind)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hr-fs-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        _scratch.Add(folder);
        var source = Path.Combine(folder, name);
        File.WriteAllBytes(source, bytes);
        return _storage.Stage(source, kind).RelativePath;
    }

    private static async Task SeedLookupsAsync(PersonnelDbContext db)
    {
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        db.FileTypes.Add(new FileType { FileTypeId = 1, Title = "رزومه" });
        db.FileTypes.Add(new FileType { FileTypeId = 2, Title = "عکس پرسنلی" });
        db.DocumentTypes.Add(new DocumentType { DocumentTypeId = 1, Title = "رزومه" });
        db.DocumentTypes.Add(new DocumentType { DocumentTypeId = 2, Title = "عکس پرسنلی" });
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
            LastName = "فایل",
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
                PersonnelCode = "FS-" + id.ToString("N")[..8],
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
        }).ToList()
    };

    private static InterviewDraft NewDraft(
        string interviewer,
        string notes,
        string? transcript = null,
        string? audio = null) => new()
    {
        HeldOn = new DateTime(2026, 11, 1),
        Interviewer = interviewer,
        Notes = notes,
        TranscriptPath = transcript,
        AudioPath = audio
    };

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
