using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SportsReservationAPI.Tests;

[Collection("Api")]
public class AuthTests
{
    private readonly ApiTestFixture _fixture;

    public AuthTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Login_WithCorrectAdminCredentials_ReturnsAdminRoleToken()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new
        {
            username = Environment.GetEnvironmentVariable("ADMIN_USERNAME"),
            password = Environment.GetEnvironmentVariable("ADMIN_PASSWORD")
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("Admin", body.GetProperty("role").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("token").GetString()));
    }

    [Fact]
    public async Task Login_WithWrongPassword_ReturnsUnauthorized()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new
        {
            username = Environment.GetEnvironmentVariable("ADMIN_USERNAME"),
            password = "definitely-not-the-right-password"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("Email ou mot de passe incorrect.", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Login_ForPendingUnactivatedAccount_ReturnsUnauthorizedNotServerError()
    {
        var email = ApiTestFixture.UniqueEmail("pending");
        await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "PendingLoginTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email, phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("pending2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });

        // Account exists but has never been activated (empty PasswordHash) — must 401 cleanly, not 500.
        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "anything" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Activate_WithValidToken_SetsPasswordAndReturnsUserRoleToken()
    {
        var participant1 = ApiTestFixture.UniqueEmail("activate-ok");
        var teamResponse = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "ActivateOkTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = participant1, phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("activate-ok2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });
        teamResponse.EnsureSuccessStatusCode();

        using var context = _fixture.CreateDbContext();
        var user = await context.Users.FirstAsync(u => u.Username == participant1);
        var token = user.VerificationToken!;

        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token, password = "BrandNewPassword123" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("User", body.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Activate_WithInvalidToken_ReturnsBadRequest()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token = "this-token-does-not-exist", password = "SomePassword123" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Activate_WithExpiredToken_ReturnsBadRequest()
    {
        var participant1 = ApiTestFixture.UniqueEmail("expired");
        await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "ExpiredTokenTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = participant1, phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("expired2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });

        // No API path produces an already-expired token — back-date it directly
        // to exercise UserService.VerifyAndSetPasswordAsync's expiry check.
        string token;
        using (var context = _fixture.CreateDbContext())
        {
            var user = await context.Users.FirstAsync(u => u.Username == participant1);
            token = user.VerificationToken!;
            user.VerificationTokenExpiresAt = DateTime.UtcNow.AddDays(-1);
            await context.SaveChangesAsync();
        }

        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token, password = "SomePassword123" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Activate_WithAlreadyUsedToken_ReturnsBadRequestAndKeepsFirstPassword()
    {
        var participant1 = ApiTestFixture.UniqueEmail("used-token");
        var createResponse = await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "UsedTokenTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = participant1, phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("used-token2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });
        createResponse.EnsureSuccessStatusCode();

        string token;
        using (var context = _fixture.CreateDbContext())
        {
            token = (await context.Users.FirstAsync(u => u.Username == participant1)).VerificationToken!;
        }

        var first = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token, password = "FirstPassword123" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token, password = "SecondPassword456" });

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        var body = await second.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("Ce lien d'activation est invalide ou a expiré.", body.GetProperty("error").GetString());

        var loginWithFirst = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = participant1, password = "FirstPassword123" });
        Assert.Equal(HttpStatusCode.OK, loginWithFirst.StatusCode);
    }

    [Fact]
    public async Task Activate_WithPasswordUnder8Characters_ReturnsBadRequest()
    {
        var participant1 = ApiTestFixture.UniqueEmail("short-pw");
        await _fixture.Client.PostAsJsonAsync("/api/teams/create-team", new
        {
            teamDto = new { teamName = "ShortPwTeam", version = "short", administration = "none" },
            playerDtos = new[]
            {
                new { firstName = "Alice", lastName = "Test", email = participant1, phoneNumber = "+33612345678", category = "woman", outfit = "no", volunteer = false, acceptMails = true },
                new { firstName = "Bob", lastName = "Test", email = ApiTestFixture.UniqueEmail("short-pw2"), phoneNumber = "+33612345679", category = "man", outfit = "no", volunteer = false, acceptMails = true }
            }
        });

        using var context = _fixture.CreateDbContext();
        var user = await context.Users.FirstAsync(u => u.Username == participant1);

        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token = user.VerificationToken, password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Le mot de passe doit contenir au moins 8 caractères.", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Login_AfterTenFailures_ReturnsTooManyRequestsEvenWithCorrectPassword()
    {
        var email = ApiTestFixture.UniqueEmail("lockout");
        await _fixture.RegisterAndActivateTeamAsync("LockoutTeam", email, ApiTestFixture.UniqueEmail("lockout2"), "CorrectPassword123");

        for (var i = 0; i < 10; i++)
        {
            var bad = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "wrong-password" });
            Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        }

        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "CorrectPassword123" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("Trop de tentatives de connexion. Réessayez dans 15 minutes.", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Login_SuccessResetsFailureCounter()
    {
        var email = ApiTestFixture.UniqueEmail("lockreset");
        await _fixture.RegisterAndActivateTeamAsync("LockResetTeam", email, ApiTestFixture.UniqueEmail("lockreset2"), "CorrectPassword123");

        for (var i = 0; i < 9; i++)
            await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "wrong-password" });

        var ok = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "CorrectPassword123" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        for (var i = 0; i < 9; i++)
            await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "wrong-password" });

        var stillOk = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "CorrectPassword123" });
        Assert.Equal(HttpStatusCode.OK, stillOk.StatusCode);
    }

    [Fact]
    public async Task Login_LockoutIsCaseInsensitive()
    {
        var email = ApiTestFixture.UniqueEmail("lockcase");
        await _fixture.RegisterAndActivateTeamAsync("LockCaseTeam", email, ApiTestFixture.UniqueEmail("lockcase2"), "CorrectPassword123");

        for (var i = 0; i < 10; i++)
            await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email.ToUpperInvariant(), password = "wrong-password" });

        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "CorrectPassword123" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task Activate_ClearsLoginLockout()
    {
        var email = ApiTestFixture.UniqueEmail("lockactivate");
        await _fixture.RegisterAndActivateTeamAsync("LockActivateTeam", email, ApiTestFixture.UniqueEmail("lockactivate2"), "CorrectPassword123");

        for (var i = 0; i < 10; i++)
            await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "wrong-password" });
        var locked = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "CorrectPassword123" });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);

        // Simulates the token a forgot-password email would carry (the endpoint
        // itself is budget-limited across the suite, so it isn't called here).
        var token = Guid.NewGuid().ToString("N");
        using (var context = _fixture.CreateDbContext())
        {
            var user = await context.Users.FirstAsync(u => u.Username == email);
            user.VerificationToken = token;
            user.VerificationTokenExpiresAt = DateTime.UtcNow.AddDays(1);
            await context.SaveChangesAsync();
        }

        var activate = await _fixture.Client.PostAsJsonAsync("/api/auth/activate", new { token, password = "NewPassword456" });
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);

        var login = await _fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = email, password = "NewPassword456" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }
}
