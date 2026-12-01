using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Infrastructure.Endpoints;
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

public sealed record DashboardVersionSummary(
    int Version,
    string Name,
    Guid CreatedByUserId,
    string? ChangeSummary,
    DateTimeOffset CreatedAt);

public sealed record DashboardDiffLine(
    string Kind,
    int? OldLine,
    int? NewLine,
    string Text);

public sealed class DashboardEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapDashboardEndpoints(app.MapGroup("/api/v1/dashboards"));

    private static RouteGroupBuilder MapDashboardEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync).RequireAuthorization();
        group.MapGet("/{dashboardId:guid}", GetAsync).RequireAuthorization();
        group.MapPost("/", CreateAsync).RequireAuthorization();
        group.MapPut("/{dashboardId:guid}", UpdateAsync).RequireAuthorization();
        group.MapDelete("/{dashboardId:guid}", DeleteAsync).RequireAuthorization();
        group.MapGet("/{dashboardId:guid}/versions", ListVersionsAsync).RequireAuthorization();
        group.MapGet("/{dashboardId:guid}/versions/{version:int}", GetVersionAsync)
            .RequireAuthorization();
        group.MapGet("/{dashboardId:guid}/diff", DiffAsync).RequireAuthorization();
        group.MapPost("/{dashboardId:guid}/rollback/{version:int}", RollbackAsync)
            .RequireAuthorization();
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

        await EnsureVersionHistoryAsync(db, dashboard, cancellationToken);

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
        if (!IsValidDashboardName(name) || !ValidateDashboardJson(request.DefinitionJson))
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
        db.DashboardVersions.Add(new DashboardVersion
        {
            Id = Guid.NewGuid(),
            DashboardId = dashboard.Id,
            Version = dashboard.Version,
            Name = dashboard.Name,
            DefinitionJson = dashboard.DefinitionJson,
            CreatedByUserId = context.User.UserId,
            ChangeSummary = "创建仪表盘",
            CreatedAt = now,
        });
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

        var name = request.Name.Trim();
        if (!IsValidDashboardName(name))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "仪表盘名称长度必须为 2 到 200 个字符。",
                null));
        }
        if (await db.Dashboards.AnyAsync(
                item =>
                    item.TenantId == request.TenantId &&
                    item.Id != dashboardId &&
                    item.Name == name,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名仪表盘已存在。",
                null));
        }

        dashboard.Name = name;
        dashboard.DefinitionJson = request.DefinitionJson;
        dashboard.Version++;
        dashboard.UpdatedAt = DateTimeOffset.UtcNow;
        db.DashboardVersions.Add(new DashboardVersion
        {
            Id = Guid.NewGuid(),
            DashboardId = dashboard.Id,
            Version = dashboard.Version,
            Name = dashboard.Name,
            DefinitionJson = dashboard.DefinitionJson,
            CreatedByUserId = context.User.UserId,
            ChangeSummary = "保存仪表盘",
            CreatedAt = dashboard.UpdatedAt,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return DashboardConflict();
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
            })
        {
            return DashboardConflict();
        }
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

    private static async Task<IResult> ListVersionsAsync(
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
            return DashboardNotFound();
        }

        await EnsureVersionHistoryAsync(db, dashboard, cancellationToken);
        var versions = await db.DashboardVersions
            .AsNoTracking()
            .Where(item => item.DashboardId == dashboardId)
            .OrderByDescending(item => item.Version)
            .Select(item => new DashboardVersionSummary(
                item.Version,
                item.Name,
                item.CreatedByUserId,
                item.ChangeSummary,
                item.CreatedAt))
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<DashboardVersionSummary>>(
            BusinessCodes.Ok,
            "ok",
            versions));
    }

    private static async Task<IResult> GetVersionAsync(
        Guid dashboardId,
        int version,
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

        var snapshot = await db.DashboardVersions
            .AsNoTracking()
            .Where(item =>
                item.DashboardId == dashboardId &&
                item.Version == version &&
                db.Dashboards.Any(dashboard =>
                    dashboard.Id == item.DashboardId &&
                    dashboard.TenantId == context.Tenant!.Tenant.Id))
            .SingleOrDefaultAsync(cancellationToken);
        if (snapshot is null)
        {
            return VersionNotFound();
        }
        return Results.Ok(new ApiEnvelope<DashboardDetail>(
            BusinessCodes.Ok,
            "ok",
            new DashboardDetail(
                snapshot.DashboardId,
                context.Tenant!.Tenant.Id,
                snapshot.Name,
                snapshot.DefinitionJson,
                snapshot.Version,
                snapshot.CreatedAt)));
    }

    private static async Task<IResult> DiffAsync(
        Guid dashboardId,
        int from,
        int to,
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
            return DashboardNotFound();
        }
        await EnsureVersionHistoryAsync(db, dashboard, cancellationToken);
        var snapshots = await db.DashboardVersions
            .AsNoTracking()
            .Where(item =>
                item.DashboardId == dashboardId &&
                (item.Version == from || item.Version == to))
            .ToDictionaryAsync(item => item.Version, cancellationToken);
        if (!snapshots.TryGetValue(from, out var oldVersion) ||
            !snapshots.TryGetValue(to, out var newVersion))
        {
            return VersionNotFound();
        }

        var oldText = $"name: {oldVersion.Name}\n{FormatJson(oldVersion.DefinitionJson)}";
        var newText = $"name: {newVersion.Name}\n{FormatJson(newVersion.DefinitionJson)}";
        return Results.Ok(new ApiEnvelope<IReadOnlyList<DashboardDiffLine>>(
            BusinessCodes.Ok,
            "ok",
            BuildLineDiff(oldText, newText)));
    }

    private static async Task<IResult> RollbackAsync(
        Guid dashboardId,
        int version,
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        TimeProvider clock,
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
        if (!context.User!.CanWriteTenant(context.Tenant!.Tenant.Id))
        {
            return Forbidden();
        }

        var dashboard = await db.Dashboards.SingleOrDefaultAsync(
            item => item.Id == dashboardId &&
                    item.TenantId == context.Tenant.Tenant.Id,
            cancellationToken);
        if (dashboard is null)
        {
            return DashboardNotFound();
        }
        await EnsureVersionHistoryAsync(db, dashboard, cancellationToken);
        var snapshot = await db.DashboardVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.DashboardId == dashboardId && item.Version == version,
                cancellationToken);
        if (snapshot is null)
        {
            return VersionNotFound();
        }

        var now = clock.GetUtcNow();
        dashboard.Name = snapshot.Name;
        dashboard.DefinitionJson = snapshot.DefinitionJson;
        dashboard.Version++;
        dashboard.UpdatedAt = now;
        db.DashboardVersions.Add(new DashboardVersion
        {
            Id = Guid.NewGuid(),
            DashboardId = dashboard.Id,
            Version = dashboard.Version,
            Name = dashboard.Name,
            DefinitionJson = dashboard.DefinitionJson,
            CreatedByUserId = context.User.UserId,
            ChangeSummary = $"从版本 {version} 回滚",
            CreatedAt = now,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return DashboardConflict();
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
            })
        {
            return DashboardConflict();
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
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return DashboardConflict();
        }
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
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                   root.TryGetProperty("apiVersion", out var apiVersion) &&
                   apiVersion.ValueKind == JsonValueKind.String &&
                   apiVersion.GetString()!.StartsWith(
                       "perses.dev/",
                       StringComparison.OrdinalIgnoreCase) &&
                   root.TryGetProperty("kind", out var kind) &&
                   kind.ValueKind == JsonValueKind.String &&
                   kind.GetString() == "Dashboard" &&
                   root.TryGetProperty("metadata", out var metadata) &&
                   metadata.ValueKind == JsonValueKind.Object &&
                   metadata.TryGetProperty("name", out var name) &&
                   name.ValueKind == JsonValueKind.String &&
                   !string.IsNullOrWhiteSpace(name.GetString()) &&
                   root.TryGetProperty("spec", out var spec) &&
                   spec.ValueKind == JsonValueKind.Object &&
                   spec.TryGetProperty("panels", out var panels) &&
                   panels.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsValidDashboardName(string name) =>
        name.Length is >= 2 and <= 200;

    private static async Task EnsureVersionHistoryAsync(
        PlatformDbContext db,
        Infrastructure.Persistence.Entities.Dashboard dashboard,
        CancellationToken cancellationToken)
    {
        if (await db.DashboardVersions.AnyAsync(
                item => item.DashboardId == dashboard.Id,
                cancellationToken))
        {
            return;
        }

        db.DashboardVersions.Add(new DashboardVersion
        {
            Id = Guid.NewGuid(),
            DashboardId = dashboard.Id,
            Version = dashboard.Version,
            Name = dashboard.Name,
            DefinitionJson = dashboard.DefinitionJson,
            CreatedByUserId = Guid.Empty,
            ChangeSummary = "迁移时生成的历史快照",
            CreatedAt = dashboard.UpdatedAt,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string FormatJson(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(
                document.RootElement,
                new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static IReadOnlyList<DashboardDiffLine> BuildLineDiff(
        string oldText,
        string newText)
    {
        var oldLines = oldText.ReplaceLineEndings("\n").Split('\n');
        var newLines = newText.ReplaceLineEndings("\n").Split('\n');
        var prefix = 0;
        while (prefix < oldLines.Length &&
               prefix < newLines.Length &&
               oldLines[prefix] == newLines[prefix])
        {
            prefix++;
        }
        var suffix = 0;
        while (suffix < oldLines.Length - prefix &&
               suffix < newLines.Length - prefix &&
               oldLines[^(suffix + 1)] == newLines[^(suffix + 1)])
        {
            suffix++;
        }

        var lines = new List<DashboardDiffLine>();
        for (var index = 0; index < prefix; index++)
        {
            lines.Add(new DashboardDiffLine(
                "context",
                index + 1,
                index + 1,
                oldLines[index]));
        }
        for (var index = prefix; index < oldLines.Length - suffix; index++)
        {
            lines.Add(new DashboardDiffLine("removed", index + 1, null, oldLines[index]));
        }
        for (var index = prefix; index < newLines.Length - suffix; index++)
        {
            lines.Add(new DashboardDiffLine("added", null, index + 1, newLines[index]));
        }
        for (var index = 0; index < suffix; index++)
        {
            var oldIndex = oldLines.Length - suffix + index;
            var newIndex = newLines.Length - suffix + index;
            lines.Add(new DashboardDiffLine(
                "context",
                oldIndex + 1,
                newIndex + 1,
                oldLines[oldIndex]));
        }
        return lines;
    }

    private static IResult DashboardNotFound() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.NotFound,
            "仪表盘不存在。",
            null));

    private static IResult VersionNotFound() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.NotFound,
            "仪表盘版本不存在。",
            null));

    private static IResult Forbidden() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Forbidden,
            "需要租户管理员权限。",
            null));

    private static IResult DashboardConflict() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Conflict,
            "仪表盘已被其他用户更新，请刷新后重试。",
            null));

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
