namespace SportsReservationAPI.Services
{
    // Shared shape for bulk mail sends: one call per item, run in parallel batches
    // so Mailgun isn't hit with every request at once. Each batch completes before
    // the next starts. The send delegate owns its own result reporting.
    public static class BatchedSend
    {
        public const int BatchSize = 5;

        public static async Task RunAsync<T>(IReadOnlyList<T> items, Func<T, Task> send)
        {
            for (var i = 0; i < items.Count; i += BatchSize)
            {
                var batch = items.Skip(i).Take(BatchSize);
                await Task.WhenAll(batch.Select(send));
            }
        }
    }
}
