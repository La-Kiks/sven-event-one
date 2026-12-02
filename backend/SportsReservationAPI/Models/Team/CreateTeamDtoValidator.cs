using FluentValidation;

namespace SportsReservationAPI.Models.Team
{
    public class CreateTeamDtoValidator: AbstractValidator<CreateTeamDto>
    {
        // Mirrors the option values in inscription-form.component.html — this DTO
        // is also reused for the participant self-edit path (UpdateTeamWithPlayersDto),
        // so a malformed direct API call on either path can't leave a team with a
        // Version/Administration value the frontend has no matching option for
        // (which renders as a silently-blank field instead of a validation error).
        private static readonly HashSet<string> ValidVersions = ["short", "long"];
        private static readonly HashSet<string> ValidAdministrations =
            ["none", "gendarmerie", "militaire", "penitancier", "municipale", "nationale", "pompier"];

        public CreateTeamDtoValidator()
        {
            RuleFor(t => t.TeamName)
                .NotEmpty().WithMessage("Le nom d'équipe est obligatoire.")
                .MaximumLength(100).WithMessage("Le nom d'équipe ne doit pas dépasser 100 caractères.");
            RuleFor(t => t.Version)
                .NotEmpty().WithMessage("La version est obligatoire.")
                .MaximumLength(50).WithMessage("La version ne doit pas dépasser 50 caractères.")
                .Must(ValidVersions.Contains).WithMessage("La version choisie n'est pas valide.");
            RuleFor(t => t.Administration)
                .NotEmpty().WithMessage("L'administration est obligatoire.")
                .Must(ValidAdministrations.Contains).WithMessage(
                    "L'administration choisie n'est pas valide.");
        }
    }
}
