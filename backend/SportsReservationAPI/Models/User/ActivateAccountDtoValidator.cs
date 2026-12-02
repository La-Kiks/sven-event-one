using FluentValidation;

namespace SportsReservationAPI.Models.User
{
    public class ActivateAccountDtoValidator : AbstractValidator<ActivateAccountDto>
    {
        public ActivateAccountDtoValidator()
        {
            RuleFor(x => x.Token)
                .NotEmpty().WithMessage("Ce lien d'activation est invalide ou incomplet.");

            RuleFor(x => x.Password)
                .NotEmpty().WithMessage("Le mot de passe est obligatoire.")
                .MinimumLength(8).WithMessage("Le mot de passe doit contenir au moins 8 caractères.");
        }
    }
}
