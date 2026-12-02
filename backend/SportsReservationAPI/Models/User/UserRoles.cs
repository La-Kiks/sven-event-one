namespace SportsReservationAPI.Models.User
{
    // User.Role values, also the JWT role claim and [Authorize(Roles = ...)] names.
    public static class UserRoles
    {
        public const string Admin = "Admin";
        public const string User = "User";
    }
}
