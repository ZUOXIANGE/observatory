using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Dashboard;

public sealed record CreateDashboardRequest(Guid TenantId, string Name, string DefinitionJson);

public sealed record UpdateDashboardRequest(
    Guid TenantId,
    string Name,
    string DefinitionJson,
    int ExpectedVersion);

public sealed record DashboardSummary(
    Guid Id,
    Guid TenantId,
    string Name,
    int Version,
    DateTimeOffset UpdatedAt,
    string? Folder);

public sealed record DashboardDetail(
    Guid Id,
    Guid TenantId,
    string Name,
    string DefinitionJson,
    int Version,
    DateTimeOffset UpdatedAt);

public static class DashboardEndpoints
{
    public static RouteGroupBuilder MapDashboardEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync).RequireAuthorization();
        group.MapGet("/{dashboardId:guid}", GetAsync).RequireAuthorization();
        group.MapPost("/", CreateAsync).RequireAuthorization();
        group.MapPut("/{dashboardId:guid}", UpdateAsync).RequireAuthorization();
        group.MapDelete("/{dashboardId:guid}", DeleteAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListAsync(
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var rows = await db.Dashboards
            .AsNoTracking()
            .Where(item => item.TenantId == context.Tenant!.Tenant.Id)
            .OrderBy(item => item.Name)
            .Select(item => new
            {
                item.Id,
                item.TenantId,
                item.Name,
                item.Version,
                item.UpdatedAt,
                item.DefinitionJson,
            })
            .ToListAsync(cancellationToken);
        var dashboards = rows.Select(item => new DashboardSummary(
            item.Id,
            item.TenantId,
            item.Name,
            item.Version,
            item.UpdatedAt,
            ReadFolder(item.DefinitionJson))).ToList();
        return Results.Ok(new ApiEnvelope<IReadOnlyList<DashboardSummary>>(
            BusinessCodes.Ok,
            "ok",
            dashboards));
    }

    private static async Task<IResult> GetAsync(
        Guid dashboardId,
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var dashboard = await db.Dashboards
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == dashboardId &&
                        item.TenantId == context.Tenant!.Tenant.Id,
                cancellationToken);
        if (dashboard is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "仪表盘不存在。",
                null));
        }

        return Results.Ok(new ApiEnvelope<DashboardDetail>(
            BusinessCodes.Ok,
            "ok",
            new DashboardDetail(
                dashboard.Id,
                dashboard.TenantId,
                dashboard.Name,
                dashboard.DefinitionJson,
                dashboard.Version,
                dashboard.UpdatedAt)));
    }

    private static async Task<IResult> CreateAsync(
        CreateDashboardRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        if (!context.User!.CanWriteTenant(context.Tenant!.Tenant.Id))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null));
        }

        var name = request.Name.Trim();
        if (name.Length is < 2 or > 200 || !ValidateDashboardJson(request.DefinitionJson))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "仪表盘名称或 Perses JSON 定义无效。",
                null));
        }

        if (await db.Dashboards.AnyAsync(
                item => item.TenantId == request.TenantId && item.Name == name,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名仪表盘已存在。",
                null));
        }

        var now = DateTimeOffset.UtcNow;
        var dashboard = new Infrastructure.Persistence.Entities.Dashboard
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Name = name,
            DefinitionJson = request.DefinitionJson,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Dashboards.Add(dashboard);
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new ApiEnvelope<DashboardSummary>(
            BusinessCodes.Ok,
            "ok",
            new DashboardSummary(
                dashboard.Id,
                dashboard.TenantId,
                dashboard.Name,
                dashboard.Version,
                dashboard.UpdatedAt,
                ReadFolder(dashboard.DefinitionJson))));
    }

    private static async Task<IResult> UpdateAsync(
        Guid dashboardId,
        UpdateDashboardRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        if (!context.User!.CanWriteTenant(context.Tenant!.Tenant.Id))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null));
        }

        var dashboard = await db.Dashboards.SingleOrDefaultAsync(
            item => item.Id == dashboardId && item.TenantId == request.TenantId,
            cancellationToken);
        if (dashboard is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "仪表盘不存在。",
                null));
        }

        if (dashboard.Version != request.ExpectedVersion)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "仪表盘已被其他用户更新，请刷新后重试。",
                null));
        }

        if (!ValidateDashboardJson(request.DefinitionJson))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "Perses JSON 定义无效。",
                null));
        }

        dashboard.Name = request.Name.Trim();
        dashboard.DefinitionJson = request.DefinitionJson;
        dashboard.Version++;
        dashboard.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<DashboardSummary>(
            BusinessCodes.Ok,
            "ok",
            new DashboardSummary(
                dashboard.Id,
                dashboard.TenantId,
                dashboard.Name,
                dashboard.Version,
                dashboard.UpdatedAt,
                ReadFolder(dashboard.DefinitionJson))));
    }

    private static async Task<IResult> DeleteAsync(
        Guid dashboardId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        if (!context.User!.CanWriteTenant(tenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null));
        }

        var dashboard = await db.Dashboards.SingleOrDefaultAsync(
            item => item.Id == dashboardId && item.TenantId == tenantId,
            cancellationToken);
        if (dashboard is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "仪表盘不存在。",
                null));
        }

        db.Dashboards.Remove(dashboard);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { dashboardId }));
    }

    private static async Task<(AuthenticatedUser? User, TenantAccess? Tenant, IResult? Error)>
        ResolveContextAsync(
            ClaimsPrincipal principal,
            Guid? tenantId,
            CurrentUserService currentUsers,
            TenantAccessService tenantAccess,
            CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return (null, null, Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null)));
        }

        var tenant = await tenantAccess.ResolveAsync(user, tenantId, cancellationToken);
        return tenant.IsSuccess
            ? (user, tenant.Value, null)
            : (user, null, Results.Ok(new ApiEnvelope<object>(
                tenant.Code,
                tenant.Message,
                null)));
    }

    private static bool ValidateDashboardJson(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("apiVersion", out _) &&
                   document.RootElement.TryGetProperty("kind", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ReadFolder(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("metadata", out var metadata) &&
                metadata.TryGetProperty("labels", out var labels) &&
                (labels.TryGetProperty("observatory.folder", out var folder) ||
                 labels.TryGetProperty("observe.folder", out folder)) &&
                folder.ValueKind == JsonValueKind.String)
            {
                var value = folder.GetString()?.Trim();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }
}
