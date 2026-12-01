using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Query;

public sealed record SaveSavedSearchRequest(
    Guid TenantId,
    string Name,
    string Signal,
    JsonElement Definition,
    string Visibility = "private");

public sealed record SavedSearchSummary(
    Guid Id,
    Guid TenantId,
    string Name,
    string Signal,
    JsonElement Definition,
    string Visibility,
    bool CanEdit,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed class SavedSearchEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapSavedSearchEndpoints(app.MapGroup("/api/v1/saved-searches"));

    private static readonly HashSet<string> AllowedSignals =
        new(StringComparer.OrdinalIgnoreCase) { "logs", "traces", "metrics" };

    private static readonly HashSet<string> AllowedVisibility =
        new(StringComparer.OrdinalIgnoreCase) { "private", "shared" };

    private static RouteGroupBuilder MapSavedSearchEndpoints(RouteGroupBuilder group)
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
            ? null
            : signal.Trim().ToLowerInvariant();
        if (normalizedSignal is not null && !AllowedSignals.Contains(normalizedSignal))
        {
            return Invalid("查询信号无效。");
        }

        var query = db.SavedSearches
            .AsNoTracking()
            .Where(item =>
                item.TenantId == context.Tenant!.Tenant.Id &&
                (item.Visibility == "shared" ||
                 item.CreatedByUserId == context.User!.UserId));
        if (normalizedSignal is not null)
        {
            query = query.Where(item => item.Signal == normalizedSignal);
        }

        var rows = await query
            .OrderBy(item => item.Signal)
            .ThenBy(item => item.Name)
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<SavedSearchSummary>>(
            BusinessCodes.Ok,
            "ok",
            rows.Select(item => ToSummary(item, context.User!))
                .Where(item => item is not null)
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

        var validation = Validate(request);
        if (validation.Error is not null)
        {
            return Invalid(validation.Error);
        }
        if (validation.Visibility == "shared" &&
            !context.User!.CanEditTenant(request.TenantId))
        {
            return Forbidden("共享查询需要租户编辑权限。");
        }

        var duplicate = await db.SavedSearches.AnyAsync(
            item =>
                item.TenantId == request.TenantId &&
                item.Signal == validation.Signal &&
                item.Name == validation.Name &&
                (validation.Visibility == "shared"
                    ? item.Visibility == "shared"
                    : item.CreatedByUserId == context.User!.UserId),
            cancellationToken);
        if (duplicate)
        {
            return Conflict("同名保存查询已存在。");
        }

        var now = clock.GetUtcNow();
        var entity = new SavedSearch
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Name = validation.Name!,
            Signal = validation.Signal!,
            DefinitionJson = validation.Definition!.Value.GetRawText(),
            Visibility = validation.Visibility!,
            CreatedByUserId = context.User!.UserId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.SavedSearches.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            context.User!.UserId,
            request.TenantId,
            "saved_search.create",
            "saved_search",
            "allowed",
            entity.Id.ToString());
        return Results.Ok(new ApiEnvelope<SavedSearchSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(entity, context.User)!));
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

        var validation = Validate(request);
        if (validation.Error is not null)
        {
            return Invalid(validation.Error);
        }
        var entity = await db.SavedSearches.SingleOrDefaultAsync(
            item => item.Id == savedSearchId && item.TenantId == request.TenantId,
            cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }
        var canEdit =
            entity.CreatedByUserId == context.User!.UserId ||
            context.User!.CanEditTenant(request.TenantId);
        if (!canEdit ||
            (validation.Visibility == "shared" &&
             !context.User!.CanEditTenant(request.TenantId)))
        {
            return Forbidden("无权修改该查询。");
        }

        var duplicate = await db.SavedSearches.AnyAsync(
            item =>
                item.Id != savedSearchId &&
                item.TenantId == request.TenantId &&
                item.Signal == validation.Signal &&
                item.Name == validation.Name &&
                (validation.Visibility == "shared"
                    ? item.Visibility == "shared"
                    : item.CreatedByUserId == context.User!.UserId),
            cancellationToken);
        if (duplicate)
        {
            return Conflict("同名保存查询已存在。");
        }

        entity.Name = validation.Name!;
        entity.Signal = validation.Signal!;
        entity.DefinitionJson = validation.Definition!.Value.GetRawText();
        entity.Visibility = validation.Visibility!;
        entity.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            context.User!.UserId,
            request.TenantId,
            "saved_search.update",
            "saved_search",
            "allowed",
            entity.Id.ToString());
        return Results.Ok(new ApiEnvelope<SavedSearchSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(entity, context.User)!));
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

        var entity = await db.SavedSearches.SingleOrDefaultAsync(
            item => item.Id == savedSearchId && item.TenantId == tenantId,
            cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }
        if (entity.CreatedByUserId != context.User!.UserId &&
            !context.User!.CanEditTenant(tenantId))
        {
            return Forbidden("无权删除该查询。");
        }

        db.SavedSearches.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            context.User!.UserId,
            tenantId,
            "saved_search.delete",
            "saved_search",
            "allowed",
            entity.Id.ToString());
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { savedSearchId }));
    }

    private static ValidationResult Validate(SaveSavedSearchRequest request)
    {
        var name = request.Name.Trim();
        var signal = request.Signal.Trim().ToLowerInvariant();
        var visibility = string.IsNullOrWhiteSpace(request.Visibility)
            ? "private"
            : request.Visibility.Trim().ToLowerInvariant();
        if (name.Length is < 2 or > 120 ||
            !AllowedSignals.Contains(signal) ||
            !AllowedVisibility.Contains(visibility) ||
            request.Definition.ValueKind != JsonValueKind.Object ||
            request.Definition.GetRawText().Length > 16_000)
        {
            return new ValidationResult(null, null, null, null, "保存查询参数无效。");
        }

        return new ValidationResult(
            name,
            signal,
            visibility,
            request.Definition.Clone(),
            null);
    }

    private static SavedSearchSummary? ToSummary(
        SavedSearch entity,
        AuthenticatedUser user)
    {
        try
        {
            using var document = JsonDocument.Parse(entity.DefinitionJson);
            return new SavedSearchSummary(
                entity.Id,
                entity.TenantId,
                entity.Name,
                entity.Signal,
                document.RootElement.Clone(),
                entity.Visibility,
                entity.CreatedByUserId == user.UserId ||
                user.CanEditTenant(entity.TenantId),
                entity.CreatedByUserId,
                entity.CreatedAt,
                entity.UpdatedAt);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Invalid(string message) =>
        Results.Ok(new ApiEnvelope<object>(BusinessCodes.InvalidRequest, message, null));

    private static IResult Forbidden(string message) =>
        Results.Ok(new ApiEnvelope<object>(BusinessCodes.Forbidden, message, null));

    private static IResult Conflict(string message) =>
        Results.Ok(new ApiEnvelope<object>(BusinessCodes.Conflict, message, null));

    private static IResult NotFound() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.NotFound,
            "保存查询不存在。",
            null));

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

    private sealed record ValidationResult(
        string? Name,
        string? Signal,
        string? Visibility,
        JsonElement? Definition,
        string? Error);
}
