namespace SportsReservationAPI.Exceptions
{
    // An announcement cannot start (one is already in progress, or no team is registered),
    // or cannot be paused, resumed or cancelled from its current status. Answered as 409.
    public class AnnouncementConflictException : Exception
    {
        public AnnouncementConflictException(string message) : base(message) { }
    }
}
