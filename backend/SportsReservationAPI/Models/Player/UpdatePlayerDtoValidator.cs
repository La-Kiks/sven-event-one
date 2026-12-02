using FluentValidation;

namespace SportsReservationAPI.Models.Player
{
    public class UpdatePlayerDtoValidator : AbstractValidator<UpdatePlayerDto>
    {
        // Mirrors the option values in inscription-form.component.html — see the
        // matching comment in CreatePlayerDtoValidator for why this isn't just
        // NotEmpty().
        private static readonly HashSet<string> ValidOutfits = ["yes", "lend", "no"];

        public UpdatePlayerDtoValidator()
        {
            RuleFor(p => p.Id)
                .GreaterThan(0).WithMessage("L'identifiant du participant n'est pas valide.");

            RuleFor(p => p.FirstName)
                .NotEmpty().WithMessage("Le prénom est obligatoire.")
                .MaximumLength(50).WithMessage("Le prénom ne doit pas dépasser 50 caractères.");

            RuleFor(p => p.LastName)
                .NotEmpty().WithMessage("Le nom est obligatoire.")
                .MaximumLength(50).WithMessage("Le nom ne doit pas dépasser 50 caractères.");

            RuleFor(p => p.Email)
                .NotEmpty().WithMessage("L'adresse email est obligatoire.")
                .EmailAddress().WithMessage("L'adresse email n'est pas valide.");

            RuleFor(p => p.PhoneNumber)
                .NotEmpty().WithMessage("Le numéro de téléphone est obligatoire.")
                .Matches(@"^\+?[1-9]\d{1,14}$").WithMessage("Le numéro de téléphone n'est pas valide.");

            RuleFor(p => p.Category)
                .NotEmpty().WithMessage("La catégorie est obligatoire.")
                .Must(Categories.All.Contains).WithMessage("La catégorie choisie n'est pas valide.");

            RuleFor(p => p.Outfit)
                .NotEmpty().WithMessage("Le choix de tenue est obligatoire.")
                .Must(ValidOutfits.Contains).WithMessage("Le choix de tenue n'est pas valide.");

            RuleFor(p => p.Volunteer)
                .NotNull().WithMessage("Veuillez indiquer si vous souhaitez être bénévole.");

            RuleFor(p => p.AcceptMails).NotNull()
                .WithMessage("Veuillez indiquer si vous acceptez de recevoir nos emails.");
        }
    }
}
