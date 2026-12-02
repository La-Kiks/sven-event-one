using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsReservationAPI.Models;
using SportsReservationAPI.Services;
using Xunit;

namespace SportsReservationAPI.Tests;

// Announcements sent in announcement batches (issues #34 and #35, ADR 0002). The test
// database is shared with the whole suite, so every test that starts an announcement first
// clears the announcement tables (a clean slate, whatever an earlier test left in progress
// or finished) and computes what it expects from the teams actually in the database.
// The scheduler's timer is off in tests: they move the factory's TestClock and run one
// scheduler tick with RunDueBatchAsync.
[Collection("Api")]
public class AnnouncementTests
{
    private readonly ApiTestFixture _fixture;

    public AnnouncementTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    private FakeMailgun Mailgun => _fixture.Factory.Mailgun;
    private TestClock Clock => _fixture.Factory.Clock;

    private static HttpRequestMessage AuthedRequest(HttpMethod method, string url, string jwt, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Authorization", $"Bearer {jwt}");
        if (body != null) request.Content = JsonContent.Create(body);
        return request;
    }

    private async Task<int> RegisterTeamAsync(string teamName, string p1Email, string p2Email)
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName, version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = p1Email, phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = p2Email, phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("teamId").GetInt32();
    }

    private async Task ClearAnnouncementsAsync()
    {
        using var context = _fixture.CreateDbContext();
        await context.Announcements.ExecuteDeleteAsync();
    }

    // Without includeActivationLink the request leaves it out: the API default (on) applies.
    private Task<HttpResponseMessage> StartAsync(string jwt, string subject, int batchSize, string message = "Nouvelle date : dimanche 4 avril 2027.",
        bool? includeActivationLink = null) =>
        _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/start", jwt,
            includeActivationLink is { } include
                ? (object)new { subject, message, batchSize, includeActivationLink = include }
                : new { subject, message, batchSize }));

    private const string ActivationHeading = "Activez le compte de votre équipe";

    private static readonly System.Text.RegularExpressions.Regex ActivationLink =
        new(@"/activer-compte\?token=([A-Za-z0-9_-]+)");

    private static bool IsCombined(FakeMail mail) => mail.Html.Contains(ActivationHeading) && mail.Html.Contains("Activer mon compte");

    private async Task<Models.User.User?> AccountOfTeamAsync(int teamId)
    {
        using var context = _fixture.CreateDbContext();
        return await context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.TeamId == teamId);
    }

    private Task<HttpResponseMessage> ActionAsync(string jwt, int id, string action) =>
        _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, $"/api/announcements/{id}/{action}", jwt));

    private Task<HttpResponseMessage> CurrentAsync(string jwt) =>
        _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/current", jwt));

    // One scheduler tick, as AnnouncementScheduler runs it: a fresh scope.
    private async Task<int> RunDueBatchAsync()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AnnouncementService>().RunDueBatchAsync();
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    // Registers teams until at least `count` exist (batches of one team need a few).
    private async Task EnsureTeamsAsync(int count)
    {
        for (var i = (await TeamsInDbAsync()).Count; i < count; i++)
            await RegisterTeamAsync($"AnnFiller{i}", ApiTestFixture.UniqueEmail("ann-filler1"), ApiTestFixture.UniqueEmail("ann-filler2"));
    }

    private static string UniqueSubject(string label) => $"{label} {Guid.NewGuid():N}";

    private List<FakeMail> MailsFor(string subject) => Mailgun.Mails.Where(m => m.Subject == subject).ToList();

    // Team ids in registration order with each team's distinct addresses (trimmed, lower-case).
    private async Task<List<(int Id, List<string> Addresses)>> TeamsInDbAsync()
    {
        using var context = _fixture.CreateDbContext();
        var teams = await context.Teams.OrderBy(t => t.Id)
            .Select(t => new { t.Id, Emails = t.Players.Select(p => p.Email).ToList() })
            .ToListAsync();
        return teams.Select(t => (t.Id, t.Emails.Select(e => e.Trim().ToLowerInvariant()).Distinct().ToList())).ToList();
    }

    [Fact]
    public async Task Start_SendsOneBatchOfTeamsInRegistrationOrder_WithUnsubscribeLinks()
    {
        await ClearAnnouncementsAsync();
        var adminJwt = await _fixture.GetAdminJwtAsync();
        await RegisterTeamAsync("AnnOrderTeamA", ApiTestFixture.UniqueEmail("ann-order-a1"), ApiTestFixture.UniqueEmail("ann-order-a2"));
        await RegisterTeamAsync("AnnOrderTeamB", ApiTestFixture.UniqueEmail("ann-order-b1"), ApiTestFixture.UniqueEmail("ann-order-b2"));
        var subject = UniqueSubject("Batch order");

        var response = await StartAsync(adminJwt, subject, batchSize: 2);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var teams = await TeamsInDbAsync();
        var expected = teams.Take(2).SelectMany(t => t.Addresses).Distinct().OrderBy(e => e).ToList();
        var mails = MailsFor(subject);
        Assert.Equal(expected, mails.Select(m => m.To.ToLowerInvariant()).OrderBy(e => e).ToList());

        var unsubscribeLinks = _fixture.Factory.Services.GetRequiredService<UnsubscribeLinkService>();
        Assert.All(mails, m => Assert.Contains(unsubscribeLinks.BuildUrl(m.To), m.Text));

        var progress = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("sending", progress.GetProperty("status").GetString());
        Assert.Equal(1, progress.GetProperty("batchesSent").GetInt32());
        Assert.Equal(2, progress.GetProperty("batchSize").GetInt32());
        Assert.Equal(teams.Count, progress.GetProperty("teamsTotal").GetInt32());
        Assert.Equal(subject, progress.GetProperty("subject").GetString());
    }

    [Fact]
    public async Task Start_SendsOneEmailPerDistinctAddress_AndRecordsEachDelivery()
    {
        await ClearAnnouncementsAsync();
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var shared = ApiTestFixture.UniqueEmail("ann-shared");
        await RegisterTeamAsync("AnnSharedTeam", shared, shared.ToUpperInvariant());
        var failing = FakeMailgun.FailingEmail("ann-fail");
        await RegisterTeamAsync("AnnFailingTeam", failing, ApiTestFixture.UniqueEmail("ann-fail-p2"));
        var subject = UniqueSubject("Dedup");

        // Large enough to take every registered team in batch 1.
        var response = await StartAsync(adminJwt, subject, batchSize: 100);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var mails = MailsFor(subject);
        Assert.Single(mails, m => m.To.Equals(shared, StringComparison.OrdinalIgnoreCase));
        Assert.Single(mails, m => m.To.Equals(failing, StringComparison.OrdinalIgnoreCase));
        // Every address of every team at most once.
        Assert.Equal(mails.Count, mails.Select(m => m.To.ToLowerInvariant()).Distinct().Count());

        using var context = _fixture.CreateDbContext();
        var announcement = await context.Announcements.SingleAsync();
        var deliveries = await context.AnnouncementDeliveries.Where(d => d.AnnouncementId == announcement.Id).ToListAsync();
        Assert.Equal(mails.Count, deliveries.Count);
        var sharedDelivery = deliveries.Single(d => d.Email == shared.ToLowerInvariant());
        Assert.True(sharedDelivery.Sent);
        Assert.Null(sharedDelivery.LastError);
        var failedDelivery = deliveries.Single(d => d.Email == failing.ToLowerInvariant());
        Assert.False(failedDelivery.Sent);
        Assert.False(string.IsNullOrEmpty(failedDelivery.LastError));

        var progress = await response.Content.ReadFromJsonAsync<JsonElement>();
        var failures = progress.GetProperty("failures").EnumerateArray().ToList();
        var failure = Assert.Single(failures, f => f.GetProperty("email").GetString() == failing.ToLowerInvariant());
        Assert.Equal("AnnFailingTeam", failure.GetProperty("teamName").GetString());
        Assert.False(string.IsNullOrEmpty(failure.GetProperty("error").GetString()));
        Assert.True(progress.GetProperty("teamsReached").GetInt32() < progress.GetProperty("teamsTotal").GetInt32());
    }

    [Fact]
    public async Task Start_WhileOneIsInProgress_Returns409AndKeepsTheFirstText()
    {
        await ClearAnnouncementsAsync();
        var adminJwt = await _fixture.GetAdminJwtAsync();
        await RegisterTeamAsync("AnnConflictTeam", ApiTestFixture.UniqueEmail("ann-conflict1"), ApiTestFixture.UniqueEmail("ann-conflict2"));
        var first = UniqueSubject("First");
        var second = UniqueSubject("Second");

        var firstResponse = await StartAsync(adminJwt, first, batchSize: 1);
        var secondResponse = await StartAsync(adminJwt, second, batchSize: 1);

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
        var error = await secondResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(AnnouncementService.AlreadyInProgressMessage, error.GetProperty("error").GetString());
        Assert.Empty(MailsFor(second));

        var current = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/current", adminJwt));
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        var body = await current.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(first, body.GetProperty("subject").GetString());
    }

    [Fact]
    public async Task LaterBatches_SkipTeamsDeletedAfterStart_AndTeamsRegisteredAfterStart()
    {
        await ClearAnnouncementsAsync();
        var adminJwt = await _fixture.GetAdminJwtAsync();
        await RegisterTeamAsync("AnnLaterOlder", ApiTestFixture.UniqueEmail("ann-later-w1"), ApiTestFixture.UniqueEmail("ann-later-w2"));
        var deletedP1 = ApiTestFixture.UniqueEmail("ann-later-x1");
        var deletedTeamId = await RegisterTeamAsync("AnnLaterDeleted", deletedP1, ApiTestFixture.UniqueEmail("ann-later-x2"));
        var keptP1 = ApiTestFixture.UniqueEmail("ann-later-y1");
        await RegisterTeamAsync("AnnLaterKept", keptP1, ApiTestFixture.UniqueEmail("ann-later-y2"));
        var teamsAtStart = (await TeamsInDbAsync()).Count;
        var subject = UniqueSubject("Later");

        // Batch 1 reaches every team but the last two registered.
        var response = await StartAsync(adminJwt, subject, batchSize: teamsAtStart - 2);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(MailsFor(subject), m => m.To == deletedP1 || m.To == keptP1);

        var lateP1 = ApiTestFixture.UniqueEmail("ann-later-z1");
        await RegisterTeamAsync("AnnLaterLate", lateP1, ApiTestFixture.UniqueEmail("ann-later-z2"));
        var delete = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Delete, $"/api/Teams/{deletedTeamId}", adminJwt));
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        // Later batches, one per day. Failed addresses are retried first, so it may take
        // more than one batch to reach the kept team.
        for (var i = 0; i < 20 && !MailsFor(subject).Any(m => m.To == keptP1); i++)
        {
            Clock.Advance(TimeSpan.FromHours(24));
            if (await RunDueBatchAsync() == 0) break;
        }

        var mails = MailsFor(subject);
        Assert.Single(mails, m => m.To == keptP1);
        Assert.DoesNotContain(mails, m => m.To == deletedP1);
        Assert.DoesNotContain(mails, m => m.To == lateP1);

        var current = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/current", adminJwt));
        var progress = await current.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(teamsAtStart - 1, progress.GetProperty("teamsTotal").GetInt32());
        Assert.True(progress.GetProperty("batchesSent").GetInt32() >= 2);
    }

    [Fact]
    public async Task Current_WithNoAnnouncement_Returns204()
    {
        await ClearAnnouncementsAsync();
        var adminJwt = await _fixture.GetAdminJwtAsync();

        var response = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/current", adminJwt));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Preview_CountsTeamsDistinctAddressesAndBatches()
    {
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var shared = ApiTestFixture.UniqueEmail("ann-preview-shared");
        await RegisterTeamAsync("AnnPreviewTeamA", ApiTestFixture.UniqueEmail("ann-preview-a1"), shared);
        await RegisterTeamAsync("AnnPreviewTeamB", ApiTestFixture.UniqueEmail("ann-preview-b1"), shared.ToUpperInvariant());

        var response = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/preview?batchSize=7", adminJwt));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var teams = await TeamsInDbAsync();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(teams.Count, body.GetProperty("teams").GetInt32());
        Assert.Equal(teams.SelectMany(t => t.Addresses).Distinct().Count(), body.GetProperty("addresses").GetInt32());
        Assert.Equal((teams.Count + 6) / 7, body.GetProperty("batches").GetInt32());
    }

    [Fact]
    public async Task PreviewAndStart_RejectInvalidInput()
    {
        await ClearAnnouncementsAsync();
        var adminJwt = await _fixture.GetAdminJwtAsync();

        foreach (var batchSize in new[] { 0, 101 })
        {
            var preview = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, $"/api/announcements/preview?batchSize={batchSize}", adminJwt));
            Assert.Equal(HttpStatusCode.BadRequest, preview.StatusCode);
            var start = await StartAsync(adminJwt, "Objet", batchSize);
            Assert.Equal(HttpStatusCode.BadRequest, start.StatusCode);
            var error = await start.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("La taille des lots doit être comprise entre 1 et 100 équipes.", error.GetProperty("error").GetString());
        }

        foreach (var (subject, message) in new[] { ("", "Message"), ("Objet", ""), (new string('a', 201), "Message") })
        {
            var start = await StartAsync(adminJwt, subject, 20, message);
            Assert.Equal(HttpStatusCode.BadRequest, start.StatusCode);
        }

        var current = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/current", adminJwt));
        Assert.Equal(HttpStatusCode.NoContent, current.StatusCode);
    }

    [Fact]
    public async Task OneShotSendAndRecipientCount_AreGone()
    {
        var adminJwt = await _fixture.GetAdminJwtAsync();

        var send = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/send", adminJwt,
            new { subject = "x", message = "y" }));
        var recipients = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/recipients", adminJwt));

        Assert.Equal(HttpStatusCode.NotFound, send.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, recipients.StatusCode);
    }

    [Fact]
    public async Task Test_SendsTheAnnouncementToTheGivenAddressOnly()
    {
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var subject = UniqueSubject("Test send");

        var response = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/test", adminJwt,
            new { subject, message = "Bonjour", toEmail = "organizer@example.com" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var mail = Assert.Single(MailsFor(subject));
        Assert.Equal("organizer@example.com", mail.To);
        Assert.Contains("Se désabonner", mail.Html);
    }

    [Fact]
    public async Task Test_WhenMailFails_Returns502()
    {
        var adminJwt = await _fixture.GetAdminJwtAsync();

        var response = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/test", adminJwt,
            new { subject = "Test", message = "Bonjour", toEmail = FakeMailgun.FailingEmail("organizer") }));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Test_WithInvalidEmail_Returns400()
    {
        var adminJwt = await _fixture.GetAdminJwtAsync();

        var response = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/test", adminJwt,
            new { subject = "Test", message = "Bonjour", toEmail = "not-an-email" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("L'adresse email n'est pas valide.", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Endpoints_WithParticipantToken_ReturnForbidden()
    {
        var (_, participantJwt) = await _fixture.RegisterAndActivateTeamAsync(
            "AnnForbiddenTeam", ApiTestFixture.UniqueEmail("annforbid1"), ApiTestFixture.UniqueEmail("annforbid2"));

        var responses = new[]
        {
            await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/current", participantJwt)),
            await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/preview?batchSize=20", participantJwt)),
            await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/test", participantJwt,
                new { subject = "x", message = "y", toEmail = "a@example.com" })),
            await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/start", participantJwt,
                new { subject = "x", message = "y", batchSize = 20 })),
            await ActionAsync(participantJwt, 1, "pause"),
            await ActionAsync(participantJwt, 1, "resume"),
            await ActionAsync(participantJwt, 1, "cancel")
        };

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
    }

    [Fact]
    public async Task Endpoints_WithoutToken_ReturnUnauthorized()
    {
        var responses = new[]
        {
            await _fixture.Client.GetAsync("/api/announcements/current"),
            await _fixture.Client.GetAsync("/api/announcements/preview?batchSize=20"),
            await _fixture.Client.PostAsJsonAsync("/api/announcements/test", new { subject = "x", message = "y", toEmail = "a@example.com" }),
            await _fixture.Client.PostAsJsonAsync("/api/announcements/start", new { subject = "x", message = "y", batchSize = 20 }),
            await _fixture.Client.PostAsync("/api/announcements/1/pause", null),
            await _fixture.Client.PostAsync("/api/announcements/1/resume", null),
            await _fixture.Client.PostAsync("/api/announcements/1/cancel", null)
        };

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
    }

    [Fact]
    public async Task Scheduler_SendsNothingBefore24Hours_ThenOneBatch_AndNotTwoWithin24Hours()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(4);
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var subject = UniqueSubject("Daily");

        var start = await StartAsync(adminJwt, subject, batchSize: 1);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var progress = await JsonAsync(start);
        Assert.Equal(TimeSpan.FromHours(24),
            progress.GetProperty("nextBatchAt").GetDateTime() - progress.GetProperty("lastBatchAt").GetDateTime());
        var afterStart = MailsFor(subject).Count;

        Clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1));
        Assert.Equal(0, await RunDueBatchAsync());
        Assert.Equal(afterStart, MailsFor(subject).Count);

        Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await RunDueBatchAsync());
        var afterSecond = MailsFor(subject).Count;
        Assert.True(afterSecond > afterStart);

        // A tick right after the batch sends nothing.
        Assert.Equal(0, await RunDueBatchAsync());
        Assert.Equal(afterSecond, MailsFor(subject).Count);

        var current = await JsonAsync(await CurrentAsync(adminJwt));
        Assert.Equal(2, current.GetProperty("batchesSent").GetInt32());
        Assert.Equal("sending", current.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Scheduler_ABatchThatTakesTimeToSend_DoesNotPushTheNextOneLater()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(4);
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var subject = UniqueSubject("SameTime");

        // Every email of this announcement takes 5 minutes to send (on the test clock).
        Mailgun.Refuse = (_, s) =>
        {
            if (s == subject) Clock.Advance(TimeSpan.FromMinutes(5));
            return false;
        };
        try
        {
            var firstStarted = Clock.GetUtcNow();
            var start = await StartAsync(adminJwt, subject, batchSize: 1);
            Assert.Equal(HttpStatusCode.OK, start.StatusCode);
            Assert.True(Clock.GetUtcNow() > firstStarted);
            var progress = await JsonAsync(start);
            Assert.Equal(firstStarted.UtcDateTime, progress.GetProperty("lastBatchAt").GetDateTime().ToUniversalTime());

            // Due exactly 24 hours after batch 1 started, not after it ended.
            Clock.Advance(firstStarted + TimeSpan.FromHours(24) - Clock.GetUtcNow());
            Assert.Equal(1, await RunDueBatchAsync());

            // Same for a scheduled batch: batch 3 is due 24 hours after batch 2 started.
            Clock.Advance(firstStarted + TimeSpan.FromHours(48) - TimeSpan.FromMinutes(1) - Clock.GetUtcNow());
            Assert.Equal(0, await RunDueBatchAsync());
            Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(1, await RunDueBatchAsync());

            var current = await JsonAsync(await CurrentAsync(adminJwt));
            Assert.Equal(3, current.GetProperty("batchesSent").GetInt32());
            Assert.Equal((firstStarted + TimeSpan.FromHours(48)).UtcDateTime,
                current.GetProperty("lastBatchAt").GetDateTime().ToUniversalTime());
        }
        finally
        {
            Mailgun.Refuse = null;
        }
    }

    [Fact]
    public async Task Scheduler_AfterAGapOfDays_SendsOneOverdueBatch_ThenWaits24HoursFromIt()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(4);
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var subject = UniqueSubject("Overdue");
        Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, subject, batchSize: 1)).StatusCode);

        // Like a server down for three days: the first tick back sends one batch, not three.
        Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(1, await RunDueBatchAsync());
        Assert.Equal(0, await RunDueBatchAsync());
        var afterOverdue = MailsFor(subject).Count;

        Clock.Advance(TimeSpan.FromHours(23));
        Assert.Equal(0, await RunDueBatchAsync());
        Assert.Equal(afterOverdue, MailsFor(subject).Count);

        Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, await RunDueBatchAsync());

        var current = await JsonAsync(await CurrentAsync(adminJwt));
        Assert.Equal(3, current.GetProperty("batchesSent").GetInt32());
    }

    [Fact]
    public async Task FailedAddress_IsRetriedFirst_AndASentAddressIsNeverResent()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(3);
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var failing = FakeMailgun.FailingEmail("ann-retry");
        var sentOnce = ApiTestFixture.UniqueEmail("ann-retry-p2");
        var corrected = ApiTestFixture.UniqueEmail("ann-retry-fixed");

        // The first registered team leads every batch of one team: give it a failing
        // participant 1 for this test, and restore its addresses afterwards.
        using var context = _fixture.CreateDbContext();
        var firstTeam = await context.Teams.Include(t => t.Players).OrderBy(t => t.Id).FirstAsync();
        var players = firstTeam.Players.OrderBy(p => p.Id).ToList();
        var originals = players.Select(p => p.Email).ToList();
        players[0].Email = failing;
        foreach (var p in players.Skip(1)) p.Email = sentOnce;
        await context.SaveChangesAsync();
        var secondTeam = (await TeamsInDbAsync()).First(t => t.Id > firstTeam.Id);
        try
        {
            var subject = UniqueSubject("Retry");
            Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, subject, batchSize: 1)).StatusCode);
            Assert.Single(MailsFor(subject), m => m.To == failing);
            Assert.Single(MailsFor(subject), m => m.To == sentOnce);

            // Batch 2 retries the failed address before any untouched team.
            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Equal(2, MailsFor(subject).Count(m => m.To == failing));
            Assert.Single(MailsFor(subject), m => m.To == sentOnce);
            Assert.DoesNotContain(MailsFor(subject), m => secondTeam.Addresses.Contains(m.To.ToLowerInvariant()));
            var progress = await JsonAsync(await CurrentAsync(adminJwt));
            Assert.Contains(progress.GetProperty("failures").EnumerateArray(), f => f.GetProperty("email").GetString() == failing);

            // Corrected between batches: batch 3 uses the new address.
            players[0].Email = corrected;
            await context.SaveChangesAsync();
            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Single(MailsFor(subject), m => m.To == corrected);
            Assert.Single(MailsFor(subject), m => m.To == sentOnce);

            // The first team is reached: batch 4 moves on to the next team.
            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Contains(MailsFor(subject), m => secondTeam.Addresses.Contains(m.To.ToLowerInvariant()));
            Assert.Single(MailsFor(subject), m => m.To == corrected);
            Assert.Single(MailsFor(subject), m => m.To == sentOnce);
        }
        finally
        {
            for (var i = 0; i < players.Count; i++) players[i].Email = originals[i];
            await context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Announcement_IsFinishedWhenEveryTeamIsReached_AndANewOneCanStart()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(3);
        var adminJwt = await _fixture.GetAdminJwtAsync();

        // Every team must be reachable: point the failing addresses other tests left in
        // the shared database elsewhere for this test, and restore them afterwards.
        using var context = _fixture.CreateDbContext();
        var failingPlayers = await context.Players.Where(p => p.Email.Contains(FakeMailgun.FailMarker)).ToListAsync();
        var originals = failingPlayers.Select(p => p.Email).ToList();
        foreach (var p in failingPlayers) p.Email = ApiTestFixture.UniqueEmail("ann-finish-fixed");
        await context.SaveChangesAsync();
        try
        {
            // Batch 1 reaches every team: finished at once.
            var first = UniqueSubject("Finished at start");
            var start = await StartAsync(adminJwt, first, batchSize: 100);
            Assert.Equal(HttpStatusCode.OK, start.StatusCode);
            var progress = await JsonAsync(start);
            Assert.Equal("finished", progress.GetProperty("status").GetString());
            Assert.Equal(progress.GetProperty("teamsTotal").GetInt32(), progress.GetProperty("teamsReached").GetInt32());
            Assert.Empty(progress.GetProperty("failures").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, progress.GetProperty("nextBatchAt").ValueKind);

            // Still shown by GET current, but no longer in progress: nothing more is sent
            // and a new announcement can start.
            var current = await JsonAsync(await CurrentAsync(adminJwt));
            Assert.Equal("finished", current.GetProperty("status").GetString());
            var sentFirst = MailsFor(first).Count;
            Clock.Advance(TimeSpan.FromHours(25));
            Assert.Equal(0, await RunDueBatchAsync());
            Assert.Equal(sentFirst, MailsFor(first).Count);

            // Finished by the scheduler: batch 2 reaches the last team.
            var teams = (await TeamsInDbAsync()).Count;
            var second = UniqueSubject("Finished by scheduler");
            var secondStart = await StartAsync(adminJwt, second, batchSize: teams - 1);
            Assert.Equal(HttpStatusCode.OK, secondStart.StatusCode);
            Assert.Equal("sending", (await JsonAsync(secondStart)).GetProperty("status").GetString());
            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            var after = await JsonAsync(await CurrentAsync(adminJwt));
            Assert.Equal(second, after.GetProperty("subject").GetString());
            Assert.Equal("finished", after.GetProperty("status").GetString());
            Assert.Equal(2, after.GetProperty("batchesSent").GetInt32());
            Assert.Equal(teams, after.GetProperty("teamsReached").GetInt32());
        }
        finally
        {
            for (var i = 0; i < failingPlayers.Count; i++) failingPlayers[i].Email = originals[i];
            await context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Pause_StopsTheSends_Resume_RestartsThem_Cancel_StopsForGood()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(4);
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var subject = UniqueSubject("Pause");
        var start = await StartAsync(adminJwt, subject, batchSize: 1);
        var id = (await JsonAsync(start)).GetProperty("id").GetInt32();

        var pause = await ActionAsync(adminJwt, id, "pause");
        Assert.Equal(HttpStatusCode.OK, pause.StatusCode);
        var paused = await JsonAsync(pause);
        Assert.Equal("paused", paused.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, paused.GetProperty("nextBatchAt").ValueKind);
        Assert.Equal("paused", (await JsonAsync(await CurrentAsync(adminJwt))).GetProperty("status").GetString());

        // Paused still counts as in progress.
        var other = await StartAsync(adminJwt, UniqueSubject("Blocked"), batchSize: 1);
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);

        var sentBeforePause = MailsFor(subject).Count;
        Clock.Advance(TimeSpan.FromHours(25));
        Assert.Equal(0, await RunDueBatchAsync());
        Assert.Equal(sentBeforePause, MailsFor(subject).Count);

        // Resumed while overdue: the next tick sends at once.
        var resume = await ActionAsync(adminJwt, id, "resume");
        Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
        Assert.Equal("sending", (await JsonAsync(resume)).GetProperty("status").GetString());
        Assert.Equal(1, await RunDueBatchAsync());
        Assert.True(MailsFor(subject).Count > sentBeforePause);

        var cancel = await ActionAsync(adminJwt, id, "cancel");
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal("cancelled", (await JsonAsync(cancel)).GetProperty("status").GetString());
        var sentBeforeCancel = MailsFor(subject).Count;
        Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, await RunDueBatchAsync());
        Assert.Equal(sentBeforeCancel, MailsFor(subject).Count);

        // Still shown as the last announcement, but no longer in progress.
        Assert.Equal("cancelled", (await JsonAsync(await CurrentAsync(adminJwt))).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, UniqueSubject("After cancel"), batchSize: 1)).StatusCode);
    }

    [Fact]
    public async Task WithActivationLink_PendingParticipant1GetsOneCombinedEmailThatActivates_OthersGetThePlainAnnouncement()
    {
        // One team for the whole story (the suite's registration budget is shared).
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var p1 = ApiTestFixture.UniqueEmail("ann-act-p1");
        var p2 = ApiTestFixture.UniqueEmail("ann-act-p2");
        var teamId = await RegisterTeamAsync("AnnActTeam", p1, p2);
        var tokenAtRegistration = (await AccountOfTeamAsync(teamId))!.VerificationToken;

        // Pending account, option on by default: participant 1 gets one combined email
        // with a fresh token, participant 2 the plain announcement.
        await ClearAnnouncementsAsync();
        var first = UniqueSubject("Activation link");
        var start = await StartAsync(adminJwt, first, batchSize: 100);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        Assert.True((await JsonAsync(start)).GetProperty("includeActivationLink").GetBoolean());
        var combined = Assert.Single(MailsFor(first), m => m.To == p1);
        Assert.True(IsCombined(combined));
        var firstToken = ActivationLink.Match(combined.Html).Groups[1].Value;
        Assert.Equal(firstToken, ActivationLink.Match(combined.Text).Groups[1].Value);
        Assert.NotEqual(tokenAtRegistration, firstToken);
        var plainP2 = Assert.Single(MailsFor(first), m => m.To == p2);
        Assert.False(IsCombined(plainP2));
        Assert.Contains("Se désabonner", plainP2.Html);

        // Both participants share an address: that address gets only the combined email,
        // with a new token that replaces the previous link.
        using var context = _fixture.CreateDbContext();
        var participant2 = (await context.Teams.Include(t => t.Players).SingleAsync(t => t.Id == teamId)).Players.OrderBy(p => p.Id).Last();
        participant2.Email = p1.ToUpperInvariant();
        await context.SaveChangesAsync();
        try
        {
            await ClearAnnouncementsAsync();
            var second = UniqueSubject("Activation link shared");
            Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, second, batchSize: 100)).StatusCode);
            var shared = Assert.Single(MailsFor(second), m => m.To.Equals(p1, StringComparison.OrdinalIgnoreCase));
            Assert.True(IsCombined(shared));
            var token = ActivationLink.Match(shared.Html).Groups[1].Value;
            Assert.NotEqual(firstToken, token);

            // The link activates the account; the previous one no longer works.
            var stale = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token = firstToken, password = "AnnouncePassword123" });
            Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
            var activate = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token, password = "AnnouncePassword123" });
            Assert.Equal(HttpStatusCode.OK, activate.StatusCode);
            Assert.True((await AccountOfTeamAsync(teamId))!.EmailVerified);
        }
        finally
        {
            participant2.Email = p2;
            await context.SaveChangesAsync();
        }

        // Activated account: both participants get the plain announcement.
        await ClearAnnouncementsAsync();
        var third = UniqueSubject("Activated");
        Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, third, batchSize: 100)).StatusCode);
        Assert.False(IsCombined(Assert.Single(MailsFor(third), m => m.To == p1)));
        Assert.False(IsCombined(Assert.Single(MailsFor(third), m => m.To == p2)));
    }

    // Verification token and expiry of every account, to check none was touched.
    private async Task<Dictionary<int, (string? Token, DateTime? ExpiresAt)>> AccountTokensAsync()
    {
        using var context = _fixture.CreateDbContext();
        return await context.Users.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => (u.VerificationToken, u.VerificationTokenExpiresAt));
    }

    [Fact]
    public async Task WithoutActivationLink_EveryoneGetsThePlainAnnouncement_AndNoAccountIsTouched()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(1);
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var before = await AccountTokensAsync();
        var subject = UniqueSubject("No activation link");

        var response = await StartAsync(adminJwt, subject, batchSize: 100, includeActivationLink: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await JsonAsync(response)).GetProperty("includeActivationLink").GetBoolean());
        var mails = MailsFor(subject);
        Assert.NotEmpty(mails);
        Assert.DoesNotContain(mails, IsCombined);
        Assert.DoesNotContain(mails, m => m.Html.Contains("/activer-compte") || m.Text.Contains("/activer-compte"));
        Assert.Equal(before, await AccountTokensAsync());
        Assert.False((await JsonAsync(await CurrentAsync(adminJwt))).GetProperty("includeActivationLink").GetBoolean());
    }

    [Fact]
    public async Task WithActivationLink_Participant1WhoseEmailBelongsToAnotherAccount_GetsThePlainAnnouncement_AndTheBatchContinues()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(2);
        var adminJwt = await _fixture.GetAdminJwtAsync();

        // The last registered team loses its account, and its participant 1 takes an email
        // that is already another account's login: its account cannot be created. Every
        // change is undone afterwards.
        var taken = ApiTestFixture.UniqueEmail("ann-taken");
        using var context = _fixture.CreateDbContext();
        var team = await context.Teams.Include(t => t.Players).Include(t => t.Account).OrderBy(t => t.Id).LastAsync();
        var participant1 = team.Participant1()!;
        var originalEmail = participant1.Email;
        var originalAccount = team.Account;
        if (originalAccount != null) context.Users.Remove(originalAccount);
        participant1.Email = taken;
        var other = new Models.User.User { Username = taken, Role = Models.User.UserRoles.User, PasswordHash = "", EmailVerified = false };
        context.Users.Add(other);
        await context.SaveChangesAsync();
        try
        {
            var subject = UniqueSubject("Taken email");

            var response = await StartAsync(adminJwt, subject, batchSize: 100);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var mails = MailsFor(subject);
            Assert.False(IsCombined(Assert.Single(mails, m => m.To == taken)));
            Assert.Null(await AccountOfTeamAsync(team.Id));
            // The rest of the batch went out: every other team's addresses were emailed.
            var others = (await TeamsInDbAsync()).Where(t => t.Id != team.Id).SelectMany(t => t.Addresses).Distinct().ToList();
            Assert.NotEmpty(others);
            Assert.All(others, a => Assert.Contains(mails, m => m.To.Equals(a, StringComparison.OrdinalIgnoreCase)));
        }
        finally
        {
            participant1.Email = originalEmail;
            context.Users.Remove(other);
            if (originalAccount != null)
                context.Users.Add(new Models.User.User
                {
                    Username = originalAccount.Username,
                    PasswordHash = originalAccount.PasswordHash,
                    Role = originalAccount.Role,
                    TeamId = team.Id,
                    EmailVerified = originalAccount.EmailVerified,
                    VerificationToken = originalAccount.VerificationToken,
                    VerificationTokenExpiresAt = originalAccount.VerificationTokenExpiresAt
                });
            await context.SaveChangesAsync();
        }
    }

    // Subject of the usual activation email (the one bulk activation sends).
    private const string ActivationSubject = "Activez votre compte - Sport Challenge Police 54";

    private List<FakeMail> ActivationMailsTo(string email) =>
        Mailgun.Mails.Where(m => m.To == email && m.Subject == ActivationSubject).ToList();

    private record SharedAddress(int TeamB, string Shared, string OtherB, List<string> TeamCAddresses);

    // Issue #43. The first registered team (A) and the second (B) lead batches of one team.
    // A's other players and B's participant 1 share one address, so A's announcement
    // reaches it in batch 1 and B comes up in batch 2. B's account is pending, or
    // activated when asked. Every change is undone afterwards.
    private async Task WithSharedAddressAcrossBatchesAsync(bool activated, Func<SharedAddress, Task> body)
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(3);
        using var context = _fixture.CreateDbContext();
        var teams = await context.Teams.Include(t => t.Players).Include(t => t.Account).OrderBy(t => t.Id).Take(3).ToListAsync();
        var playersA = teams[0].Players.OrderBy(p => p.Id).ToList();
        var playersB = teams[1].Players.OrderBy(p => p.Id).ToList();
        var originals = playersA.Concat(playersB).Select(p => (Player: p, p.Email)).ToList();
        var account = teams[1].Account;
        var original = account == null ? null : new { account.Id, account.EmailVerified, account.VerificationToken, account.VerificationTokenExpiresAt };

        var shared = ApiTestFixture.UniqueEmail("ann-shared");
        var otherB = ApiTestFixture.UniqueEmail("ann-shared-b2");
        playersA[0].Email = ApiTestFixture.UniqueEmail("ann-shared-a1");
        foreach (var p in playersA.Skip(1)) p.Email = shared;
        playersB[0].Email = shared;
        foreach (var p in playersB.Skip(1)) p.Email = otherB;
        if (account != null)
            account.EmailVerified = activated;
        else if (activated)
            context.Users.Add(new Models.User.User { Username = shared, Role = Models.User.UserRoles.User, TeamId = teams[1].Id, EmailVerified = true });
        await context.SaveChangesAsync();
        try
        {
            var teamC = (await TeamsInDbAsync()).Single(t => t.Id == teams[2].Id);
            await body(new SharedAddress(teams[1].Id, shared, otherB, teamC.Addresses));
        }
        finally
        {
            Mailgun.Refuse = null;
            foreach (var (player, email) in originals) player.Email = email;
            await context.SaveChangesAsync();
            using var restore = _fixture.CreateDbContext();
            if (original == null)
                await restore.Users.Where(u => u.TeamId == teams[1].Id).ExecuteDeleteAsync();
            else
                await restore.Users.Where(u => u.Id == original.Id).ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.EmailVerified, original.EmailVerified)
                    .SetProperty(u => u.VerificationToken, original.VerificationToken)
                    .SetProperty(u => u.VerificationTokenExpiresAt, original.VerificationTokenExpiresAt));
        }
    }

    private async Task<int> TeamsReachedAsync(string adminJwt) =>
        (await JsonAsync(await CurrentAsync(adminJwt))).GetProperty("teamsReached").GetInt32();

    private async Task<List<string?>> FailedAddressesAsync(string adminJwt) =>
        (await JsonAsync(await CurrentAsync(adminJwt))).GetProperty("failures").EnumerateArray()
            .Select(f => f.GetProperty("email").GetString()).ToList();

    [Fact]
    public async Task WithActivationLink_PendingParticipant1AlreadyReachedInAnEarlierBatch_GetsTheActivationEmailOnly()
    {
        await WithSharedAddressAcrossBatchesAsync(activated: false, async s =>
        {
            var adminJwt = await _fixture.GetAdminJwtAsync();
            var subject = UniqueSubject("Shared across batches");
            Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, subject, batchSize: 1)).StatusCode);
            Assert.False(IsCombined(Assert.Single(MailsFor(subject), m => m.To == s.Shared)));
            Assert.Empty(ActivationMailsTo(s.Shared));
            var reachedAfterA = await TeamsReachedAsync(adminJwt);

            // Batch 2 is team B: its participant 1 gets the usual activation email, with
            // the account's current link, never the announcement a second time.
            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Single(MailsFor(subject), m => m.To == s.Shared);
            var activation = Assert.Single(ActivationMailsTo(s.Shared));
            var token = ActivationLink.Match(activation.Html).Groups[1].Value;
            Assert.Equal((await AccountOfTeamAsync(s.TeamB))!.VerificationToken, token);
            Assert.Single(MailsFor(subject), m => m.To == s.OtherB);
            Assert.Equal(reachedAfterA + 1, await TeamsReachedAsync(adminJwt));
            Assert.DoesNotContain(s.Shared, await FailedAddressesAsync(adminJwt));

            // Team B counts as reached: batch 3 moves on, nothing more to the shared address.
            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Contains(MailsFor(subject), m => s.TeamCAddresses.Contains(m.To.ToLowerInvariant()));
            Assert.Single(MailsFor(subject), m => m.To == s.Shared);
            Assert.Single(ActivationMailsTo(s.Shared));
        });
    }

    [Fact]
    public async Task WithoutActivationLink_Participant1AlreadyReachedInAnEarlierBatch_GetsNothingMore()
    {
        await WithSharedAddressAcrossBatchesAsync(activated: false, async s =>
        {
            var adminJwt = await _fixture.GetAdminJwtAsync();
            var subject = UniqueSubject("Shared across batches, no link");
            Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, subject, batchSize: 1, includeActivationLink: false)).StatusCode);
            var reachedAfterA = await TeamsReachedAsync(adminJwt);

            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Single(MailsFor(subject), m => m.To == s.Shared);
            Assert.Empty(ActivationMailsTo(s.Shared));
            Assert.Single(MailsFor(subject), m => m.To == s.OtherB);
            Assert.Equal(reachedAfterA + 1, await TeamsReachedAsync(adminJwt));
        });
    }

    [Fact]
    public async Task WithActivationLink_ActivatedParticipant1AlreadyReachedInAnEarlierBatch_GetsNothingMore()
    {
        await WithSharedAddressAcrossBatchesAsync(activated: true, async s =>
        {
            var adminJwt = await _fixture.GetAdminJwtAsync();
            var subject = UniqueSubject("Shared across batches, activated");
            Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, subject, batchSize: 1)).StatusCode);
            var reachedAfterA = await TeamsReachedAsync(adminJwt);
            var tokenBefore = (await AccountOfTeamAsync(s.TeamB))!.VerificationToken;

            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Single(MailsFor(subject), m => m.To == s.Shared);
            Assert.Empty(ActivationMailsTo(s.Shared));
            Assert.Single(MailsFor(subject), m => m.To == s.OtherB);
            Assert.Equal(tokenBefore, (await AccountOfTeamAsync(s.TeamB))!.VerificationToken);
            Assert.Equal(reachedAfterA + 1, await TeamsReachedAsync(adminJwt));
        });
    }

    [Fact]
    public async Task WithActivationLink_FailedActivationEmail_IsListedAndRetriedFirst()
    {
        await WithSharedAddressAcrossBatchesAsync(activated: false, async s =>
        {
            var adminJwt = await _fixture.GetAdminJwtAsync();
            var subject = UniqueSubject("Shared across batches, failing");
            Mailgun.Refuse = (to, mailSubject) => to == s.Shared && mailSubject == ActivationSubject;
            Assert.Equal(HttpStatusCode.OK, (await StartAsync(adminJwt, subject, batchSize: 1)).StatusCode);
            var reachedAfterA = await TeamsReachedAsync(adminJwt);

            // Batch 2: the activation email fails; team B is not reached yet.
            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Single(ActivationMailsTo(s.Shared));
            Assert.Contains(s.Shared, await FailedAddressesAsync(adminJwt));
            Assert.Equal(reachedAfterA, await TeamsReachedAsync(adminJwt));

            // Batch 3 retries it before team C, still without the announcement.
            Mailgun.Refuse = null;
            Clock.Advance(TimeSpan.FromHours(24));
            Assert.Equal(1, await RunDueBatchAsync());
            Assert.Equal(2, ActivationMailsTo(s.Shared).Count);
            Assert.True(ActivationMailsTo(s.Shared)[1].Delivered);
            Assert.Single(MailsFor(subject), m => m.To == s.Shared);
            Assert.Single(MailsFor(subject), m => m.To == s.OtherB);
            Assert.DoesNotContain(MailsFor(subject), m => s.TeamCAddresses.Contains(m.To.ToLowerInvariant()));
            Assert.DoesNotContain(s.Shared, await FailedAddressesAsync(adminJwt));
            Assert.Equal(reachedAfterA + 1, await TeamsReachedAsync(adminJwt));
        });
    }

    [Fact]
    public async Task Test_WithActivationLink_IncludesASampleBlock_WithoutItThePlainAnnouncement()
    {
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var withSubject = UniqueSubject("Test with link");
        var withoutSubject = UniqueSubject("Test without link");

        var with = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/test", adminJwt,
            new { subject = withSubject, message = "Bonjour", toEmail = "organizer@example.com", includeActivationLink = true }));
        var without = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Post, "/api/announcements/test", adminJwt,
            new { subject = withoutSubject, message = "Bonjour", toEmail = "organizer@example.com", includeActivationLink = false }));

        Assert.Equal(HttpStatusCode.OK, with.StatusCode);
        Assert.Equal(HttpStatusCode.OK, without.StatusCode);
        var sample = Assert.Single(MailsFor(withSubject));
        Assert.True(IsCombined(sample));
        // A sample: the activation page without any token.
        Assert.Contains("/activer-compte\">Activer mon compte</a>", sample.Html);
        Assert.DoesNotContain("token=", sample.Html);
        var plain = Assert.Single(MailsFor(withoutSubject));
        Assert.False(IsCombined(plain));
        Assert.DoesNotContain("/activer-compte", plain.Html);
    }

    [Fact]
    public async Task Preview_CountsTeamsWithAPendingAccount()
    {
        var adminJwt = await _fixture.GetAdminJwtAsync();

        var response = await _fixture.Client.SendAsync(AuthedRequest(HttpMethod.Get, "/api/announcements/preview?batchSize=20", adminJwt));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var context = _fixture.CreateDbContext();
        var expected = await context.Teams.CountAsync(t => t.Account == null || !t.Account.EmailVerified);
        Assert.Equal(expected, (await JsonAsync(response)).GetProperty("pendingAccounts").GetInt32());
    }

    [Fact]
    public async Task InvalidTransitions_Return409_AndUnknownAnnouncement404()
    {
        await ClearAnnouncementsAsync();
        await EnsureTeamsAsync(3);
        var adminJwt = await _fixture.GetAdminJwtAsync();
        var start = await StartAsync(adminJwt, UniqueSubject("Transitions"), batchSize: 1);
        var id = (await JsonAsync(start)).GetProperty("id").GetInt32();

        async Task AssertConflict(string action, string message)
        {
            var response = await ActionAsync(adminJwt, id, action);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(message, (await JsonAsync(response)).GetProperty("error").GetString());
        }

        await AssertConflict("resume", AnnouncementService.AlreadySendingMessage);
        Assert.Equal(HttpStatusCode.OK, (await ActionAsync(adminJwt, id, "pause")).StatusCode);
        await AssertConflict("pause", AnnouncementService.AlreadyPausedMessage);
        Assert.Equal(HttpStatusCode.OK, (await ActionAsync(adminJwt, id, "cancel")).StatusCode);
        await AssertConflict("pause", AnnouncementService.EndedMessage);
        await AssertConflict("resume", AnnouncementService.EndedMessage);
        await AssertConflict("cancel", AnnouncementService.EndedMessage);

        var unknown = await ActionAsync(adminJwt, id + 1000, "pause");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("Annonce introuvable.", (await JsonAsync(unknown)).GetProperty("error").GetString());
    }
}
