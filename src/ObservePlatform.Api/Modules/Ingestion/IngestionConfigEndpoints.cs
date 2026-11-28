using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.Api.Modules.Ingestion;

public sealed record CollectorConfigPreview(string Config, string Sha256);

public static class IngestionConfigEndpoints
{
    public static RouteGroupBuilder MapIngestionConfigEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/config-preview", PreviewAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> PreviewAsync(
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        CollectorConfigRenderer renderer,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null));
        }

        if (!user.IsPlatformAdmin)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "只有平台管理员可以查看 Collector 配置。",
                null));
        }

        var tenants = await db.Tenants
            .AsNoTracking()
            .Where(item => item.IsActive)
            .Select(item => new CollectorTenant(
                item.Id.ToString(),
                item.StorageDatabase,
                item.TraceSamplePercent))
            .ToListAsync(cancellationToken);
        var config = renderer.Render(tenants);
        var checksum = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(config))).ToLowerInvariant();
        return Results.Ok(new ApiEnvelope<CollectorConfigPreview>(
            BusinessCodes.Ok,
            "ok",
            new CollectorConfigPreview(config, checksum)));
    }
}
