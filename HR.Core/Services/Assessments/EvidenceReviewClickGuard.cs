namespace HR.Services.Assessments
{
    /// <summary>
    /// One in-flight evidence verify or reject. A second click is ignored until
    /// the save and the following reload finish, including after a failure.
    /// </summary>
    public sealed class EvidenceReviewClickGuard
    {
        public bool IsBusy { get; private set; }

        public bool ReviewButtonsEnabled => !IsBusy;

        public bool TryBegin()
        {
            if (IsBusy)
                return false;

            IsBusy = true;
            return true;
        }

        public void End()
            => IsBusy = false;
    }
}
