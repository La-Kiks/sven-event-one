namespace SportsReservationAPI.Services
{
    // Sends the daily announcement batches (docs/adr/0002). About every minute it asks
    // AnnouncementService.RunDueBatchAsync to send one batch of the announcement in
    // "sending" whose last batch is at least 24 hours old. The schedule lives in the
    // database (LastBatchAt), so after a restart an overdue batch goes out on the first
    // tick, and never two within 24 hours. Ticks run one after the other (PeriodicTimer
    // never overlaps them) and RunDueBatchAsync takes AnnouncementSendLock, so a tick
    // cannot overlap a manual action either. A failing tick is logged and the next one
    // runs as usual.
    public class AnnouncementScheduler : BackgroundService
    {
        public static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<AnnouncementScheduler> _logger;

        public AnnouncementScheduler(IServiceScopeFactory scopeFactory, ILogger<AnnouncementScheduler> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TickInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                    await TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Shutting down.
            }
        }

        private async Task TickAsync(CancellationToken stoppingToken)
        {
            try
            {
                // A fresh scope per tick: the DbContext is scoped.
                using var scope = _scopeFactory.CreateScope();
                var announcements = scope.ServiceProvider.GetRequiredService<AnnouncementService>();
                await announcements.RunDueBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Announcement scheduler tick failed; retrying at the next tick");
            }
        }
    }
}
