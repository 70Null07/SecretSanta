using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecretSanta.ApiService.DTOs;
using SecretSanta.ApiService.Services;

namespace SecretSanta.ApiService.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class GiftsController(AppDbContext db) : ControllerBase
    {
        private readonly AppDbContext _db = db;

        [HttpPost("{gameId}/gifts")]
        public async Task<IActionResult> AddGift(int gameId, [FromBody] UserGiftDto dto)
        {
            if (!this.TryGetCurrentUserId(out var userId))
                return Unauthorized();

            await using var transaction = await _db.Database.BeginTransactionAsync();
            var game = await GameService.LockAsync(_db, gameId);
            if (game == null) return this.ApiError(StatusCodes.Status404NotFound, "game_not_found");

            if (!await CanAccessGame(gameId, userId))
                return Forbid();

            var gift = new UserGift
            {
                GameId = gameId,
                UserId = userId,
                GiftName = dto.GiftName,
                DeliveryMethod = dto.DeliveryMethod
            };
            _db.UserGifts.Add(gift);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Ok(dto);
        }

        [HttpGet("{gameId}/gifts")]
        public async Task<IActionResult> GetUserGifts(int gameId)
        {
            if (!this.TryGetCurrentUserId(out var userId))
                return Unauthorized();

            if (!await _db.Games.AnyAsync(g => g.GameId == gameId))
                return this.ApiError(StatusCodes.Status404NotFound, "game_not_found");

            if (!await CanAccessGame(gameId, userId))
                return Forbid();

            var gifts = await _db.UserGifts
                .Where(g => g.GameId == gameId && g.UserId == userId)
                .Select(g => new UserGiftDto
                {
                    UserGiftId = g.UserGiftId,
                    GiftName = g.GiftName,
                    DeliveryMethod = g.DeliveryMethod
                })
                .ToListAsync();

            return Ok(gifts);
        }

        [HttpDelete("{gameId}/gifts/{giftId}")]
        public async Task<IActionResult> DeleteGift(int gameId, int giftId)
        {
            if (!this.TryGetCurrentUserId(out var userId))
                return Unauthorized();

            await using var transaction = await _db.Database.BeginTransactionAsync();
            if (await GameService.LockAsync(_db, gameId) is null)
                return this.ApiError(StatusCodes.Status404NotFound, "game_not_found");

            if (!await CanAccessGame(gameId, userId))
                return Forbid();

            var gift = await _db.UserGifts.FirstOrDefaultAsync(g =>
                g.UserGiftId == giftId &&
                g.GameId == gameId &&
                g.UserId == userId);

            if (gift == null)
                return this.ApiError(StatusCodes.Status404NotFound, "gift_not_found");

            _db.UserGifts.Remove(gift);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok();
        }

        private Task<bool> CanAccessGame(int gameId, int userId) =>
            _db.Games.AnyAsync(g => g.GameId == gameId &&
                (g.CreatorId == userId || g.UserGames.Any(ug => ug.UserId == userId)));

    }
}

