using FluentValidation;

namespace SportsReservationAPI.Models.Announcement
{
    public class TestAnnouncementDtoValidator : AbstractValidator<TestAnnouncementDto>
    {
        public TestAnnouncementDtoValidator()
        {
            Include(new AnnouncementDtoValidator());
            RuleFor(x => x.ToEmail)
                .NotEmpty().WithMessage("L'adresse email est obligatoire.")
                .EmailAddress().WithMessage("L'adresse email n'est pas valide.");
        }
    }
}
