using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SportsReservationAPI.Exceptions;
using SportsReservationAPI.Models;
using SportsReservationAPI.Models.Team;
using SportsReservationAPI.Models.User;

namespace SportsReservationAPI.Services
{
    public class UserService
    {
        private readonly ReservationContext _context;
        private readonly MailService _mailService;
        private readonly ApiSettings _apiSettings;
        private readonly PasswordResetRateLimiter _rateLimiter;

        public UserService(ReservationContext context, MailService mailService, IOptions<ApiSettings> apiSettings, PasswordResetRateLimiter rateLimiter)
        {
            _context = context;
            _mailService = mailService;
            _apiSettings = apiSettings.Value;
            _rateLimiter = rateLimiter;
        }

        // Builds a pending (unsaved) account. Caller is responsible for attaching it to a Team
        // and calling SaveChangesAsync — this lets TeamService create the Team + User in one
        // atomic SaveChanges call via EF's navigation fixup, instead of a manual transaction.
        public async Task<User> BuildPendingAccountAsync(string email)
        {
            var exists = await _context.Users.AnyAsync(u => u.Username == email);
            if (exists)
                throw new ValidationException("Cet email est déjà associé à un compte.");

            var user = new User
            {
                Username = email,
                Role = UserRoles.User,
                PasswordHash = "",
                EmailVerified = false
            };
            IssueVerificationToken(user);
            return user;
        }

