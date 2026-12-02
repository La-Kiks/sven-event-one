namespace SportsReservationAPI.Models.User
{
    public class BulkAccountResult
    {
        public int TeamId { get; set; }
        public string TeamName { get; set; } = "";
        public string Status { get; set; } = ""; // BulkSendStatus.Sent | BulkSendStatus.Failed
        public string? Error { get; set; }
    }
}
