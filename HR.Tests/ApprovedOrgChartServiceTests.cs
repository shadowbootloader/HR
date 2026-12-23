using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Approved department charts: draft lifecycle, approval aligning live seats, vacancy, and permissions.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ApprovedOrgChartServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Admin);
        await SeedLookupsAsync();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void Catalog_ApproveChart_DefaultsToAdminAndDepartmentManagerOnly()
    {
        Assert.Contains(PermissionKeys.DepartmentsApproveChart, PermissionKeys.All);
        Assert.Equal("Departments.ApproveChart", PermissionKeys.DepartmentsApproveChart);
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Admin }, PermissionKeys.DepartmentsApproveChart));
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.DepartmentManager }, PermissionKeys.DepartmentsApproveChart));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Hr }, PermissionKeys.DepartmentsApproveChart));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Viewer }, PermissionKeys.DepartmentsApproveChart));
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Employee }, PermissionKeys.DepartmentsApproveChart));
        Assert.True(PermissionCatalog.IsWriteKey(PermissionKeys.DepartmentsApproveChart));
        Assert.Equal("تصویب چارت مصوب", PermissionKeys.PersianTitle(PermissionKeys.DepartmentsApproveChart));
    }

    [Fact]
    public void Constructor_RejectsNullFactory()
        => Assert.Throws<ArgumentNullException>(() => new ApprovedOrgChartService(null!));

    [Fact]
    public async Task SignedOut_Reads_ThrowUnauthorized_BeforeAContextIsCreated()
    {
        AuthSession.SignOut();
        var factory = new RejectingFactory();
        var service = new ApprovedOrgChartService(factory);

        var approved = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetApprovedAsync(1));
        var draft = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetDraftAsync(1));
        var vacancies = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ListVacanciesAsync());

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, approved.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, draft.Message);
        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, vacancies.Message);
        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public async Task OpenDraft_WithoutApprovedChart_StartsFromActivePositions_AndKeepsSeatIds()
    {
        var department = await CreateDepartmentAsync("مالی");
        var positions = new OrgPositionService(_store.Factory());
        var lead = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "مدیر مالی",
            IsActive = true,
            SortOrder = 1
        });
        var clerk = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "کارشناس",
            ReportsToPositionId = lead.Id,
            IsActive = true,
            SortOrder = 2
        });
        await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "بایگان غیرفعال",
            IsActive = false
        });

        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);

        Assert.Equal(OrgChartVersionStatus.Draft, draft.Version.Status);
        Assert.Equal(1, draft.Version.VersionNumber);
        Assert.Equal(2, draft.Seats.Count);
        Assert.Contains(draft.Seats, seat => seat.SeatId == lead.Id && seat.Title == "مدیر مالی");
        Assert.Contains(draft.Seats, seat => seat.SeatId == clerk.Id && seat.ReportsToSeatId == lead.Id);
        Assert.DoesNotContain(draft.Seats, seat => seat.Title == "بایگان غیرفعال");

        var again = await service.OpenDraftAsync(department.DepartmentId);
        Assert.Equal(draft.Version.VersionId, again.Version.VersionId);
        Assert.Equal(draft.Version.ConcurrencyToken, again.Version.ConcurrencyToken);
    }

    [Fact]
    public async Task SaveDraft_ReplacesSeats_RotatesToken_AndRejectsStaleToken()
    {
        var department = await CreateDepartmentAsync("حقوقی");
        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        var seatId = Guid.NewGuid();

        var saved = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seatId, Title = "مشاور", SortOrder = 1 }
        });

        Assert.NotEqual(draft.Version.ConcurrencyToken, saved.Version.ConcurrencyToken);
        Assert.Equal(seatId, Assert.Single(saved.Seats).SeatId);

        var stale = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, saved.Seats));
        Assert.Equal(ApprovedOrgChartService.StaleTokenMessage, stale.Message);
    }

    [Fact]
    public async Task SaveDraft_RejectsInvalidCharts()
    {
        var home = await CreateDepartmentAsync("خانه");
        var other = await CreateDepartmentAsync("دیگر");
        var foreign = await new OrgPositionService(_store.Factory()).CreateAsync(new OrgPositionRecord
        {
            DepartmentId = other.DepartmentId,
            Title = "پست دیگر",
            IsActive = true
        });
        var inactiveProfile = await SeedJobProfileAsync("غیرفعال", isActive: false);
        var service = Charts();
        var draft = await service.OpenDraftAsync(home.DepartmentId);
        var token = draft.Version.ConcurrencyToken;
        var versionId = draft.Version.VersionId;
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        var missingTitle = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(versionId, token, new[] { new OrgChartSeat { SeatId = a, Title = "  " } }));
        Assert.Equal(OrgPositionService.MissingTitleMessage, missingTitle.Message);

        var tooLong = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(versionId, token, new[] { new OrgChartSeat { SeatId = a, Title = new string('ا', 101) } }));
        Assert.Equal(OrgPositionService.TitleTooLongMessage, tooLong.Message);

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(versionId, token, new[]
            {
                new OrgChartSeat { SeatId = a, Title = "یک" },
                new OrgChartSeat { SeatId = a, Title = "دو" }
            }));
        Assert.Equal(ApprovedOrgChartService.DuplicateSeatMessage, duplicate.Message);

        var outside = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(versionId, token, new[]
            {
                new OrgChartSeat { SeatId = a, Title = "یک", ReportsToSeatId = b }
            }));
        Assert.Equal(ApprovedOrgChartService.ReportsOutsideChartMessage, outside.Message);

        var cycle = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(versionId, token, new[]
            {
                new OrgChartSeat { SeatId = a, Title = "یک", ReportsToSeatId = b },
                new OrgChartSeat { SeatId = b, Title = "دو", ReportsToSeatId = a }
            }));
        Assert.Equal(ApprovedOrgChartService.ReportCycleMessage, cycle.Message);

        var inactive = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(versionId, token, new[]
            {
                new OrgChartSeat { SeatId = a, Title = "یک", JobProfileId = inactiveProfile }
            }));
        Assert.Equal(OrgPositionService.InactiveJobProfileMessage, inactive.Message);

        var stolen = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(versionId, token, new[]
            {
                new OrgChartSeat { SeatId = foreign.Id, Title = "دزدیده" }
            }));
        Assert.Equal(ApprovedOrgChartService.OtherDepartmentSeatMessage, stolen.Message);
    }

    [Fact]
    public async Task Approve_CreatesUpdatesAndDeactivatesLiveSeats_WithoutTouchingOccupants()
    {
        var department = await CreateDepartmentAsync("عملیات");
        var employeeId = await SeedEmployeeAsync("نیما", "رضایی", department.DepartmentId);
        var positions = new OrgPositionService(_store.Factory());
        var lead = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "سرپرست",
            IsActive = true
        });
        var vacant = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "کارشناس قدیم",
            ReportsToPositionId = lead.Id,
            IsActive = true
        });
        await positions.AssignAsync(lead.Id, employeeId);

        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        var kept = draft.Seats.Single(seat => seat.SeatId == lead.Id);
        var newSeatId = Guid.NewGuid();
        var saved = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat
            {
                SeatId = kept.SeatId,
                Title = "سرپرست عملیات",
                SortOrder = 1,
                OccupantEmployeeId = Guid.NewGuid(),
                OccupantName = "نباید ذخیره شود"
            },
            new OrgChartSeat
            {
                SeatId = newSeatId,
                Title = "کارشناس جدید",
                ReportsToSeatId = kept.SeatId,
                SortOrder = 2
            }
        });

        var approved = await service.ApproveAsync(saved.Version.VersionId, saved.Version.ConcurrencyToken, "تصویب اول");
        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);
        Assert.Equal("تصویب اول", approved.Version.ApprovalNote);
        Assert.Equal(employeeId, approved.Seats.Single(seat => seat.SeatId == lead.Id).OccupantEmployeeId);
        Assert.True(approved.Seats.Single(seat => seat.SeatId == newSeatId).IsVacant);

        await using var db = _store.Open();
        var liveLead = await db.OrgPositions.SingleAsync(item => item.Id == lead.Id);
        var liveNew = await db.OrgPositions.SingleAsync(item => item.Id == newSeatId);
        var liveOld = await db.OrgPositions.SingleAsync(item => item.Id == vacant.Id);
        Assert.Equal("سرپرست عملیات", liveLead.Title);
        Assert.Equal(employeeId, liveLead.OccupantEmployeeId);
        Assert.True(liveNew.IsActive);
        Assert.Null(liveNew.OccupantEmployeeId);
        Assert.False(liveOld.IsActive);
        Assert.Null(liveOld.OccupantEmployeeId);

        var stored = await db.OrgChartVersionSeats.Where(item => item.VersionId == approved.Version.VersionId).ToListAsync();
        Assert.All(stored, seat => Assert.DoesNotContain("نباید", seat.Title));
        Assert.Null(await service.GetDraftAsync(department.DepartmentId));
    }

    [Fact]
    public async Task Approve_OccupiedRemovedSeat_FailsAndLeavesChartUnchanged()
    {
        var department = await CreateDepartmentAsync("فروش");
        var employeeId = await SeedEmployeeAsync("سارا", "محمدی", department.DepartmentId);
        var positions = new OrgPositionService(_store.Factory());
        var occupied = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "فروشنده",
            IsActive = true
        });
        var keep = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "مدیر فروش",
            IsActive = true
        });
        await positions.AssignAsync(occupied.Id, employeeId);

        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        var saved = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = keep.Id, Title = keep.Title }
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ApproveAsync(saved.Version.VersionId, saved.Version.ConcurrencyToken, null));
        Assert.Contains("فروشنده", error.Message);
        Assert.Contains("متصدی", error.Message);

        Assert.Null(await service.GetApprovedAsync(department.DepartmentId));
        var stillDraft = await service.GetDraftAsync(department.DepartmentId);
        Assert.Equal(saved.Version.ConcurrencyToken, stillDraft!.Version.ConcurrencyToken);
        await using var db = _store.Open();
        var live = await db.OrgPositions.SingleAsync(item => item.Id == occupied.Id);
        Assert.True(live.IsActive);
        Assert.Equal(employeeId, live.OccupantEmployeeId);
    }

    [Fact]
    public async Task Approve_EmptyChart_IsRejected()
    {
        var department = await CreateDepartmentAsync("خالی");
        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null));
        Assert.Equal(ApprovedOrgChartService.EmptyChartMessage, error.Message);
    }

    [Fact]
    public async Task SecondApproval_SupersedesPrevious_AndApprovedVersionsStayFrozen()
    {
        var department = await CreateDepartmentAsync("فناوری");
        var service = Charts();
        var first = await service.OpenDraftAsync(department.DepartmentId);
        var seatId = Guid.NewGuid();
        first = await service.SaveDraftAsync(first.Version.VersionId, first.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seatId, Title = "توسعه‌دهنده" }
        });
        var approved = await service.ApproveAsync(first.Version.VersionId, first.Version.ConcurrencyToken, null);

        var frozen = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveDraftAsync(approved.Version.VersionId, approved.Version.ConcurrencyToken, approved.Seats));
        Assert.Equal(ApprovedOrgChartService.NotDraftMessage, frozen.Message);

        var second = await service.OpenDraftAsync(department.DepartmentId);
        Assert.Equal(2, second.Version.VersionNumber);
        Assert.Equal(seatId, Assert.Single(second.Seats).SeatId);
        second = await service.SaveDraftAsync(second.Version.VersionId, second.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = seatId, Title = "توسعه‌دهنده ارشد" }
        });
        var next = await service.ApproveAsync(second.Version.VersionId, second.Version.ConcurrencyToken, "نسخه دو");

        var versions = await service.ListVersionsAsync(department.DepartmentId);
        Assert.Equal(new[] { 2, 1 }, versions.Select(item => item.VersionNumber).ToArray());
        Assert.Equal(OrgChartVersionStatus.Approved, versions[0].Status);
        Assert.Equal(OrgChartVersionStatus.Superseded, versions[1].Status);
        Assert.Equal("توسعه‌دهنده ارشد", Assert.Single((await service.GetApprovedAsync(department.DepartmentId))!.Seats).Title);
        Assert.Equal(OrgChartVersionStatus.Superseded, (await service.GetVersionAsync(approved.Version.VersionId))!.Version.Status);
        Assert.Equal("توسعه‌دهنده", Assert.Single((await service.GetVersionAsync(approved.Version.VersionId))!.Seats).Title);
        Assert.Equal(next.Version.VersionId, versions[0].VersionId);
    }

    [Fact]
    public async Task Vacancy_UsesLiveOccupant_AndNeverStoredOnTheVersion()
    {
        var parent = await CreateDepartmentAsync("ستاد");
        var child = await CreateDepartmentAsync("زیرستاد", parent.DepartmentId);
        var employeeId = await SeedEmployeeAsync("مینا", "کاظمی", parent.DepartmentId);
        var service = Charts();

        var parentDraft = await service.OpenDraftAsync(parent.DepartmentId);
        var occupiedId = Guid.NewGuid();
        var vacantId = Guid.NewGuid();
        parentDraft = await service.SaveDraftAsync(parentDraft.Version.VersionId, parentDraft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = occupiedId, Title = "مدیر ستاد" },
            new OrgChartSeat { SeatId = vacantId, Title = "کارشناس ستاد", ReportsToSeatId = occupiedId }
        });
        await service.ApproveAsync(parentDraft.Version.VersionId, parentDraft.Version.ConcurrencyToken, null);
        await new OrgPositionService(_store.Factory()).AssignAsync(occupiedId, employeeId);

        var childDraft = await service.OpenDraftAsync(child.DepartmentId);
        childDraft = await service.SaveDraftAsync(childDraft.Version.VersionId, childDraft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = Guid.NewGuid(), Title = "کارشناس زیرستاد" }
        });
        await service.ApproveAsync(childDraft.Version.VersionId, childDraft.Version.ConcurrencyToken, null);

        var approved = await service.GetApprovedAsync(parent.DepartmentId);
        Assert.Equal(employeeId, approved!.Seats.Single(seat => seat.SeatId == occupiedId).OccupantEmployeeId);
        Assert.True(approved.Seats.Single(seat => seat.SeatId == vacantId).IsVacant);

        var parentOnly = await service.ListVacanciesAsync(parent.DepartmentId, includeSubDepartments: false);
        Assert.Equal(vacantId, Assert.Single(parentOnly).SeatId);
        Assert.Equal("مدیر ستاد", parentOnly[0].ReportsToTitle);

        var withChildren = await service.ListVacanciesAsync(parent.DepartmentId, includeSubDepartments: true);
        Assert.Equal(2, withChildren.Count);

        var summary = await service.GetVacancySummaryAsync();
        var parentRow = summary.Single(item => item.DepartmentId == parent.DepartmentId);
        Assert.True(parentRow.HasApprovedChart);
        Assert.Equal(2, parentRow.ApprovedSeats);
        Assert.Equal(1, parentRow.VacantSeats);

        await new OrgPositionService(_store.Factory()).UnassignAsync(occupiedId);
        var after = await service.GetApprovedAsync(parent.DepartmentId);
        Assert.True(after!.Seats.Single(seat => seat.SeatId == occupiedId).IsVacant);
    }

    [Fact]
    public async Task DirectDelete_OfApprovedSeat_IsRejected_AndHistorySurvivesUnapprovedDelete()
    {
        var department = await CreateDepartmentAsync("پشتیبانی");
        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        var approvedSeat = Guid.NewGuid();
        draft = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = approvedSeat, Title = "پشتیبان" }
        });
        var approved = await service.ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null);

        var positions = new OrgPositionService(_store.Factory());
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() => positions.DeleteAsync(approvedSeat));
        Assert.Equal(ApprovedOrgChartService.ApprovedSeatDeleteMessage, blocked.Message);

        var extra = await positions.CreateAsync(new OrgPositionRecord
        {
            DepartmentId = department.DepartmentId,
            Title = "موقت",
            IsActive = true
        });
        var historyDraft = await service.OpenDraftAsync(department.DepartmentId);
        historyDraft = await service.SaveDraftAsync(historyDraft.Version.VersionId, historyDraft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = approvedSeat, Title = "پشتیبان" },
            new OrgChartSeat { SeatId = extra.Id, Title = "موقت" }
        });
        await service.DiscardDraftAsync(historyDraft.Version.VersionId, historyDraft.Version.ConcurrencyToken);

        Assert.True(await positions.DeleteAsync(extra.Id));
        var stillApproved = await service.GetVersionAsync(approved.Version.VersionId);
        Assert.Equal(approvedSeat, Assert.Single(stillApproved!.Seats).SeatId);
        await using var db = _store.Open();
        Assert.False(await db.OrgPositions.AnyAsync(item => item.Id == extra.Id));
    }

    [Fact]
    public async Task Drafting_RequiresDepartmentWrite_Approval_RequiresApproveChart()
    {
        var department = await CreateDepartmentAsync("دسترسی");
        SignIn(AppRoles.Hr);
        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        draft = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = Guid.NewGuid(), Title = "کارشناس" }
        });

        var hrApprove = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, null));
        Assert.Equal(PermissionService.DeniedMessage, hrApprove.Message);

        var managerEmployee = await SeedEmployeeAsync("مدیر", "واحد", department.DepartmentId);
        await using (var db = _store.Open())
        {
            var row = await db.Departments.SingleAsync(item => item.DepartmentId == department.DepartmentId);
            row.ManagerEmployeeId = managerEmployee;
            var userId = Guid.NewGuid();
            db.AppUsers.Add(new AppUser
            {
                AppUserId = userId,
                Username = "dept-manager-" + Next(),
                DisplayName = "مدیر واحد",
                EmployeeId = managerEmployee,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            AuthSession.SignIn(new CurrentUser
            {
                UserId = userId,
                Username = "dept-manager",
                DisplayName = "مدیر واحد",
                EmployeeId = managerEmployee,
                Roles = new[] { AppRoles.DepartmentManager }
            });
        }

        var managerDraft = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.OpenDraftAsync(department.DepartmentId));
        Assert.Equal(PermissionService.DeniedMessage, managerDraft.Message);

        var approved = await service.ApproveAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, "مدیر");
        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);

        SignIn(AppRoles.Viewer);
        var visible = await service.GetApprovedAsync(department.DepartmentId);
        Assert.NotNull(visible);
        var viewerWrite = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.OpenDraftAsync(department.DepartmentId));
        Assert.Equal(PermissionService.DeniedMessage, viewerWrite.Message);
    }

    [Fact]
    public async Task DiscardDraft_RemovesOnlyTheOpenDraft()
    {
        var department = await CreateDepartmentAsync("دورریز");
        var service = Charts();
        var draft = await service.OpenDraftAsync(department.DepartmentId);
        await service.DiscardDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken);
        Assert.Null(await service.GetDraftAsync(department.DepartmentId));
        Assert.Empty(await service.ListVersionsAsync(department.DepartmentId));
    }

    [Fact]
    public void UpgradeAndDbScripts_ContainIdempotentAdditiveApprovedOrgChartSchema()
    {
        var root = FindRepoRoot();
        var dbDir = Path.Combine(root, "HR", "DB");
        var sqlFiles = Directory.GetFiles(dbDir, "*.sql").Select(Path.GetFileName).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "DbScript.sql", "DbUpgrade.sql" }, sqlFiles);

        var upgradeScript = File.ReadAllText(Path.Combine(dbDir, "DbUpgrade.sql"));
        Assert.Contains("dbo.OrgChartVersion", upgradeScript, StringComparison.Ordinal);
        Assert.Contains("dbo.OrgChartVersionSeat", upgradeScript, StringComparison.Ordinal);
        Assert.Contains("UX_OrgChartVersion_DepartmentDraft", upgradeScript, StringComparison.Ordinal);
        Assert.Contains("UX_OrgChartVersion_DepartmentApproved", upgradeScript, StringComparison.Ordinal);
        Assert.Contains("WHERE [Status] = 0", upgradeScript, StringComparison.Ordinal);
        Assert.Contains("WHERE [Status] = 1", upgradeScript, StringComparison.Ordinal);
        Assert.Contains("SET ANSI_NULLS ON", upgradeScript, StringComparison.Ordinal);
        Assert.Contains("SET QUOTED_IDENTIFIER ON", upgradeScript, StringComparison.Ordinal);
        var firstGo = upgradeScript.IndexOf("\nGO", StringComparison.Ordinal);
        Assert.True(firstGo > 0);
        var firstBatch = upgradeScript[..firstGo];
        Assert.Contains("SET ANSI_NULLS ON", firstBatch, StringComparison.Ordinal);
        Assert.Contains("SET QUOTED_IDENTIFIER ON", firstBatch, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE", firstBatch, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP TABLE", SqlFixtureSafety.StripComments(upgradeScript), StringComparison.OrdinalIgnoreCase);

        var dbScript = File.ReadAllText(Path.Combine(dbDir, "DbScript.sql"));
        Assert.Contains("CREATE TABLE [dbo].[OrgChartVersion]", dbScript, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE [dbo].[OrgChartVersionSeat]", dbScript, StringComparison.Ordinal);
        Assert.Contains("UX_OrgChartVersion_DepartmentDraft", dbScript, StringComparison.Ordinal);
        Assert.Contains("UX_OrgChartVersion_DepartmentApproved", dbScript, StringComparison.Ordinal);
        Assert.Contains("interface IApprovedOrgChartService", File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Org", "ApprovedChartContracts.cs")));
    }

    private ApprovedOrgChartService Charts() => new(_store.Factory());

    private async Task<Department> CreateDepartmentAsync(string title, short? parentId = null)
    {
        await using var db = _store.Open();
        var department = new Department
        {
            Title = title + "-" + Next(),
            ParentDepartmentId = parentId,
            IsActive = true
        };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return department;
    }

    private async Task<Guid> SeedJobProfileAsync(string title, bool isActive)
    {
        await using var db = _store.Open();
        var profile = new JobProfile
        {
            Id = Guid.NewGuid(),
            Code = "JP-" + Next(),
            Title = title,
            IsActive = isActive,
            CreatedAt = DateTime.UtcNow
        };
        db.JobProfiles.Add(profile);
        await db.SaveChangesAsync();
        return profile.Id;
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

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short departmentId)
    {
        await using var db = _store.Open();
        var seq = Next();
        var employee = SqlitePersonnelStore.NewEmployee($"420000{seq:D4}", $"chart-{seq}@example.com");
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
            PersonnelCode = "C-" + seq,
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private int Next() => ++_seq;

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed class RejectingFactory : IDbContextFactory<PersonnelDbContext>
    {
        public int CreateCalls { get; private set; }

        public PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            throw new InvalidOperationException("زمینه نباید برای خواندن بدون ورود ساخته شود.");
        }
    }
}
