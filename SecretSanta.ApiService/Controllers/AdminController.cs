using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SecretSanta.ApiService.DTOs;
using SecretSanta.ApiService.Services;

namespace SecretSanta.ApiService.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public sealed class AdminController(AppDbContext db, GameService games, IPasswordHasher<User> passwordHasher) : ControllerBase
{
    [HttpGet("users")]
    public async Task<IActionResult> Users(string? search = null, int page = 1, CancellationToken ct = default)
    {
        if (page < 1 || page > 100000) return this.ApiError(400, "validation_failed");
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = LoginIdentifier.Normalize(search);
            query = query.Where(x => x.NormalizedDisplayName.Contains(term) ||
                (x.NormalizedEmail != null && x.NormalizedEmail.Contains(term)));
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.UserId).Skip((page - 1) * 25).Take(25)
            .Select(x => new AdminUserDto(x.UserId, x.DisplayName, x.RealName, x.Email,
                x.IsAdmin, x.IsBlocked, x.UserGames.Count)).ToListAsync(ct);
        return Ok(new { Items = items, Total = total, Page = page, PageSize = 25 });
    }

    [HttpPut("users/{id:int}")]
    public async Task<IActionResult> UpdateUser(int id, UpdateUserRequest request, CancellationToken ct)
    {
        if (!this.TryGetCurrentUserId(out var actorId)) return Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdminAccounts.LockAsync(db, ct);
        if (!await db.Users.AnyAsync(x => x.UserId == actorId && x.IsAdmin && !x.IsBlocked, ct))
            return Forbid();
        var user = await db.Users.SingleOrDefaultAsync(x => x.UserId == id, ct);
        if (user is null) return this.ApiError(404, "user_not_found");
        if (id == actorId && (!request.IsAdmin || request.IsBlocked))
            return this.ApiError(409, "cannot_change_own_access");
        if (user.IsAdmin && !user.IsBlocked && (!request.IsAdmin || request.IsBlocked) &&
            !await db.Users.AnyAsync(x => x.UserId != id && x.IsAdmin && !x.IsBlocked, ct))
            return this.ApiError(409, "last_admin_required");

        user.DisplayName = request.DisplayName.Trim();
        user.RealName = request.RealName?.Trim();
        user.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        user.IsAdmin = request.IsAdmin;
        user.IsBlocked = request.IsBlocked;
        if (request.NewPassword is not null)
            user.PasswordHash = passwordHasher.HashPassword(user, request.NewPassword);
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return this.ApiError(409, "identity_taken");
        }
        return Ok();
    }

    [HttpGet("games")]
    public async Task<IActionResult> Games(string? search = null, int page = 1, CancellationToken ct = default)
    {
        if (page < 1 || page > 100000) return this.ApiError(400, "validation_failed");
        var query = db.Games.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(x => x.Name.ToLower().Contains(term));
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.GameId).Skip((page - 1) * 25).Take(25)
            .Include(x => x.UserGames).ThenInclude(x => x.User).ToListAsync(ct);
        return Ok(new { Items = items.Select(GameMapping.ToDto), Total = total, Page = page, PageSize = 25 });
    }

    [HttpDelete("games/{id:int}")]
    public async Task<IActionResult> DeleteGame(int id, CancellationToken ct) =>
        this.GameResult(await games.DeleteAsync(id, ct));
}
