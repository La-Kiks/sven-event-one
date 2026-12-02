using FluentValidation;

namespace SportsReservationAPI.Models.Announcement
{
    public class AnnouncementDtoValidator : AbstractValidator<AnnouncementDto>
    {
        public AnnouncementDtoValidator()
        {
            RuleFor(x => x.Subject)
                .NotEmpty().WithMessage("L'objet est obligatoire.")
                .MaximumLength(200).WithMessage("L'objet ne doit pas dépasser 200 caractères.");
            RuleFor(x => x.Message)
                .NotEmpty().WithMessage("Le message est obligatoire.")
                .MaximumLength(10000).WithMessage("Le message ne doit pas dépasser 10 000 caractères.");
        }
    }
}
