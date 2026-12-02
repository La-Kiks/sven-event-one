using SportsReservationAPI.Services;
using Xunit;

namespace SportsReservationAPI.Tests;

public class AnnouncementEmailFormattingTests
{
    private const string Url = "https://example.com/desabonnement?email=a%40example.com&sig=abc";

    [Fact]
    public void BuildAnnouncementHtml_GreetsByEncodedFirstName()
    {
        // ASCII name on purpose: WebUtility.HtmlEncode turns Latin-1 letters like "é"
        // into numeric entities (&#233;), which is valid HTML but noisy to assert on.
        var html = MailService.BuildAnnouncementHtml("Zoe <b>", "Salut", Url);

        Assert.Contains("<p>Bonjour Zoe &lt;b&gt;,</p>", html);
    }

    [Fact]
    public void BuildAnnouncementHtml_WithoutName_UsesPlainGreeting()
    {
        var html = MailService.BuildAnnouncementHtml(null, "Salut", Url);

        Assert.Contains("<p>Bonjour,</p>", html);
    }

    [Fact]
    public void BuildAnnouncementHtml_EncodesMarkupInMessage()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "<script>alert(1)</script>", Url);

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void BuildAnnouncementHtml_SplitsParagraphsAndLineBreaks()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "Ligne 1\r\nLigne 2\r\n\r\nParagraphe 2", Url);

        Assert.Contains("<p>Ligne 1<br>Ligne 2</p>", html);
        Assert.Contains("<p>Paragraphe 2</p>", html);
    }

    [Fact]
    public void BuildAnnouncementHtml_LinksUrls()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "Voir https://example.com/mon-equipe?a=1&b=2 merci", Url);

        Assert.Contains("<a href=\"https://example.com/mon-equipe?a=1&amp;b=2\">https://example.com/mon-equipe?a=1&amp;b=2</a>", html);
    }

    [Fact]
    public void BuildAnnouncementHtml_EndsWithFooter()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "Salut", Url);

        Assert.Contains("Vous recevez cet email car vous êtes inscrit(e) à Hyrox Police 54.", html);
        Assert.Contains("Sport Challenge Police 54", html);
    }

    [Fact]
    public void BuildAnnouncementText_HasGreetingMessageAndFooter()
    {
        var text = MailService.BuildAnnouncementText("Alice", "Ligne 1\nLigne 2", Url);

        Assert.StartsWith("Bonjour Alice,\n\nLigne 1\nLigne 2\n\n", text);
        Assert.Contains("Vous recevez cet email car vous êtes inscrit(e) à Hyrox Police 54.", text);
        Assert.EndsWith("Sport Challenge Police 54", text);
    }

    [Fact]
    public void BuildAnnouncementHtml_HasUnsubscribeLinkBeforeSignature()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "Salut", Url);

        const string sentence = "Vous ne souhaitez plus recevoir d'emails sur nos prochaines éditions ?";
        Assert.Contains(sentence, html);
        Assert.Contains("<a href=\"https://example.com/desabonnement?email=a%40example.com&amp;sig=abc\">Se désabonner</a>", html);
        var idx = html.IndexOf(sentence, StringComparison.Ordinal);
        Assert.True(idx > html.IndexOf("Vous recevez cet email car vous êtes inscrit(e) à Hyrox Police 54.", StringComparison.Ordinal));
        Assert.True(idx < html.IndexOf("Sport Challenge Police 54", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildAnnouncementText_HasUnsubscribeLine()
    {
        var text = MailService.BuildAnnouncementText("Alice", "Salut", Url);

        Assert.Contains("Se désabonner : " + Url, text);
        Assert.EndsWith("Sport Challenge Police 54", text);
    }

    private const string ActivationUrl = "https://example.com/activer-compte?token=abc_123";

    [Fact]
    public void BuildAnnouncementHtml_WithoutActivationUrl_IsThePlainAnnouncement()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "Salut", Url);

        Assert.Equal(
            "<p>Bonjour Alice,</p><p>Salut</p>" +
            "<p style=\"color:#666;font-size:12px\">Vous recevez cet email car vous êtes inscrit(e) à Hyrox Police 54.</p>" +
            "<p style=\"color:#666;font-size:12px\">Vous ne souhaitez plus recevoir d'emails sur nos prochaines éditions ? " +
            "<a href=\"https://example.com/desabonnement?email=a%40example.com&amp;sig=abc\">Se désabonner</a></p>" +
            "<p>Sport Challenge Police 54</p>",
            html);
        Assert.Equal(html, MailService.BuildAnnouncementHtml("Alice", "Salut", Url, null));
        Assert.Equal(MailService.BuildAnnouncementText("Alice", "Salut", Url),
            MailService.BuildAnnouncementText("Alice", "Salut", Url, null));
        Assert.DoesNotContain("Activer mon compte", MailService.BuildAnnouncementText("Alice", "Salut", Url));
    }

    [Fact]
    public void BuildAnnouncementHtml_WithActivationUrl_HasEscapedTextThenActivationLinkThenUnsubscribeLink()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "Nouvelle date <b>4 avril</b>", Url, ActivationUrl);

        var text = html.IndexOf("Nouvelle date &lt;b&gt;4 avril&lt;/b&gt;", StringComparison.Ordinal);
        var heading = html.IndexOf("<p><strong>Activez le compte de votre équipe</strong></p>", StringComparison.Ordinal);
        var paragraph = html.IndexOf(
            "<p>Vous avez inscrit votre équipe : activez son compte pour vous connecter, vérifier vos informations et confirmer votre venue.</p>",
            StringComparison.Ordinal);
        var link = html.IndexOf("<a href=\"https://example.com/activer-compte?token=abc_123\">Activer mon compte</a>", StringComparison.Ordinal);
        var note = html.IndexOf(
            "Ce lien est valable 7 jours. Passé ce délai, utilisez « Mot de passe oublié » sur la page de connexion.",
            StringComparison.Ordinal);
        var unsubscribe = html.IndexOf("<a href=\"https://example.com/desabonnement?email=a%40example.com&amp;sig=abc\">Se désabonner</a>",
            StringComparison.Ordinal);
        var footer = html.IndexOf("Vous recevez cet email car", StringComparison.Ordinal);

        Assert.DoesNotContain("<b>", html);
        Assert.True(text >= 0, "escaped text");
        Assert.True(heading > text, "heading after the text");
        Assert.True(paragraph > heading, "paragraph after the heading");
        Assert.True(link > paragraph, "activation link after the paragraph");
        Assert.True(note > link, "validity note after the link");
        Assert.True(footer > note, "footer after the activation block");
        Assert.True(unsubscribe > footer, "unsubscribe link last");
    }

    [Fact]
    public void BuildAnnouncementHtml_EncodesActivationUrl()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "Salut", Url, "https://example.com/x?a=\"><script>");

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&quot;&gt;&lt;script&gt;", html);
    }

    [Fact]
    public void BuildAnnouncementText_WithActivationUrl_HasTextThenActivationLinkThenUnsubscribeLink()
    {
        var text = MailService.BuildAnnouncementText("Alice", "Nouvelle date", Url, ActivationUrl);

        var message = text.IndexOf("Nouvelle date", StringComparison.Ordinal);
        var heading = text.IndexOf("Activez le compte de votre équipe", StringComparison.Ordinal);
        var link = text.IndexOf("Activer mon compte : " + ActivationUrl, StringComparison.Ordinal);
        var note = text.IndexOf("« Mot de passe oublié »", StringComparison.Ordinal);
        var unsubscribe = text.IndexOf("Se désabonner : " + Url, StringComparison.Ordinal);

        Assert.True(message >= 0);
        Assert.True(heading > message);
        Assert.True(link > heading);
        Assert.True(note > link);
        Assert.True(unsubscribe > note);
        Assert.EndsWith("Sport Challenge Police 54", text);
    }

    [Fact]
    public void BuildAnnouncementHtml_EncodesUnsubscribeUrl()
    {
        var html = MailService.BuildAnnouncementHtml("Alice", "Salut", "https://example.com/x?a=\"><script>");

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&quot;&gt;&lt;script&gt;", html);
    }
}
