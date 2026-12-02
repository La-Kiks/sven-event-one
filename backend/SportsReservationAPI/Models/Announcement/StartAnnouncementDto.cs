namespace SportsReservationAPI.Models.Announcement
{
    public class StartAnnouncementDto : AnnouncementDto
    {
        public int BatchSize { get; set; } = AnnouncementLimits.DefaultBatchSize;
    }

    public static class AnnouncementLimits
    {
        public const int DefaultBatchSize = 20;
        public const int MinBatchSize = 1;
        public const int MaxBatchSize = 100;
        public const string BatchSizeMessage = "La taille des lots doit être comprise entre 1 et 100 équipes.";
    }
}
