namespace SportsReservationAPI.Models.User
{
    // What it takes to email a team's activation link: the pending account (new or
    // existing, with a fresh token) and participant 1's address, first name and link.
    public record PendingAccountActivation(User Account, string Email, string FirstName, string ActivationUrl);
}
