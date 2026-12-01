using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Modules.Identity;

namespace Observatory.Api.Modules.Ingestion;

public sealed record CollectorConfigPreview(string Config, string Sha256);

public sealed class IngestionConfigEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapIngestionConfigEndpoints(app.MapGroup("/api/v1/ingestion"));

    private static RouteGroupBuilder MapIngestionConfigEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/config-preview", PreviewAsync).RequireAuthorization();
        group.MapGet("/config-versions", ListVersionsAsync).RequireAuthorization();
        group.MapPost("/config-versions", PublishAsync).RequireAuthorization();
        group.MapPost("/config-versions/{versionId:guid}/activate", ActivateAsync)
            .RequireAuthorization();
        group.MapGet("/active-config", ActiveConfigAsync).AllowAnonymous();
        return group;
    }

    private static async Task<IResult> ListVersionsAsync(
        int? limit,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        CollectorConfigVersionService versions,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }
        if (!user.IsPlatformAdmin)
        {
            return Forbidden();
        }

        return Results.Ok(new ApiEnvelope<IReadOnlyList<CollectorConfigVersionSummary>>(
            BusinessCodes.Ok,
            "ok",
            await versions.ListAsync(limit ?? 50, cancellationToken)));
    }

    private static async Task<IResult> PublishAsync(
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        CollectorConfigVersionService versions,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }
        if (!user.IsPlatformAdmin)
        {
            return Forbidden();
        }

        var result = await versions.PublishCurrentAsync(user.UserId, cancellationToken);
        return Results.Ok(ApiEnvelope<CollectorConfigVersionSummary>.From(result));
    }

    private static async Task<IResult> ActivateAsync(
        Guid versionId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        CollectorConfigVersionService versions,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }
        if (!user.IsPlatformAdmin)
        {
            return Forbidden();
        }

        var result = await versions.ActivateAsync(
            versionId,
            user.UserId,
            cancellationToken);
        return Results.Ok(ApiEnvelope<CollectorConfigVersionSummary>.From(result));
    }

    private static async Task<IResult> ActiveConfigAsync(
        HttpRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        CollectorConfigVersionService versions,
        IOptions<IngestionOptions> settings,
        CancellationToken cancellationToken)
    {
        var pullToken = settings.Value.PullToken;
        if (!string.IsNullOrWhiteSpace(pullToken))
        {
            var supplied = request.Headers["X-Observatory-Config-Token"].ToString();
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(supplied),
                    Encoding.UTF8.GetBytes(pullToken)))
            {
                return Unauthorized();
            }
        }
        else
        {
            var user = await currentUsers.ResolveAsync(principal, cancellationToken);
            if (user is null)
            {
                return Unauthorized();
            }
            if (!user.IsPlatformAdmin)
            {
                return Forbidden();
            }
        }

        var active = await versions.GetActiveContentAsync(cancellationToken);
        return active is null
            ? Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "尚未发布 Collector 配置。",
                null))
            : Results.Ok(new ApiEnvelope<ActiveCollectorConfig>(
                BusinessCodes.Ok,
                "ok",
                new ActiveCollectorConfig(
                    active.Value.Summary.Version,
                    active.Value.Summary.Checksum,
                    active.Value.Content)));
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
                item.TraceSamplePercent,
                item.QuotaEnforcementEnabled && item.QuotaStatus == "exceeded"))
            .ToListAsync(cancellationToken);
        var config = renderer.Render(tenants);
        var checksum = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(config))).ToLowerInvariant();
        return Results.Ok(new ApiEnvelope<CollectorConfigPreview>(
            BusinessCodes.Ok,
            "ok",
            new CollectorConfigPreview(config, checksum)));
    }

    private static IResult Unauthorized() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Unauthorized,
            "需要登录或有效的配置拉取令牌。",
            null));

    private static IResult Forbidden() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Forbidden,
            "只有平台管理员可以管理 Collector 配置。",
            null));
}

public sealed record ActiveCollectorConfig(
    int Version,
    string Checksum,
    string Config);
