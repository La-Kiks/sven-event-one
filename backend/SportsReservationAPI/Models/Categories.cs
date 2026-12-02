namespace SportsReservationAPI.Models
{
    // Player and team category values, as stored in the Category columns and sent
    // in JSON. Mirrored by ui/src/app/models/category.ts.
    public static class Categories
    {
        public const string Man = "man";
        public const string Woman = "woman";
        public const string Mixt = "mixt";

        public static readonly IReadOnlySet<string> All = new HashSet<string> { Man, Woman, Mixt };
    }
}
