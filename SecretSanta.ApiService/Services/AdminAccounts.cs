using Microsoft.EntityFrameworkCore;

namespace SecretSanta.ApiService.Services;

public static class AdminAccounts
{
    // Serialize bootstrap and role changes to preserve at least one active admin.
    public static Task LockAsync(AppDbContext db, CancellationToken ct = default) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(1935763310)", ct);

    public static async Task BootstrapAsync(IServiceProvider services, IConfiguration configuration)
    {
        var id = configuration.GetValue<int>("Admin:BootstrapUserId");
        if (id <= 0) return;
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockAsync(db);
        if (await db.Users.AnyAsync(x => x.IsAdmin && !x.IsBlocked)) return;
        var user = await db.Users.SingleOrDefaultAsync(x => x.UserId == id && !x.IsBlocked);
        if (user is null)
            throw new InvalidOperationException("Admin:BootstrapUserId must identify an existing, unblocked user.");
        user.IsAdmin = true;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
