using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationCyclesWorkspaceServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private EvaluationCyclesWorkspaceService _workspace = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new EvaluationCyclesWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void ValidateDraft_RejectsMissingFieldsInvalidDatesAndClosedStatus()
    {
        Assert.Equal(EvaluationCyclesWorkspaceService.MissingCodeMessage, EvaluationCyclesWorkspaceService.ValidateDraft(null));
        Assert.Equal(EvaluationCyclesWorkspaceService.MissingCodeMessage, EvaluationCyclesWorkspaceService.ValidateDraft(new EvaluationCycleFormDraft
        {
            Title = "دوره بهاره",
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 6, 1)
        }));
        Assert.Equal(EvaluationCyclesWorkspaceService.CodeTooLongMessage, EvaluationCyclesWorkspaceService.ValidateDraft(Draft(
            new string('a', EvaluationCyclesWorkspaceService.MaxCodeLength + 1), "عنوان")));
        Assert.Equal(EvaluationCyclesWorkspaceService.MissingTitleMessage, EvaluationCyclesWorkspaceService.ValidateDraft(new EvaluationCycleFormDraft
        {
            Code = "CYC-1",
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 6, 1)
        }));
        Assert.Equal(EvaluationCyclesWorkspaceService.MissingStartDateMessage, EvaluationCyclesWorkspaceService.ValidateDraft(new EvaluationCycleFormDraft
        {
            Code = "CYC-1",
            Title = "دوره",
            EndDate = new DateTime(2026, 6, 1)
        }));
        Assert.Equal(EvaluationCyclesWorkspaceService.MissingEndDateMessage, EvaluationCyclesWorkspaceService.ValidateDraft(new EvaluationCycleFormDraft
        {
            Code = "CYC-1",
            Title = "دوره",
            StartDate = new DateTime(2026, 3, 1)
        }));
        Assert.Equal(EvaluationCyclesWorkspaceService.InvalidDatesMessage, EvaluationCyclesWorkspaceService.ValidateDraft(new EvaluationCycleFormDraft
        {
            Code = "CYC-1",
            Title = "دوره",
            StartDate = new DateTime(2026, 6, 2),
            EndDate = new DateTime(2026, 6, 1)
        }));
        Assert.Equal(EvaluationCyclesWorkspaceService.ClosedCycleMessage, EvaluationCyclesWorkspaceService.ValidateDraft(new EvaluationCycleFormDraft
        {
            Code = "CYC-1",
            Title = "دوره",
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 6, 1),
            Status = EvaluationCycleStatuses.Closed
        }));
        Assert.Equal(EvaluationCyclesWorkspaceService.InvalidStatusMessage, EvaluationCyclesWorkspaceService.ValidateDraft(new EvaluationCycleFormDraft
        {
            Code = "CYC-1",
            Title = "دوره",
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 6, 1),
            Status = "Paused"
        }));
        Assert.Null(EvaluationCyclesWorkspaceService.ValidateDraft(Draft("CYC-1", "دوره بهاره")));
        Assert.Equal("پیش‌نویس", EvaluationCycleUiLabels.Status(EvaluationCycleStatuses.Planned));
        Assert.Equal("فعال", EvaluationCycleUiLabels.Status(EvaluationCycleStatuses.Active));
        Assert.Equal("بسته‌شده", EvaluationCycleUiLabels.Status(EvaluationCycleStatuses.Closed));
        Assert.Equal("۱۲", EvaluationCycleUiLabels.ToPersianDigits(12));
        Assert.Equal(EvaluationCycleStatuses.Planned, EvaluationCycleUiLabels.StatusValue("پیش‌نویس"));
        Assert.Contains(EvaluationCycleStatuses.Active, EvaluationCycleUiLabels.AllowedNextStatuses(EvaluationCycleStatuses.Planned));
        Assert.Empty(EvaluationCycleUiLabels.AllowedNextStatuses(EvaluationCycleStatuses.Closed));
        Assert.Equal("فصلی", EvaluationCycleUiLabels.PeriodKind(new DateTime(2026, 3, 1), new DateTime(2026, 6, 1)));
    }

    [Fact]
    public async Task LoadList_AppliesSearchAndStatusFiltersAndComputesMetrics()
    {
        await _workspace.CreateAsync(Draft("CYC-SPRING", "دوره بهاره", EvaluationCycleStatuses.Active, new DateTime(2026, 3, 1), new DateTime(2026, 6, 1)));
        await _workspace.CreateAsync(Draft("CYC-FALL", "دوره پاییزه", EvaluationCycleStatuses.Planned, new DateTime(2026, 9, 1), new DateTime(2026, 12, 1)));
        var closed = await _workspace.CreateAsync(Draft("CYC-OLD", "دوره قدیمی", EvaluationCycleStatuses.Planned, new DateTime(2025, 1, 1), new DateTime(2025, 3, 1)));
        await _workspace.CloseAsync(closed.Id);

        var all = await _workspace.LoadListAsync();
        Assert.True(all.CanManage);
        Assert.False(all.CatalogIsEmpty);
        Assert.Equal(3, all.Metrics.Total);
        Assert.Equal(1, all.Metrics.Active);
        Assert.Equal(1, all.Metrics.Planned);
        Assert.Equal(1, all.Metrics.Closed);
        Assert.Equal("۳", all.Metrics.TotalLabel);
        Assert.Equal(3, all.Cycles.Count);
        Assert.Equal(2, all.FormStatuses.Count);

        var active = await _workspace.LoadListAsync(new EvaluationCycleListFilter { Status = EvaluationCycleUiLabels.ActiveFilter });
        Assert.Equal("CYC-SPRING", Assert.Single(active.Cycles).Code);
        Assert.Equal("فعال", active.Cycles[0].StatusLabel);
        Assert.False(active.Cycles[0].CanActivate);
        Assert.True(active.Cycles[0].CanClose);

        var planned = await _workspace.LoadListAsync(new EvaluationCycleListFilter { Status = EvaluationCycleStatuses.Planned });
        var plannedRow = Assert.Single(planned.Cycles);
        Assert.Equal("CYC-FALL", plannedRow.Code);
        Assert.True(plannedRow.CanActivate);
        Assert.Equal("#FBBF24", plannedRow.StatusBorder);

        var closedRows = await _workspace.LoadListAsync(new EvaluationCycleListFilter { Status = EvaluationCycleUiLabels.ClosedFilter });
        var closedRow = Assert.Single(closedRows.Cycles);
        Assert.Equal("CYC-OLD", closedRow.Code);
        Assert.False(closedRow.CanEdit);
        Assert.False(closedRow.CanClose);

        var search = await _workspace.LoadListAsync(new EvaluationCycleListFilter { SearchText = "پاییزه" });
        Assert.Equal("دوره پاییزه", Assert.Single(search.Cycles).Title);
        Assert.Contains("فصلی", search.Cycles[0].PeriodPreview);
    }

    [Fact]
    public async Task CreateUpdateActivateAndClose_RoundTripWorkspace()
    {
        var created = await _workspace.CreateAsync(new EvaluationCycleFormDraft
        {
            Code = "  CYC-2026  ",
            Title = " دوره بهاره ",
            StartDate = new DateTime(2026, 3, 1, 8, 0, 0),
            EndDate = new DateTime(2026, 6, 1, 18, 0, 0),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        Assert.Equal("CYC-2026", created.Code);
        Assert.Equal("دوره بهاره", created.Title);
        Assert.Equal(EvaluationCycleStatuses.Planned, created.Status);

        var updated = await _workspace.UpdateAsync(new EvaluationCycleFormDraft
        {
            Id = created.Id,
            Code = "CYC-2026",
            Title = "دوره بهاره ویرایش",
            StartDate = new DateTime(2026, 3, 2),
            EndDate = new DateTime(2026, 6, 15),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        Assert.Equal("دوره بهاره ویرایش", updated.Title);

        var activated = await _workspace.ActivateAsync(created.Id);
        Assert.Equal(EvaluationCycleStatuses.Active, activated.Status);
        Assert.True(activated.IsActive);

        var alreadyActive = await Assert.ThrowsAsync<InvalidOperationException>(() => _workspace.ActivateAsync(created.Id));
        Assert.Equal(EvaluationCyclesWorkspaceService.AlreadyActiveMessage, alreadyActive.Message);

        var reverted = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.TransitionAsync(created.Id, EvaluationCycleStatuses.Planned));
        Assert.Equal(EvaluationCycleLifecycleService.IllegalTransitionMessage, reverted.Message);

        var closed = await _workspace.TransitionAsync(created.Id, EvaluationCycleUiLabels.ClosedFilter);
        Assert.Equal(EvaluationCycleStatuses.Closed, closed.Status);
        Assert.False(closed.IsActive);

        var snapshot = await _workspace.LoadListAsync(new EvaluationCycleListFilter { Status = EvaluationCycleUiLabels.ClosedFilter });
        var row = Assert.Single(snapshot.Cycles);
        Assert.Equal("دوره بهاره ویرایش", row.Title);
        Assert.Equal("#475569", row.StatusBorder);

        var closedActivate = await Assert.ThrowsAsync<InvalidOperationException>(() => _workspace.ActivateAsync(created.Id));
        Assert.Equal(EvaluationCyclesWorkspaceService.ClosedActivateMessage, closedActivate.Message);

        var closedUpdate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.UpdateAsync(Draft("CYC-2026", "پس از بستن", EvaluationCycleStatuses.Planned, id: created.Id)));
        Assert.Equal(EvaluationCycleService.ClosedCycleMessage, closedUpdate.Message);
    }

    [Fact]
    public async Task Create_RejectsDuplicateCode()
    {
        await _workspace.CreateAsync(Draft("DUP-1", "اول"));
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.CreateAsync(Draft("DUP-1", "دوم")));
        Assert.Equal(EvaluationCycleService.DuplicateCodeMessage, duplicate.Message);
    }

    [Fact]
    public async Task EmptyCatalog_ReportsEmptySnapshot()
    {
        var snapshot = await _workspace.LoadListAsync();
        Assert.True(snapshot.CatalogIsEmpty);
        Assert.Equal(0, snapshot.Metrics.Total);
        Assert.Empty(snapshot.Cycles);
        Assert.Equal(2, snapshot.FormStatuses.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task Writes_RequirePeopleManagement_AndReadsRejectSignedOut(string? role)
    {
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.CreateAsync(Draft("blocked", "ممنوع")));
        var update = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.UpdateAsync(Draft("blocked", "ممنوع", id: Guid.NewGuid())));
        var activate = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.ActivateAsync(Guid.NewGuid()));
        var close = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.CloseAsync(Guid.NewGuid()));
        var transition = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.TransitionAsync(Guid.NewGuid(), EvaluationCycleStatuses.Active));

        if (role == null)
        {
            Assert.Equal(SignInRequired, create.Message);
            Assert.Equal(SignInRequired, update.Message);
            Assert.Equal(SignInRequired, activate.Message);
            Assert.Equal(SignInRequired, close.Message);
            Assert.Equal(SignInRequired, transition.Message);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadListAsync());
        }
        else
        {
            Assert.Equal(PeopleDenied, create.Message);
            Assert.Equal(PeopleDenied, update.Message);
            Assert.Equal(PeopleDenied, activate.Message);
            Assert.Equal(PeopleDenied, close.Message);
            Assert.Equal(PeopleDenied, transition.Message);
            var snapshot = await _workspace.LoadListAsync();
            Assert.False(snapshot.CanManage);
            Assert.True(snapshot.CatalogIsEmpty);
        }
    }

    [Fact]
    public async Task Viewer_CanReadCyclesWithoutManageActions()
    {
        await _workspace.CreateAsync(Draft("CYC-VIEW", "دوره مشاهده", EvaluationCycleStatuses.Active));
        SignIn(AppRoles.Viewer);

        var snapshot = await _workspace.LoadListAsync();
        Assert.False(snapshot.CanManage);
        var row = Assert.Single(snapshot.Cycles);
        Assert.False(row.CanManage);
        Assert.False(row.CanEdit);
        Assert.False(row.CanActivate);
        Assert.False(row.CanClose);
        Assert.Equal("دوره مشاهده", row.Title);
    }

    [Fact]
    public void Constructor_RejectsNullFactory()
        => Assert.Throws<ArgumentNullException>(() => new EvaluationCyclesWorkspaceService(null!));

    private static EvaluationCycleFormDraft Draft(
        string code,
        string title,
        string status = EvaluationCycleStatuses.Planned,
        DateTime? start = null,
        DateTime? end = null,
        Guid? id = null)
        => new()
        {
            Id = id ?? Guid.Empty,
            Code = code,
            Title = title,
            StartDate = start ?? new DateTime(2026, 1, 1),
            EndDate = end ?? new DateTime(2026, 3, 31),
            Status = status,
            IsActive = true
        };

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
