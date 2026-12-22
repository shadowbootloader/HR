using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Offline SQLite reproductions of the Phase 4 SQL Server employee-update and
/// document-link failures. SQL Server / LocalDB are not used.
/// </summary>
[Collection("AuthSession")]
public class Phase4EmployeeUpdateDocLinkTests : IAsyncLifetime
{
    private readonly OfflineFilesystemFixture _fx = new();

    public async Task InitializeAsync()
    {
        await _fx.InitializeAsync();
        await using var db = _fx.CreateWriterContext();
        await AssessmentCatalogBootstrap.RunAsync(db);
    }

    public Task DisposeAsync() => _fx.DisposeAsync();

    [Fact]
    public async Task Update_ReplacingResume_StoresOriginalFileNameWithoutStagingPrefix()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("orig-name");
        var first = _fx.Stage("resume.pdf", new byte[] { 1, 2, 3, 4 }, FileKind.Document);
        employee.PersonFiles.Add(new PersonFile { FileTypeId = 1, FileAddress = first });
        employee.SelfAssessment = Scores(15);

        await using (var create = _fx.CreateWriterContext())
            await new EmployeeService(create, storage: _fx.Storage).CreateAsync(CloneWithChildren(employee));

        await using var load = _fx.CreateWriterContext();
        var incoming = await new EmployeeService(load, storage: _fx.Storage).GetByIdAsync(employee.EmployeeId);
        Assert.NotNull(incoming);
        incoming!.LastName = "ویرایش";
        incoming.SelfAssessment = Scores(40);
        var replacement = _fx.Stage("resume-2.pdf", new byte[] { 9, 8, 7 }, FileKind.Document);
        incoming.PersonFiles.Clear();
        incoming.PersonFiles.Add(new PersonFile { FileTypeId = 1, FileAddress = replacement });

        await using (var update = _fx.CreateWriterContext())
            await new EmployeeService(update, storage: _fx.Storage).UpdateAsync(incoming);

