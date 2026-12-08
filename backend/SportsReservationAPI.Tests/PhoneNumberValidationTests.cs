using SportsReservationAPI.Models.Player;
using Xunit;

namespace SportsReservationAPI.Tests;

// Validator-level tests: no HTTP and no team registration (the suite's team budget is near MaxTeams).
// Both validators share the phone rule, so each case runs through both.
public class PhoneNumberValidationTests
{
    public static TheoryData<string> AcceptedNumbers => new()
    {
        "0612345678",
        "06 12 34 56 78",
        "06.12.34.56.78",
        "06-12-34-56-78",
        " 06 12 34 56 78 ",
        "+33612345678",
        "+33 6 12 34 56 78",
        "(06) 12 34 56 78",
    };

    public static TheoryData<string> RefusedNumbers => new()
    {
        "abc",
        "12",
        "06 12 34",
        "0612345678901234567",
        "00612345678",
    };

    private static bool CreateAccepts(string phone) =>
        !new CreatePlayerDtoValidator().Validate(new CreatePlayerDto { PhoneNumber = phone })
            .Errors.Any(e => e.PropertyName == nameof(CreatePlayerDto.PhoneNumber));

    private static bool UpdateAccepts(string phone) =>
        !new UpdatePlayerDtoValidator().Validate(new UpdatePlayerDto { PhoneNumber = phone })
            .Errors.Any(e => e.PropertyName == nameof(UpdatePlayerDto.PhoneNumber));

    [Theory]
    [MemberData(nameof(AcceptedNumbers))]
    public void AcceptsFrenchAndInternationalFormats(string phone)
    {
        Assert.True(CreateAccepts(phone), $"registration refused '{phone}'");
        Assert.True(UpdateAccepts(phone), $"team editing refused '{phone}'");
    }

    [Theory]
    [MemberData(nameof(RefusedNumbers))]
    public void RefusesInvalidNumbers(string phone)
    {
        Assert.False(CreateAccepts(phone), $"registration accepted '{phone}'");
        Assert.False(UpdateAccepts(phone), $"team editing accepted '{phone}'");
    }

    [Fact]
    public void RefusalUsesTheFrenchMessage()
    {
        var error = new UpdatePlayerDtoValidator().Validate(new UpdatePlayerDto { PhoneNumber = "abc" })
            .Errors.Single(e => e.PropertyName == nameof(UpdatePlayerDto.PhoneNumber));
        Assert.Equal("Le numéro de téléphone n'est pas valide.", error.ErrorMessage);
    }
}
