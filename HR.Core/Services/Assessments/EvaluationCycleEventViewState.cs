namespace HR.Services.Assessments
{
    public enum EvaluationCyclePageLoadTrigger
    {
        PageOpen,
        FilterChange,
        Selection,
        SavedChange,
        PendingWork
    }

    public sealed class EvaluationCycleEventLoadPlan
    {
        public bool LoadList { get; init; }
        public bool LoadNotices { get; init; }
        public bool LoadHistory { get; init; }
        public int NoticeLoadCount => LoadNotices ? 1 : 0;
        public int HistoryLoadCount => LoadHistory ? 1 : 0;
    }

    /// <summary>
    /// Display state for cycle history and recent-change notices, without WPF.
    /// </summary>
    public sealed class EvaluationCycleEventViewState
    {
        public Guid? SelectedCycleId { get; private set; }
        public string? SelectedCycleTitle { get; private set; }
        public int HistoryGeneration { get; private set; }
        public int NoticeGeneration { get; private set; }
        public int AccessEpoch { get; private set; }
        public EvaluationCycleHistorySnapshot? History { get; private set; }
        public EvaluationCycleNoticeSnapshot? Notices { get; private set; }
        public string? HistoryErrorText { get; private set; }
        public string? NoticeErrorText { get; private set; }
        public bool HistoryLoading { get; private set; }
        public bool NoticeLoading { get; private set; }
        public bool KeepHistoryWhileLoading { get; private set; }
        public bool KeepNoticesWhileLoading { get; private set; }
        public bool AccessLost { get; private set; }
        public bool ShowHistoryHint
            => SelectedCycleId == null && string.IsNullOrWhiteSpace(HistoryErrorText);

        private bool _pendingList;
        private bool _pendingNotices;
        private bool _pendingHistory;

        public bool HasPendingWork => _pendingList || _pendingNotices || _pendingHistory;

        public EvaluationCycleEventLoadPlan Plan(EvaluationCyclePageLoadTrigger trigger)
            => trigger switch
            {
                EvaluationCyclePageLoadTrigger.PageOpen => new()
                {
                    LoadList = true,
                    LoadNotices = true,
                    LoadHistory = SelectedCycleId != null
                },
                EvaluationCyclePageLoadTrigger.FilterChange => new()
                {
                    LoadList = true
                },
                EvaluationCyclePageLoadTrigger.Selection => new()
                {
                    LoadHistory = SelectedCycleId != null
                },
                EvaluationCyclePageLoadTrigger.SavedChange => new()
                {
                    LoadList = true,
                    LoadNotices = true,
                    LoadHistory = SelectedCycleId != null
                },
                EvaluationCyclePageLoadTrigger.PendingWork => new(),
                _ => new()
            };

        /// <summary>
        /// After a load finishes, leftover work must run only what is already
        /// pending. Access loss clears that work and must not start another loop.
        /// </summary>
        public bool ShouldContinueAfterLoad(bool reloadQueued)
            => !AccessLost && (reloadQueued || HasPendingWork);

        public void Accumulate(EvaluationCycleEventLoadPlan plan)
        {
            ArgumentNullException.ThrowIfNull(plan);
            _pendingList |= plan.LoadList;
            _pendingNotices |= plan.LoadNotices;
            _pendingHistory |= plan.LoadHistory;
        }

        public bool ConsumePendingList()
        {
            var pending = _pendingList;
            _pendingList = false;
            return pending;
        }

        public EvaluationCycleEventLoadPlan ConsumePendingFollowUp()
        {
            var plan = new EvaluationCycleEventLoadPlan
            {
                LoadNotices = _pendingNotices,
                LoadHistory = _pendingHistory && SelectedCycleId != null
            };
            _pendingNotices = false;
            _pendingHistory = false;
            return plan;
        }

        public void ClearPending()
        {
            _pendingList = false;
            _pendingNotices = false;
            _pendingHistory = false;
        }

        public void SelectCycle(Guid cycleId, string? title)
        {
            if (cycleId == Guid.Empty)
                return;

            if (SelectedCycleId != cycleId)
            {
                History = null;
                HistoryErrorText = null;
                HistoryLoading = false;
                KeepHistoryWhileLoading = false;
                HistoryGeneration++;
            }

            SelectedCycleId = cycleId;
            SelectedCycleTitle = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        }

        public void SyncSelectedTitle(string? title)
        {
            if (SelectedCycleId == null)
            {
                SelectedCycleTitle = null;
                return;
            }

            SelectedCycleTitle = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        }

        public void NoteListLoadSucceeded()
        {
            if (!AccessLost)
                return;

            AccessLost = false;
            HistoryErrorText = null;
            NoticeErrorText = null;
        }

        public void Clear()
        {
            SelectedCycleId = null;
            SelectedCycleTitle = null;
            History = null;
            Notices = null;
            HistoryErrorText = null;
            NoticeErrorText = null;
            HistoryLoading = false;
            NoticeLoading = false;
            KeepHistoryWhileLoading = false;
            KeepNoticesWhileLoading = false;
            HistoryGeneration++;
            NoticeGeneration++;
        }

        public void NoteAccessLost(string? refusalText = null)
        {
            AccessEpoch++;
            AccessLost = true;
            Clear();
            ClearPending();
            if (!string.IsNullOrWhiteSpace(refusalText))
            {
                HistoryErrorText = refusalText;
                NoticeErrorText = refusalText;
            }
        }

        public void ClearSelection()
        {
            SelectedCycleId = null;
            SelectedCycleTitle = null;
            History = null;
            HistoryErrorText = null;
            HistoryLoading = false;
            KeepHistoryWhileLoading = false;
            HistoryGeneration++;
        }

        public int BeginHistoryLoad(Guid cycleId)
        {
            var sameSelection = SelectedCycleId == cycleId && History != null;
            SelectedCycleId = cycleId;
            KeepHistoryWhileLoading = sameSelection;
            if (!sameSelection)
            {
                History = null;
                HistoryErrorText = null;
            }
            else
            {
                HistoryErrorText = null;
            }

            HistoryLoading = true;
            return ++HistoryGeneration;
        }

        public int BeginNoticeLoad()
        {
            KeepNoticesWhileLoading = Notices != null;
            NoticeErrorText = null;

            NoticeLoading = true;
            return ++NoticeGeneration;
        }

        public bool IsHistoryCurrent(int generation, int accessEpoch, Guid cycleId)
            => accessEpoch == AccessEpoch
                && generation == HistoryGeneration
                && SelectedCycleId == cycleId;

        public bool IsNoticeCurrent(int generation, int accessEpoch)
            => accessEpoch == AccessEpoch && generation == NoticeGeneration;

        public bool TryApplyHistory(
            int generation,
            int accessEpoch,
            Guid cycleId,
            EvaluationCycleHistorySnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            if (!IsHistoryCurrent(generation, accessEpoch, cycleId))
                return false;

            History = snapshot;
            HistoryErrorText = null;
            HistoryLoading = false;
            KeepHistoryWhileLoading = false;
            return true;
        }

        public bool TryApplyHistoryError(
            int generation,
            int accessEpoch,
            Guid cycleId,
            string error)
        {
            if (!IsHistoryCurrent(generation, accessEpoch, cycleId))
                return false;

            History = null;
            HistoryErrorText = string.IsNullOrWhiteSpace(error)
                ? EvaluationCycleEventLabels.HistoryLoadFailed
                : error;
            HistoryLoading = false;
            KeepHistoryWhileLoading = false;
            return true;
        }

        public bool TryApplyNotices(
            int generation,
            int accessEpoch,
            EvaluationCycleNoticeSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            if (!IsNoticeCurrent(generation, accessEpoch))
                return false;

            Notices = snapshot;
            NoticeErrorText = null;
            NoticeLoading = false;
            KeepNoticesWhileLoading = false;
            return true;
        }

        public bool TryApplyNoticeError(int generation, int accessEpoch, string error)
        {
            if (!IsNoticeCurrent(generation, accessEpoch))
                return false;

            Notices = null;
            NoticeErrorText = string.IsNullOrWhiteSpace(error)
                ? EvaluationCycleEventLabels.NoticesLoadFailed
                : error;
            NoticeLoading = false;
            KeepNoticesWhileLoading = false;
            return true;
        }

        public bool ShouldIgnoreLateHistory(int generation, int accessEpoch)
            => accessEpoch != AccessEpoch || generation != HistoryGeneration;

        public bool ShouldIgnoreLateNotices(int generation, int accessEpoch)
            => accessEpoch != AccessEpoch || generation != NoticeGeneration;
    }
}
