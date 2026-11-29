using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Query;

public sealed record SavedLogSearchDefinition(
    string Service,
    string Severity,
    string SearchText,
    int Hours,
    string TraceId = "");

public sealed record SaveSavedSearchRequest(
    Guid TenantId,
    string Name,
    string Signal,
    SavedLogSearchDefinition Definition);

public sealed record SavedSearchSummary(
    Guid Id,
    Guid TenantId,
    string Name,
    string Signal,
    SavedLogSearchDefinition Definition,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public static class SavedSearchEndpoints
{
    private static readonly HashSet<string> AllowedSignals =
        new(StringComparer.OrdinalIgnoreCase) { "logs" };

    private static readonly HashSet<string> AllowedSeverities =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "",
            "error",
            "warn",
            "warning",
            "info",
            "debug",
            "trace",
            "fatal",
        };

    public static RouteGroupBuilder MapSavedSearchEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("", ListAsync).RequireAuthorization();
        group.MapPost("", CreateAsync).RequireAuthorization();
        group.MapPut("/{savedSearchId:guid}", UpdateAsync).RequireAuthorization();
        group.MapDelete("/{savedSearchId:guid}", DeleteAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListAsync(
        Guid? tenantId,
        string? signal,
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

        var normalizedSignal = string.IsNullOrWhiteSpace(signal)
            ? "logs"
            : signal.Trim().ToLowerInvariant();
        var rows = await db.SavedSearches
            .AsNoTracking()
            .Where(item =>
                item.TenantId == context.Tenant!.Tenant.Id &&
                item.Signal == normalizedSignal)
            .OrderBy(item => item.Name)
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<SavedSearchSummary>>(
            BusinessCodes.Ok,
            "ok",
            rows.Select(item => ToSummary(item)).Where(item => item is not null)
                .Cast<SavedSearchSummary>()
                .ToList()));
    }

    private static async Task<IResult> CreateAsync(
        SaveSavedSearchRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        TimeProvider clock,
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
        if (!context.User!.CanEditTenant(request.TenantId))
        {
            return Forbidden("需要租户编辑权限才能保存共享查询。");
        }

        var validation = Validate(request);
        if (validation.Error is not null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                validation.Error,
                null));
        }
        var name = validation.Name!;
        var signalName = validation.Signal!;
        if (await db.SavedSearches.AnyAsync(
                item =>
                    item.TenantId == request.TenantId &&
                    item.Signal == signalName &&
                    item.Name == name,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名保存查询已存在。",
                null));
        }

        var now = clock.GetUtcNow();
        var entity = new SavedSearch
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Name = name,
            Signal = signalName,
            DefinitionJson = JsonSerializer.Serialize(validation.Definition),
            CreatedByUserId = context.User.UserId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.SavedSearches.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, request.TenantId, "saved_search.create", "saved_search",
            "allowed", entity.Id.ToString());
        return Results.Ok(new ApiEnvelope<SavedSearchSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(entity)));
    }

    private static async Task<IResult> UpdateAsync(
        Guid savedSearchId,
        SaveSavedSearchRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        TimeProvider clock,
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
        if (!context.User!.CanEditTenant(request.TenantId))
        {
            return Forbidden("需要租户编辑权限才能修改共享查询。");
        }

        var validation = Validate(request);
        if (validation.Error is not null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                validation.Error,
                null));
        }
        var entity = await db.SavedSearches.SingleOrDefaultAsync(
            item => item.Id == savedSearchId && item.TenantId == request.TenantId,
            cancellationToken);
        if (entity is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "保存查询不存在。",
                null));
        }

        var name = validation.Name!;
        var signalName = validation.Signal!;
        if (await db.SavedSearches.AnyAsync(
                item =>
                    item.Id != savedSearchId &&
                    item.TenantId == request.TenantId &&
                    item.Signal == signalName &&
                    item.Name == name,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名保存查询已存在。",
                null));
        }

        entity.Name = name;
        entity.Signal = signalName;
        entity.DefinitionJson = JsonSerializer.Serialize(validation.Definition);
        entity.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, request.TenantId, "saved_search.update", "saved_search",
            "allowed", entity.Id.ToString());
        return Results.Ok(new ApiEnvelope<SavedSearchSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(entity)));
    }

    private static async Task<IResult> DeleteAsync(
        Guid savedSearchId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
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
        if (!context.User!.CanEditTenant(tenantId))
        {
            return Forbidden("需要租户编辑权限才能删除共享查询。");
        }
        var entity = await db.SavedSearches.SingleOrDefaultAsync(
            item => item.Id == savedSearchId && item.TenantId == tenantId,
            cancellationToken);
        if (entity is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "保存查询不存在。",
                null));
        }

        db.SavedSearches.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, tenantId, "saved_search.delete", "saved_search",
            "allowed", entity.Id.ToString());
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { savedSearchId }));
    }

    private static (string? Name, string? Signal, SavedLogSearchDefinition? Definition, string? Error)
        Validate(SaveSavedSearchRequest request)
    {
        var name = request.Name.Trim();
        var signal = request.Signal.Trim().ToLowerInvariant();
        var service = request.Definition.Service.Trim();
        var severity = request.Definition.Severity.Trim().ToLowerInvariant();
        var searchText = request.Definition.SearchText.Trim();
        var traceId = request.Definition.TraceId.Trim();
        if (name.Length is < 2 or > 120 ||
            !AllowedSignals.Contains(signal) ||
            service.Length > 160 ||
            searchText.Length > 500 ||
            traceId.Length > 64 ||
            request.Definition.Hours is < 1 or > 720 ||
            !AllowedSeverities.Contains(severity))
        {
            return (null, null, null, "保存查询参数无效。");
        }

        return (
            name,
            signal,
            new SavedLogSearchDefinition(
                service,
                severity,
                searchText,
                request.Definition.Hours,
                traceId),
            null);
    }

    private static SavedSearchSummary? ToSummary(SavedSearch entity)
    {
        try
        {
            var definition = JsonSerializer.Deserialize<SavedLogSearchDefinition>(
                entity.DefinitionJson);
            return definition is null
                ? null
                : new SavedSearchSummary(
                    entity.Id,
                    entity.TenantId,
                    entity.Name,
                    entity.Signal,
                    definition,
                    entity.CreatedByUserId,
                    entity.CreatedAt,
                    entity.UpdatedAt);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Forbidden(string message) =>
        Results.Ok(new ApiEnvelope<object>(BusinessCodes.Forbidden, message, null));

    private static async Task<(
        AuthenticatedUser? User,
        TenantAccess? Tenant,
        IResult? Error)> ResolveContextAsync(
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
}
