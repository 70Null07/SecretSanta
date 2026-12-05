using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SecretSanta.ApiService.DTOs;

namespace SecretSanta.ApiService.Services;

public sealed record GameError(int StatusCode, string Code);

public sealed class GameService(AppDbContext db, TimeProvider clock)
{
    // Every operation that changes a game's membership or state takes this lock.
    // PostgreSQL serializes manual draws, scheduled draws and participant changes
    // across API instances, not just within a single process.
    public static Task<Game?> LockAsync(AppDbContext db, int gameId, CancellationToken ct = default) =>
        db.Games.FromSqlInterpolated($"SELECT * FROM \"Games\" WHERE \"GameId\" = {gameId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

    public async Task<GameError?> DrawAsync(int gameId, int? actorId, bool isAdmin = false,
        bool scheduled = false, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var game = await LockAsync(db, gameId, ct);
        if (game is null) return new(404, "game_not_found");
        if (!scheduled && !CanManage(game, actorId, isAdmin)) return new(403, "forbidden");
        if (game.IsDrawn) return new(409, "game_already_drawn");
        if (scheduled && (game.AutoStartAt is null || game.AutoStartAt > clock.GetUtcNow().UtcDateTime))
            return new(409, "game_not_due");

        var participants = await db.UserGames.Where(x => x.GameId == gameId)
            .OrderBy(x => x.UserId).Select(x => x.UserId).ToListAsync(ct);
        if (participants.Count < 2) return new(400, "not_enough_participants");

        for (var i = participants.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (participants[i], participants[j]) = (participants[j], participants[i]);
        }

        var gifts = (await db.UserGifts.Where(x => x.GameId == gameId).ToListAsync(ct))
            .GroupBy(x => x.UserId).ToDictionary(x => x.Key, x => x.ToList());
        for (var i = 0; i < participants.Count; i++)
        {
            var receiver = participants[(i + 1) % participants.Count];
            var selected = gifts.TryGetValue(receiver, out var choices)
                ? choices[RandomNumberGenerator.GetInt32(choices.Count)].UserGiftId : (int?)null;
            db.SantaAssignments.Add(new SantaAssignment
            {
                GameId = gameId, GiverUserId = participants[i], ReceiverUserId = receiver,
                SelectedGiftId = selected, CreatedAt = clock.GetUtcNow().UtcDateTime
            });
        }
        game.IsDrawn = true;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    public async Task<GameError?> RemoveParticipantAsync(int gameId, int participantId,
        int actorId, bool isAdmin, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var game = await LockAsync(db, gameId, ct);
        if (game is null) return new(404, "game_not_found");
        if (!CanManage(game, actorId, isAdmin)) return new(403, "forbidden");
        if (game.IsDrawn) return new(409, "game_already_drawn");
        if (game.CreatorId == participantId) return new(409, "cannot_remove_creator");
        var member = await db.UserGames.FindAsync([participantId, gameId], ct);
        if (member is null) return new(404, "participant_not_found");

        await db.UserGifts.Where(x => x.GameId == gameId && x.UserId == participantId).ExecuteDeleteAsync(ct);
        db.UserGames.Remove(member);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    public async Task<GameError?> JoinAsync(string inviteToken, int userId, CancellationToken ct = default)
    {
        var gameId = await db.GameInvites.Where(x => x.Token == inviteToken)
            .Select(x => (int?)x.GameId).SingleOrDefaultAsync(ct);
        if (gameId is null) return new(404, "invite_not_found");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var game = await LockAsync(db, gameId.Value, ct);
        if (game is null) return new(404, "game_not_found");
        if (game.IsDrawn) return new(409, "game_already_drawn");
        if (!await db.UserGames.AnyAsync(x => x.GameId == gameId && x.UserId == userId, ct))
        {
            db.UserGames.Add(new UserGame { GameId = gameId.Value, UserId = userId });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return null;
    }

    public async Task<GameError?> UpdateAsync(int gameId, CreateGameRequest request, int actorId,
        bool isAdmin, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var game = await LockAsync(db, gameId, ct);
        if (game is null) return new(404, "game_not_found");
        if (!CanManage(game, actorId, isAdmin)) return new(403, "forbidden");
        if (game.IsDrawn) return new(409, "game_already_drawn");
        var scheduledAt = request.AutoStartAt?.UtcDateTime;
        if (scheduledAt != game.AutoStartAt && scheduledAt <= clock.GetUtcNow().UtcDateTime)
            return new(400, "start_date_must_be_future");
        game.Name = request.Name.Trim();
        game.GiftCost = request.GiftCost;
        game.AutoStartAt = scheduledAt;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    public async Task<GameError?> DeleteAsync(int gameId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var game = await LockAsync(db, gameId, ct);
        if (game is null) return new(404, "game_not_found");
        db.Games.Remove(game);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    private static bool CanManage(Game game, int? actorId, bool isAdmin) =>
        actorId.HasValue && (isAdmin || game.CreatorId == actorId);
}
