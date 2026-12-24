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

        public void Clear()
        {
            SelectedPlanId = null;
            SelectedEmployeeId = Guid.Empty;
            Snapshot = null;
            ErrorText = null;
            IsLoading = false;
            LoadGeneration++;
        }

        public void NoteAccessLost()
        {
            AccessEpoch++;
            Clear();
        }

        public int BeginLoad(int? planId, Guid employeeId)
        {
            SelectedPlanId = planId;
            SelectedEmployeeId = employeeId;
            Snapshot = null;
            ErrorText = null;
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
            return true;
        }

        public bool ShouldIgnoreLateResult(int generation, int accessEpoch)
            => accessEpoch != AccessEpoch || generation != LoadGeneration;
    }
}
