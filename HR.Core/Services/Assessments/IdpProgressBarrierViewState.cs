namespace HR.Services.Assessments
{
    /// <summary>
    /// وضعیت نمایش زمینه برنامه و موانع، بدون وابستگی به WPF.
    /// </summary>
    public sealed class IdpProgressBarrierViewState
    {
        public int? SelectedPlanId { get; private set; }
        public Guid SelectedEmployeeId { get; private set; }
        public int LoadGeneration { get; private set; }
        public int AccessEpoch { get; private set; }
        public IdpProgressBarrierContextSnapshot? Snapshot { get; private set; }
        public string? ErrorText { get; private set; }
        public bool IsLoading { get; private set; }
        public bool KeepContentWhileLoading { get; private set; }

        public static bool ShouldRefreshAfterUnchangedPageReload => true;

        public void Clear()
        {
            SelectedPlanId = null;
            SelectedEmployeeId = Guid.Empty;
            Snapshot = null;
            ErrorText = null;
            IsLoading = false;
            KeepContentWhileLoading = false;
            LoadGeneration++;
        }

        public void NoteAccessLost(string? refusalText = null)
        {
            AccessEpoch++;
            Clear();
            if (!string.IsNullOrWhiteSpace(refusalText))
                ErrorText = refusalText;
        }

        public void NoteNewPlanForm()
        {
            SelectedPlanId = null;
            Snapshot = null;
            ErrorText = null;
            IsLoading = false;
            KeepContentWhileLoading = false;
            LoadGeneration++;
        }

        public void NoteEmployeeOnlySelection(Guid employeeId)
        {
            SelectedPlanId = null;
            SelectedEmployeeId = employeeId;
            Snapshot = null;
            ErrorText = null;
            KeepContentWhileLoading = false;
            LoadGeneration++;
        }

        public bool TrySelectSavedPlan(int planId, Guid employeeId, bool saveStillOnCurrentForm)
        {
            if (!saveStillOnCurrentForm || planId <= 0 || employeeId == Guid.Empty)
                return false;

            SelectedPlanId = planId;
            SelectedEmployeeId = employeeId;
            return true;
        }

        public int BeginLoad(int? planId, Guid employeeId)
        {
            var sameSelection = SelectedPlanId == planId
                && SelectedEmployeeId == employeeId
                && Snapshot != null;
            SelectedPlanId = planId;
            SelectedEmployeeId = employeeId;
            KeepContentWhileLoading = sameSelection;
            if (!sameSelection)
            {
                Snapshot = null;
                ErrorText = null;
            }
            else
            {
                ErrorText = null;
            }

            IsLoading = true;
            return ++LoadGeneration;
        }

        public bool IsCurrent(int generation, int accessEpoch, int? planId, Guid employeeId)
            => accessEpoch == AccessEpoch
                && generation == LoadGeneration
                && SelectedPlanId == planId
                && SelectedEmployeeId == employeeId;

        public bool TryApply(
            int generation,
            int accessEpoch,
            int? planId,
            Guid employeeId,
            IdpProgressBarrierContextSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            if (!IsCurrent(generation, accessEpoch, planId, employeeId))
                return false;

            Snapshot = snapshot;
            ErrorText = null;
            IsLoading = false;
            KeepContentWhileLoading = false;
            return true;
        }

        public bool TryApplyError(
            int generation,
            int accessEpoch,
            int? planId,
            Guid employeeId,
            string error)
        {
            if (!IsCurrent(generation, accessEpoch, planId, employeeId))
                return false;

            Snapshot = null;
            ErrorText = string.IsNullOrWhiteSpace(error)
                ? IdpProgressBarrierLabels.LoadFailed
                : error;
            IsLoading = false;
            KeepContentWhileLoading = false;
            return true;
        }

        public bool ShouldIgnoreLateResult(int generation, int accessEpoch)
            => accessEpoch != AccessEpoch || generation != LoadGeneration;
    }
}
