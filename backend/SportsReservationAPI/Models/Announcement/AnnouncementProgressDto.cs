namespace SportsReservationAPI.Models.Announcement
{
    public class AnnouncementProgressDto
    {
        public int Id { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int BatchSize { get; set; }
        // Lower-case status name, e.g. "sending".
        public string Status { get; set; } = string.Empty;
        public DateTime StartedAt { get; set; }
        public DateTime? LastBatchAt { get; set; }
        public int BatchesSent { get; set; }
        // Batches sent so far plus those still needed for the teams not yet reached.
        public int TotalBatches { get; set; }
        // Target teams that still exist, and those among them with every address sent.
        public int TeamsTotal { get; set; }
        public int TeamsReached { get; set; }
        public List<AnnouncementFailureDto> Failures { get; set; } = [];
    }

    public class AnnouncementFailureDto
    {
        public string Email { get; set; } = string.Empty;
        public string TeamName { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
        public DateTime LastAttemptAt { get; set; }
    }

    public class AnnouncementPreviewDto
    {
        public int Teams { get; set; }
        public int Addresses { get; set; }
        public int Batches { get; set; }
    }
}