        public async Task<User> VerifyAndSetPasswordAsync(string token, string newPassword)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.VerificationToken == token);
            if (user == null || user.VerificationTokenExpiresAt == null || user.VerificationTokenExpiresAt < DateTime.UtcNow)
                throw new ValidationException("Ce lien d'activation est invalide ou a expiré.");

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
            user.EmailVerified = true;
            user.VerificationToken = null;
            user.VerificationTokenExpiresAt = null;
            await _context.SaveChangesAsync();
            return user;
        }

        // Admin-triggered: creates an account for a team that doesn't have one yet (backfill),
        // or resends a fresh activation link if the existing account was never activated.
        // Throws AccountAlreadyActivatedException if the team's account is already verified.
        public async Task<User> CreateOrRefreshAccountForTeamAsync(int teamId)
        {
            var team = await _context.Teams
                .Include(t => t.Players)
                .Include(t => t.Account)
                .FirstOrDefaultAsync(t => t.Id == teamId);

            if (team == null || team.Players.Count == 0)
                throw new ValidationException("Équipe introuvable ou sans participant.");

            if (team.Account != null && team.Account.EmailVerified)
                throw new AccountAlreadyActivatedException("Ce compte est déjà activé.");

            var activation = await PreparePendingAccountAsync(team);

            await _context.SaveChangesAsync();

            await _mailService.SendActivationEmailAsync(activation.Email, activation.FirstName, activation.ActivationUrl);

            return activation.Account;
        }

        // Admin-triggered bulk backfill: prepares an account for every team missing a
        // verified one, then sends all activation emails in parallel batches via BatchedSend (DB
        // writes stay sequential — DbContext isn't safe for concurrent use — only the
        // independent Mailgun HTTP calls are parallelized). Returns one result per team
        // attempted; teams already fully verified are excluded from the query entirely.
        public async Task<List<BulkAccountResult>> CreateAccountsForPendingTeamsAsync()
        {
            var teams = await _context.Teams
                .Include(t => t.Players)
                .Include(t => t.Account)
                .Where(t => t.Account == null || !t.Account.EmailVerified)
                .ToListAsync();

            var results = new List<BulkAccountResult>();
            var toSend = new List<(BulkAccountResult Result, string Email, string FirstName, string ActivationUrl)>();

            foreach (var team in teams)
            {
                var result = new BulkAccountResult { TeamId = team.Id, TeamName = team.Name };

                PendingAccountActivation activation;
                try
                {
                    activation = await PreparePendingAccountAsync(team);
                }
                catch (ValidationException ex)
                {
                    result.Status = BulkSendStatus.Failed;
                    result.Error = ex.Message;
                    results.Add(result);
                    continue;
                }

                results.Add(result);
                toSend.Add((result, activation.Email, activation.FirstName, activation.ActivationUrl));
            }

            await _context.SaveChangesAsync();

            await BatchedSend.RunAsync(toSend, async item =>
            {
                var sent = await _mailService.SendActivationEmailAsync(item.Email, item.FirstName, item.ActivationUrl);
                item.Result.Status = sent ? BulkSendStatus.Sent : BulkSendStatus.Failed;
                if (!sent) item.Result.Error = "Échec de l'envoi de l'email.";
            });

            return results;
        }

        // Prepares one team's pending account for an activation email: creates the account
        // when the team has none, otherwise issues a fresh verification token. The team must
        // be loaded with Players and Account, and must not have a verified account. Sends no
        // email and does not save: the caller calls SaveChangesAsync (once, for a batch).
        // Throws ValidationException when the team has no participant or participant 1's
        // email already belongs to another account.
        public async Task<PendingAccountActivation> PreparePendingAccountAsync(Team team)
        {
            if (team.Players.Count == 0)
                throw new ValidationException("Équipe sans participant.");

            var participant1 = team.Participant1()!;
            var user = team.Account;

            if (user == null)
            {
                user = await BuildPendingAccountAsync(participant1.Email);
                user.TeamId = team.Id;
                _context.Users.Add(user);
            }
            else
            {
                IssueVerificationToken(user);
            }

            return new PendingAccountActivation(user, user.Username, participant1.FirstName, BuildActivationUrl(user.VerificationToken!));
        }

        // The page an activation link leads to. Without a token it only says the link is
        // incomplete: used as the sample link of an announcement's test send.
        public string ActivationPageUrl => $"{_apiSettings.FrontendBaseUrl}/activer-compte";

        public string BuildActivationUrl(string token)
        {
            return $"{ActivationPageUrl}?token={token}";
        }

        // Public self-service password reset. Reuses the activation token fields
        // and the existing /activer-compte flow — VerifyAndSetPasswordAsync works
        // identically whether the account was previously verified or not.
        // Always completes without throwing except for the two rate-limit cases;
        // the caller (AuthController) must return the same generic response for
        // every other outcome (unknown email, email in cooldown) to avoid
        // revealing which emails have an account.
        public async Task RequestPasswordResetAsync(string email, string? ipAddress)
        {
            if (!_rateLimiter.TryRegisterIpRequest(ipAddress ?? "unknown"))
                throw new RateLimitExceededException("Trop de tentatives depuis cette adresse. Réessayez plus tard.");

            // Check only: the cap counts resets actually issued, recorded below.
            if (_rateLimiter.IsGlobalCapReached())
                throw new RateLimitExceededException("Trop de demandes de réinitialisation aujourd'hui. Réessayez demain.");

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == email && u.Role == UserRoles.User);
            if (user == null || user.TeamId == null)
                return;

            if (_rateLimiter.IsEmailInCooldown(email))
                return;

            var team = await _context.Teams.Include(t => t.Players).FirstOrDefaultAsync(t => t.Id == user.TeamId);
            if (team == null || team.Players.Count == 0)
                return;

            var participant1 = team.Participant1()!;

            IssueVerificationToken(user);
            await _context.SaveChangesAsync();

            _rateLimiter.RecordEmailRequest(email);
            // Counts even if the best-effort send below fails.
            _rateLimiter.RecordGlobalReset();

            await _mailService.SendPasswordResetEmailAsync(user.Username, participant1.FirstName, BuildActivationUrl(user.VerificationToken));
        }

        // Activation and password-reset links share these fields and this validity.
        private static readonly TimeSpan VerificationTokenValidity = TimeSpan.FromDays(7);

        private static void IssueVerificationToken(User user)
        {
            user.VerificationToken = GenerateToken();
            user.VerificationTokenExpiresAt = DateTime.UtcNow.Add(VerificationTokenValidity);
        }

        private static string GenerateToken()
        {
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .Replace("+", "-").Replace("/", "_").Replace("=", "");
        }
    }
}
