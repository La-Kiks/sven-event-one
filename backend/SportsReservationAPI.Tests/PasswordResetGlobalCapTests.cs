using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SportsReservationAPI.Services;
using Xunit;

namespace SportsReservationAPI.Tests;

// Second host on the same test database, whose password-reset limiter has a
// tiny global cap and a per-IP limit high enough to never trigger. Needed
// because the main fixture's limiter is a process-wide singleton (5/h per IP
// makes the real 20/day cap unreachable). Startup (migrate + dev-admin seed)
// re-runs against the shared database; both steps are idempotent.
public class SmallResetCapWebApplicationFactory : CustomWebApplicationFactory
{
    public const int GlobalCap = 2;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<PasswordResetRateLimiter>();
            services.AddSingleton(new PasswordResetRateLimiter(
                maxRequestsPerIpPerHour: 100,
                maxGlobalPerDay: GlobalCap));
        });
    }
}

// In the "Api" collection so it runs after the fixture has (re)created the
// database and never in parallel with the other integration tests.
// Does not use the main host's /api/auth/forgot-password budget.
[Collection("Api")]
public class PasswordResetGlobalCapTests
{
    private readonly ApiTestFixture _fixture;

    public PasswordResetGlobalCapTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ForgotPassword_GlobalCap_CountsOnlyResetsActuallyIssued()
    {
        var alice = ApiTestFixture.UniqueEmail("cap-a");
        var bob = ApiTestFixture.UniqueEmail("cap-b");
        await _fixture.RegisterAndActivateTeamAsync("CapTeamA", alice, ApiTestFixture.UniqueEmail("cap-a2"));
        await _fixture.RegisterAndActivateTeamAsync("CapTeamB", bob, ApiTestFixture.UniqueEmail("cap-b2"));
        var aliceActivationToken = await GetTokenAsync(alice);
        var bobActivationToken = await GetTokenAsync(bob);

        using var factory = new SmallResetCapWebApplicationFactory();
        using var client = factory.CreateClient();

        // Unknown emails exceed the cap in number but must not consume it.
        for (var i = 0; i < SmallResetCapWebApplicationFactory.GlobalCap + 1; i++)
        {
            var unknown = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = ApiTestFixture.UniqueEmail("cap-unknown") });
            Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        }

        // First real reset is issued.
        var aliceReset = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = alice });
        Assert.Equal(HttpStatusCode.OK, aliceReset.StatusCode);
        var aliceResetToken = await GetTokenAsync(alice);
        Assert.NotEqual(aliceActivationToken, aliceResetToken);

        // Same email in cooldown: silent, nothing issued, cap not consumed.
        var aliceAgain = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = alice });
        Assert.Equal(HttpStatusCode.OK, aliceAgain.StatusCode);
        Assert.Equal(aliceResetToken, await GetTokenAsync(alice));

        // Second real reset is issued: cap now reached.
        var bobReset = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = bob });
        Assert.Equal(HttpStatusCode.OK, bobReset.StatusCode);
        Assert.NotEqual(bobActivationToken, await GetTokenAsync(bob));

        var capped = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = ApiTestFixture.UniqueEmail("cap-after") });
        Assert.Equal(HttpStatusCode.TooManyRequests, capped.StatusCode);
        var body = await capped.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Trop de demandes de réinitialisation aujourd'hui. Réessayez demain.", body.GetProperty("error").GetString());
    }

    private async Task<string?> GetTokenAsync(string email)
    {
        using var context = _fixture.CreateDbContext();
        return (await context.Users.AsNoTracking().FirstAsync(u => u.Username == email)).VerificationToken;
    }
}
