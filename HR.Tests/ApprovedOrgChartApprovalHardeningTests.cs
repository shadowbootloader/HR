using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ApprovedOrgChartApprovalHardeningTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Admin);
        await SeedLookupsAsync();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task Sqlite_KeepsFilteredUniqueDraftAndApprovedIndexes()
    {
        await using var db = _store.Open();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        if (command.Connection!.State != System.Data.ConnectionState.Open)
            await command.Connection.OpenAsync();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name IN ('UX_OrgChartVersion_DepartmentDraft', 'UX_OrgChartVersion_DepartmentApproved')";
        var sql = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            sql.Add(reader.GetString(0));

        Assert.Equal(2, sql.Count);
        Assert.Contains(sql, item => item.Contains("UX_OrgChartVersion_DepartmentDraft", StringComparison.Ordinal) && item.Contains("WHERE", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(sql, item => item.Contains("UX_OrgChartVersion_DepartmentApproved", StringComparison.Ordinal) && item.Contains("WHERE", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000001", "ffffffff-ffff-ffff-ffff-ffffffffffff")]
    [InlineData("ffffffff-ffff-ffff-ffff-ffffffffffff", "00000000-0000-0000-0000-000000000001")]
    public async Task SecondApproval_SupersedesBeforeApproving_ForBothGuidOrders(string approvedId, string draftId)
    {
        var department = await CreateDepartmentAsync("ترتیب");
        var approvedVersionId = Guid.Parse(approvedId);
        var draftVersionId = Guid.Parse(draftId);
        var seatId = Guid.NewGuid();
        await SeedApprovedAndDraftAsync(department.DepartmentId, approvedVersionId, draftVersionId, seatId);

        var recorder = new SqlRecorder();
        var service = new ApprovedOrgChartService(_store.Factory(recorder));
        var draft = await service.GetDraftAsync(department.DepartmentId);
        var approved = await service.ApproveAsync(draft!.Version.VersionId, draft.Version.ConcurrencyToken, "دوم");

        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);
        Assert.Equal(OrgChartVersionStatus.Superseded, (await service.GetVersionAsync(approvedVersionId))!.Version.Status);

        var statusUpdates = recorder.Commands
            .Where(item => item.Contains("OrgChartVersion", StringComparison.OrdinalIgnoreCase)
                && item.Contains("UPDATE", StringComparison.OrdinalIgnoreCase)
                && item.Contains("Status", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var supersededAt = statusUpdates.FindIndex(item => HasStatus(item, 2));
        var approvedAt = statusUpdates.FindIndex(item => HasStatus(item, 1));
        Assert.True(supersededAt >= 0, "supersede UPDATE was not recorded:\n" + string.Join("\n", recorder.Commands));
        Assert.True(approvedAt >= 0, "approve UPDATE was not recorded:\n" + string.Join("\n", recorder.Commands));
        Assert.True(supersededAt < approvedAt, "supersede must be saved before the new approved row");
    }

    [Fact]
    public async Task Approve_ChangedProfileOnOccupiedSeat_RecalculatesOnce()
    {
        var department = await CreateDepartmentAsync("حقوق");
        var employeeId = await SeedEmployeeAsync("نیما", "رضایی", department.DepartmentId);
        var firstProfile = await SeedJobProfileAsync("کارشناس");
        var secondProfile = await SeedJobProfileAsync("سرپرست");
        var positions = new OrgPositionService(_store.Factory());
        var seat = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "کارشناس",
            JobProfileId = firstProfile,
            IsActive = true
        });
        await positions.AssignAsync(seat.Id, employeeId);

        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        draft = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seat.Id, Title = "کارشناس", JobProfileId = firstProfile }
        });
        await service.ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null);
        var before = await CountLogsAsync(employeeId);

        var next = await service.OpenDraftAsync(department.DepartmentId);
        next = await service.SaveDraftAsync(next.Version.VersionId, next.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seat.Id, Title = "کارشناس", JobProfileId = secondProfile }
        });
        await service.ApproveAsync(next.Version.VersionId, next.Version.ConcurrencyToken, null);

        Assert.Equal(before + 1, await CountLogsAsync(employeeId));
        await using var db = _store.Open();
        Assert.Equal(secondProfile, (await db.OrgPositions.SingleAsync(item => item.Id == seat.Id)).JobProfileId);
        Assert.Equal(CompensationTriggerReasons.PositionUpdated, (await db.CompensationAdjustmentLogs
            .Where(item => item.EmployeeId == employeeId)
            .OrderByDescending(item => item.OccurredAt)
            .FirstAsync()).TriggerReason);
    }

    [Fact]
    public async Task Approve_UnchangedOrVacantSeat_DoesNotRecalculate()
    {
        var department = await CreateDepartmentAsync("ثابت");
        var employeeId = await SeedEmployeeAsync("سارا", "محمدی", department.DepartmentId);
        var profile = await SeedJobProfileAsync("ثابت");
        var positions = new OrgPositionService(_store.Factory());
        var occupied = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "مدیر",
            JobProfileId = profile,
            IsActive = true
        });
        var vacant = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "کارشناس",
            JobProfileId = profile,
            ReportsToPositionId = occupied.Id,
            IsActive = true
        });
        await positions.AssignAsync(occupied.Id, employeeId);

        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        draft = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = occupied.Id, Title = "مدیر", JobProfileId = profile },
            new OrgChartSeat { SeatId = vacant.Id, Title = "کارشناس", JobProfileId = profile, ReportsToSeatId = occupied.Id }
        });
        await service.ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null);
        var afterFirst = await CountLogsAsync(employeeId);

        var next = await service.OpenDraftAsync(department.DepartmentId);
        next = await service.SaveDraftAsync(next.Version.VersionId, next.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = occupied.Id, Title = "مدیر", JobProfileId = profile, Description = "بدون تغییر حقوق" },
            new OrgChartSeat { SeatId = vacant.Id, Title = "کارشناس ارشد", JobProfileId = profile, ReportsToSeatId = occupied.Id }
        });
        await service.ApproveAsync(next.Version.VersionId, next.Version.ConcurrencyToken, null);

        Assert.Equal(afterFirst, await CountLogsAsync(employeeId));
    }

    [Fact]
    public async Task Approve_WithoutCompensationTables_SucceedsAndLeavesDraftApproved()
    {
        var department = await CreateDepartmentAsync("بدون حقوق");
        var employeeId = await SeedEmployeeAsync("مینا", "کاظمی", department.DepartmentId);
        var firstProfile = await SeedJobProfileAsync("قدیم");
        var secondProfile = await SeedJobProfileAsync("جدید");
        var positions = new OrgPositionService(_store.Factory());
        var seat = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "کارشناس",
            JobProfileId = firstProfile,
            IsActive = true
        });
        await positions.AssignAsync(seat.Id, employeeId);

        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        draft = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seat.Id, Title = "کارشناس", JobProfileId = firstProfile }
        });
        await service.ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null);

        var next = await service.OpenDraftAsync(department.DepartmentId);
        next = await service.SaveDraftAsync(next.Version.VersionId, next.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seat.Id, Title = "کارشناس", JobProfileId = secondProfile }
        });

        await using (var db = _store.Open())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS CompensationAdjustmentLog");
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS EmployeeCompensationSnapshot");
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS CompensationPolicyRule");
            Assert.False(await CompensationAutoRecalc.IsSchemaReadyAsync(db));
        }

        var approved = await service.ApproveAsync(next.Version.VersionId, next.Version.ConcurrencyToken, "بدون جدول حقوق");
        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);
        Assert.Null(await service.GetDraftAsync(department.DepartmentId));
        await using var check = _store.Open();
        Assert.Equal(secondProfile, (await check.OrgPositions.SingleAsync(item => item.Id == seat.Id)).JobProfileId);
    }

    [Fact]
    public async Task Approve_CompensationFailure_LeavesDraftUnapproved()
    {
        var department = await CreateDepartmentAsync("شکست");
        var employeeId = await SeedEmployeeAsync("کاوه", "نوری", department.DepartmentId);
        var firstProfile = await SeedJobProfileAsync("اول");
        var secondProfile = await SeedJobProfileAsync("دوم");
        var positions = new OrgPositionService(_store.Factory());
        var seat = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "کارشناس",
            JobProfileId = firstProfile,
            IsActive = true
        });
        await positions.AssignAsync(seat.Id, employeeId);

        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        draft = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seat.Id, Title = "کارشناس", JobProfileId = firstProfile }
        });
        await service.ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null);

        var next = await service.OpenDraftAsync(department.DepartmentId);
        next = await service.SaveDraftAsync(next.Version.VersionId, next.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seat.Id, Title = "کارشناس", JobProfileId = secondProfile }
        });

        var failing = new ApprovedOrgChartService(_store.Factory(new FailOnSqlSubstringInterceptor("CompensationAdjustmentLog", "forced-sql-failure")));
        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            failing.ApproveAsync(next.Version.VersionId, next.Version.ConcurrencyToken, null));
        Assert.Contains("forced-sql-failure", error.GetBaseException().Message + error.Message);

        var stillDraft = await service.GetDraftAsync(department.DepartmentId);
        Assert.NotNull(stillDraft);
        Assert.Equal(next.Version.VersionId, stillDraft!.Version.VersionId);
        Assert.Equal(OrgChartVersionStatus.Approved, (await service.GetApprovedAsync(department.DepartmentId))!.Version.Status);
        await using var db = _store.Open();
        Assert.Equal(firstProfile, (await db.OrgPositions.SingleAsync(item => item.Id == seat.Id)).JobProfileId);
    }

    private ApprovedOrgChartService Charts() => new(_store.Factory());

    private async Task SeedApprovedAndDraftAsync(short departmentId, Guid approvedId, Guid draftId, Guid seatId)
    {
        await using var db = _store.Open();
        db.OrgChartVersions.Add(new OrgChartVersion
        {
            VersionId = approvedId,
            DepartmentId = departmentId,
            VersionNumber = 1,
            Status = (byte)OrgChartVersionStatus.Approved,
            CreatedAtUtc = DateTime.UtcNow,
            ApprovedAtUtc = DateTime.UtcNow,
            ConcurrencyToken = Guid.NewGuid(),
            Seats =
            {
                new OrgChartVersionSeat { VersionId = approvedId, SeatId = seatId, Title = "یک", SortOrder = 0 }
            }
        });
        db.OrgChartVersions.Add(new OrgChartVersion
        {
            VersionId = draftId,
            DepartmentId = departmentId,
            VersionNumber = 2,
            Status = (byte)OrgChartVersionStatus.Draft,
            CreatedAtUtc = DateTime.UtcNow,
            ConcurrencyToken = Guid.NewGuid(),
            Seats =
            {
                new OrgChartVersionSeat { VersionId = draftId, SeatId = seatId, Title = "دو", SortOrder = 0 }
            }
        });
        db.OrgPositions.Add(new OrgPosition
        {
            Id = seatId,
            DepartmentId = departmentId,
            Title = "یک",
            IsActive = true
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> CountLogsAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        return await db.CompensationAdjustmentLogs.CountAsync(item => item.EmployeeId == employeeId);
    }

    private async Task<Department> CreateDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var department = new Department { Title = title + "-" + Next(), IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department;
    }

    private async Task<Guid> SeedJobProfileAsync(string title)
    {
        await using var db = _store.Open();
        var profile = new JobProfile
        {
            Id = Guid.NewGuid(),
            Code = "JP-" + Next(),
            Title = title,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.JobProfiles.Add(profile);
        await db.SaveChangesAsync();
        return profile.Id;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short departmentId)
    {
        await using var db = _store.Open();
        var seq = Next();
        var employee = SqlitePersonnelStore.NewEmployee($"450000{seq:D4}", $"hard-{seq}@example.com");
        employee.FirstName = firstName;
        employee.LastName = lastName;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارمند",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            Salary = 0,
            PersonnelCode = "H-" + seq,
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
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

    private static bool HasStatus(string command, int status)
    {
        var marker = "\"Status\" = @";
        var start = command.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return false;
        start += marker.Length;
        var end = start;
        while (end < command.Length && (char.IsLetterOrDigit(command[end]) || command[end] == '_'))
            end++;
        var parameter = command[start..end];
        return command.Contains(parameter + "=" + status, StringComparison.OrdinalIgnoreCase);
    }

    private int Next() => ++_seq;

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
        PermissionRuntime.Clear();
    }

    private sealed class SqlRecorder : DbCommandInterceptor
    {
        public List<string> Commands { get; } = new();

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Commands.Add(Describe(command));
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(Describe(command));
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(Describe(command));
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(Describe(command));
            return ValueTask.FromResult(result);
        }

        private static string Describe(DbCommand command)
        {
            var parts = command.Parameters.Cast<DbParameter>()
                .Select(parameter => parameter.ParameterName.TrimStart('@', '$') + "=" + parameter.Value);
            return command.CommandText + " | " + string.Join(";", parts);
        }
    }
}
