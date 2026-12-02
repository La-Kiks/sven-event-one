using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SportsReservationAPI.Tests;

// Runs against its own host (IsolatedRateLimitWebApplicationFactory) so that
// using up the per-IP forgot-password budget here does not count against the
// shared fixture's limiter, which PasswordResetTests relies on.
[Collection("Api")]
public class ForgotPasswordIpLimitTests
{
    // Taking the fixture guarantees the test database exists before the
    // isolated host boots.
    public ForgotPasswordIpLimitTests(ApiTestFixture fixture)
    {
        _ = fixture;
    }

    [Fact]
    public async Task ForgotPassword_SixthRequestFromSameClientWithinAnHour_ReturnsTooManyRequests()
    {
        using var factory = new IsolatedRateLimitWebApplicationFactory();
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            var allowed = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = ApiTestFixture.UniqueEmail($"ip-limit{i}") });
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        var sixth = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = ApiTestFixture.UniqueEmail("ip-limit5") });

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        var body = await sixth.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Trop de tentatives depuis cette adresse. Réessayez plus tard.", body.GetProperty("error").GetString());
    }
}
