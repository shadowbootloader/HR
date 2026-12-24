using HR.Services.Assessments;

namespace HR.Tests;

/// <summary>
/// Leftover work on the evaluation-cycles page must follow pending view-state
/// loads. The page decision is source-checked and the view state is exercised
/// without WPF.
/// </summary>
public class EvaluationCycleLeftoverReloadTests
{
    [Fact]
    public void Page_LeftoverWork_DoesNotForceAFilterChangeListLoad()
    {
        var code = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "Pages", "EvaluationCyclesPage.xaml.cs"));
        var start = code.IndexOf("private async Task RunLoadAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "RunLoadAsync was not found.");
        var next = code.IndexOf("private void SyncSelectedCycleFromList", start, StringComparison.Ordinal);
        Assert.True(next > start, "Could not bound RunLoadAsync.");
        var body = code[start..next];

        var leftover = body.LastIndexOf("ShouldContinueAfterLoad", StringComparison.Ordinal);
        Assert.True(leftover >= 0, "RunLoadAsync must ask the view state whether leftover work remains.");
        var tail = body[leftover..];
        Assert.DoesNotContain("EvaluationCyclePageLoadTrigger.FilterChange", tail);
        Assert.Contains("EvaluationCyclePageLoadTrigger.PendingWork", tail);
    }

    [Fact]
    public async Task SelectionDuringHistory_LoadsNoList_AndShowsNewestHistory()
    {
        var sim = new PageLoadSimulator();
        await sim.OpenAsync();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        sim.State.SelectCycle(first, "اول");
        sim.DuringHistory = async () =>
        {
            sim.State.SelectCycle(second, "دوم");
            await sim.RunAsync(EvaluationCyclePageLoadTrigger.Selection);
        };

        await sim.RunAsync(EvaluationCyclePageLoadTrigger.Selection);

        Assert.Equal(1, sim.ListLoads);
        Assert.Equal(second, sim.LastHistoryCycle);
        Assert.Equal(second, sim.State.SelectedCycleId);
        Assert.False(sim.State.HasPendingWork);
    }

    [Fact]
    public async Task FilterOrSaveDuringLoad_StillRunsItsOwnLoads()
    {
        var sim = new PageLoadSimulator();
        await sim.OpenAsync();
        var cycleId = Guid.NewGuid();
        sim.State.SelectCycle(cycleId, "دوره");
        sim.DuringHistory = async () =>
            await sim.RunAsync(EvaluationCyclePageLoadTrigger.FilterChange);

        await sim.RunAsync(EvaluationCyclePageLoadTrigger.Selection);
        Assert.Equal(2, sim.ListLoads);

        sim.DuringHistory = async () =>
            await sim.RunAsync(EvaluationCyclePageLoadTrigger.SavedChange);
        await sim.RunAsync(EvaluationCyclePageLoadTrigger.Selection);
        Assert.Equal(3, sim.ListLoads);
        Assert.True(sim.NoticeLoads >= 2);
        Assert.Equal(cycleId, sim.LastHistoryCycle);
    }

    [Fact]
    public async Task SeveralQuickSelections_EndWithTheLastCycleHistory()
    {
        var sim = new PageLoadSimulator();
        await sim.OpenAsync();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        sim.State.SelectCycle(first, "اول");
        sim.DuringHistory = async () =>
        {
            sim.State.SelectCycle(second, "دوم");
            await sim.RunAsync(EvaluationCyclePageLoadTrigger.Selection);
            sim.State.SelectCycle(third, "سوم");
            await sim.RunAsync(EvaluationCyclePageLoadTrigger.Selection);
        };

        await sim.RunAsync(EvaluationCyclePageLoadTrigger.Selection);

        Assert.Equal(1, sim.ListLoads);
        Assert.Equal(third, sim.LastHistoryCycle);
        Assert.Equal(third, sim.State.SelectedCycleId);
    }

    [Fact]
    public async Task LostAccess_ClearsEverything_AndDoesNotLoop()
    {
        var sim = new PageLoadSimulator { LoseAccessOnNextList = true };
        sim.DuringList = async () =>
        {
            sim.State.SelectCycle(Guid.NewGuid(), "صف");
            await sim.RunAsync(EvaluationCyclePageLoadTrigger.Selection);
        };

        await sim.OpenAsync();

        Assert.True(sim.State.AccessLost);
        Assert.Null(sim.State.SelectedCycleId);
        Assert.False(sim.State.HasPendingWork);
        Assert.Equal(1, sim.ListLoads);
        Assert.Equal(0, sim.HistoryLoads);
        Assert.False(sim.State.ShouldContinueAfterLoad(reloadQueued: true));
    }

    [Fact]
    public void PendingWorkPlan_AddsNoListNoticeOrHistoryLoad()
    {
        var state = new EvaluationCycleEventViewState();
        state.SelectCycle(Guid.NewGuid(), "دوره");
        var pending = state.Plan(EvaluationCyclePageLoadTrigger.PendingWork);
        Assert.False(pending.LoadList);
        Assert.Equal(0, pending.NoticeLoadCount);
        Assert.Equal(0, pending.HistoryLoadCount);
        Assert.True(state.ShouldContinueAfterLoad(reloadQueued: true));
        state.NoteAccessLost("دسترسی قطع شد.");
        Assert.False(state.ShouldContinueAfterLoad(reloadQueued: true));
    }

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

    /// <summary>
    /// Mirrors EvaluationCyclesPage.RunLoadAsync using the view state only.
    /// </summary>
    private sealed class PageLoadSimulator
    {
        public EvaluationCycleEventViewState State { get; } = new();
        public int ListLoads { get; private set; }
        public int NoticeLoads { get; private set; }
        public int HistoryLoads { get; private set; }
        public Guid? LastHistoryCycle { get; private set; }
        public bool LoseAccessOnNextList { get; set; }
        public Func<Task>? DuringList { get; set; }
        public Func<Task>? DuringHistory { get; set; }

        private bool _busy;
        private bool _reloadQueued;
        private bool _snapshotLoaded;

        public Task OpenAsync() => RunAsync(EvaluationCyclePageLoadTrigger.PageOpen);

        public async Task RunAsync(EvaluationCyclePageLoadTrigger trigger)
        {
            State.Accumulate(State.Plan(trigger));
            if (_busy)
            {
                _reloadQueued = true;
                return;
            }

            _busy = true;
            try
            {
                do
                {
                    _reloadQueued = false;
                    if (!State.ConsumePendingList())
                        continue;

                    ListLoads++;
                    if (DuringList != null)
                    {
                        var during = DuringList;
                        DuringList = null;
                        await during();
                    }

                    if (LoseAccessOnNextList)
                    {
                        LoseAccessOnNextList = false;
                        _snapshotLoaded = false;
                        State.NoteAccessLost("برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.");
                        return;
                    }

                    _snapshotLoaded = true;
                    State.NoteListLoadSucceeded();
                }
                while (_reloadQueued);

                if (!_snapshotLoaded)
                    return;

                var followUp = State.ConsumePendingFollowUp();
                if (followUp.LoadNotices)
                    NoticeLoads++;
                if (followUp.LoadHistory && State.SelectedCycleId is Guid cycleId)
                {
                    HistoryLoads++;
                    LastHistoryCycle = cycleId;
                    if (DuringHistory != null)
                    {
                        var during = DuringHistory;
                        DuringHistory = null;
                        await during();
                    }
                }
            }
            finally
            {
                _busy = false;
            }

            if (State.ShouldContinueAfterLoad(_reloadQueued))
                await RunAsync(EvaluationCyclePageLoadTrigger.PendingWork);
        }
    }
}
