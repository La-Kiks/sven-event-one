namespace SportsReservationAPI.Models.Announcement
{
    // A message composed once and emailed in announcement batches (GLOSSARY.md,
    // docs/adr/0002). Subject, message and batch size never change after start:
    // there is deliberately no setter path from the API once the row exists.
    public class Announcement
    {
        public int Id { get; set; }
        public required string Subject { get; set; }
        public required string Message { get; set; }
        public int BatchSize { get; set; }
        // Participant 1 of a team whose account is pending gets the announcement and
        // their activation link in one combined email (issue #37).
        public bool IncludeActivationLink { get; set; }

        // Stored as a string so new statuses need no migration.
        public AnnouncementStatus Status { get; set; }

        public DateTime StartedAt { get; set; }
        // Reference for the next batch: AnnouncementScheduler sends one 24 hours after it.
        public DateTime? LastBatchAt { get; set; }
        public int BatchesSent { get; set; }

        // Teams registered when the announcement started; never grows afterwards.
        public List<AnnouncementTarget> Targets { get; set; } = [];
        public List<AnnouncementDelivery> Deliveries { get; set; } = [];
    }

    public enum AnnouncementStatus
    {
        // In progress (sending or paused): only one announcement at a time.
        // Sending: the scheduler sends a batch every 24 hours.
        Sending,
        // Paused by the admin: the scheduler skips it until it is resumed.
        Paused,
        // Ended: cancelled by the admin (final), or finished when no target team
        // still has an address not sent successfully, or no target team is left.
        Cancelled,
        Finished
    }

    // One team targeted by an announcement. No foreign key to Teams on purpose:
    // a team deleted later simply no longer matches, and is skipped.
    public class AnnouncementTarget
    {
        public int AnnouncementId { get; set; }
        public int TeamId { get; set; }
    }

    // Delivery of one announcement to one email address (trimmed, lower-case).
    // Sent addresses are never emailed again; failed ones are retried first.
    public class AnnouncementDelivery
    {
        public int Id { get; set; }
        public int AnnouncementId { get; set; }
        public required string Email { get; set; }
        // Team the last attempt was made for (no foreign key, see AnnouncementTarget).
        public int TeamId { get; set; }
        public bool Sent { get; set; }
        // With the activation option: this address got its activation link with this
        // announcement (combined email, or the usual activation email alone when the
        // announcement had already reached it for another team, issue #43), or no link
        // could be prepared for it. Participant 1 of a pending team whose address is
        // sent but not handled still needs the activation email.
        public bool ActivationHandled { get; set; }
        // Last failure of the announcement email, or of the activation email when the
        // announcement itself was sent.
        public string? LastError { get; set; }
        public DateTime LastAttemptAt { get; set; }
    }
}
