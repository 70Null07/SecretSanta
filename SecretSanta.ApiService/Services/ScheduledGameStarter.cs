using Microsoft.EntityFrameworkCore;

namespace SecretSanta.ApiService.Services;

public sealed class ScheduledGameStarter(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<ScheduledGameStarter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), clock);
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Scheduled game scan failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var dueIds = await db.Games.AsNoTracking()
            .Where(x => !x.IsDrawn && x.AutoStartAt <= now && x.UserGames.Count >= 2)
            .OrderBy(x => x.AutoStartAt).Select(x => x.GameId).ToListAsync(ct);
        foreach (var id in dueIds)
        {
            try
            {
                // A fresh context per game isolates a failed draw from later games.
                await using var gameScope = scopes.CreateAsyncScope();
                var result = await gameScope.ServiceProvider.GetRequiredService<GameService>()
                    .DrawAsync(id, null, scheduled: true, ct: ct);
                if (result is null) logger.LogInformation("Automatically started game {GameId}", id);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception exception) { logger.LogError(exception, "Could not start game {GameId}", id); }
        }
    }
}
