using FluentValidation;

namespace SportsReservationAPI.Models.Announcement
{
    public class StartAnnouncementDtoValidator : AbstractValidator<StartAnnouncementDto>
    {
        public StartAnnouncementDtoValidator()
        {
            Include(new AnnouncementDtoValidator());
            RuleFor(x => x.BatchSize)
                .InclusiveBetween(AnnouncementLimits.MinBatchSize, AnnouncementLimits.MaxBatchSize)
                .WithMessage(AnnouncementLimits.BatchSizeMessage);
        }
    }
}
