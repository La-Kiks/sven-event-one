namespace SportsReservationAPI.Models.Team
{
    public class Team
    {
        public int Id { get; set; }
        public required string Name { get; set; }
        public required string Version { get; set; }
        public string Category { get; set; } = string.Empty;
        public required string Administration { get; set; }
        public bool IsPaid { get; set; } = false;

        public List<Player.Player> Players { get; set; } = [];
        public User.User? Account { get; set; }

        // Participant 1 is the earliest-created player row (lowest Id): their email is the
        // team's login. EF's navigation order isn't stable, so never use Players[0].
        // A method (not a property) so EF doesn't map it and JSON never serialises it.
        // Requires Players to be loaded (Include); null when the team has no players.
        public Player.Player? Participant1() => Players.MinBy(p => p.Id);
    }
}
