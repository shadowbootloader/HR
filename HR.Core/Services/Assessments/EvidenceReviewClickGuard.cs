namespace HR.Services.Assessments
{
    /// <summary>
    /// One in-flight write on the evidence execution page, including verify,
    /// reject, and the other save buttons. A second click is ignored until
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
