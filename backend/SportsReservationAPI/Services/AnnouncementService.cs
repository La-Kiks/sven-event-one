using System.Collections.Concurrent;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SportsReservationAPI.Exceptions;
using SportsReservationAPI.Models;
using SportsReservationAPI.Models.Announcement;

namespace SportsReservationAPI.Services
{
    // Announcements sent in announcement batches of teams (docs/adr/0002).
    // Delivery is tracked per email address (trimmed, lower-case): an address sent
    // successfully is never emailed again for the same announcement, a failed one is
    // retried first in the next batch.
    public class AnnouncementService
    {
        public const string AlreadyInProgressMessage =
            "Une annonce est déjà en cours d'envoi. Attendez qu'elle soit terminée avant d'en lancer une autre.";
        public const string NoTeamsMessage = "Aucune équipe inscrite : rien à envoyer.";
        private const string SendFailedMessage = "Échec de l'envoi de l'email.";

        // "In progress": only one such announcement at a time. A later paused status
        // belongs here too; finished and cancelled ones do not.
        private static readonly Expression<Func<Announcement, bool>> IsInProgress =
            a => a.Status == AnnouncementStatus.Sending;

        private readonly ReservationContext _context;
        private readonly MailService _mailService;
        private readonly UnsubscribeLinkService _unsubscribeLinks;
        private readonly TimeProvider _clock;
        private readonly ILogger<AnnouncementService> _logger;

        public AnnouncementService(ReservationContext context, MailService mailService, UnsubscribeLinkService unsubscribeLinks,
            TimeProvider clock, ILogger<AnnouncementService> logger)
        {
            _context = context;
            _mailService = mailService;
            _unsubscribeLinks = unsubscribeLinks;
            _clock = clock;
            _logger = logger;
        }

        public Task<bool> SendTestAsync(string toEmail, string subject, string message)
        {
            var email = toEmail.Trim();
            return _mailService.SendAnnouncementEmailAsync(email, null, subject, message, _unsubscribeLinks.BuildUrl(email));
        }

        // What starting now would take: every registered team, every distinct address.
        public async Task<AnnouncementPreviewDto> PreviewAsync(int batchSize)
        {
            var teams = await LoadTeamsAsync(null);
            var addresses = teams.SelectMany(t => t.Addresses).Select(a => a.Key).Distinct().Count();
            return new AnnouncementPreviewDto
            {
                Teams = teams.Count,
                Addresses = addresses,
                Batches = CeilDiv(teams.Count, batchSize)
            };
        }

        public Task<Announcement?> GetInProgressAsync() =>
            _context.Announcements
                .Where(IsInProgress)
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync();

        public async Task<AnnouncementProgressDto?> GetCurrentProgressAsync()
        {
            var announcement = await GetInProgressAsync();
            return announcement == null ? null : await BuildProgressAsync(announcement);
        }

        // Saves the announcement with the teams registered right now, then sends batch 1.
        // Throws AnnouncementConflictException when one is already in progress or
        // nothing can be sent.
        public async Task<AnnouncementProgressDto> StartAsync(string subject, string message, int batchSize)
        {
            if (await GetInProgressAsync() != null)
                throw new AnnouncementConflictException(AlreadyInProgressMessage);

            var teamIds = await _context.Teams.OrderBy(t => t.Id).Select(t => t.Id).ToListAsync();
            if (teamIds.Count == 0)
                throw new AnnouncementConflictException(NoTeamsMessage);

            var announcement = new Announcement
            {
                Subject = subject.Trim(),
                Message = message,
                BatchSize = batchSize,
                Status = AnnouncementStatus.Sending,
                StartedAt = _clock.GetUtcNow().UtcDateTime,
                Targets = teamIds.Select(id => new AnnouncementTarget { TeamId = id }).ToList()
            };
            _context.Announcements.Add(announcement);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Announcement {Id} \"{Subject}\" started: {Teams} teams, batches of {BatchSize}",
                announcement.Id, announcement.Subject, teamIds.Count, batchSize);

            await SendNextBatchAsync(announcement);
            return await BuildProgressAsync(announcement);
        }