        await using var check = _fx.CreateReadDb();
        var live = await check.Db.Documents
            .Where(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted)
            .ToListAsync();
        Assert.Single(live);
        Assert.Equal("resume-2.pdf", live[0].OriginalFileName);
        Assert.DoesNotContain("_staging/", live[0].OriginalFileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FailedUpdate_KeepsOriginalResumeFileName()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("orig-roll");
        var first = _fx.Stage("resume.pdf", new byte[] { 1, 2, 3, 4 }, FileKind.Document);
        employee.PersonFiles.Add(new PersonFile { FileTypeId = 1, FileAddress = first });
        employee.SelfAssessment = Scores(12);

        await using (var create = _fx.CreateWriterContext())
            await new EmployeeService(create, storage: _fx.Storage).CreateAsync(CloneWithChildren(employee));

        await using var load = _fx.CreateWriterContext();
        var incoming = await new EmployeeService(load, storage: _fx.Storage).GetByIdAsync(employee.EmployeeId);
        Assert.NotNull(incoming);
        incoming!.LastName = "نباید بماند";
        incoming.SelfAssessment = Scores(44);
        var replacement = _fx.Stage("resume-fail.pdf", new byte[] { 3, 3, 3 }, FileKind.Document);
        incoming.PersonFiles.Clear();
        incoming.PersonFiles.Add(new PersonFile { FileTypeId = 1, FileAddress = replacement });

        var interceptor = new FailOnSqlSubstringInterceptor(
            "AssessmentAttempt",
            "شکست ارزیابی پس از ویرایش کارمند.");
        await using (var update = _fx.CreateWriterContext(interceptor))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EmployeeService(update, storage: _fx.Storage).UpdateAsync(incoming));
            Assert.Contains("شکست ارزیابی پس از ویرایش کارمند", error.Message);
        }

        await using var check = _fx.CreateReadDb();
        Assert.Equal("فایل", await check.Db.Employees.Where(item => item.EmployeeId == employee.EmployeeId)
            .Select(item => item.LastName).SingleAsync());
        var live = await check.Db.Documents
            .Where(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted)
            .ToListAsync();
        Assert.Single(live);
        Assert.Equal("resume.pdf", live[0].OriginalFileName);
    }

    [Fact]
    public async Task Update_WithExistingSelfAssessment_AndANewPhoto_Saves()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("photo-assess");
        employee.SelfAssessment = Scores(40);
        await using (var create = _fx.CreateWriterContext())
            await new EmployeeService(create, storage: _fx.Storage).CreateAsync(CloneWithChildren(employee));

        await using var load = _fx.CreateWriterContext();
        var loaded = await new EmployeeService(load, storage: _fx.Storage).GetByIdAsync(employee.EmployeeId);
        Assert.NotNull(loaded?.SelfAssessment);

        var incoming = OfflineFilesystemFixture.Clone(loaded!);
        incoming.SelfAssessment = Scores(80);
        incoming.SelfAssessment.EmployeeId = employee.EmployeeId;
        var photo = _fx.Stage("photo.png", new byte[] { 1, 2, 3, 4 }, FileKind.Image);
        incoming.PersonFiles.Add(new PersonFile { FileTypeId = 2, FileAddress = photo });

        await using (var update = _fx.CreateWriterContext())
        {
            var updated = await new EmployeeService(update).UpdateAsync(incoming);
            Assert.Equal(80, updated.SelfAssessment!.Discipline);
            Assert.Single(updated.PersonFiles);
        }

        await using var read = _fx.CreateReadDb();
        var reread = await new EmployeeService(read.Db, storage: _fx.Storage).GetByIdAsync(employee.EmployeeId);
        Assert.Single(reread!.PersonFiles);
        Assert.False(_fx.Storage.IsStagingPath(reread.PersonFiles.Single().FileAddress));
        Assert.True(File.Exists(_fx.Storage.FullPath(reread.PersonFiles.Single().FileAddress)));
        var document = await read.Db.Documents.SingleAsync(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted);
        Assert.Equal("photo.png", document.OriginalFileName);
    }

    [Fact]
    public async Task Update_KeepingPersistedPhoto_AndChangingSelfAssessment_Saves()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("keep-photo");
        employee.SelfAssessment = Scores(40);
        var photo = _fx.Stage("photo.png", new byte[] { 8, 8, 8 }, FileKind.Image);
        employee.PersonFiles.Add(new PersonFile { FileTypeId = 2, FileAddress = photo });
        await using (var create = _fx.CreateWriterContext())
            await new EmployeeService(create, storage: _fx.Storage).CreateAsync(CloneWithChildren(employee));

        await using var load = _fx.CreateWriterContext();
        var loaded = await new EmployeeService(load, storage: _fx.Storage).GetByIdAsync(employee.EmployeeId);
        Assert.NotNull(loaded);
        Assert.False(_fx.Storage.IsStagingPath(loaded!.PersonFiles.Single().FileAddress));
        loaded.SelfAssessment = Scores(70);
        loaded.SelfAssessment.EmployeeId = employee.EmployeeId;

        await using (var update = _fx.CreateWriterContext())
            await new EmployeeService(update).UpdateAsync(loaded);

        await using var read = _fx.CreateReadDb();
        var reread = await new EmployeeService(read.Db, storage: _fx.Storage).GetByIdAsync(employee.EmployeeId);
        Assert.Equal(70, reread!.SelfAssessment!.Discipline);
        Assert.Single(reread.PersonFiles);
        Assert.True(File.Exists(_fx.Storage.FullPath(reread.PersonFiles.Single().FileAddress)));
        Assert.Equal("photo.png", (await read.Db.Documents.SingleAsync(item =>
            item.EmployeeId == employee.EmployeeId && !item.IsDeleted)).OriginalFileName);
    }

    [Fact]
    public async Task Update_ReplacingOtherActivity_AndKeepingPersistedPhoto_Saves()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("other-activity");
        employee.OtherActivities.Add(new OtherActivity { Title = "تدریس", ExecutionPlace = "تهران" });
        employee.Courses.Add(new Course
        {
            Title = "ایمنی",
            InstitutionName = "مرکز",
            DurationHours = 8
        });
        var photo = _fx.Stage("photo.png", new byte[] { 5, 6, 7 }, FileKind.Image);
        employee.PersonFiles.Add(new PersonFile { FileTypeId = 2, FileAddress = photo });

        await using (var create = _fx.CreateWriterContext())
            await new EmployeeService(create, storage: _fx.Storage).CreateAsync(CloneWithChildren(employee));

        await using var load = _fx.CreateWriterContext();
        var loaded = await new EmployeeService(load, storage: _fx.Storage).GetByIdAsync(employee.EmployeeId);
        Assert.NotNull(loaded);
        loaded!.FirstName = "نرگس";
        foreach (var file in loaded.PersonFiles)
            file.PersonFileId = Guid.Empty;
        loaded.OtherActivities.Clear();
        loaded.OtherActivities.Add(new OtherActivity { Title = "پژوهش", ExecutionPlace = "اصفهان" });
        loaded.Courses.Clear();
        loaded.Courses.Add(new Course
        {
            Title = "کیفیت",
            InstitutionName = "مرکز",
            DurationHours = 12
        });

        await using (var update = _fx.CreateWriterContext())
            await new EmployeeService(update, storage: _fx.Storage).UpdateAsync(loaded);

        await using var read = _fx.CreateReadDb();
        var edited = await new EmployeeService(read.Db, storage: _fx.Storage).GetByIdAsync(employee.EmployeeId);
        Assert.Equal("نرگس", edited!.FirstName);
        Assert.Equal("پژوهش", Assert.Single(edited.OtherActivities).Title);
        Assert.Equal("کیفیت", Assert.Single(edited.Courses).Title);
        Assert.Single(edited.PersonFiles);
        Assert.True(File.Exists(_fx.Storage.FullPath(edited.PersonFiles.Single().FileAddress)));
    }

    [Fact]
    public async Task BorrowedTrackedUpdate_ReplacingOtherActivity_KeepsUnrelatedPendingChange()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("tracked-activity");
        employee.OtherActivities.Add(new OtherActivity { Title = "تدریس", ExecutionPlace = "تهران" });
        var other = OfflineFilesystemFixture.NewEmployee("unrelated-pending");

        await using (var seed = _fx.CreateWriterContext())
        {
            await new EmployeeService(seed, storage: _fx.Storage).CreateAsync(CloneWithChildren(employee));
            await new EmployeeService(seed, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(other));
        }

        await using var db = _fx.CreateTrackingContext();
        var tracked = await db.Employees
            .Include(item => item.Supplement)
            .Include(item => item.PersonFiles)
            .Include(item => item.OtherActivities)
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        var unrelated = await db.Employees.SingleAsync(item => item.EmployeeId == other.EmployeeId);
        unrelated.FirstName = "معلق";
        tracked.OtherActivities.Clear();
        tracked.OtherActivities.Add(new OtherActivity { Title = "پژوهش", ExecutionPlace = "اصفهان" });

        await new EmployeeService(db, ownsContext: false, storage: _fx.Storage).UpdateAsync(tracked);

        Assert.Equal(EntityState.Modified, db.Entry(unrelated).State);
        Assert.Equal("معلق", unrelated.FirstName);

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal("پژوهش", (await fresh.Db.OtherActivities.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).Title);
        Assert.Equal("آوا", (await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == other.EmployeeId)).FirstName);
    }

    [Fact]
    public async Task BorrowedTrackedUpdate_Failure_RestoresOtherActivityAndUnrelatedPending()
    {
        var employee = OfflineFilesystemFixture.NewEmployee("tracked-fail");
        employee.OtherActivities.Add(new OtherActivity { Title = "تدریس", ExecutionPlace = "تهران" });
        var other = OfflineFilesystemFixture.NewEmployee("unrelated-fail");

        await using (var seed = _fx.CreateWriterContext())
        {
            await new EmployeeService(seed, storage: _fx.Storage).CreateAsync(CloneWithChildren(employee));
            await new EmployeeService(seed, storage: _fx.Storage).CreateAsync(OfflineFilesystemFixture.Clone(other));
        }

        var interceptor = new FailOnSqlSubstringInterceptor("UPDATE", "forced employee update failure", alsoContains: "Employee");
        await using var db = _fx.CreateTrackingContext(interceptor);
        var tracked = await db.Employees
            .Include(item => item.Supplement)
            .Include(item => item.OtherActivities)
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        var unrelated = await db.Employees.SingleAsync(item => item.EmployeeId == other.EmployeeId);
        unrelated.FirstName = "معلق";
        tracked.FirstName = "نرگس";
        tracked.OtherActivities.Clear();
        tracked.OtherActivities.Add(new OtherActivity { Title = "پژوهش", ExecutionPlace = "اصفهان" });

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new EmployeeService(db, ownsContext: false, storage: _fx.Storage).UpdateAsync(tracked));

        Assert.True(interceptor.SawMatch);
        Assert.Equal(EntityState.Modified, db.Entry(unrelated).State);
        Assert.Equal("معلق", unrelated.FirstName);

        await using var fresh = _fx.CreateReadDb();
        Assert.Equal("تدریس", (await fresh.Db.OtherActivities.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).Title);
        Assert.Equal("آوا", (await fresh.Db.Employees.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId)).FirstName);
    }

    private static Employee CloneWithChildren(Employee source)
    {
        var clone = OfflineFilesystemFixture.Clone(source);
        clone.OtherActivities = source.OtherActivities.Select(item => new OtherActivity
        {
            OtherActivityId = item.OtherActivityId,
            EmployeeId = source.EmployeeId,
            Title = item.Title,
            ExecutionPlace = item.ExecutionPlace,
            Description = item.Description
        }).ToList();
        clone.Courses = source.Courses.Select(item => new Course
        {
            CourseId = item.CourseId,
            EmployeeId = source.EmployeeId,
            Title = item.Title,
            InstitutionName = item.InstitutionName,
            DurationHours = item.DurationHours,
            Description = item.Description
        }).ToList();
        clone.SelfAssessment = source.SelfAssessment == null ? null : new EmployeeSelfAssessment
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
        };
        return clone;
    }

    private static EmployeeSelfAssessment Scores(byte score) => new()
    {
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
}
