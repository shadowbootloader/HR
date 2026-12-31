using System.Globalization;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Pre-activation warning for employees the snapshot writer would record without a job profile.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationCycleMissingJobProfileWarningTests : IAsyncLifetime
{
    private static readonly StringComparer PersianNameComparer =
        StringComparer.Create(CultureInfo.GetCultureInfo("fa-IR"), ignoreCase: true);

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
    public async Task Preview_MatchesSnapshotWriterNoProfilePeople_ThenActivationRecordsThem()
    {
        var none = await SeedEmployeeAsync("بدون‌انتصاب", first: "بهرام");
        var inactive = await SeedEmployeeAsync("غیرفعال", first: "مینا");
        var expired = await SeedEmployeeAsync("منقضی", first: "نیما");
        var future = await SeedEmployeeAsync("آینده", first: "سارا");
        var deleted = await SeedEmployeeAsync("حذف‌شده", deleted: true, first: "حذف");
        var live = await SeedEmployeeAsync("جاری", first: "آوا");
        var inactiveProfile = await _profiles.CreateJobProfileAsync(Profile("JP-OFF", "خاموش"));
        var liveProfile = await _profiles.CreateJobProfileAsync(Profile("JP-ON", "روشن"));
        await AssignAsync(inactive.EmployeeId, inactiveProfile.Id, DateTime.UtcNow.AddDays(-10), null);
        await _profiles.SetActiveAsync(inactiveProfile.Id, false);
        await AssignAsync(expired.EmployeeId, liveProfile.Id, DateTime.UtcNow.AddDays(-20), DateTime.UtcNow.AddDays(-1));
        await AssignAsync(future.EmployeeId, liveProfile.Id, DateTime.UtcNow.AddDays(2), null);
        await AssignAsync(live.EmployeeId, liveProfile.Id, DateTime.UtcNow.AddDays(-3), null);

        var created = await _cycles.CreateCycleAsync(Sample("WARN-MATCH", "تطبیق"));
        var preview = await _cycles.PreviewMissingJobProfilesForActivationAsync(created.Id);
        Assert.True(preview.WouldSnapshot);
        Assert.Equal(4, preview.Count);
        Assert.Equal(0, preview.HiddenCount);
        Assert.Equal(
            SortedNames(none, inactive, expired, future),
            preview.Names);
        Assert.DoesNotContain("حذف حذف‌شده", preview.Names);
        Assert.DoesNotContain("آوا جاری", preview.Names);

        var warning = EvaluationCycleService.FormatMissingJobProfileWarning(preview);
        Assert.NotNull(warning);
        Assert.StartsWith(EvaluationCycleUiLabels.ToPersianDigits(4) + " نفر شناسنامه شغلی ندارند و در اسنپ‌شات این دوره بدون شناسنامه ثبت می‌شوند:", warning);
        foreach (var name in preview.Names)
            Assert.Contains(name, warning);

        await _workspace.ActivateAsync(created.Id);

        await using var db = _store.Open();
        var snapshotId = (await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).SnapshotId;
        Assert.NotNull(snapshotId);
        var noProfileIds = await db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
            .Where(item => item.CycleSnapshotId == snapshotId && item.JobProfileVersionId == null)
            .Select(item => item.EmployeeId)
            .ToListAsync();
        Assert.Equal(4, noProfileIds.Count);
        Assert.Contains(none.EmployeeId, noProfileIds);
        Assert.Contains(inactive.EmployeeId, noProfileIds);
        Assert.Contains(expired.EmployeeId, noProfileIds);
        Assert.Contains(future.EmployeeId, noProfileIds);
        Assert.DoesNotContain(deleted.EmployeeId, noProfileIds);
        Assert.DoesNotContain(live.EmployeeId, noProfileIds);

        var recordedNames = await db.Employees.AsNoTracking()
            .Where(item => noProfileIds.Contains(item.EmployeeId))
            .Select(item => new { item.FirstName, item.LastName, item.EmployeeId })
            .ToListAsync();
        Assert.Equal(
            preview.Names,
            recordedNames
                .OrderBy(item => item.LastName, PersianNameComparer)
                .ThenBy(item => item.FirstName, PersianNameComparer)
                .ThenBy(item => item.EmployeeId)
                .Select(item => (item.FirstName + " " + item.LastName).Trim())
                .ToList());
    }

    [Fact]
    public async Task Preview_ZeroMissingProfiles_HasNoWarning()
    {
        var employee = await SeedEmployeeAsync("پوشش");
        var profile = await _profiles.CreateJobProfileAsync(Profile("JP-ALL", "کامل"));
        await AssignAsync(employee.EmployeeId, profile.Id, DateTime.UtcNow.AddDays(-1), null);
        var created = await _cycles.CreateCycleAsync(Sample("WARN-ZERO", "صفر"));

        var preview = await _workspace.PreviewMissingJobProfilesForActivationAsync(created.Id);
        Assert.True(preview.WouldSnapshot);
        Assert.Equal(0, preview.Count);
        Assert.Equal(0, preview.HiddenCount);
        Assert.Empty(preview.Names);
        Assert.Null(EvaluationCycleService.FormatMissingJobProfileWarning(preview));
    }

    [Fact]
    public async Task Preview_WriteWithoutEmployeesRead_HidesNamesAndKeepsFullCount()
    {
        var first = await SeedEmployeeAsync("خوانا", first: "سارا");
        var second = await SeedEmployeeAsync("پنهان", first: "نیما");
        var created = await _cycles.CreateCycleAsync(Sample("WARN-HIDE", "پنهان"));

        PermissionRuntime.Replace(Guid.Empty, new[] { PermissionKeys.EvaluationCyclesWrite }, lastAdminSafety: false);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "cycle-only",
            DisplayName = "فعال‌ساز",
            Roles = new[] { AppRoles.Employee }
        });

        var preview = await _cycles.PreviewMissingJobProfilesForActivationAsync(created.Id);
        Assert.True(preview.WouldSnapshot);
        Assert.Equal(2, preview.Count);
        Assert.Empty(preview.Names);
        Assert.DoesNotContain("سارا خوانا", preview.Names);
        Assert.DoesNotContain("نیما پنهان", preview.Names);
        Assert.Equal(2, preview.HiddenCount);

        var warning = EvaluationCycleService.FormatMissingJobProfileWarning(preview);
        Assert.NotNull(warning);
        Assert.DoesNotContain("سارا خوانا", warning);
        Assert.DoesNotContain("نیما پنهان", warning);
        Assert.DoesNotContain(first.FirstName, warning);
        Assert.DoesNotContain(second.FirstName, warning);
        Assert.Contains(EvaluationCycleUiLabels.ToPersianDigits(2) + " کارمند دیگر به‌خاطر محدودیت دسترسی نام برده نشد.", warning);
        Assert.StartsWith(EvaluationCycleUiLabels.ToPersianDigits(2) + " نفر شناسنامه شغلی ندارند و در اسنپ‌شات این دوره بدون شناسنامه ثبت می‌شوند:", warning);
    }

    [Fact]
    public async Task Preview_WithoutWritePermission_IsDenied()
    {
        await SeedEmployeeAsync("ممنوع");
        var created = await _cycles.CreateCycleAsync(Sample("WARN-DENY", "ممنوع"));
        SignIn(AppRoles.Viewer);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _cycles.PreviewMissingJobProfilesForActivationAsync(created.Id));
        Assert.Equal(PermissionServiceDenied(), denied.Message);

        await using var db = _store.Open();
        Assert.Equal(EvaluationCycleStatuses.Planned, (await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id)).Status);
        Assert.Equal(0, await db.EvaluationCycleSnapshots.CountAsync());
    }

    [Fact]
    public async Task Preview_QueryCount_StaysFixed_ForTwoAndFiftyEmployees()
    {
        await SeedEmployeesAsync(2, "کم");
        var few = await CountPreviewReadsAsync("WARN-Q2");
        await SeedEmployeesAsync(48, "زیاد");
        var many = await CountPreviewReadsAsync("WARN-Q50");
        Assert.Equal(few, many);
        Assert.True(few > 0);
    }

    [Fact]
    public async Task Preview_WhenWriterWouldNotSnapshot_ShowsNoWarning()
    {
        var employee = await SeedEmployeeAsync("تلاش");
        var withAttempts = await _cycles.CreateCycleAsync(Sample("WARN-ATT", "با تلاش"));
        await SeedAttemptAsync(withAttempts.Id, employee.EmployeeId);
        var attemptsPreview = await _cycles.PreviewMissingJobProfilesForActivationAsync(withAttempts.Id);
        Assert.False(attemptsPreview.WouldSnapshot);
        Assert.Equal(0, attemptsPreview.Count);
        Assert.Equal(0, attemptsPreview.HiddenCount);
        Assert.Empty(attemptsPreview.Names);
        Assert.Null(EvaluationCycleService.FormatMissingJobProfileWarning(attemptsPreview));

        var active = await _cycles.CreateCycleAsync(Sample("WARN-ACT", "فعال"));
        await _workspace.ActivateAsync(active.Id);
        var activePreview = await _cycles.PreviewMissingJobProfilesForActivationAsync(active.Id);
        Assert.False(activePreview.WouldSnapshot);
        Assert.Equal(0, activePreview.Count);
        Assert.Equal(0, activePreview.HiddenCount);
        Assert.Null(EvaluationCycleService.FormatMissingJobProfileWarning(activePreview));
    }

    [Fact]
    public void FormatMissingJobProfileWarning_TruncatesAfterTwentyNames()
    {
        var names = Enumerable.Range(1, 22).Select(i => "نفر " + i).ToList();
        var preview = new EvaluationCycleMissingJobProfilePreview
        {
            WouldSnapshot = true,
            Count = names.Count,
            Names = names
        };

        var warning = EvaluationCycleService.FormatMissingJobProfileWarning(preview);
        Assert.NotNull(warning);
        Assert.Contains("نفر ۱", warning);
        Assert.Contains("نفر ۲۰", warning);
        Assert.DoesNotContain("نفر ۲۱", warning);
        Assert.Contains("و " + EvaluationCycleUiLabels.ToPersianDigits(2) + " نفر دیگر", warning);
    }

    private async Task<int> CountPreviewReadsAsync(string code)
    {
        var created = await _cycles.CreateCycleAsync(Sample(code, code));
        var recorder = new RecordingInterceptor();
        var cycles = new EvaluationCycleService(_store.Factory(recorder));
        recorder.CommandTexts.Clear();
        await cycles.PreviewMissingJobProfilesForActivationAsync(created.Id);
        return recorder.CommandTexts.Count;
    }

    private static List<string> SortedNames(params Employee[] employees)
        => employees
            .OrderBy(item => item.LastName, PersianNameComparer)
            .ThenBy(item => item.FirstName, PersianNameComparer)
            .ThenBy(item => item.EmployeeId)
            .Select(item => (item.FirstName + " " + item.LastName).Trim())
            .ToList();

    private static string PermissionServiceDenied()
        => "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";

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

    private async Task SeedEmployeesAsync(int count, string prefix)
    {
        for (var i = 0; i < count; i++)
            await SeedEmployeeAsync(prefix + i);
    }

    private async Task<Employee> SeedEmployeeAsync(
        string lastName,
        bool deleted = false,
        string first = "آوا")
    {
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (1000000000 + n).ToString(),
            $"warn-{n}@example.com");
        employee.FirstName = first;
        employee.LastName = lastName;
        employee.IsDeleted = deleted;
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
            PersonnelCode = "P" + n.ToString("D6"),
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

    private async Task AssignAsync(Guid employeeId, Guid profileId, DateTime from, DateTime? to)
    {
        await using var db = _store.Open();
        db.EmployeeJobAssignments.Add(new EmployeeJobAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            JobProfileId = profileId,
            EffectiveFrom = from,
            EffectiveTo = to,
            IsPrimary = true
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedAttemptAsync(Guid cycleId, Guid employeeId)
    {
        await using var db = _store.Open();
        var assessment = new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = "ASM-" + (++_seq),
            Title = "آزمون",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        };
        db.Assessments.Add(assessment);
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessment.AssessmentId,
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            StartedAt = DateTime.UtcNow,
            Status = "Completed"
        });
        await db.SaveChangesAsync();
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
