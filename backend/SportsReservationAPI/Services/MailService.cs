using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using SportsReservationAPI.Models;

namespace SportsReservationAPI.Services;

public class MailService
{
    // Shown for a send that failed, in announcement deliveries and bulk account activation.
    public const string SendFailedMessage = "Échec de l'envoi de l'email.";

    private readonly HttpClient _httpClient;
    private readonly MailSettings _mailSettings;
    private readonly ILogger<MailService> _logger;

    public MailService(HttpClient httpClient, IOptions<ApiSettings> apiSettings, ILogger<MailService> logger)
    {
        _httpClient = httpClient;
        _mailSettings = apiSettings.Value.Mail;
        _logger = logger;
    }

    public Task<bool> SendActivationEmailAsync(string toEmail, string toName, string activationUrl)
    {
        var toNameHtml = WebUtility.HtmlEncode(toName);
        var text =
            $"Bonjour {toName},\n\n" +
            "Votre equipe a bien ete enregistree. Cliquez sur le lien ci-dessous pour verifier votre email et definir votre mot de passe :\n" +
            $"{activationUrl}\n\n" +
            "Ce lien est valable 7 jours.\n\n" +
            "A bientot,\nSport Challenge Police 54";
        var html =
            $"<p>Bonjour {toNameHtml},</p>" +
            "<p>Votre équipe a bien été enregistrée. Cliquez sur le lien ci-dessous pour vérifier votre email et définir votre mot de passe :</p>" +
            $"<p><a href=\"{activationUrl}\">{activationUrl}</a></p>" +
            "<p>Ce lien est valable 7 jours.</p>" +
            "<p>À bientôt,<br>Sport Challenge Police 54</p>";

        return SendEmailAsync(toEmail, toName, "Activez votre compte - Sport Challenge Police 54", text, html);
    }

    public Task<bool> SendPasswordResetEmailAsync(string toEmail, string toName, string resetUrl)
    {
        var toNameHtml = WebUtility.HtmlEncode(toName);
        var text =
            $"Bonjour {toName},\n\n" +
            "Vous avez demande la reinitialisation de votre mot de passe. Cliquez sur le lien ci-dessous pour en definir un nouveau :\n" +
            $"{resetUrl}\n\n" +
            "Ce lien est valable 7 jours. Si vous n'etes pas a l'origine de cette demande, ignorez cet email.\n\n" +
            "A bientot,\nSport Challenge Police 54";
        var html =
            $"<p>Bonjour {toNameHtml},</p>" +
            "<p>Vous avez demandé la réinitialisation de votre mot de passe. Cliquez sur le lien ci-dessous pour en définir un nouveau :</p>" +
            $"<p><a href=\"{resetUrl}\">{resetUrl}</a></p>" +
            "<p>Ce lien est valable 7 jours. Si vous n'êtes pas à l'origine de cette demande, ignorez cet email.</p>" +
            "<p>À bientôt,<br>Sport Challenge Police 54</p>";

        return SendEmailAsync(toEmail, toName, "Réinitialisation de votre mot de passe - Sport Challenge Police 54", text, html);
    }

    private const string AnnouncementFooter = "Vous recevez cet email car vous êtes inscrit(e) à Hyrox Police 54.";
    private const string UnsubscribeSentence = "Vous ne souhaitez plus recevoir d'emails sur nos prochaines éditions ?";
    private const string Signature = "Sport Challenge Police 54";
    private static readonly Regex UrlPattern = new(@"https?://[^\s<]+", RegexOptions.Compiled);

    // Activation block of the combined announcement email (issue #37), wording agreed
    // with the client. Our own constants: inserted as-is, like the footer.
    private const string ActivationHeading = "Activez le compte de votre équipe";
    private const string ActivationParagraph =
        "Vous avez inscrit votre équipe : activez son compte pour vous connecter, vérifier vos informations et confirmer votre venue.";
    private const string ActivationLinkLabel = "Activer mon compte";
    private const string ActivationValidity =
        "Ce lien est valable 7 jours. Passé ce délai, utilisez « Mot de passe oublié » sur la page de connexion.";

