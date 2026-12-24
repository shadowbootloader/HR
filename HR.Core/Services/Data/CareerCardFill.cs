namespace HR.Services.Data
{
    /// <summary>
    /// Splits a Career list into batches so the nine-box cells can fill without
    /// building every card in one UI turn. Every index is included once, in order.
    /// </summary>
    public static class CareerCardFill
    {
        public const int BatchSize = 16;

        public static IReadOnlyList<CareerFillBatch> Batches(int total, int batchSize = BatchSize)
        {
            if (total < 0)
                throw new ArgumentOutOfRangeException(nameof(total));
            if (batchSize < 1)
                throw new ArgumentOutOfRangeException(nameof(batchSize));
            if (total == 0)
                return Array.Empty<CareerFillBatch>();

            var batches = new List<CareerFillBatch>((total + batchSize - 1) / batchSize);
            for (var start = 0; start < total; start += batchSize)
                batches.Add(new CareerFillBatch(start, Math.Min(batchSize, total - start)));
            return batches;
        }

        public static bool CoversEveryIndex(int total, IReadOnlyList<CareerFillBatch> batches)
        {
            var next = 0;
            foreach (var batch in batches)
            {
                if (batch.Start != next || batch.Count < 1)
                    return false;
                next += batch.Count;
            }

            return next == total;
        }
    }

    public readonly record struct CareerFillBatch(int Start, int Count);
}
