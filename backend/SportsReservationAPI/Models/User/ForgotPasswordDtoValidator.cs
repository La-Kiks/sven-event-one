using FluentValidation;

namespace SportsReservationAPI.Models.User
{
    public class ForgotPasswordDtoValidator : AbstractValidator<ForgotPasswordDto>
    {
        public ForgotPasswordDtoValidator()
        {
            RuleFor(x => x.Email)
                .NotEmpty().WithMessage("L'adresse email est obligatoire.")
                .EmailAddress().WithMessage("L'adresse email n'est pas valide.");
        }
    }
}
