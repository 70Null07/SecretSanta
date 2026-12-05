using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecretSanta.ApiService.Services;

namespace SecretSanta.ApiService.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class AssignmentsController(AppDbContext db, GameService games) : ControllerBase
    {
        private readonly AppDbContext _db = db;

        public class UserGiftDto(string iGiftName, string iDeliv)
        {
            public int UserGiftId { get; set; }
            public string GiftName { get; set; } = iGiftName;
            public string DeliveryMethod { get; set; } = iDeliv;
        }

        public class RecieverGiftDto(string recieverName, List<AssignmentsController.UserGiftDto> recieverGifts)
        {
            public string RecieverName { get; set; } = recieverName;
            public List<UserGiftDto> RecieverGifts { get; set; } = recieverGifts;
        }

        [HttpPost("draw/{gameId}")]
        public async Task<IActionResult> Draw(int gameId, CancellationToken ct)
        {
            if (!this.TryGetCurrentUserId(out var userId)) return Unauthorized();
            return this.GameResult(await games.DrawAsync(gameId, userId, User.IsInRole("Admin"), ct: ct));
        }

        // Посмотреть кому дарить
        [HttpGet("giver/{gameId}")]
        public async Task<IActionResult> GetAssignment(int gameId)
        {
            if (!this.TryGetCurrentUserId(out var userId))
                return Unauthorized();

            var isParticipant = await _db.UserGames
                .AnyAsync(ug => ug.GameId == gameId && ug.UserId == userId);
            if (!isParticipant)
                return Forbid();

            var assignment = await _db.SantaAssignments
                .FirstOrDefaultAsync(a => a.GiverUserId == userId && a.GameId == gameId);

            if (assignment == null)
                return NotFound();

            var receiver = await _db.Users
                .FirstOrDefaultAsync(user => user.UserId == assignment.ReceiverUserId);
            if (receiver == null)
                return this.ApiError(StatusCodes.Status404NotFound, "recipient_not_found");

            var wishes = await _db.UserGifts.Where(a => a.GameId == gameId && a.UserId == assignment.ReceiverUserId).ToListAsync();

            List<UserGiftDto> wisheslist = new();

            foreach(var w in wishes)
            {
                wisheslist.Add(new UserGiftDto(w.GiftName, w.DeliveryMethod));
            }

            var recievergifts = new RecieverGiftDto(receiver.DisplayName, wisheslist);

            return Ok(recievergifts);
        }
    }
}

