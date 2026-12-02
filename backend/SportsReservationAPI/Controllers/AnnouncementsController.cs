using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SportsReservationAPI.Exceptions;
using SportsReservationAPI.Models.Announcement;
using SportsReservationAPI.Models.User;
using SportsReservationAPI.Services;

namespace SportsReservationAPI.Controllers
{
    [Route("api/announcements")]
    [ApiController]
    [Authorize(Roles = UserRoles.Admin)]
    public class AnnouncementsController : ControllerBase
    {
        private readonly AnnouncementService _announcementService;

        public AnnouncementsController(AnnouncementService announcementService)
        {
            _announcementService = announcementService;
        }

        // The latest announcement with its progress (in progress, finished or cancelled),
        // or 204 when there has never been one.
        [HttpGet("current")]
        public async Task<IActionResult> GetCurrent()
        {
            var progress = await _announcementService.GetCurrentProgressAsync();
            return progress == null ? NoContent() : Ok(progress);
        }

        // Teams, distinct addresses and batches that starting now would take.
        [HttpGet("preview")]
        public async Task<IActionResult> Preview([FromQuery] int batchSize = AnnouncementLimits.DefaultBatchSize)
        {
            if (batchSize < AnnouncementLimits.MinBatchSize || batchSize > AnnouncementLimits.MaxBatchSize)
                return BadRequest(new { error = AnnouncementLimits.BatchSizeMessage });

            return Ok(await _announcementService.PreviewAsync(batchSize));
        }

        [HttpPost("test")]
        public async Task<IActionResult> SendTest([FromBody] TestAnnouncementDto dto)
        {
            var sent = await _announcementService.SendTestAsync(dto.ToEmail, dto.Subject, dto.Message, dto.IncludeActivationLink);
            if (!sent)
                return StatusCode(StatusCodes.Status502BadGateway,
                    new { error = "L'email de test n'a pas pu être envoyé. Vérifiez la configuration Mailgun." });

            return Ok(new { sent = true });
        }

        // Saves the announcement (text locked from now on) and sends batch 1 at once.
        [HttpPost("start")]
        public async Task<IActionResult> Start([FromBody] StartAnnouncementDto dto)
        {
            try
            {
                return Ok(await _announcementService.StartAsync(dto.Subject, dto.Message, dto.BatchSize, dto.IncludeActivationLink));
            }
            catch (AnnouncementConflictException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }

        // Sending -> paused: no batch goes out until it is resumed.
        [HttpPost("{id:int}/pause")]
        public Task<IActionResult> Pause(int id) => ChangeStatus(() => _announcementService.PauseAsync(id));

        // Paused -> sending: next batch 24 hours after the last one, at once if overdue.
        [HttpPost("{id:int}/resume")]
        public Task<IActionResult> Resume(int id) => ChangeStatus(() => _announcementService.ResumeAsync(id));

        // Sending or paused -> cancelled, final.
        [HttpPost("{id:int}/cancel")]
        public Task<IActionResult> Cancel(int id) => ChangeStatus(() => _announcementService.CancelAsync(id));

        private async Task<IActionResult> ChangeStatus(Func<Task<AnnouncementProgressDto?>> change)
        {
            try
            {
                var progress = await change();
                return progress == null ? NotFound(new { error = "Annonce introuvable." }) : Ok(progress);
            }
            catch (AnnouncementConflictException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }
    }
}
