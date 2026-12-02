namespace SportsReservationAPI.Tests;

// A clock that tests move forward by hand (registered as the app's TimeProvider in
// CustomWebApplicationFactory). Starts at the real time; only AnnouncementService reads it.
public class TestClock : TimeProvider
{
    private DateTimeOffset _now = TimeProvider.System.GetUtcNow();
    private readonly object _sync = new();

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync) return _now;
    }

    public void Advance(TimeSpan by)
    {
        lock (_sync) _now += by;
    }
}
