using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

namespace SecretSanta.ApiService.Services;

public static class TokenAccountValidator
{
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        if (!int.TryParse(context.Principal?.FindFirstValue("uid"), out var id))
        {
            context.Fail("Invalid account");
            return;
        }
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id,
            context.HttpContext.RequestAborted);
        if (user is null || user.IsBlocked)
        {
            context.Fail("Account unavailable");
            return;
        }
        // Roles come from current database state, never from browser storage or a
        // stale token. Blocking and demotion affect already issued tokens as well.
        var identity = (ClaimsIdentity)context.Principal!.Identity!;
        foreach (var claim in identity.FindAll(identity.RoleClaimType).ToArray()) identity.RemoveClaim(claim);
        if (user.IsAdmin) identity.AddClaim(new Claim(identity.RoleClaimType, "Admin"));
    }
}
