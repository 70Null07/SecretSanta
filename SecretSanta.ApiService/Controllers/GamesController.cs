using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecretSanta.ApiService.DTOs;
using SecretSanta.ApiService.Services;

namespace SecretSanta.ApiService.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public sealed class GamesController(AppDbContext db, GameService games, TimeProvider clock) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> CreateGame(CreateGameRequest request, CancellationToken ct)
    {
        if (!this.TryGetCurrentUserId(out var userId)) return Unauthorized();
        if (request.AutoStartAt <= clock.GetUtcNow())
            return this.ApiError(400, "start_date_must_be_future");
        var game = new Game
        {
            Name = request.Name.Trim(), CreatorId = userId, GiftCost = request.GiftCost,
            AutoStartAt = request.AutoStartAt?.UtcDateTime,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
            UserGames = [new UserGame { UserId = userId }]
        };
        db.Games.Add(game);
        await db.SaveChangesAsync(ct);
        return Ok(new GameDto
        {
            GameId = game.GameId, Name = game.Name, CreatedAt = game.CreatedAt,
            GiftCost = game.GiftCost, AutoStartAt = game.AutoStartAt, ParticipantCount = 1
        });
    }

    [HttpGet]
    [HttpGet("user")]
    public async Task<IActionResult> GetUserGames(CancellationToken ct)
    {
        if (!this.TryGetCurrentUserId(out var userId)) return Unauthorized();
        var items = await db.Games.AsNoTracking()
            .Where(x => x.CreatorId == userId || x.UserGames.Any(m => m.UserId == userId))
            .OrderByDescending(x => x.GameId)
            .Include(x => x.UserGames).ThenInclude(x => x.User).ToListAsync(ct);
        return Ok(items.Select(GameMapping.ToDto));
    }

    [HttpGet("{gameId:int}")]
    public async Task<IActionResult> GetGame(int gameId, CancellationToken ct)
    {
        if (!this.TryGetCurrentUserId(out var userId)) return Unauthorized();
        var game = await db.Games.AsNoTracking().Include(x => x.UserGames).ThenInclude(x => x.User)
            .SingleOrDefaultAsync(x => x.GameId == gameId, ct);
        if (game is null) return this.ApiError(404, "game_not_found");
        if (game.CreatorId != userId && !game.UserGames.Any(x => x.UserId == userId) && !User.IsInRole("Admin"))
            return Forbid();
        return Ok(GameMapping.ToDto(game));
    }

    [HttpPut("{gameId:int}")]
    public async Task<IActionResult> UpdateGame(int gameId, CreateGameRequest request, CancellationToken ct)
    {
        if (!this.TryGetCurrentUserId(out var userId)) return Unauthorized();
        return this.GameResult(await games.UpdateAsync(gameId, request, userId, User.IsInRole("Admin"), ct));
    }

    [HttpDelete("{gameId:int}/participants/{participantId:int}")]
    public async Task<IActionResult> RemoveParticipant(int gameId, int participantId, CancellationToken ct)
    {
        if (!this.TryGetCurrentUserId(out var userId)) return Unauthorized();
        return this.GameResult(await games.RemoveParticipantAsync(gameId, participantId, userId, User.IsInRole("Admin"), ct));
    }

    [HttpPost("join/{inviteToken}")]
    public async Task<IActionResult> JoinGame(string inviteToken, CancellationToken ct)
    {
        if (!this.TryGetCurrentUserId(out var userId)) return Unauthorized();
        return this.GameResult(await games.JoinAsync(inviteToken, userId, ct));
    }

    [HttpPost("{gameId:int}/invite")]
    public async Task<IActionResult> CreateInvite(int gameId, CancellationToken ct)
    {
        if (!this.TryGetCurrentUserId(out var userId)) return Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var game = await GameService.LockAsync(db, gameId, ct);
        if (game is null) return this.ApiError(404, "game_not_found");
        if (game.CreatorId != userId && !User.IsInRole("Admin")) return Forbid();
        if (game.IsDrawn) return this.ApiError(409, "game_already_drawn");
        var invite = await db.GameInvites.SingleOrDefaultAsync(x => x.GameId == gameId, ct);
        if (invite is null)
        {
            invite = new GameInvite { GameId = gameId, Token = Guid.NewGuid().ToString() };
            db.GameInvites.Add(invite);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Ok(new { InviteToken = invite.Token });
    }
}

