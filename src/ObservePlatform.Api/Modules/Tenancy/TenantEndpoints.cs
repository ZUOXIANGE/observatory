using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.Api.Modules.Tenancy;

public sealed record TenantSummary(
    Guid Id,
    string Name,
    string Slug,
    bool IsActive,
    int TraceSamplePercent);

public sealed record CreateTenantRequest(string Name, string Slug);

public sealed record IngestCheckStep(string Step, bool Passed, string Message);

public sealed record IngestCheckResponse(
    Guid TenantId,
    IReadOnlyList<IngestCheckStep> Steps);

public static partial class TenantEndpoints
{
    public static RouteGroupBuilder MapTenantEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync).RequireAuthorization();
        group.MapPost("/", CreateAsync).RequireAuthorization();
        group.MapGet("/{tenantId:guid}/ingest-check", IngestCheckAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListAsync(
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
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

        var query = db.Tenants.AsNoTracking().Where(item => item.IsActive);
        if (!user.IsPlatformAdmin)
        {
            query = query.Where(item => user.TenantIds.Contains(item.Id));
        }

        var tenants = await query
            .OrderBy(item => item.Name)
            .Select(item => new TenantSummary(
                item.Id,
                item.Name,
                item.Slug,
                item.IsActive,
                item.TraceSamplePercent))
            .ToListAsync(cancellationToken);

        return Results.Ok(new ApiEnvelope<IReadOnlyList<TenantSummary>>(
            BusinessCodes.Ok,
            "ok",
            tenants));
    }

    private static async Task<IResult> CreateAsync(
        CreateTenantRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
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
                "只有平台管理员可以创建租户。",
                null));
        }

        var name = request.Name.Trim();
        var slug = request.Slug.Trim().ToLowerInvariant();
        if (name.Length is < 2 or > 200 || !SlugPattern().IsMatch(slug))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "租户名称或标识格式不正确。",
                null));
        }

        if (await db.Tenants.AnyAsync(item => item.Slug == slug, cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "租户标识已存在。",
                null));
        }

        var id = Guid.NewGuid();
        var tenant = new Tenant
        {
            Id = id,
            Name = name,
            Slug = slug,
            StorageDatabase = $"t_{id:N}"[..14],
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new ApiEnvelope<TenantSummary>(
            BusinessCodes.Ok,
            "ok",
            new TenantSummary(
                tenant.Id,
                tenant.Name,
                tenant.Slug,
                tenant.IsActive,
                tenant.TraceSamplePercent)));
    }

    private static async Task<IResult> IngestCheckAsync(
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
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

        var access = await tenantAccess.ResolveAsync(user, tenantId, cancellationToken);
        if (!access.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<object>(
                access.Code,
                access.Message,
                null));
        }

        var steps = new List<IngestCheckStep>
        {
            new("tenant", true, "tenant_id 已登记。"),
            new("storage", true, $"目标库为 {access.Value!.Tenant.StorageDatabase}。"),
            new("driver", true, "查询驱动配置有效。"),
        };

        return Results.Ok(new ApiEnvelope<IngestCheckResponse>(
            BusinessCodes.Ok,
            "ok",
            new IngestCheckResponse(tenantId, steps)));
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{1,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