    // Admin-written announcement (AnnouncementService). Same never-throw contract as
    // the other senders: false on any failure or missing Mailgun config. With an
    // activation URL it is the combined email: the activation block goes between the
    // message and the unsubscribe footer.
    public Task<bool> SendAnnouncementEmailAsync(string toEmail, string? toName, string subject, string message, string unsubscribeUrl,
        string? activationUrl = null)
    {
        return SendEmailAsync(
            toEmail,
            toName ?? "",
            subject,
            BuildAnnouncementText(toName, message, unsubscribeUrl, activationUrl),
            BuildAnnouncementHtml(toName, message, unsubscribeUrl, activationUrl));
    }

    public static string BuildAnnouncementText(string? toName, string message, string unsubscribeUrl, string? activationUrl = null)
    {
        var greeting = string.IsNullOrWhiteSpace(toName) ? "Bonjour," : $"Bonjour {toName},";
        var body = message.Replace("\r\n", "\n").Trim();
        var activation = activationUrl == null
            ? ""
            : $"{ActivationHeading}\n{ActivationParagraph}\n{ActivationLinkLabel} : {activationUrl}\n{ActivationValidity}\n\n";
        return $"{greeting}\n\n{body}\n\n{activation}{AnnouncementFooter}\n\n{UnsubscribeSentence} Se désabonner : {unsubscribeUrl}\n\n{Signature}";
    }

    // Everything the admin typed is HTML-encoded FIRST; only then are paragraphs,
    // line breaks and links added, so the message can never inject markup.
    public static string BuildAnnouncementHtml(string? toName, string message, string unsubscribeUrl, string? activationUrl = null)
    {
        var greeting = string.IsNullOrWhiteSpace(toName)
            ? "Bonjour,"
            : $"Bonjour {WebUtility.HtmlEncode(toName)},";

        var paragraphs = Regex.Split(message.Replace("\r\n", "\n").Trim(), @"\n\s*\n")
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p =>
            {
                var encoded = WebUtility.HtmlEncode(p.Trim());
                var linked = UrlPattern.Replace(encoded, m => $"<a href=\"{m.Value}\">{m.Value}</a>");
                return $"<p>{linked.Replace("\n", "<br>")}</p>";
            });

        return $"<p>{greeting}</p>{string.Concat(paragraphs)}" +
               (activationUrl == null ? "" : BuildActivationBlockHtml(activationUrl)) +
               // Footer and signature are our own constants, not user input: inserted as-is
               // so "é"/"à" stay readable (WebUtility.HtmlEncode would turn them into &#233;).
               $"<p style=\"color:#666;font-size:12px\">{AnnouncementFooter}</p>" +
               $"<p style=\"color:#666;font-size:12px\">{UnsubscribeSentence} <a href=\"{WebUtility.HtmlEncode(unsubscribeUrl)}\">Se désabonner</a></p>" +
               $"<p>{Signature}</p>";
    }

    // The link is styled like the activation email's: a plain link in its own paragraph.
    private static string BuildActivationBlockHtml(string activationUrl) =>
        $"<p><strong>{ActivationHeading}</strong></p>" +
        $"<p>{ActivationParagraph}</p>" +
        $"<p><a href=\"{WebUtility.HtmlEncode(activationUrl)}\">{ActivationLinkLabel}</a></p>" +
        $"<p>{ActivationValidity}</p>";

    private async Task<bool> SendEmailAsync(string toEmail, string toName, string subject, string text, string html)
    {
        if (string.IsNullOrWhiteSpace(_mailSettings.ApiKey) || string.IsNullOrWhiteSpace(_mailSettings.Domain))
        {
            _logger.LogWarning("Mailgun is not configured (MAILGUN_API_KEY/MAILGUN_DOMAIN missing) - skipping email to {Email}", toEmail);
            return false;
        }

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{_mailSettings.BaseUrl}/v3/{_mailSettings.Domain}/messages");
            var authBytes = Encoding.UTF8.GetBytes($"api:{_mailSettings.ApiKey}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(authBytes));

            var fromName = string.IsNullOrWhiteSpace(_mailSettings.FromName) ? "Sport Challenge Police 54" : _mailSettings.FromName;
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["from"] = $"{fromName} <{_mailSettings.FromAddress}>",
                ["to"] = $"{toName} <{toEmail}>",
                ["subject"] = subject,
                ["text"] = text,
                ["html"] = html
            });

            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var responseBody = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Mailgun request failed ({StatusCode}) for {Email}: {Body}", response.StatusCode, toEmail, responseBody);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send email to {Email}", toEmail);
            return false;
        }
    }
}
