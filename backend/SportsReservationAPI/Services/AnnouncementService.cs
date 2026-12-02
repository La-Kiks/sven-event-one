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
            "Une annonce est déjà en cours. Attendez qu'elle soit terminée ou annulez-la avant d'en lancer une autre.";
        public const string NoTeamsMessage = "Aucune équipe inscrite : rien à envoyer.";
        public const string AlreadyPausedMessage = "L'annonce est déjà en pause.";
        public const string AlreadySendingMessage = "L'annonce est déjà en cours d'envoi.";
        public const string EndedMessage = "Cette annonce est terminée ou annulée : elle ne peut plus être modifiée.";
        private const string SendFailedMessage = "Échec de l'envoi de l'email.";

        // Time between two batches; LastBatchAt is the reference.
        public static readonly TimeSpan BatchInterval = TimeSpan.FromHours(24);

        // "In progress": only one such announcement at a time. Cancelled and finished
        // ones are ended and no longer block a new start.
        private static readonly Expression<Func<Announcement, bool>> IsInProgress =
            a => a.Status == AnnouncementStatus.Sending || a.Status == AnnouncementStatus.Paused;

        private readonly ReservationContext _context;
        private readonly MailService _mailService;
        private readonly UserService _userService;
        private readonly UnsubscribeLinkService _unsubscribeLinks;
        private readonly TimeProvider _clock;
        private readonly AnnouncementSendLock _sendLock;
        private readonly ILogger<AnnouncementService> _logger;

        public AnnouncementService(ReservationContext context, MailService mailService, UserService userService,
            UnsubscribeLinkService unsubscribeLinks, TimeProvider clock, AnnouncementSendLock sendLock, ILogger<AnnouncementService> logger)
        {
            _context = context;
            _mailService = mailService;
            _userService = userService;
            _unsubscribeLinks = unsubscribeLinks;
            _clock = clock;
            _sendLock = sendLock;
            _logger = logger;
        }

        // With the activation link, the test shows a sample block: its link is the
        // activation page without a token, which only says the link is incomplete.
        public Task<bool> SendTestAsync(string toEmail, string subject, string message, bool includeActivationLink)
        {
            var email = toEmail.Trim();
            var sampleActivationUrl = includeActivationLink ? _userService.ActivationPageUrl : null;
            return _mailService.SendAnnouncementEmailAsync(email, null, subject, message, _unsubscribeLinks.BuildUrl(email), sampleActivationUrl);
        }

        // What starting now would take: every registered team, every distinct address.
        public async Task<AnnouncementPreviewDto> PreviewAsync(int batchSize)
        {
            var teams = await LoadTeamsAsync(null);
            var addresses = teams.SelectMany(t => t.Addresses).Select(a => a.Key).Distinct().Count();
            var pendingAccounts = await _context.Teams.CountAsync(t => t.Account == null || !t.Account.EmailVerified);
            return new AnnouncementPreviewDto
            {
                Teams = teams.Count,
                Addresses = addresses,
                Batches = CeilDiv(teams.Count, batchSize),
                PendingAccounts = pendingAccounts
            };
        }

        public Task<Announcement?> GetInProgressAsync() =>
            _context.Announcements
                .Where(IsInProgress)
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync();

        // What /annonce shows: the latest announcement, whatever its status (null when
        // there has never been one). Only one can be in progress, so when one is sending
        // or paused it is the latest; a finished or cancelled one stays visible as a
        // summary (teams reached, remaining failed addresses) until the next one starts.
        public async Task<AnnouncementProgressDto?> GetCurrentProgressAsync()
        {
            var latest = await _context.Announcements
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync();
            return latest == null ? null : await BuildProgressAsync(latest);
        }

        // Saves the announcement with the teams registered right now, then sends batch 1.
        // Throws AnnouncementConflictException when one is already in progress or
        // nothing can be sent.
        public async Task<AnnouncementProgressDto> StartAsync(string subject, string message, int batchSize, bool includeActivationLink)
        {
            using var gate = await _sendLock.AcquireAsync();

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
                IncludeActivationLink = includeActivationLink,
                Status = AnnouncementStatus.Sending,
                StartedAt = _clock.GetUtcNow().UtcDateTime,
                Targets = teamIds.Select(id => new AnnouncementTarget { TeamId = id }).ToList()
            };
            _context.Announcements.Add(announcement);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Announcement {Id} \"{Subject}\" started: {Teams} teams, batches of {BatchSize}, activation link {Activation}",
                announcement.Id, announcement.Subject, teamIds.Count, batchSize, includeActivationLink ? "included" : "not included");

            await SendNextBatchAsync(announcement);
            return await BuildProgressAsync(announcement);
        }

        // One scheduler tick: sends one batch of the announcement in "sending" whose
        // last batch is at least 24 hours old (per the injected clock). Paused, cancelled
        // and finished announcements are skipped. Returns the number of teams sent to
        // (0 when nothing was due or nothing was left).
        public async Task<int> RunDueBatchAsync(CancellationToken cancellationToken = default)
        {
            using var gate = await _sendLock.AcquireAsync(cancellationToken);

            var dueIfLastBefore = _clock.GetUtcNow().UtcDateTime - BatchInterval;
            var announcement = await _context.Announcements
                .Where(a => a.Status == AnnouncementStatus.Sending
                    && (a.LastBatchAt == null || a.LastBatchAt <= dueIfLastBefore))
                .OrderBy(a => a.Id)
                .FirstOrDefaultAsync(cancellationToken);

            return announcement == null ? 0 : await SendNextBatchAsync(announcement);
        }

        // Sending -> paused: the scheduler skips it; it still counts as in progress.
        public Task<AnnouncementProgressDto?> PauseAsync(int id) =>
            ChangeStatusAsync(id, AnnouncementStatus.Paused, status => status switch
            {
                AnnouncementStatus.Sending => null,
                AnnouncementStatus.Paused => AlreadyPausedMessage,
                _ => EndedMessage
            });

        // Paused -> sending: the next batch goes out once 24 hours have passed since the
        // last one, on the next tick if already overdue.
        public Task<AnnouncementProgressDto?> ResumeAsync(int id) =>
            ChangeStatusAsync(id, AnnouncementStatus.Sending, status => status switch
            {
                AnnouncementStatus.Paused => null,
                AnnouncementStatus.Sending => AlreadySendingMessage,
                _ => EndedMessage
            });

        // Sending or paused -> cancelled, final: the remaining teams are not emailed and
        // a new announcement can start.
        public Task<AnnouncementProgressDto?> CancelAsync(int id) =>
            ChangeStatusAsync(id, AnnouncementStatus.Cancelled, status =>
                status is AnnouncementStatus.Sending or AnnouncementStatus.Paused ? null : EndedMessage);

        // Null when the announcement does not exist. Throws AnnouncementConflictException
        // with the French message when the transition is not allowed from its status.
        private async Task<AnnouncementProgressDto?> ChangeStatusAsync(int id, AnnouncementStatus target,
            Func<AnnouncementStatus, string?> refusal)
        {
            using var gate = await _sendLock.AcquireAsync();

            var announcement = await _context.Announcements.FirstOrDefaultAsync(a => a.Id == id);
            if (announcement == null)
                return null;

            var error = refusal(announcement.Status);
            if (error != null)
                throw new AnnouncementConflictException(error);

            var from = announcement.Status;
            announcement.Status = target;
            await _context.SaveChangesAsync();
            _logger.LogInformation("Announcement {Id}: {From} -> {To}", announcement.Id, from, target);

            return await BuildProgressAsync(announcement);
        }

        // Sends the next batch: up to BatchSize target teams that still exist and still
        // have an address not sent successfully, teams with failed addresses first, then
        // untouched teams, each group in registration order (team id). Addresses are
        // read from the players now, so a corrected address is used. Mail calls run in
        // parallel through BatchedSend; database writes stay sequential afterwards.
        // The announcement becomes finished when no target team is left with an address
        // not sent successfully; while failed addresses remain, later batches retry them.
        // Returns the number of teams in the batch (0 when nothing was left to send).
        // Callers hold AnnouncementSendLock.
        private async Task<int> SendNextBatchAsync(Announcement announcement)
        {
            var deliveries = await _context.AnnouncementDeliveries
                .Where(d => d.AnnouncementId == announcement.Id)
                .ToDictionaryAsync(d => d.Email);

            var teams = await LoadTeamsAsync(announcement.Id);
            var batch = PendingTeams(teams, deliveries)
                .OrderBy(x => x.Pending.Any(a => deliveries.ContainsKey(a.Key)) ? 0 : 1)
                .ThenBy(x => x.Team.Id)
                .Take(announcement.BatchSize)
                .ToList();

            if (batch.Count == 0)
            {
                announcement.Status = AnnouncementStatus.Finished;
                await _context.SaveChangesAsync();
                _logger.LogInformation("Announcement {Id} finished: no target team left to reach", announcement.Id);
                return 0;
            }

            var activationUrls = announcement.IncludeActivationLink
                ? await PrepareActivationLinksAsync(batch)
                : new Dictionary<string, string>();

            // One email per distinct address, even when two teams of the batch share one.
            // An address with an activation link gets the combined email.
            var seen = new HashSet<string>();
            var recipients = new List<Recipient>();
            foreach (var entry in batch)
                foreach (var address in entry.Pending)
                    if (seen.Add(address.Key))
                        recipients.Add(new Recipient(entry.Team.Id, address.Key, address.Email, address.FirstName,
                            activationUrls.GetValueOrDefault(address.Key)));

            var results = new ConcurrentDictionary<string, bool>();
            await BatchedSend.RunAsync(recipients, async r =>
            {
                var sent = await _mailService.SendAnnouncementEmailAsync(
                    r.Email, r.FirstName, announcement.Subject, announcement.Message, _unsubscribeLinks.BuildUrl(r.Email), r.ActivationUrl);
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
                    deliveries[r.Key] = delivery;
                }
                delivery.TeamId = r.TeamId;
                delivery.Sent = sent;
                delivery.LastError = sent ? null : SendFailedMessage;
                delivery.LastAttemptAt = now;
            }

            announcement.BatchesSent++;
            announcement.LastBatchAt = now;
            var finished = !PendingTeams(teams, deliveries).Any();
            if (finished)
                announcement.Status = AnnouncementStatus.Finished;
            await _context.SaveChangesAsync();

            _logger.LogInformation("Announcement {Id} batch {Batch}: {Teams} teams, {Sent} sent, {Failed} failed, {Combined} with an activation link{Finished}",
                announcement.Id, announcement.BatchesSent, batch.Count, results.Count(r => r.Value), results.Count(r => !r.Value),
                recipients.Count(r => r.ActivationUrl != null), finished ? "; finished" : "");

            return batch.Count;
        }

        // Activation links for the combined email, by address key: for each team of the
        // batch whose account is pending (none yet, or not activated) and whose participant 1
        // (lowest player Id) has an address not yet sent successfully. The account is
        // prepared as bulk activation does (created, or given a fresh verification token,
        // which invalidates the previous link) and saved before any email goes out. When
        // it cannot be (participant 1's email already belongs to another account), a
        // warning is logged and that address gets the plain announcement.
        private async Task<Dictionary<string, string>> PrepareActivationLinksAsync(List<PendingTeam> batch)
        {
            var pendingByTeam = batch.ToDictionary(x => x.Team.Id, x => x.Pending);
            var teamIds = pendingByTeam.Keys.ToList();
            var teams = await _context.Teams
                .Include(t => t.Players)
                .Include(t => t.Account)
                .Where(t => teamIds.Contains(t.Id) && (t.Account == null || !t.Account.EmailVerified))
                .OrderBy(t => t.Id)
                .ToListAsync();

            var urls = new Dictionary<string, string>();
            foreach (var team in teams)
            {
                var participant1 = team.Participant1();
                if (participant1 == null || string.IsNullOrWhiteSpace(participant1.Email))
                    continue;
                var key = UnsubscribeLinkService.Normalize(participant1.Email);
                if (urls.ContainsKey(key) || !pendingByTeam[team.Id].Any(a => a.Key == key))
                    continue;

                try
                {
                    urls[key] = (await _userService.PreparePendingAccountAsync(team)).ActivationUrl;
                }
                catch (ValidationException ex)
                {
                    _logger.LogWarning("Announcement activation link skipped for team {TeamId}: {Error} Sending the plain announcement.",
                        team.Id, ex.Message);
                }
            }

            if (urls.Count > 0)
                await _context.SaveChangesAsync();
            return urls;
        }

        // Target teams with at least one address not sent successfully, and those addresses.
        private static IEnumerable<PendingTeam> PendingTeams(List<TeamAddresses> teams, Dictionary<string, AnnouncementDelivery> deliveries) =>
            teams
                .Select(t => new PendingTeam(t, t.Addresses.Where(a => !(deliveries.TryGetValue(a.Key, out var d) && d.Sent)).ToList()))
                .Where(x => x.Pending.Count > 0);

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
                IncludeActivationLink = announcement.IncludeActivationLink,
                Status = announcement.Status.ToString().ToLowerInvariant(),
                StartedAt = AsUtc(announcement.StartedAt),
                LastBatchAt = announcement.LastBatchAt is { } last ? AsUtc(last) : null,
                NextBatchAt = announcement.Status == AnnouncementStatus.Sending && announcement.LastBatchAt is { } previous
                    ? AsUtc(previous + BatchInterval)
                    : null,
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
        private record PendingTeam(TeamAddresses Team, List<Address> Pending);
        private record Recipient(int TeamId, string Key, string Email, string FirstName, string? ActivationUrl);
    }
}