        // Sends the next batch: up to BatchSize target teams that still exist and still
        // have an address not sent successfully, teams with failed addresses first, then
        // untouched teams, each group in registration order (team id). Addresses are
        // read from the players now, so a corrected address is used. Mail calls run in
        // parallel through BatchedSend; database writes stay sequential afterwards.
        // Returns the number of teams in the batch (0 when nothing was left to send).
        public async Task<int> SendNextBatchAsync(Announcement announcement)
        {
            var deliveries = await _context.AnnouncementDeliveries
                .Where(d => d.AnnouncementId == announcement.Id)
                .ToDictionaryAsync(d => d.Email);

            var teams = await LoadTeamsAsync(announcement.Id);
            var batch = teams
                .Select(t => new
                {
                    Team = t,
                    Pending = t.Addresses.Where(a => !(deliveries.TryGetValue(a.Key, out var d) && d.Sent)).ToList()
                })
                .Where(x => x.Pending.Count > 0)
                .OrderBy(x => x.Pending.Any(a => deliveries.ContainsKey(a.Key)) ? 0 : 1)
                .ThenBy(x => x.Team.Id)
                .Take(announcement.BatchSize)
                .ToList();

            if (batch.Count == 0)
                return 0;

            // One email per distinct address, even when two teams of the batch share one.
            var seen = new HashSet<string>();
            var recipients = new List<Recipient>();
            foreach (var entry in batch)
                foreach (var address in entry.Pending)
                    if (seen.Add(address.Key))
                        recipients.Add(new Recipient(entry.Team.Id, address.Key, address.Email, address.FirstName));

            var results = new ConcurrentDictionary<string, bool>();
            await BatchedSend.RunAsync(recipients, async r =>
            {
                var sent = await _mailService.SendAnnouncementEmailAsync(
                    r.Email, r.FirstName, announcement.Subject, announcement.Message, _unsubscribeLinks.BuildUrl(r.Email));
                results[r.Key] = sent;
            });

            var now = _clock.GetUtcNow().UtcDateTime;
            foreach (var r in recipients)
            {
                var sent = results.GetValueOrDefault(r.Key);
                if (!deliveries.TryGetValue(r.Key, out var delivery))
                {
                    delivery = new AnnouncementDelivery { AnnouncementId = announcement.Id, Email = r.Key };
                    _context.AnnouncementDeliveries.Add(delivery);
                }
                delivery.TeamId = r.TeamId;
                delivery.Sent = sent;
                delivery.LastError = sent ? null : SendFailedMessage;
                delivery.LastAttemptAt = now;
            }

            announcement.BatchesSent++;
            announcement.LastBatchAt = now;
            await _context.SaveChangesAsync();

            _logger.LogInformation("Announcement {Id} batch {Batch}: {Teams} teams, {Sent} sent, {Failed} failed",
                announcement.Id, announcement.BatchesSent, batch.Count, results.Count(r => r.Value), results.Count(r => !r.Value));

            return batch.Count;
        }

        private async Task<AnnouncementProgressDto> BuildProgressAsync(Announcement announcement)
        {
            var deliveries = await _context.AnnouncementDeliveries
                .Where(d => d.AnnouncementId == announcement.Id)
                .ToListAsync();
            var byEmail = deliveries.ToDictionary(d => d.Email);

            var teams = await LoadTeamsAsync(announcement.Id);
            var reached = teams.Count(t => t.Addresses.All(a => byEmail.TryGetValue(a.Key, out var d) && d.Sent));
            var remaining = teams.Count - reached;

            // Only failures still relevant: the address still belongs to a target team.
            var teamNameByAddress = teams
                .SelectMany(t => t.Addresses.Select(a => (a.Key, t.Name)))
                .GroupBy(x => x.Key)
                .ToDictionary(g => g.Key, g => g.First().Name);
            var failures = deliveries
                .Where(d => !d.Sent && teamNameByAddress.ContainsKey(d.Email))
                .OrderBy(d => d.Email)
                .Select(d => new AnnouncementFailureDto
                {
                    Email = d.Email,
                    TeamName = teamNameByAddress[d.Email],
                    Error = d.LastError ?? SendFailedMessage,
                    LastAttemptAt = AsUtc(d.LastAttemptAt)
                })
                .ToList();

            return new AnnouncementProgressDto
            {
                Id = announcement.Id,
                Subject = announcement.Subject,
                Message = announcement.Message,
                BatchSize = announcement.BatchSize,
                Status = announcement.Status.ToString().ToLowerInvariant(),
                StartedAt = AsUtc(announcement.StartedAt),
                LastBatchAt = announcement.LastBatchAt is { } last ? AsUtc(last) : null,
                BatchesSent = announcement.BatchesSent,
                TotalBatches = announcement.BatchesSent + CeilDiv(remaining, announcement.BatchSize),
                TeamsTotal = teams.Count,
                TeamsReached = reached,
                Failures = failures
            };
        }

        // Teams in registration order with their distinct addresses. With an
        // announcement id, only its target teams that still exist; otherwise every team.
        // When an address is shared by several players of a team, the lowest-Id player
        // supplies the email casing and first name.
        private async Task<List<TeamAddresses>> LoadTeamsAsync(int? announcementId)
        {
            var query = _context.Teams.AsQueryable();
            if (announcementId != null)
                query = query.Where(t => _context.AnnouncementTargets
                    .Any(x => x.AnnouncementId == announcementId && x.TeamId == t.Id));

            var rows = await query
                .OrderBy(t => t.Id)
                .Select(t => new
                {
                    t.Id,
                    t.Name,
                    Players = t.Players.OrderBy(p => p.Id).Select(p => new { p.Email, p.FirstName }).ToList()
                })
                .ToListAsync();

            return rows.Select(t => new TeamAddresses(
                    t.Id,
                    t.Name,
                    t.Players
                        .Where(p => !string.IsNullOrWhiteSpace(p.Email))
                        .GroupBy(p => UnsubscribeLinkService.Normalize(p.Email))
                        .Select(g => new Address(g.Key, g.First().Email.Trim(), g.First().FirstName))
                        .ToList()))
                .ToList();
        }

        // datetime2 comes back without a kind: mark it UTC so JSON carries the "Z".
        private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

        private static int CeilDiv(int value, int divisor) => divisor <= 0 ? 0 : (value + divisor - 1) / divisor;

        private record Address(string Key, string Email, string FirstName);
        private record TeamAddresses(int Id, string Name, List<Address> Addresses);
        private record Recipient(int TeamId, string Key, string Email, string FirstName);
    }
}
