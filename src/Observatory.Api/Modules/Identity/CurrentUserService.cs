using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Infrastructure.Persistence;

namespace Observatory.Api.Modules.Identity;

[RegisterScoped]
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
        var groupRoles = await db.AccessGroupMembers
            .Where(item => item.UserId == userId)
            .Join(
                db.AccessGroups,
                member => member.GroupId,
                group => group.Id,
                (member, group) => new { group.TenantId, group.Role })
            .ToListAsync(cancellationToken);
        var combinedRoles = bindings
            .Select(item => new { item.TenantId, item.Role })
            .Concat(groupRoles.Select(item => new { item.TenantId, Role = item.Role }))
            .ToList();
        var tenantIds = combinedRoles.Select(item => item.TenantId).ToHashSet();
        var roles = combinedRoles
            .GroupBy(item => item.TenantId)
            .ToDictionary(
                group => group.Key,
                group => group.MaxBy(item => RoleRank(item.Role))!.Role);

        return new AuthenticatedUser(user.Id, user.IsPlatformAdmin, tenantIds, roles);
    }

    private static int RoleRank(string role) =>
        role switch
        {
            "TenantAdmin" => 3,
            "TenantEditor" => 2,
            "TenantViewer" => 1,
            _ => 0,
        };
}

