using System.Collections.Concurrent;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SportsReservationAPI.Exceptions;
using SportsReservationAPI.Models;
using SportsReservationAPI.Models.Announcement;
using SportsReservationAPI.Models.Team;

namespace SportsReservationAPI.Services
{
    // Announcements sent in announcement batches of teams (docs/adr/0002).
    // Delivery is tracked per email address (trimmed, lower-case): an address sent
    // successfully is never emailed again for the same announcement, a failed one is
    // retried first in the next batch. With the activation option, participant 1 of a
    // pending team whose address the announcement already reached for another team gets
    // the usual activation email alone when the team comes up (issue #43).
    public class AnnouncementService
    {
        public const string AlreadyInProgressMessage =
            "Une annonce est déjà en cours. Attendez qu'elle soit terminée ou annulez-la avant d'en lancer une autre.";
        public const string NoTeamsMessage = "Aucune équipe inscrite : rien à envoyer.";
        public const string AlreadyPausedMessage = "L'annonce est déjà en pause.";
        public const string AlreadySendingMessage = "L'annonce est déjà en cours d'envoi.";
        public const string EndedMessage = "Cette annonce est terminée ou annulée : elle ne peut plus être modifiée.";
        private const string ActivationSendFailedMessage = "Échec de l'envoi de l'email d'activation.";

