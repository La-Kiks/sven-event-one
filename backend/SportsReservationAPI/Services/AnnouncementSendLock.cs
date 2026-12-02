namespace SportsReservationAPI.Services
{
    // Single-flight for announcements (docs/adr/0002): one process-wide gate taken by
    // every action that sends a batch or changes an announcement's status (start, the
    // scheduler tick, pause, resume, cancel). A tick can therefore never overlap a
    // running batch or a manual action, and each one re-reads the status inside the
    // gate. Singleton: the app runs as a single backend instance.
    public sealed class AnnouncementSendLock
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken);
            return new Releaser(_gate);
        }

        private sealed class Releaser : IDisposable
        {
            private SemaphoreSlim? _gate;

            public Releaser(SemaphoreSlim gate) => _gate = gate;

            public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
        }
    }
}
