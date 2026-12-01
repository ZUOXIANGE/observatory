using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Ingestion;

public sealed class StreamEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapStreamEndpoints(app.MapGroup("/api/v1/streams"));

    private static readonly HashSet<string> AllowedSignals =
        new(StringComparer.OrdinalIgnoreCase) { "logs", "traces", "metrics" };

    private static RouteGroupBuilder MapStreamEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("", ListAsync).RequireAuthorization();
        group.MapGet("/{streamName}", GetAsync).RequireAuthorization();
        group.MapPut("/{streamName}", UpdateAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListAsync(
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        IStreamCatalogDriver catalog,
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

        var streams = await catalog.ListAsync(
            context.Tenant!.Tenant.StorageDatabase,
            cancellationToken);
        if (!streams.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<object>(
                streams.Code,
                streams.Message,
                null));
        }

        var metadata = await db.StreamDefinitions
            .AsNoTracking()
            .Where(item => item.TenantId == context.Tenant.Tenant.Id)
            .ToDictionaryAsync(
                item => item.Name,
                item => item,
                StringComparer.OrdinalIgnoreCase,
                cancellationToken);
        var result = streams.Value!
            .Select(stream => ToSummary(stream, metadata.GetValueOrDefault(stream.Name)))
            .ToList();
        return Results.Ok(new ApiEnvelope<IReadOnlyList<StreamSummary>>(
            BusinessCodes.Ok,
            "ok",
            result));
    }

    private static async Task<IResult> GetAsync(
        string streamName,
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        IStreamCatalogDriver catalog,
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

        var stream = await catalog.DescribeAsync(
            context.Tenant!.Tenant.StorageDatabase,
            streamName,
            cancellationToken);
        if (!stream.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<object>(
                stream.Code,
                stream.Message,
                null));
        }

        var metadata = await db.StreamDefinitions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.TenantId == context.Tenant.Tenant.Id && item.Name == streamName,
                cancellationToken);
        return Results.Ok(new ApiEnvelope<StreamSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(stream.Value!, metadata)));
    }

    private static async Task<IResult> UpdateAsync(
        string streamName,
        UpdateStreamRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        IStreamCatalogDriver catalog,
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

        if (!context.User!.CanWriteTenant(request.TenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null));
        }

        var displayName = request.DisplayName.Trim();
        var description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        var signal = string.IsNullOrWhiteSpace(request.Signal)
            ? null
            : request.Signal.Trim().ToLowerInvariant();
        if (displayName.Length is < 1 or > 200 ||
            description?.Length > 2000 ||
            request.RetentionDays is < 1 or > 3650 ||
            (signal is not null && !AllowedSignals.Contains(signal)))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "数据流配置参数无效。",
                null));
        }

        var catalogEntry = await catalog.DescribeAsync(
            context.Tenant!.Tenant.StorageDatabase,
            streamName,
            cancellationToken);
        if (!catalogEntry.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<object>(
                catalogEntry.Code,
                catalogEntry.Message,
                null));
        }

        var retention = await catalog.SetRetentionAsync(
            context.Tenant.Tenant.StorageDatabase,
            catalogEntry.Value!.Name,
            request.RetentionDays,
            cancellationToken);
        if (!retention.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<object>(
                retention.Code,
                retention.Message,
                null));
        }
        var updatedCatalog = catalogEntry.Value with
        {
            RetentionDays = request.RetentionDays,
        };

        var now = clock.GetUtcNow();
        var definition = await db.StreamDefinitions.SingleOrDefaultAsync(
            item => item.TenantId == request.TenantId &&
                    item.Name == catalogEntry.Value.Name,
            cancellationToken);
        if (definition is null)
        {
            definition = new StreamDefinition
            {
                Id = Guid.NewGuid(),
                TenantId = request.TenantId,
                Name = catalogEntry.Value.Name,
                DisplayName = displayName,
                Description = description,
                Signal = signal,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.StreamDefinitions.Add(definition);
        }
        else
        {
            definition.DisplayName = displayName;
            definition.Description = description;
            definition.Signal = signal;
            definition.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            context.User.UserId,
            request.TenantId,
            "stream.update",
            "stream",
            "allowed",
            catalogEntry.Value.Name);
        return Results.Ok(new ApiEnvelope<StreamSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(updatedCatalog, definition)));
    }

    private static StreamSummary ToSummary(
        StreamCatalogEntry stream,
        StreamDefinition? definition) =>
        new(
            stream.Name,
            definition?.DisplayName ?? stream.Name,
            definition?.Description,
            definition?.Signal ?? stream.Signal,
            stream.Fields.Count,
            stream.RetentionDays,
            stream.RowCount,
            stream.DataBytes,
            stream.Fields,
            definition?.UpdatedAt);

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
