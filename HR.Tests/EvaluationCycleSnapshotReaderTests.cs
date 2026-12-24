using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Cycle snapshot reader. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationCycleSnapshotReaderTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private EvaluationCycleService _cycles = null!;
    private EvaluationCyclesWorkspaceService _workspace = null!;
    private JobProfileService _profiles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        await SeedLookupsAsync();
        _cycles = new EvaluationCycleService(_store.Factory());
        _workspace = new EvaluationCyclesWorkspaceService(_store.Factory());
        _profiles = new JobProfileService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task NoSnapshotRow_IsCycleHasNoSnapshot()
    {
        var employee = await SeedEmployeeAsync("بدون‌تصویر");
        var created = await _cycles.CreateCycleAsync(Sample("READ-NONE", "بدون تصویر"));

        await using var db = _store.Open();
        var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, created.Id, new[] { employee.EmployeeId });
        Assert.False(result.HasSnapshot);
        Assert.Null(result.SnapshotId);
        var answer = Assert.Single(result.Employees).Value;
        Assert.Equal(employee.EmployeeId, answer.EmployeeId);
        Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.CycleHasNoSnapshot, answer.Kind);
        Assert.Null(answer.JobProfileVersionId);
        Assert.Empty(answer.Requirements);
    }

    [Fact]
    public async Task EmployeeWithVersion_ReturnsSnapshotProfileAndRequirements()
    {
        var employee = await SeedEmployeeAsync("با‌نسخه");
        var competencyId = await SeedCompetencyAsync("read-lead", "رهبری تصویر");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-READ", "شناسنامه تصویر"));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyId, RequiredLevel = 4, IsCritical = true }
        });
        var assignmentId = await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-2), null);
        var created = await _cycles.CreateCycleAsync(Sample("READ-VER", "با نسخه"));
        await _workspace.ActivateAsync(created.Id);

        Guid versionId;
        int versionNumber;
        await using (var db = _store.Open())
        {
            var row = await db.EvaluationCycleEmployeeSnapshots.SingleAsync(item => item.EmployeeId == employee.EmployeeId);
            versionId = row.JobProfileVersionId!.Value;
            versionNumber = (await db.JobProfileVersions.SingleAsync(item => item.Id == versionId)).VersionNumber;
        }

        await using (var db = _store.Open())
        {
            var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, created.Id, new[] { employee.EmployeeId });
            Assert.True(result.HasSnapshot);
            Assert.NotNull(result.SnapshotId);
            var answer = result.Employees[employee.EmployeeId];
            Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile, answer.Kind);
            Assert.Equal(assignmentId, answer.EmployeeJobAssignmentId);
            Assert.Equal(versionId, answer.JobProfileVersionId);
            Assert.Equal(versionNumber, answer.VersionNumber);
            Assert.Equal("JP-READ", answer.ProfileCode);
            Assert.Equal("شناسنامه تصویر", answer.ProfileTitle);
            var requirement = Assert.Single(answer.Requirements);
            Assert.Equal(competencyId, requirement.CompetencyId);
            Assert.Equal("read-lead", requirement.Code);
            Assert.Equal("رهبری تصویر", requirement.Title);
            Assert.Equal(4, requirement.RequiredLevel);
            Assert.True(requirement.IsCritical);
        }
    }

    [Fact]
    public async Task EmployeeInSnapshotWithoutVersion_IsSeparateFromMissingEmployee()
    {
        var none = await SeedEmployeeAsync("بدون‌شغل");
        var created = await _cycles.CreateCycleAsync(Sample("READ-NOP", "بدون شناسنامه"));
        await _workspace.ActivateAsync(created.Id);
        var later = await SeedEmployeeAsync("بعدا");

        await using var db = _store.Open();
        var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
            db,
            created.Id,
            new[] { none.EmployeeId, later.EmployeeId });
        Assert.True(result.HasSnapshot);
        var withoutProfile = result.Employees[none.EmployeeId];
        Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithoutJobProfile, withoutProfile.Kind);
        Assert.Null(withoutProfile.JobProfileVersionId);
        Assert.Null(withoutProfile.EmployeeJobAssignmentId);
        Assert.Empty(withoutProfile.Requirements);
        var missing = result.Employees[later.EmployeeId];
        Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.NotInSnapshot, missing.Kind);
        Assert.Null(missing.JobProfileVersionId);
        Assert.Empty(missing.Requirements);
        Assert.NotEqual(withoutProfile.Kind, missing.Kind);
    }

    [Fact]
    public async Task VersionWithZeroRequirements_IsWithJobProfileAndEmptyList()
    {
        var employee = await SeedEmployeeAsync("صفر");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-ZERO", "بدون الزام"));
        var assignmentId = await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
        var created = await _cycles.CreateCycleAsync(Sample("READ-ZERO", "صفر الزام"));
        await _workspace.ActivateAsync(created.Id);

        await using var db = _store.Open();
        var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, created.Id, new[] { employee.EmployeeId });
        var answer = result.Employees[employee.EmployeeId];
        Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile, answer.Kind);
        Assert.Equal(assignmentId, answer.EmployeeJobAssignmentId);
        Assert.NotNull(answer.JobProfileVersionId);
        Assert.Equal("JP-ZERO", answer.ProfileCode);
        Assert.Equal("بدون الزام", answer.ProfileTitle);
        Assert.Empty(answer.Requirements);
    }

    [Fact]
    public async Task LiveProfileEditsAfterActivation_DoNotChangeReaderResult()
    {
        var employee = await SeedEmployeeAsync("زنده");
        var competencyId = await SeedCompetencyAsync("read-live", "شایستگی زنده");
        var otherCompetencyId = await SeedCompetencyAsync("read-live-2", "شایستگی تازه");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-RLIVE", "عنوان اصلی"));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyId, RequiredLevel = 3, IsCritical = false }
        });
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-2), null);
        var created = await _cycles.CreateCycleAsync(Sample("READ-LIVE", "ویرایش زنده"));
        await _workspace.ActivateAsync(created.Id);

        await _profiles.UpdateJobProfileAsync(new JobProfileRecord
        {
            Id = profile.Id,
            Code = "JP-RLIVE",
            Title = "عنوان عوض‌شده",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            IsActive = true
        });
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = otherCompetencyId, RequiredLevel = 5, IsCritical = true }
        });
        await _profiles.SetActiveAsync(profile.Id, false);

        await using var db = _store.Open();
        var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, created.Id, new[] { employee.EmployeeId });
        var answer = result.Employees[employee.EmployeeId];
        Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile, answer.Kind);
        Assert.Equal("عنوان اصلی", answer.ProfileTitle);
        Assert.Equal("JP-RLIVE", answer.ProfileCode);
        var requirement = Assert.Single(answer.Requirements);
        Assert.Equal(competencyId, requirement.CompetencyId);
        Assert.Equal(3, requirement.RequiredLevel);
        Assert.False(requirement.IsCritical);
        Assert.Equal("شایستگی زنده", requirement.Title);
    }

    [Fact]
    public async Task JobChangeAfterActivation_KeepsSnapshotProfile()
    {
        var employee = await SeedEmployeeAsync("جابه‌جا");
        var first = await _profiles.CreateJobProfileAsync(Profile("JP-OLD", "شغل اول"));
        var second = await _profiles.CreateJobProfileAsync(Profile("JP-NEW", "شغل دوم"));
        var firstAssignment = await AssignAsync(employee.EmployeeId, first.Id, DateTime.UtcNow.AddDays(-5), null);
        var created = await _cycles.CreateCycleAsync(Sample("READ-JOB", "تغییر شغل"));
        await _workspace.ActivateAsync(created.Id);

        await using (var db = _store.Open())
        {
            var assignment = await db.EmployeeJobAssignments.SingleAsync(item => item.Id == firstAssignment);
            assignment.EffectiveTo = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        await AssignAsync(employee.EmployeeId, second.Id, DateTime.UtcNow.AddMinutes(-1), null);

        await using (var db = _store.Open())
        {
            var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, created.Id, new[] { employee.EmployeeId });
            var answer = result.Employees[employee.EmployeeId];
            Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile, answer.Kind);
            Assert.Equal(firstAssignment, answer.EmployeeJobAssignmentId);
            Assert.Equal("JP-OLD", answer.ProfileCode);
            Assert.Equal("شغل اول", answer.ProfileTitle);
        }
    }

    [Fact]
    public async Task OtherCycleSnapshot_IsNeverReturned()
    {
        var employee = await SeedEmployeeAsync("دوچرخه");
        var firstProfile = await _profiles.CreateJobProfileAsync(Profile("JP-C1", "چرخه یک"));
        var secondProfile = await _profiles.CreateJobProfileAsync(Profile("JP-C2", "چرخه دو"));
        var firstAssignment = await AssignAsync(employee.EmployeeId, firstProfile.Id, DateTime.UtcNow.AddDays(-8), null);
        var first = await _cycles.CreateCycleAsync(Sample("READ-C1", "اول"));
        await _workspace.ActivateAsync(first.Id);

        await using (var db = _store.Open())
        {
            var assignment = await db.EmployeeJobAssignments.SingleAsync(item => item.Id == firstAssignment);
            assignment.EffectiveTo = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        await AssignAsync(employee.EmployeeId, secondProfile.Id, DateTime.UtcNow.AddMinutes(-1), null);
        var second = await _cycles.CreateCycleAsync(Sample("READ-C2", "دوم"));
        await _workspace.ActivateAsync(second.Id);

        await using (var db = _store.Open())
        {
            var firstRead = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, first.Id, new[] { employee.EmployeeId });
            var secondRead = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, second.Id, new[] { employee.EmployeeId });
            Assert.Equal("JP-C1", firstRead.Employees[employee.EmployeeId].ProfileCode);
            Assert.Equal("چرخه یک", firstRead.Employees[employee.EmployeeId].ProfileTitle);
            Assert.Equal("JP-C2", secondRead.Employees[employee.EmployeeId].ProfileCode);
            Assert.Equal("چرخه دو", secondRead.Employees[employee.EmployeeId].ProfileTitle);
            Assert.NotEqual(firstRead.SnapshotId, secondRead.SnapshotId);
        }
    }

    [Fact]
    public async Task SnapshotRowWithoutCyclePointer_StillHasSnapshot()
    {
        var employee = await SeedEmployeeAsync("اشاره‌گر");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-PTR", "اشاره‌گر"));
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
        var created = await _cycles.CreateCycleAsync(Sample("READ-PTR", "اشاره‌گر"));
        await _workspace.ActivateAsync(created.Id);

        Guid snapshotId;
        await using (var db = _store.Open())
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
            snapshotId = cycle.SnapshotId!.Value;
            cycle.SnapshotId = null;
            await db.SaveChangesAsync();
        }

        await using (var db = _store.Open())
        {
            Assert.Null((await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).SnapshotId);
            Assert.Equal(1, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == created.Id));
            var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, created.Id, new[] { employee.EmployeeId });
            Assert.True(result.HasSnapshot);
            Assert.Equal(snapshotId, result.SnapshotId);
            Assert.Equal(
                EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile,
                result.Employees[employee.EmployeeId].Kind);
        }
    }

    [Fact]
    public async Task DuplicateAndEmptyEmployeeLists_AreHandled()
    {
        var employee = await SeedEmployeeAsync("تکرار");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-DUP", "تکرار"));
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
        var withSnapshot = await _cycles.CreateCycleAsync(Sample("READ-DUP", "تکرار"));
        await _workspace.ActivateAsync(withSnapshot.Id);
        var withoutSnapshot = await _cycles.CreateCycleAsync(Sample("READ-EMP", "خالی"));

        await using var db = _store.Open();
        var duplicates = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
            db,
            withSnapshot.Id,
            new[] { employee.EmployeeId, employee.EmployeeId, employee.EmployeeId });
        Assert.True(duplicates.HasSnapshot);
        Assert.Single(duplicates.Employees);
        Assert.Equal(
            EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithJobProfile,
            duplicates.Employees[employee.EmployeeId].Kind);

        var emptyWithSnapshot = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
            db,
            withSnapshot.Id,
            Array.Empty<Guid>());
        Assert.True(emptyWithSnapshot.HasSnapshot);
        Assert.NotNull(emptyWithSnapshot.SnapshotId);
        Assert.Empty(emptyWithSnapshot.Employees);

        var emptyWithoutSnapshot = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
            db,
            withoutSnapshot.Id,
            Array.Empty<Guid>());
        Assert.False(emptyWithoutSnapshot.HasSnapshot);
        Assert.Null(emptyWithoutSnapshot.SnapshotId);
        Assert.Empty(emptyWithoutSnapshot.Employees);
    }

    [Fact]
    public async Task MissingCycleId_IsCycleHasNoSnapshotForEveryId()
    {
        var first = await SeedEmployeeAsync("نیست-یک");
        var second = await SeedEmployeeAsync("نیست-دو");
        var missingCycleId = Guid.NewGuid();

        await using var db = _store.Open();
        var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
            db,
            missingCycleId,
            new[] { first.EmployeeId, second.EmployeeId });
        Assert.False(result.HasSnapshot);
        Assert.Null(result.SnapshotId);
        Assert.Equal(2, result.Employees.Count);
        Assert.All(result.Employees.Values, answer =>
        {
            Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.CycleHasNoSnapshot, answer.Kind);
            Assert.Null(answer.JobProfileVersionId);
            Assert.Empty(answer.Requirements);
        });
        Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.CycleHasNoSnapshot, result.Employees[first.EmployeeId].Kind);
        Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.CycleHasNoSnapshot, result.Employees[second.EmployeeId].Kind);
    }

    [Fact]
    public async Task TwoThousandIds_ReturnAnswerForEachWithFixedCommandCount()
    {
        var created = await _cycles.CreateCycleAsync(Sample("READ-2K", "دوهزار"));
        var snapshotId = Guid.NewGuid();
        var inSnapshot = new List<Guid>(2000);
        await using (var db = _store.Open())
        {
            db.EvaluationCycleSnapshots.Add(new EvaluationCycleSnapshot
            {
                Id = snapshotId,
                EvaluationCycleId = created.Id,
                TakenAt = DateTime.UtcNow,
                TakenBy = "reader-test"
            });
            for (var i = 0; i < 2000; i++)
            {
                var employee = SqlitePersonnelStore.NewEmployee(
                    (2000000000 + i).ToString(),
                    $"read-2k-{i}@example.com");
                db.Employees.Add(employee);
                inSnapshot.Add(employee.EmployeeId);
                db.EvaluationCycleEmployeeSnapshots.Add(new EvaluationCycleEmployeeSnapshot
                {
                    Id = Guid.NewGuid(),
                    CycleSnapshotId = snapshotId,
                    EmployeeId = employee.EmployeeId
                });
            }

            await db.SaveChangesAsync();
        }

        var missing = Guid.NewGuid();
        var requested = inSnapshot.Concat(new[] { missing }).ToList();
        var recorder = new RecordingInterceptor();
        await using (var db = _store.Open(recorder))
        {
            recorder.CommandTexts.Clear();
            var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, created.Id, requested);
            Assert.True(result.HasSnapshot);
            Assert.Equal(2001, result.Employees.Count);
            Assert.All(inSnapshot, id =>
                Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithoutJobProfile, result.Employees[id].Kind));
            Assert.Equal(EvaluationCycleEmployeeSnapshotReadKind.NotInSnapshot, result.Employees[missing].Kind);
            Assert.Equal(2, recorder.CommandTexts.Count);
        }
    }

    [Fact]
    public void SqlServer_TranslatesTwoThousandAndTwentyFiveHundredIdsWithoutExceedingParameterLimit()
    {
        AssertSqlServerIdList(2000, expectOpenJson: false, maxParameters: 2100);
        AssertSqlServerIdList(2500, expectOpenJson: true, maxParameters: 2100);
    }

    [Fact]
    public async Task QueryCount_StaysFixed_ForTwoAndFiftyEmployees()
    {
        var fewIds = await SeedEmployeesWithProfileAsync(2, "کم", "JP-Q2");
        var fewCycle = await _cycles.CreateCycleAsync(Sample("READ-Q2", "دو نفر"));
        await _workspace.ActivateAsync(fewCycle.Id);

        var manyIds = await SeedEmployeesWithProfileAsync(50, "زیاد", "JP-Q50");
        var manyCycle = await _cycles.CreateCycleAsync(Sample("READ-Q50", "پنجاه نفر"));
        await _workspace.ActivateAsync(manyCycle.Id);

        var few = await CountReaderCommandsAsync(fewCycle.Id, fewIds);
        var many = await CountReaderCommandsAsync(manyCycle.Id, manyIds);
        Assert.Equal(few, many);
        Assert.Equal(4, few);
    }

    [Fact]
    public async Task LoadForReadableEmployeesAsync_TracksNothingAndWritesNothing()
    {
        var employee = await SeedEmployeeAsync("ردیابی");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-TRK", "ردیابی"));
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
        var created = await _cycles.CreateCycleAsync(Sample("READ-TRK", "ردیابی"));
        await _workspace.ActivateAsync(created.Id);

        var recorder = new RecordingInterceptor();
        var saves = new CountingSaveChangesInterceptor();
        await using var db = _store.Open(recorder, saves);
        recorder.CommandTexts.Clear();
        var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, created.Id, new[] { employee.EmployeeId });
        Assert.True(result.HasSnapshot);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(0, saves.Calls);
        Assert.All(recorder.CommandTexts, text =>
            Assert.StartsWith("SELECT", text.TrimStart(), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(recorder.CommandTexts, text =>
            text.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
            || text.Contains("UPDATE", StringComparison.OrdinalIgnoreCase)
            || text.Contains("DELETE", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertSqlServerIdList(int count, bool expectOpenJson, int maxParameters)
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
        var snapshot = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(
                "Server=127.0.0.1,1;Database=unused;Connect Timeout=1;Pooling=false;TrustServerCertificate=True",
                sql => sql.UseHierarchyId())
            .Options;
        using var db = new PersonnelDbContext(options);
        var sql = db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
            .Where(item => item.CycleSnapshotId == snapshot && ids.Contains(item.EmployeeId))
            .Select(item => new { item.EmployeeId, item.EmployeeJobAssignmentId, item.JobProfileVersionId })
            .ToQueryString();
        var declareCount = sql.Split('\n').Count(line => line.Contains("DECLARE @", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(expectOpenJson, sql.Contains("OPENJSON", StringComparison.OrdinalIgnoreCase));
        Assert.InRange(declareCount, 1, maxParameters);
        if (!expectOpenJson)
            Assert.Equal(count + 1, declareCount);
    }

    private async Task<int> CountReaderCommandsAsync(Guid cycleId, IReadOnlyList<Guid> employeeIds)
    {
        var recorder = new RecordingInterceptor();
        await using var db = _store.Open(recorder);
        recorder.CommandTexts.Clear();
        var result = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(db, cycleId, employeeIds);
        Assert.True(result.HasSnapshot);
        Assert.Equal(employeeIds.Count, result.Employees.Count);
        return recorder.CommandTexts.Count;
    }

    private async Task<List<Guid>> SeedEmployeesWithProfileAsync(int count, string prefix, string profileCode)
    {
        var competencyId = await SeedCompetencyAsync(profileCode.ToLowerInvariant() + "-c", prefix);
        var profile = await _profiles.CreateJobProfileAsync(Profile(profileCode, prefix));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyId, RequiredLevel = 3, IsCritical = true }
        });
        var ids = new List<Guid>(count);
        for (var i = 0; i < count; i++)
        {
            var employee = await SeedEmployeeAsync(prefix + i);
            await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
            ids.Add(employee.EmployeeId);
        }

        return ids;
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        await db.SaveChangesAsync();
    }

    private async Task<Employee> SeedEmployeeAsync(string lastName)
    {
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (1000000000 + n).ToString(),
            $"read-{n}@example.com");
        employee.FirstName = "آوا";
        employee.LastName = lastName;
        db.Employees.Add(employee);
        var dept = await EnsureDepartmentAsync(db);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            PersonnelCode = "R" + n.ToString("D6"),
            DepartmentId = dept
        });
        await db.SaveChangesAsync();
        return employee;
    }

    private static async Task<short> EnsureDepartmentAsync(PersonnelDbContext db)
    {
        var existing = await db.Departments.Select(item => item.DepartmentId).FirstOrDefaultAsync();
        if (existing != 0)
            return existing;
        var dept = new Department { Title = "ستاد آزمون", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> AssignAsync(Guid employeeId, Guid profileId, DateTime from, DateTime? to)
    {
        await using var db = _store.Open();
        var assignment = new EmployeeJobAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            JobProfileId = profileId,
            EffectiveFrom = from,
            EffectiveTo = to,
            IsPrimary = true
        };
        db.EmployeeJobAssignments.Add(assignment);
        await db.SaveChangesAsync();
        return assignment.Id;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var existing = await db.Competencies.FirstOrDefaultAsync(item => item.Code == code);
        if (existing != null)
            return existing.Id;

        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "cycle-snapshot-reader-test"
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private static EvaluationCycleRecord Sample(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        };

    private static JobProfileRecord Profile(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        };

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
