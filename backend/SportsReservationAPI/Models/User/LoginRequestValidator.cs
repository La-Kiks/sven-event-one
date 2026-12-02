using FluentValidation;
using SportsReservationAPI.Controllers;

namespace SportsReservationAPI.Models.User
{
    // Only rejects an explicit JSON null (which used to hit the implicit
    // DataAnnotations [Required], now disabled): an empty string still goes
    // through the normal credential check and its 401.
    public class LoginRequestValidator : AbstractValidator<LoginRequest>
    {
        public LoginRequestValidator()
        {
            RuleFor(x => x.Username)
                .NotNull().WithMessage("Veuillez saisir votre email et votre mot de passe.");
            RuleFor(x => x.Password)
                .NotNull().WithMessage("Veuillez saisir votre email et votre mot de passe.");
        }
    }
}
