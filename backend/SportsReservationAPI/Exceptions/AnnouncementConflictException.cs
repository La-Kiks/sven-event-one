namespace SportsReservationAPI.Exceptions
{
    // An announcement cannot start: one is already in progress, or no team is registered.
    public class AnnouncementConflictException : Exception
    {
        public AnnouncementConflictException(string message) : base(message) { }
    }
}
