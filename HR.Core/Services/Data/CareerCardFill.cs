namespace HR.Services.Data
{
    /// <summary>
    /// Career card fill timing and which explanation lines have text to show.
    /// </summary>
    public static class CareerCardFill
    {
        public static readonly TimeSpan BatchBudget = TimeSpan.FromMilliseconds(40);

        public static bool ShouldYield(TimeSpan elapsed, int addedSinceYield, bool hasMore)
            => hasMore && addedSinceYield > 0 && elapsed >= BatchBudget;

        public static bool HasShownText(string? text)
            => !string.IsNullOrWhiteSpace(text);
    }
}
