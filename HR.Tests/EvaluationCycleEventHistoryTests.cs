using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-M05 cycle event history and in-app notices. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvaluationCycleEventHistoryTests : IAsyncLifetime
{
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";
    private const string Denied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";

    private SqlitePersonnelStore _store = null!;
    private EvaluationCycleService _cycles = null!;
    private EvaluationCyclesWorkspaceService _workspace = null!;
    private EvaluationCycleEventReader _reader = null!;
    private NineBoxTalentService _talent = null!;
    private RecommendationsWorkspaceService _recommendations = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        var factory = _store.Factory();
        _cycles = new EvaluationCycleService(factory);
        _workspace = new EvaluationCyclesWorkspaceService(factory);
        _reader = new EvaluationCycleEventReader(factory);
        _talent = new NineBoxTalentService(factory);
        _recommendations = new RecommendationsWorkspaceService(factory);
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task CreateActivateCloseAndStatusUpdate_EachAddExactlyOneEvent()
    {
        var created = await _workspace.CreateAsync(Draft("EVT-1", "دوره رویداد"));
        var afterCreate = Assert.Single(await EventsAsync(created.Id));
        Assert.Null(afterCreate.FromStatus);
        Assert.Equal(EvaluationCycleStatuses.Planned, afterCreate.ToStatus);
        Assert.Null(afterCreate.Reason);
        Assert.Equal(AuthSession.ActorName, afterCreate.Actor);
        Assert.True(afterCreate.OccurredAt <= DateTime.UtcNow.AddMinutes(1));
        Assert.True(afterCreate.OccurredAt >= DateTime.UtcNow.AddMinutes(-5));

        await _workspace.ActivateAsync(created.Id);
        var afterActivate = await EventsAsync(created.Id);
        Assert.Equal(2, afterActivate.Count);
        Assert.Equal(EvaluationCycleStatuses.Planned, afterActivate[0].FromStatus);
        Assert.Equal(EvaluationCycleStatuses.Active, afterActivate[0].ToStatus);

        var reopen = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.UpdateAsync(Draft("EVT-1", "دوره رویداد", EvaluationCycleStatuses.Planned, created.Id)));
        Assert.Equal(EvaluationCycleLifecycleService.IllegalTransitionMessage, reopen.Message);
        Assert.Equal(2, (await EventsAsync(created.Id)).Count);

        await _workspace.CloseAsync(created.Id);
        var afterClose = await EventsAsync(created.Id);
        Assert.Equal(3, afterClose.Count);
        Assert.Equal(EvaluationCycleStatuses.Active, afterClose[0].FromStatus);
        Assert.Equal(EvaluationCycleStatuses.Closed, afterClose[0].ToStatus);
        Assert.All(afterClose, item => Assert.Null(item.Reason));
    }

    [Fact]
    public async Task PlainEditsRefusedCallsAndFailedSaves_AddNoEvent()
    {
        var created = await _cycles.CreateCycleAsync(Sample("EVT-EDIT", "عنوان اول"));
        Assert.Single(await EventsAsync(created.Id));

        await _cycles.UpdateCycleAsync(new EvaluationCycleRecord
        {
            Id = created.Id,
            Code = "EVT-EDIT-2",
            Title = "عنوان دوم",
            StartDate = new DateTime(2026, 2, 1),
            EndDate = new DateTime(2026, 4, 1),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        Assert.Single(await EventsAsync(created.Id));

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _cycles.CreateCycleAsync(Sample("EVT-EDIT-2", "تکراری")));
        Assert.Equal(EvaluationCycleService.DuplicateCodeMessage, duplicate.Message);

        SignIn(AppRoles.Viewer);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _cycles.CreateCycleAsync(Sample("EVT-DENY", "ممنوع")));
        SignIn(AppRoles.Hr);

        await _cycles.CloseCycleAsync(created.Id);
        Assert.Equal(2, (await EventsAsync(created.Id)).Count);
        var secondClose = await Assert.ThrowsAsync<InvalidOperationException>(() => _cycles.CloseCycleAsync(created.Id));
        Assert.Equal(EvaluationCycleService.AlreadyClosedMessage, secondClose.Message);
        Assert.Equal(2, (await EventsAsync(created.Id)).Count);

        var fail = new FailOnSaveChangesInterceptor(1);
        var failing = new EvaluationCycleService(_store.Factory(fail));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failing.CreateCycleAsync(Sample("EVT-FAIL", "ناموفق")));

        await using var db = _store.Open();
        Assert.False(await db.EvaluationCycles.AnyAsync(item => item.Code == "EVT-FAIL"));
        Assert.False(await db.EvaluationCycleEvents.AnyAsync(item => item.ToStatus == EvaluationCycleStatuses.Planned
            && item.EvaluationCycleId != created.Id));
        Assert.Equal(2, await db.EvaluationCycleEvents.CountAsync());
    }

    [Fact]
    public async Task FailedUpdateSave_LeavesCycleAndEventsUnchanged()
    {
        var created = await _cycles.CreateCycleAsync(Sample("EVT-UPD-FAIL", "قبل"));
        var fail = new FailOnSaveChangesInterceptor(1);
        var failing = new EvaluationCycleService(_store.Factory(fail));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failing.UpdateCycleAsync(new EvaluationCycleRecord
            {
                Id = created.Id,
                Code = "EVT-UPD-FAIL",
                Title = "بعد",
                StartDate = created.StartDate,
                EndDate = created.EndDate,
                Status = EvaluationCycleStatuses.Active,
                IsActive = true
            }));

        await using var db = _store.Open();
        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == created.Id);
        Assert.Equal("قبل", cycle.Title);
        Assert.Equal(EvaluationCycleStatuses.Planned, cycle.Status);
        Assert.Single(await db.EvaluationCycleEvents.Where(item => item.EvaluationCycleId == created.Id).ToListAsync());
    }

    [Fact]
    public async Task ActorName_IsCutToColumnLength()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr-long",
            DisplayName = new string('ن', 120),
            Roles = new[] { AppRoles.Hr }
        });

        var created = await _cycles.CreateCycleAsync(Sample("EVT-ACTOR", "بازیگر"));
        var row = Assert.Single(await EventsAsync(created.Id));
        Assert.Equal(100, row.Actor!.Length);
        Assert.Equal(new string('ن', 100), row.Actor);
    }

    [Theory]
    [InlineData(AppRoles.Admin, true)]
    [InlineData(AppRoles.Hr, true)]
    [InlineData(AppRoles.DepartmentManager, false)]
    [InlineData(AppRoles.Viewer, false)]
    public async Task DefaultRoles_CanReadHistory_ActorOnlyWithWrite(string role, bool canSeeActor)
    {
        var created = await _cycles.CreateCycleAsync(Sample("EVT-ROLE-" + role, "نقش " + role));
        SignIn(role);

        var history = await _reader.LoadHistoryAsync(created.Id);
        var notices = await _reader.LoadRecentChangesAsync();
        var historyRow = Assert.Single(history.Events);
        var noticeRow = Assert.Single(notices.Notices);
        Assert.Equal(created.Id, historyRow.EvaluationCycleId);
        Assert.Equal("نقش " + role, noticeRow.CycleTitle);
        if (canSeeActor)
        {
            Assert.False(string.IsNullOrWhiteSpace(historyRow.Actor));
            Assert.Equal(historyRow.Actor, noticeRow.Actor);
            Assert.True(historyRow.ShowActor);
        }
        else
        {
            Assert.Null(historyRow.Actor);
            Assert.Null(noticeRow.Actor);
            Assert.Null(historyRow.ActorLabel);
            Assert.False(historyRow.ShowActor);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Employee)]
    public async Task Reads_RejectSignedOutAndAccountsWithoutCycleRead(string? role)
    {
        var created = await _cycles.CreateCycleAsync(Sample("EVT-AUTH", "دسترسی"));
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var history = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _reader.LoadHistoryAsync(created.Id));
        var notices = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _reader.LoadRecentChangesAsync());
        if (role == null)
        {
            Assert.Equal(SignInRequired, history.Message);
            Assert.Equal(SignInRequired, notices.Message);
        }
        else
        {
            Assert.Equal(Denied, history.Message);
            Assert.Equal(Denied, notices.Message);
        }
    }

    [Fact]
    public async Task CustomAccountWithoutCycleRead_IsRefused()
    {
        var created = await _cycles.CreateCycleAsync(Sample("EVT-CUSTOM", "سفارشی"));
        var userId = Guid.NewGuid();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "custom-cycle",
            DisplayName = "حساب سفارشی",
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.DashboardSelf }, lastAdminSafety: false);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _reader.LoadHistoryAsync(created.Id));
        Assert.Equal(Denied, denied.Message);
    }

    [Fact]
    public async Task PermissionRemovedMidSession_IsRespected_AndActorFollowsWrite()
    {
        var created = await _cycles.CreateCycleAsync(Sample("EVT-MID", "میان نشست"));
        var userId = await SeedAccountAsync("cycle-refresh", AppRoles.Hr);
        await using (var schemaDb = _store.Open())
            await PermissionSchema.EnsureAsync(schemaDb);

        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "cycle-refresh",
            DisplayName = "منابع انسانی تازه‌سازی",
            Roles = new[] { AppRoles.Hr }
        });

        var before = await _reader.LoadHistoryAsync(created.Id);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(before.Events).Actor));

        await using (var db = _store.Open())
        {
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                Id = Guid.NewGuid(),
                AppUserId = userId,
                PermissionKey = PermissionKeys.EvaluationCyclesWrite,
                Effect = PermissionOverrideEffects.Deny,
                UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var withoutWrite = Assert.Single((await _reader.LoadHistoryAsync(created.Id)).Events);
        Assert.Null(withoutWrite.Actor);

        await using (var db = _store.Open())
        {
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                Id = Guid.NewGuid(),
                AppUserId = userId,
                PermissionKey = PermissionKeys.EvaluationCyclesRead,
                Effect = PermissionOverrideEffects.Deny,
                UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _reader.LoadHistoryAsync(created.Id));
        Assert.Equal(Denied, denied.Message);
    }

    [Fact]
    public async Task HistoryAndNotices_AreNewestFirst_Limited_AndStableWhenTimesMatch()
    {
        var cycle = await SeedCycleWithoutEventsAsync("LIM", "چرخه سقف");
        var stamp = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        var ids = new List<Guid>();
        await using (var db = _store.Open())
        {
            for (var i = 0; i < EvaluationCycleEventReader.HistoryLimit + 5; i++)
            {
                var id = Guid.Parse($"aaaaaaaa-aaaa-aaaa-aaaa-{i:D12}");
                ids.Add(id);
                db.EvaluationCycleEvents.Add(new EvaluationCycleEvent
                {
                    Id = id,
                    EvaluationCycleId = cycle,
                    FromStatus = EvaluationCycleStatuses.Planned,
                    ToStatus = EvaluationCycleStatuses.Active,
                    Actor = "seed",
                    OccurredAt = stamp
                });
            }

            await db.SaveChangesAsync();
        }

        var history = await _reader.LoadHistoryAsync(cycle);
        var historyAgain = await _reader.LoadHistoryAsync(cycle);
        Assert.Equal(EvaluationCycleEventReader.HistoryLimit, history.Events.Count);
        Assert.Equal(history.Events.Select(item => item.Id), historyAgain.Events.Select(item => item.Id));
        Assert.All(history.Events, item => Assert.Contains(item.Id, ids));
        Assert.True(history.Events.Zip(history.Events.Skip(1), (left, right) => left.OccurredAt >= right.OccurredAt).All(item => item));

        var extra = await _cycles.CreateCycleAsync(Sample("LIM-NEW", "تازه‌تر"));
        var notices = await _reader.LoadRecentChangesAsync();
        Assert.True(notices.Notices.Count <= EvaluationCycleEventReader.NoticeLimit);
        Assert.Equal(extra.Id, notices.Notices[0].EvaluationCycleId);
        Assert.Equal("تازه‌تر", notices.Notices[0].CycleTitle);
    }

    [Fact]
    public async Task ReaderAndListQueryCounts_StayTheSame_ForFewAndManyRows()
    {
        var few = await _cycles.CreateCycleAsync(Sample("Q-FEW", "کم"));
        var fewHistory = await CountQueriesAsync(() => _reader.LoadHistoryAsync(few.Id));
        var fewNotices = await CountQueriesAsync(() => _reader.LoadRecentChangesAsync());
        var fewList = await CountQueriesAsync(() => _workspace.LoadListAsync());

        for (var i = 0; i < 8; i++)
        {
            var created = await _cycles.CreateCycleAsync(Sample("Q-MANY-" + i, "زیاد " + i));
            await _cycles.UpdateCycleAsync(new EvaluationCycleRecord
            {
                Id = created.Id,
                Code = created.Code,
                Title = created.Title,
                StartDate = created.StartDate,
                EndDate = created.EndDate,
                Status = EvaluationCycleStatuses.Active,
                IsActive = true
            });
        }

        var manyHistory = await CountQueriesAsync(() => _reader.LoadHistoryAsync(few.Id));
        var manyNotices = await CountQueriesAsync(() => _reader.LoadRecentChangesAsync());
        var manyList = await CountQueriesAsync(() => _workspace.LoadListAsync());
        Assert.Equal(fewHistory, manyHistory);
        Assert.Equal(fewNotices, manyNotices);
        Assert.Equal(fewList, manyList);

        var recorder = new RecordingInterceptor();
        await new EvaluationCyclesWorkspaceService(_store.Factory(recorder)).LoadListAsync();
        Assert.DoesNotContain(recorder.CommandTexts, sql => sql.Contains("EvaluationCycleEvent", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CycleWithoutEvents_ReportsNoHistoryRecorded()
    {
        var cycleId = await SeedCycleWithoutEventsAsync("OLD", "چرخه قدیمی");
        var history = await _reader.LoadHistoryAsync(cycleId);
        Assert.False(history.HistoryRecorded);
        Assert.Empty(history.Events);
        Assert.Equal(EvaluationCycleEventLabels.NoHistoryRecorded, history.EmptyLabel);
        Assert.DoesNotContain("تغییری رخ نداده", history.EmptyLabel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownMissingFields_AreLabeledUnknownOrNotRecorded()
    {
        var cycleId = await SeedCycleWithoutEventsAsync("UNK", "ناشناخته");
        await using (var db = _store.Open())
        {
            db.EvaluationCycleEvents.Add(new EvaluationCycleEvent
            {
                Id = Guid.NewGuid(),
                EvaluationCycleId = cycleId,
                FromStatus = "Paused",
                ToStatus = "",
                Reason = null,
                Actor = null,
                OccurredAt = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc)
            });
            await db.SaveChangesAsync();
        }

        var row = Assert.Single((await _reader.LoadHistoryAsync(cycleId)).Events);
        Assert.Equal(EvaluationCycleEventLabels.Unknown, row.FromStatusLabel);
        Assert.Equal(EvaluationCycleEventLabels.Unknown, row.ToStatusLabel);
        Assert.Equal(EvaluationCycleEventLabels.NotRecorded, row.ReasonLabel);
        Assert.Equal(EvaluationCycleEventLabels.NotRecorded, row.ActorLabel);
    }

    [Fact]
    public void ViewState_LateResultsSelectionChangeAccessLossErrorAndRefresh()
    {
        var state = new EvaluationCycleEventViewState();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var first = History(firstId, "اول");
        var second = History(secondId, "دوم");

        var firstGeneration = state.BeginHistoryLoad(firstId);
        var firstEpoch = state.AccessEpoch;
        var secondGeneration = state.BeginHistoryLoad(secondId);
        Assert.False(state.TryApplyHistory(firstGeneration, firstEpoch, firstId, first));
        Assert.Null(state.History);
        Assert.True(state.TryApplyHistory(secondGeneration, firstEpoch, secondId, second));
        Assert.Equal(secondId, state.History?.CycleId);

        var refresh = state.BeginHistoryLoad(secondId);
        Assert.True(state.KeepHistoryWhileLoading);
        Assert.Same(second, state.History);
        var updated = History(secondId, "تازه");
        Assert.True(state.TryApplyHistory(refresh, state.AccessEpoch, secondId, updated));
        Assert.Same(updated, state.History);

        var failed = state.BeginHistoryLoad(secondId);
        Assert.True(state.TryApplyHistoryError(failed, state.AccessEpoch, secondId, "خواندن سابقه انجام نشد."));
        Assert.Null(state.History);
        Assert.Equal("خواندن سابقه انجام نشد.", state.HistoryErrorText);

        var late = state.BeginHistoryLoad(secondId);
        var epochBeforeLoss = state.AccessEpoch;
        state.NoteAccessLost(Denied);
        Assert.False(state.TryApplyHistory(late, epochBeforeLoss, secondId, updated));
        Assert.Null(state.History);
        Assert.Equal(Denied, state.HistoryErrorText);
        Assert.Equal(Denied, state.NoticeErrorText);

        var noticeGeneration = state.BeginNoticeLoad();
        var notices = new EvaluationCycleNoticeSnapshot { Notices = updated.Events };
        Assert.True(state.TryApplyNotices(noticeGeneration, state.AccessEpoch, notices));
        var noticeRefresh = state.BeginNoticeLoad();
        Assert.True(state.KeepNoticesWhileLoading);
        Assert.Same(notices, state.Notices);
        Assert.True(state.TryApplyNoticeError(noticeRefresh, state.AccessEpoch, "اعلان انجام نشد."));
        Assert.Null(state.Notices);
        Assert.Equal("اعلان انجام نشد.", state.NoticeErrorText);
    }

    [Fact]
    public void LoadPlan_CountsHistoryAndNoticeLoadsPerTrigger()
    {
        var state = new EvaluationCycleEventViewState();

        var pageOpen = state.Plan(EvaluationCyclePageLoadTrigger.PageOpen);
        Assert.True(pageOpen.LoadList);
        Assert.Equal(1, pageOpen.NoticeLoadCount);
        Assert.Equal(0, pageOpen.HistoryLoadCount);

        var filter = state.Plan(EvaluationCyclePageLoadTrigger.FilterChange);
        Assert.True(filter.LoadList);
        Assert.Equal(0, filter.NoticeLoadCount);
        Assert.Equal(0, filter.HistoryLoadCount);

        var cycleId = Guid.NewGuid();
        state.SelectCycle(cycleId, "دوره انتخاب");
        var selection = state.Plan(EvaluationCyclePageLoadTrigger.Selection);
        Assert.False(selection.LoadList);
        Assert.Equal(0, selection.NoticeLoadCount);
        Assert.Equal(1, selection.HistoryLoadCount);

        var saved = state.Plan(EvaluationCyclePageLoadTrigger.SavedChange);
        Assert.True(saved.LoadList);
        Assert.Equal(1, saved.NoticeLoadCount);
        Assert.Equal(1, saved.HistoryLoadCount);

        state.ClearSelection();
        var savedWithoutSelection = state.Plan(EvaluationCyclePageLoadTrigger.SavedChange);
        Assert.Equal(1, savedWithoutSelection.NoticeLoadCount);
        Assert.Equal(0, savedWithoutSelection.HistoryLoadCount);
    }

    [Fact]
    public void QueuedReload_KeepsPendingNoticeAndHistoryRefresh()
    {
        var state = new EvaluationCycleEventViewState();
        var cycleId = Guid.NewGuid();

        state.Accumulate(state.Plan(EvaluationCyclePageLoadTrigger.PageOpen));
        Assert.True(state.ConsumePendingList());
        state.Accumulate(state.Plan(EvaluationCyclePageLoadTrigger.FilterChange));
        Assert.True(state.HasPendingWork);
        Assert.True(state.ConsumePendingList());
        var afterFilterQueue = state.ConsumePendingFollowUp();
        Assert.Equal(1, afterFilterQueue.NoticeLoadCount);
        Assert.Equal(0, afterFilterQueue.HistoryLoadCount);

        state.SelectCycle(cycleId, "دوره صف");
        state.Accumulate(state.Plan(EvaluationCyclePageLoadTrigger.PageOpen));
        Assert.True(state.ConsumePendingList());
        state.Accumulate(state.Plan(EvaluationCyclePageLoadTrigger.SavedChange));
        Assert.True(state.ConsumePendingList());
        var afterSavedQueue = state.ConsumePendingFollowUp();
        Assert.Equal(1, afterSavedQueue.NoticeLoadCount);
        Assert.Equal(1, afterSavedQueue.HistoryLoadCount);
        Assert.False(state.HasPendingWork);
    }

    [Fact]
    public void SelectedCycleTitle_FollowsSelectionRenameAndClear()
    {
        var state = new EvaluationCycleEventViewState();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        state.SelectCycle(first, "عنوان اول");
        Assert.Equal(first, state.SelectedCycleId);
        Assert.Equal("عنوان اول", state.SelectedCycleTitle);

        state.SelectCycle(second, "عنوان دوم");
        Assert.Equal(second, state.SelectedCycleId);
        Assert.Equal("عنوان دوم", state.SelectedCycleTitle);

        state.SyncSelectedTitle("عنوان دوم ویرایش");
        Assert.Equal("عنوان دوم ویرایش", state.SelectedCycleTitle);

        state.ClearSelection();
        Assert.Null(state.SelectedCycleId);
        Assert.Null(state.SelectedCycleTitle);
    }

    [Fact]
    public void SuccessfulListLoad_ClearsRefusalText_AndHintStaysHiddenWhileRefused()
    {
        var state = new EvaluationCycleEventViewState();
        Assert.True(state.ShowHistoryHint);

        state.NoteAccessLost(Denied);
        Assert.Equal(Denied, state.HistoryErrorText);
        Assert.False(state.ShowHistoryHint);
        Assert.Null(state.SelectedCycleId);

        state.NoteListLoadSucceeded();
        Assert.Null(state.HistoryErrorText);
        Assert.Null(state.NoticeErrorText);
        Assert.True(state.ShowHistoryHint);
        Assert.False(state.AccessLost);
    }

    [Fact]
    public async Task ScoresNineBoxAndRecommendations_StayIdentical_AfterEventWritesAndReads()
    {
        var employeeId = await SeedScoredEmployeeAsync();
        var beforePlacement = await _talent.EvaluateNineBoxAsync(employeeId);
        var beforeRecommendations = await SnapshotRecommendationsAsync();

        var created = await _workspace.CreateAsync(Draft("EVT-SCORE", "چرخه نمره"));
        await _workspace.ActivateAsync(created.Id);
        await _reader.LoadHistoryAsync(created.Id);
        await _reader.LoadRecentChangesAsync();
        await SeedInsufficientAggregatesAsync(created.Id);
        await _workspace.CloseAsync(created.Id);

        var afterPlacement = await _talent.EvaluateNineBoxAsync(employeeId);
        Assert.Equal(beforePlacement.PerformanceScore, afterPlacement.PerformanceScore);
        Assert.Equal(beforePlacement.PotentialScore, afterPlacement.PotentialScore);
        Assert.Equal(beforePlacement.BoxNumber, afterPlacement.BoxNumber);
        Assert.Equal(beforePlacement.PlacementStatus, afterPlacement.PlacementStatus);

        var afterRecommendations = await SnapshotRecommendationsAsync();
        Assert.Equal(beforeRecommendations.MatchScores, afterRecommendations.MatchScores);
        Assert.Equal(beforeRecommendations.TalentKinds, afterRecommendations.TalentKinds);
    }

    [Fact]
    public void Page_ShowsHistoryAndNotices_WithoutUnreadOrOtherPages()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EvaluationCyclesPage.xaml.cs"));
        var dashboard = File.ReadAllText(Path.Combine(root, "HR", "Pages", "DashboardPage.xaml.cs"));
        var main = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));

        Assert.Contains("سابقه وضعیت چرخه", xaml);
        Assert.Contains("HistoryCycleTitleText", xaml);
        Assert.Contains("تغییرات اخیر چرخه‌ها", xaml);
        Assert.Contains("EvaluationCyclePageLoadTrigger.PageOpen", code);
        Assert.Contains("EvaluationCyclePageLoadTrigger.FilterChange", code);
        Assert.Contains("EvaluationCyclePageLoadTrigger.Selection", code);
        Assert.Contains("EvaluationCyclePageLoadTrigger.SavedChange", code);
        Assert.Contains("برای این چرخه سابقه‌ای ثبت نشده است.", xaml);
        Assert.Contains("Mode=OneWay", xaml);
        Assert.DoesNotContain("خوانده‌نشده", xaml);
        Assert.DoesNotContain("unread", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("EvaluationCycleEventReader", code);
        Assert.Contains("EvaluationCycleEventViewState", code);
        Assert.DoesNotContain("DispatcherTimer", code);
        Assert.DoesNotContain("EvaluationCycleEvent", dashboard);
        Assert.DoesNotContain("EvaluationCycleEvent", main);
        Assert.Contains("CanManage != true", code);
    }

    private async Task<List<EvaluationCycleEvent>> EventsAsync(Guid cycleId)
    {
        await using var db = _store.Open();
        return await db.EvaluationCycleEvents.AsNoTracking()
            .Where(item => item.EvaluationCycleId == cycleId)
            .OrderByDescending(item => item.OccurredAt)
            .ThenByDescending(item => item.Id)
            .ToListAsync();
    }

    private async Task<int> CountQueriesAsync(Func<Task> action)
    {
        var recorder = new RecordingInterceptor();
        var factory = _store.Factory(recorder);
        _reader = new EvaluationCycleEventReader(factory);
        _workspace = new EvaluationCyclesWorkspaceService(factory);
        recorder.CommandTexts.Clear();
        await action();
        var count = recorder.CommandTexts.Count;
        var plain = _store.Factory();
        _reader = new EvaluationCycleEventReader(plain);
        _workspace = new EvaluationCyclesWorkspaceService(plain);
        return count;
    }

    private async Task<Guid> SeedCycleWithoutEventsAsync(string code, string title)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code + "-" + (++_seq),
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "legacy"
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task<Guid> SeedAccountAsync(string username, string roleName)
    {
        await using var db = _store.Open();
        if (!await db.Roles.AnyAsync())
        {
            db.Roles.AddRange(
                new Role { RoleId = 1, Name = AppRoles.Admin },
                new Role { RoleId = 2, Name = AppRoles.Hr },
                new Role { RoleId = 3, Name = AppRoles.Viewer },
                new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
                new Role { RoleId = 5, Name = AppRoles.Employee });
            await db.SaveChangesAsync();
        }

        var roleId = await db.Roles.Where(item => item.Name == roleName).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = username,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private async Task SeedInsufficientAggregatesAsync(Guid cycleId)
    {
        await using var db = _store.Open();
        var snapshotId = await db.EvaluationCycleSnapshots
            .Where(item => item.EvaluationCycleId == cycleId)
            .Select(item => item.Id)
            .SingleAsync();
        var employeeIds = await db.EvaluationCycleEmployeeSnapshots
            .Where(item => item.CycleSnapshotId == snapshotId)
            .Select(item => item.EmployeeId)
            .ToListAsync();
        var policyId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        db.AggregationPolicies.Add(new AggregationPolicy
        {
            Id = policyId,
            Code = "POL-EVT-" + cycleId.ToString("N")[..8],
            Title = "سیاست رویداد",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.AggregationPolicyVersions.Add(new AggregationPolicyVersion
        {
            Id = versionId,
            PolicyId = policyId,
            VersionNumber = 1,
            MissingSourcePolicy = AggregationMissingSourcePolicies.Skip,
            LateResponsePolicy = AggregationLateResponsePolicies.Reject,
            IsImmutable = true,
            PublishedAt = DateTime.UtcNow
        });
        foreach (var employeeId in employeeIds)
        {
            db.EvaluationAggregates.Add(new EvaluationAggregate
            {
                Id = Guid.NewGuid(),
                EmployeeId = employeeId,
                EvaluationCycleId = cycleId,
                PolicyVersionId = versionId,
                Score = null,
                ResultDecision = EvaluationAggregateResultDecisions.InsufficientData,
                Status = EvaluationAggregateStatuses.Draft,
                ComputedAt = DateTime.UtcNow,
                ComputedBy = "test"
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedScoredEmployeeAsync()
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var employee = SqlitePersonnelStore.NewEmployee("7100000001", "cycle-event-score@example.com");
        employee.FirstName = "نمره";
        employee.LastName = "ثابت";
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var cycleA = await SeedCycleWithoutEventsAsync("SCR-A", "چرخه نمره الف");
        var cycleB = await SeedCycleWithoutEventsAsync("SCR-B", "چرخه نمره ب");
        var performanceId = await SeedAssessmentAsync("perf-evt", EvaluationAxes.Performance);
        var potentialId = await SeedAssessmentAsync("pot-evt", EvaluationAxes.Potential);
        await SeedAttemptAsync(performanceId, employee.EmployeeId, cycleA, 82, new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc));
        await SeedAttemptAsync(performanceId, employee.EmployeeId, cycleB, 84, new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc));
        await SeedAttemptAsync(potentialId, employee.EmployeeId, cycleB, 88, new DateTime(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc));
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedAssessmentAsync(string code, string axis)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = code,
            Category = "استعداد",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            EvaluationAxis = axis,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return assessmentId;
    }

    private async Task SeedAttemptAsync(Guid assessmentId, Guid employeeId, Guid cycleId, double score, DateTime submittedAt)
    {
        await using var db = _store.Open();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = score,
            EvaluationCycleId = cycleId,
            AttemptNumber = 1
        });
        await db.SaveChangesAsync();
    }

    private async Task<RecommendationScoreSnapshot> SnapshotRecommendationsAsync()
    {
        var snapshot = await _recommendations.LoadWorkspaceAsync();
        return new RecommendationScoreSnapshot(
            snapshot.Matches.Select(item => item.EmployeeId.ToString("N") + ":" + item.MatchScore.ToString("0.###")).ToArray(),
            snapshot.TalentRecommendations.Select(item => item.EmployeeId.ToString("N") + ":" + item.Kind + ":" + item.NineBoxLabel).ToArray());
    }

    private static EvaluationCycleHistorySnapshot History(Guid cycleId, string title)
        => new()
        {
            CycleId = cycleId,
            HistoryRecorded = true,
            Events =
            [
                new EvaluationCycleEventRow
                {
                    Id = Guid.NewGuid(),
                    EvaluationCycleId = cycleId,
                    CycleTitle = title,
                    ToStatus = EvaluationCycleStatuses.Planned
                }
            ]
        };

    private static EvaluationCycleFormDraft Draft(
        string code,
        string title,
        string status = EvaluationCycleStatuses.Planned,
        Guid? id = null)
        => new()
        {
            Id = id ?? Guid.Empty,
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = status,
            IsActive = true
        };

    private static EvaluationCycleRecord Sample(string code, string title) => new()
    {
        Code = code,
        Title = title,
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2026, 3, 31),
        Status = EvaluationCycleStatuses.Planned,
        IsActive = true
    };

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

    private sealed record RecommendationScoreSnapshot(string[] MatchScores, string[] TalentKinds);
}
