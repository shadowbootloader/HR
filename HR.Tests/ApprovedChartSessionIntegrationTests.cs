using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ApprovedChartSessionIntegrationTests : IAsyncLifetime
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
    public async Task RealService_SessionEditsSaveApproveVacanciesAndHistory()
    {
        var department = await CreateDepartmentAsync("عملیات");
        var service = ApprovedChartComposition.CreateService(_store.Factory());
        Assert.IsType<ApprovedOrgChartService>(service);

        var opened = await service.OpenDraftAsync(department.DepartmentId);
        var session = new ApprovedChartSession();
        session.Load(opened, readOnly: false);

        var root = session.AddRoot("مدیر عملیات", null, null, "ریشه");
        var child = session.AddChild(root, "کارشناس عملیات", null, null, null);
        session.SelectedSeatId = child;
        session.EditSelected("کارشناس ارشد عملیات", null, null, "شرح پست");
        Assert.True(session.IsDirty);
        Assert.True(session.CanUndo);

        var saved = await service.SaveDraftAsync(
            session.Document!.Version.VersionId,
            session.Document.Version.ConcurrencyToken,
            session.SnapshotSeats());
        session.MarkSaved(saved);
        Assert.False(session.IsDirty);
        Assert.Equal(2, saved.Seats.Count);
        Assert.Contains(saved.Seats, seat => seat.Title == "کارشناس ارشد عملیات");

        var approved = await service.ApproveAsync(saved.Version.VersionId, saved.Version.ConcurrencyToken, "یکپارچه");
        session.Load(approved, readOnly: true);
        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);
        Assert.Equal("یکپارچه", approved.Version.ApprovalNote);

        var history = await service.ListVersionsAsync(department.DepartmentId);
        Assert.Contains(history, item => item.VersionId == approved.Version.VersionId && item.Status == OrgChartVersionStatus.Approved);

        var vacancies = await service.ListVacanciesAsync(department.DepartmentId);
        Assert.Equal(2, vacancies.Count);
        Assert.All(vacancies, row => Assert.Equal(department.DepartmentId, row.DepartmentId));

        var summary = await service.GetVacancySummaryAsync();
        var board = ApprovedChartVacancy.BuildBoard(summary, vacancies);
        var card = Assert.Single(board.Departments, item => item.DepartmentId == department.DepartmentId);
        Assert.True(card.HasApprovedChart);
        Assert.Equal(2, card.VacantSeats);
        Assert.Contains("خالی", card.CountLabel);

        var vacantOnly = ApprovedChartVacancy.FilterSeatsVacantOnly(
            approved.Seats.Select(ApprovedChartSeatDraft.From).ToList());
        Assert.Equal(2, vacantOnly.Count);
    }

    [Fact]
    public async Task RealService_DepartmentWithoutApprovedChart_IsNotCountedAsZero()
    {
        var withChart = await CreateDepartmentAsync("دارای چارت");
        var withoutChart = await CreateDepartmentAsync("بدون چارت");
        var service = ApprovedChartComposition.CreateService(_store.Factory());
        var draft = await service.OpenDraftAsync(withChart.DepartmentId);
        var saved = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = Guid.NewGuid(), Title = "کارشناس" }
        });
        await service.ApproveAsync(saved.Version.VersionId, saved.Version.ConcurrencyToken, null);

        var board = ApprovedChartVacancy.BuildBoard(
            await service.GetVacancySummaryAsync(),
            await service.ListVacanciesAsync());
        var missing = Assert.Single(board.Departments, item => item.DepartmentId == withoutChart.DepartmentId);
        Assert.False(missing.HasApprovedChart);
        Assert.Equal(ApprovedChartVacancy.MissingApprovedChartLabel, missing.CountLabel);
        Assert.True(board.DepartmentsWithoutApprovedChart >= 1);
    }

    private async Task<Department> CreateDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var department = new Department
        {
            Title = title + "-" + Next(),
            IsActive = true
        };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department;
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
}
