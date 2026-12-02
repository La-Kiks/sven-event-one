namespace SportsReservationAPI.Models.Announcement
{
    public class AnnouncementDto
    {
        public string Subject { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        // Combined email with the activation link for participant 1 of a pending
        // account (on the test send: a sample block). On unless the admin opts out.
        public bool IncludeActivationLink { get; set; } = true;
    }
}
