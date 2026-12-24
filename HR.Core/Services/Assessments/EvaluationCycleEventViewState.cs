namespace HR.Services.Assessments
{
    /// <summary>
    /// Display state for cycle history and recent-change notices, without WPF.
    /// </summary>
    public sealed class EvaluationCycleEventViewState
    {
        public Guid? SelectedCycleId { get; private set; }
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

        public void Clear()
        {
            SelectedCycleId = null;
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
            Clear();
            if (!string.IsNullOrWhiteSpace(refusalText))
            {
                HistoryErrorText = refusalText;
                NoticeErrorText = refusalText;
            }
        }

        public void ClearSelection()
        {
            SelectedCycleId = null;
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
