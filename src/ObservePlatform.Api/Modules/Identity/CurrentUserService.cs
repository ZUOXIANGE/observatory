using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Infrastructure.Persistence;

namespace ObservePlatform.Api.Modules.Identity;

public sealed class CurrentUserService(PlatformDbContext db, TimeProvider clock)
{
    public async Task<AuthenticatedUser?> ResolveAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        var subject = principal.FindFirstValue("sub");
        var sessionId = principal.FindFirstValue("sid");
        if (!Guid.TryParse(subject, out var userId) ||
            !Guid.TryParse(sessionId, out var parsedSessionId))
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var session = await db.RefreshSessions.SingleOrDefaultAsync(
            item => item.Id == parsedSessionId &&
                    item.UserId == userId &&
                    item.RevokedAt == null &&
                    item.ExpiresAt > now,
            cancellationToken);
        if (session is null)
        {
            return null;
        }

        var user = await db.Users.SingleOrDefaultAsync(
            item => item.Id == userId && item.IsActive,
            cancellationToken);
        if (user is null)
        {
            return null;
        }

        var bindings = await db.RoleBindings
            .Where(item => item.UserId == userId)
            .ToListAsync(cancellationToken);
        var tenantIds = bindings.Select(item => item.TenantId).ToHashSet();
        var roles = bindings
            .GroupBy(item => item.TenantId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(item => item.Role, StringComparer.Ordinal).First().Role);

        return new AuthenticatedUser(user.Id, user.IsPlatformAdmin, tenantIds, roles);
    }
}

