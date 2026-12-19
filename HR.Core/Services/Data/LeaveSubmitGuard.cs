namespace HR.Services.Data
{
    /// <summary>
    /// Prevents re-entrant leave register/end submissions from double-clicks
    /// or overlapping UI handlers. The first caller enters; later callers
    /// are rejected until <see cref="Exit"/> runs.
    /// </summary>
    public sealed class LeaveSubmitGuard
    {
        private int _busy;

        public bool IsBusy => Volatile.Read(ref _busy) != 0;

        public bool TryEnter()
            => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

        public void Exit()
            => Interlocked.Exchange(ref _busy, 0);
    }
}
