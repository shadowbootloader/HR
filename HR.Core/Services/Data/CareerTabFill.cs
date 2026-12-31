namespace HR.Services.Data
{
    /// <summary>
    /// Decides whether a Career tab is fully shown. A tab counts as shown only
    /// after its fill finishes. Leaving, a changed reload, or a failed fill
    /// clears that mark so the next visit binds everyone again.
    /// </summary>
    public sealed class CareerTabFill
    {
        public string? CompletedKey { get; private set; }

        public bool FillInProgress { get; private set; }

        public bool IsFullyShown(string loadedKey)
            => !FillInProgress && CompletedKey == loadedKey;

        public bool ShouldSkipBind(string? shownPageKey, string loadedPageKey, string loadedTabKey)
            => shownPageKey == loadedPageKey && IsFullyShown(loadedTabKey);

        public bool ShouldCancelFillForReload(bool loadedDataUnchanged)
            => FillInProgress && !loadedDataUnchanged;

        public void BeginFill()
        {
            FillInProgress = true;
            CompletedKey = null;
        }

        public void CompleteFill(string key)
        {
            FillInProgress = false;
            CompletedKey = key;
        }

        public void CancelFill()
        {
            FillInProgress = false;
            CompletedKey = null;
        }

        public void FailFill() => CancelFill();
    }
}
