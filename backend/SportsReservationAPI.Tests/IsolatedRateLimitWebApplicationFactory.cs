using Microsoft.AspNetCore.Mvc.Testing;

namespace SportsReservationAPI.Tests;

// A second, independent host of the real app with default settings. Its own
// service container means its own singleton rate limiters, so a test can
// exhaust a limiter's budget here without touching the shared ApiTestFixture
// host that the rest of the "Api" collection uses. It points at the same test
// database: only build it inside a test, after the fixture has created the DB.
public class IsolatedRateLimitWebApplicationFactory : WebApplicationFactory<Program>
{
}
