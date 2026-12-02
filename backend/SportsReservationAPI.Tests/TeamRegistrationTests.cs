using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SportsReservationAPI.Tests;

[Collection("Api")]
public class TeamRegistrationTests
{
    private readonly ApiTestFixture _fixture;

    public TeamRegistrationTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreateTeam_WithValidPayload_ReturnsTeamId()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "ValidRegTeam", version = "long", administration = "pompier" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = ApiTestFixture.UniqueEmail("reg1"), phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("reg2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("teamId").GetInt32() > 0);
    }

    [Fact]
    public async Task CreateTeam_WithOnePlayer_ReturnsBadRequest()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "OnePlayerTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = ApiTestFixture.UniqueEmail("onlyone"), phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true }
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Une équipe doit compter exactement deux participants.", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task CreateTeam_WithInvalidEmail_ReturnsFrenchErrorBody()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "InvalidEmailTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = ApiTestFixture.UniqueEmail("bademail1"), phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = "not-an-email", phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("L'adresse email n'est pas valide.", body.GetProperty("error").GetString());
        Assert.False(body.TryGetProperty("title", out _), "validation errors must not use the problem-details shape");
    }

    [Fact]
    public async Task CreateTeam_WithMalformedJson_ReturnsGenericFrenchError()
    {
        // Each case would make System.Text.Json or the model binder fail before
        // the validators run; none of their English text may reach the client.
        var malformedBodies = new[]
        {
            """{"teamDto":{"teamName":"X","version":"short","administration":"none"},"playerDtos":[{"volunteer":"oui"}]}""",
            """{"teamDto": """,
            "",
        };

        foreach (var raw in malformedBodies)
        {
            var response = await _fixture.Client.PostAsync("/api/teams/create-team",
                new StringContent(raw, System.Text.Encoding.UTF8, "application/json"));

            Assert.True(HttpStatusCode.BadRequest == response.StatusCode, $"{raw}: expected 400, got {(int)response.StatusCode}");
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("La requête est invalide. Vérifiez les informations saisies et réessayez.", body.GetProperty("error").GetString());
        }
    }

    [Fact]
    public async Task CreateTeam_WithDuplicateParticipant1Email_ReturnsBadRequest()
    {
        var sharedEmail = ApiTestFixture.UniqueEmail("dup");
        var payload = new
        {
            teamDto = new { teamName = "FirstDupTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = sharedEmail, phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("dup2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        };
        var firstResponse = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", payload);
        firstResponse.EnsureSuccessStatusCode();

        var secondPayload = new
        {
            teamDto = new { teamName = "SecondDupTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Someone", lastName = "Else", email = sharedEmail, phoneNumber = "+33612345680", category = "man", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Other", lastName = "Person", email = ApiTestFixture.UniqueEmail("dup3"), phoneNumber = "+33612345681", category = "woman", outfit = "no", volunteer = false, acceptMails = true }
            }
        };

        var secondResponse = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", secondPayload);

        Assert.Equal(HttpStatusCode.BadRequest, secondResponse.StatusCode);
        var body = await secondResponse.Content.ReadAsStringAsync();
        Assert.Contains("associé", body);
    }

    [Fact]
    public async Task CreateTeam_WhenTeamCapReached_ReturnsConflictAndCreatesNothing()
    {
        // The shared DB already holds other tests' teams, so top it up to the cap
        // with bare filler rows, then remove exactly those rows afterwards so that
        // tests running later in the collection still have room to register.
        var countBefore = await _fixture.Client.GetFromJsonAsync<JsonElement>("/api/teams/count");
        var maxTeams = countBefore.GetProperty("max").GetInt32();
        var missing = Math.Max(0, maxTeams - countBefore.GetProperty("current").GetInt32());

        var fillerIds = new List<int>();
        try
        {
            using (var context = _fixture.CreateDbContext())
            {
                var fillers = Enumerable.Range(0, missing)
                    .Select(i => new SportsReservationAPI.Models.Team.Team
                    {
                        Name = $"CapFillerTeam{i}",
                        Version = "short",
                        Administration = "none"
                    })
                    .ToList();
                context.Teams.AddRange(fillers);
                await context.SaveChangesAsync();
                fillerIds.AddRange(fillers.Select(t => t.Id));
            }

            var atCap = await _fixture.Client.GetFromJsonAsync<JsonElement>("/api/teams/count");
            Assert.True(atCap.GetProperty("isFull").GetBoolean());

            var participant1 = ApiTestFixture.UniqueEmail("cap1");
            var response = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
            {
                teamDto = new { teamName = "OverCapTeam", version = "short", administration = "none" },
                playerDtos = new[]
                {
                    new { firstName = "Alice", lastName = "Test", email = participant1, phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                    new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("cap2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
                }
            });

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal($"Les inscriptions sont closes : le nombre maximum de {maxTeams} équipes a été atteint.", body.GetProperty("error").GetString());

            var afterRefusal = await _fixture.Client.GetFromJsonAsync<JsonElement>("/api/teams/count");
            Assert.Equal(atCap.GetProperty("current").GetInt32(), afterRefusal.GetProperty("current").GetInt32());
            using (var context = _fixture.CreateDbContext())
            {
                Assert.False(await context.Users.AnyAsync(u => u.Username == participant1));
            }
        }
        finally
        {
            using var context = _fixture.CreateDbContext();
            var fillers = await context.Teams.Where(t => fillerIds.Contains(t.Id)).ToListAsync();
            context.Teams.RemoveRange(fillers);
            await context.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task GetTeamCount_IncreasesAfterRegistration()
    {
        var before = await _fixture.Client.GetFromJsonAsync<JsonElement>("/api/teams/count");
        var beforeCount = before.GetProperty("current").GetInt32();

        await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "CountTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = ApiTestFixture.UniqueEmail("count1"), phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("count2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });

        var after = await _fixture.Client.GetFromJsonAsync<JsonElement>("/api/teams/count");
        Assert.Equal(beforeCount + 1, after.GetProperty("current").GetInt32());
    }

    [Fact]
    public async Task CreateTeam_DerivesMixtCategoryWhenPlayersDiffer()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "MixtCategoryTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = ApiTestFixture.UniqueEmail("mixt1"), phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("mixt2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        var teamId = created.GetProperty("teamId").GetInt32();

        var adminJwt = await _fixture.GetAdminJwtAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/Teams/{teamId}");
        request.Headers.Add("Authorization", $"Bearer {adminJwt}");
        var teamResponse = await _fixture.Client.SendAsync(request);
        var team = await teamResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("mixt", team.GetProperty("category").GetString());
    }
}
