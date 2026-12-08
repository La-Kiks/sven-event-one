using System.Text.RegularExpressions;

namespace SportsReservationAPI.Models.Player
{
    // The phone number rule shared by the create and update validators. People type
    // French numbers the way they read them ("06 12 34 56 78", "06.12.34.56.78"), so
    // separators are ignored; what remains must be a French national number (0 + 9
    // digits) or an international one (optional +, 7 to 15 digits).
    public static partial class PhoneNumbers
    {
        [GeneratedRegex(@"[\s.\-()]")]
        private static partial Regex Separators();

        [GeneratedRegex(@"^(0[1-9]\d{8}|\+?[1-9]\d{6,14})$")]
        private static partial Regex ValidDigits();

        public static bool IsValid(string? phoneNumber) =>
            phoneNumber != null && ValidDigits().IsMatch(Separators().Replace(phoneNumber, ""));
    }
}