        // Time between two batches; LastBatchAt (when the last batch started) is the reference.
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
            var pendingAccounts = await _context.Teams.CountAsync(Team.IsAccountPending);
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
        // need an email (see PendingTeams), teams with a failed email first, then
        // untouched teams, each group in registration order (team id). Addresses are
        // read from the players now, so a corrected address is used. Mail calls run in
        // parallel through BatchedSend; database writes stay sequential afterwards.
        // The announcement becomes finished when no target team needs an email any more;
        // while failed emails remain, later batches retry them.
        // Returns the number of teams in the batch (0 when nothing was left to send).
        // Callers hold AnnouncementSendLock.
        private async Task<int> SendNextBatchAsync(Announcement announcement)
        {
            // The 24-hour reference is when the batch started, so sending time does not
            // push the next batch later each day (issue #44).
            var batchStartedAt = _clock.GetUtcNow().UtcDateTime;
            var deliveries = await _context.AnnouncementDeliveries
                .Where(d => d.AnnouncementId == announcement.Id)
                .ToDictionaryAsync(d => d.Email);

            var teams = await LoadTeamsAsync(announcement.Id, announcement.IncludeActivationLink);
            var batch = PendingTeams(teams, deliveries)
                .OrderBy(x => x.Pending.Any(a => deliveries.ContainsKey(a.Key))
                    || (x.ActivationOnly != null && deliveries[x.ActivationOnly.Key].LastError != null) ? 0 : 1)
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
                : new Dictionary<string, string?>();

            // One email per distinct address, even when two teams of the batch share one.
            // An address with an activation link gets the combined email. An address the
            // announcement already reached gets the usual activation email alone, never
            // the announcement again (issue #43).
            var seen = new HashSet<string>();
            var recipients = new List<Recipient>();
            var unprepared = new List<string>();
            foreach (var entry in batch)
            {
                foreach (var address in entry.Pending)
                    if (seen.Add(address.Key))
                        recipients.Add(new Recipient(entry.Team.Id, address.Key, address.Email, address.FirstName,
                            activationUrls.GetValueOrDefault(address.Key), ActivationOnly: false));

                if (entry.ActivationOnly is { } p1 && seen.Add(p1.Key) && activationUrls.TryGetValue(p1.Key, out var url))
                {
                    if (url == null)
                        unprepared.Add(p1.Key);
                    else
                        recipients.Add(new Recipient(entry.Team.Id, p1.Key, p1.Email, p1.FirstName, url, ActivationOnly: true));
                }
            }

            var results = new ConcurrentDictionary<string, bool>();
            await BatchedSend.RunAsync(recipients, async r =>
            {
                var sent = r.ActivationOnly
                    ? await _mailService.SendActivationEmailAsync(r.Email, r.FirstName, r.ActivationUrl!)
                    : await _mailService.SendAnnouncementEmailAsync(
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
                if (r.ActivationOnly)
                {
                    delivery.ActivationHandled = sent;
                    delivery.LastError = sent ? null : ActivationSendFailedMessage;
                }
                else
                {
                    delivery.Sent = sent;
                    delivery.ActivationHandled = sent && activationUrls.ContainsKey(r.Key);
                    delivery.LastError = sent ? null : MailService.SendFailedMessage;
                }
                delivery.LastAttemptAt = now;
            }
            // No link could be prepared (warning logged): nothing more to send there.
            foreach (var key in unprepared)
            {
                deliveries[key].ActivationHandled = true;
                deliveries[key].LastError = null;
            }

            announcement.BatchesSent++;
            announcement.LastBatchAt = batchStartedAt;
            var finished = !PendingTeams(teams, deliveries).Any();
            if (finished)
                announcement.Status = AnnouncementStatus.Finished;
            await _context.SaveChangesAsync();

            _logger.LogInformation("Announcement {Id} batch {Batch}: {Teams} teams, {Sent} sent, {Failed} failed, {Combined} with an activation link, {ActivationOnly} activation email alone{Finished}",
                announcement.Id, announcement.BatchesSent, batch.Count, results.Count(r => r.Value), results.Count(r => !r.Value),
                recipients.Count(r => r.ActivationUrl != null && !r.ActivationOnly), recipients.Count(r => r.ActivationOnly),
                finished ? "; finished" : "");

            return batch.Count;
        }

        // Activation links by address key, null when none could be prepared: for each team
        // of the batch whose participant 1 needs one (TeamAddresses.Activation), either
        // with the announcement (address not sent yet) or alone (PendingTeam.ActivationOnly).
        // The account is prepared as bulk activation does (created, or given a fresh
        // verification token, which invalidates the previous link) and saved before any
        // email goes out. When it cannot be (participant 1's email already belongs to
        // another account), a warning is logged and that address gets the plain
        // announcement, or nothing more when the announcement already reached it.
        private async Task<Dictionary<string, string?>> PrepareActivationLinksAsync(List<PendingTeam> batch)
        {
            var keyByTeam = batch
                .Where(x => x.Team.Activation is { } p1 && (x.ActivationOnly != null || x.Pending.Any(a => a.Key == p1.Key)))
                .ToDictionary(x => x.Team.Id, x => x.Team.Activation!.Key);
            var teamIds = keyByTeam.Keys.ToList();
            var teams = await _context.Teams
                .Include(t => t.Players)
                .Include(t => t.Account)
                .Where(t => teamIds.Contains(t.Id))
                .Where(Team.IsAccountPending)
                .OrderBy(t => t.Id)
                .ToListAsync();

            var urls = new Dictionary<string, string?>();
            foreach (var team in teams)
            {
                var key = keyByTeam[team.Id];
                if (urls.ContainsKey(key))
                    continue;

                try
                {
                    urls[key] = (await _userService.PreparePendingAccountAsync(team)).ActivationUrl;
                }
                catch (ValidationException ex)
                {
                    urls[key] = null;
                    _logger.LogWarning("Announcement activation link skipped for team {TeamId}: {Error} No activation link is sent.",
                        team.Id, ex.Message);
                }
            }

            if (urls.Values.Any(u => u != null))
                await _context.SaveChangesAsync();
            return urls;
        }

        // Target teams that still need an email, and what they need: their addresses not
        // sent successfully, plus participant 1's address when it needs the usual
        // activation email alone (issue #43): the option is on, the account pending, and
        // the announcement already reached that address (for another team, in an earlier
        // batch) without its activation link being handled.
        private static IEnumerable<PendingTeam> PendingTeams(List<TeamAddresses> teams, Dictionary<string, AnnouncementDelivery> deliveries) =>
            teams
                .Select(t => new PendingTeam(t,
                    t.Addresses.Where(a => !(deliveries.TryGetValue(a.Key, out var d) && d.Sent)).ToList(),
                    t.Activation is { } p1 && deliveries.TryGetValue(p1.Key, out var d1) && d1.Sent && !d1.ActivationHandled ? p1 : null))
                .Where(x => x.Pending.Count > 0 || x.ActivationOnly != null);

        private async Task<AnnouncementProgressDto> BuildProgressAsync(Announcement announcement)
        {
            var deliveries = await _context.AnnouncementDeliveries
                .Where(d => d.AnnouncementId == announcement.Id)
                .ToListAsync();
            var byEmail = deliveries.ToDictionary(d => d.Email);

            var teams = await LoadTeamsAsync(announcement.Id, announcement.IncludeActivationLink);
            var pending = PendingTeams(teams, byEmail).ToList();
            var remaining = pending.Count;
            var reached = teams.Count - remaining;

            // Only failures still relevant: the address still belongs to a target team, and
            // still needs the announcement or its activation email. A failed activation
            // email names the team it is for.
            var teamNameByAddress = teams
                .SelectMany(t => t.Addresses.Select(a => (a.Key, t.Name)))
                .GroupBy(x => x.Key)
                .ToDictionary(g => g.Key, g => g.First().Name);
            var activationTeamByAddress = pending
                .Where(x => x.ActivationOnly != null)
                .GroupBy(x => x.ActivationOnly!.Key)
                .ToDictionary(g => g.Key, g => g.First().Team.Name);
            var failures = deliveries
                .Where(d => teamNameByAddress.ContainsKey(d.Email)
                    && (!d.Sent || (d.LastError != null && activationTeamByAddress.ContainsKey(d.Email))))
                .OrderBy(d => d.Email)
                .Select(d => new AnnouncementFailureDto
                {
                    Email = d.Email,
                    TeamName = d.Sent ? activationTeamByAddress[d.Email] : teamNameByAddress[d.Email],
                    Error = d.LastError ?? MailService.SendFailedMessage,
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
        // supplies the email casing and first name. With withActivation, Activation is
        // participant 1's address when the team's account is pending (none yet, or not
        // activated); otherwise it is null.
        private async Task<List<TeamAddresses>> LoadTeamsAsync(int? announcementId, bool withActivation = false)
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
            HashSet<int> pendingIds = withActivation
                ? (await query.Where(Team.IsAccountPending).Select(t => t.Id).ToListAsync()).ToHashSet()
                : [];

            return rows.Select(t =>
                {
                    var addresses = t.Players
                        .Where(p => !string.IsNullOrWhiteSpace(p.Email))
                        .GroupBy(p => UnsubscribeLinkService.Normalize(p.Email))
                        .Select(g => new Address(g.Key, g.First().Email.Trim(), g.First().FirstName))
                        .ToList();
                    var participant1 = t.Players.FirstOrDefault();
                    var activation = pendingIds.Contains(t.Id)
                        && participant1 != null && !string.IsNullOrWhiteSpace(participant1.Email)
                        ? addresses.First(a => a.Key == UnsubscribeLinkService.Normalize(participant1.Email))
                        : null;
                    return new TeamAddresses(t.Id, t.Name, addresses, activation);
                })
                .ToList();
        }

        // datetime2 comes back without a kind: mark it UTC so JSON carries the "Z".
        private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

        private static int CeilDiv(int value, int divisor) => divisor <= 0 ? 0 : (value + divisor - 1) / divisor;

        private record Address(string Key, string Email, string FirstName);
        private record TeamAddresses(int Id, string Name, List<Address> Addresses, Address? Activation);
        private record PendingTeam(TeamAddresses Team, List<Address> Pending, Address? ActivationOnly);
        // ActivationOnly: the usual activation email (ActivationUrl set), not the announcement.
        private record Recipient(int TeamId, string Key, string Email, string FirstName, string? ActivationUrl, bool ActivationOnly);
    }
}
