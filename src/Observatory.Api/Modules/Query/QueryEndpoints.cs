using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Query;

public sealed record QueryHistorySummary(
    Guid Id,
    string Sql,
    int RowLimit,
    int RowCount,
    bool Truncated,
    double DurationMs,
    string Outcome,
    string? Error,
    DateTimeOffset ExecutedAt);

public sealed class QueryEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapQueryEndpoints(app.MapGroup("/api/v1"));

    private static RouteGroupBuilder MapQueryEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/query", ExecuteTemplateAsync).RequireAuthorization();
        group.MapPost("/query/sql", ExecuteTenantSqlAsync).RequireAuthorization();
        group.MapPost("/query/validate", ValidateTenantSqlAsync).RequireAuthorization();
        group.MapPost("/query/promql", ExecutePromqlAsync).RequireAuthorization();
        group.MapGet("/query/history", ListQueryHistoryAsync).RequireAuthorization();
        group.MapDelete("/query/history", ClearQueryHistoryAsync).RequireAuthorization();
        group.MapPost("/admin/query/sql", ExecuteAdminSqlAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ExecuteTemplateAsync(
        TelemetryQueryRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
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

        var result = await queryService.ExecuteTemplateAsync(user, request, cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> ExecuteTenantSqlAsync(
        TenantSqlRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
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

        var result = await queryService.ExecuteTenantSqlAsync(user, request, cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> ValidateTenantSqlAsync(
        TenantSqlRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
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

        var result = await queryService.ValidateTenantSqlAsync(user, request, cancellationToken);
        return Results.Ok(ApiEnvelope<TenantSqlValidation>.From(result));
    }

    private static async Task<IResult> ExecuteAdminSqlAsync(
        AdminSqlRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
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

        var result = await queryService.ExecuteAdminSqlAsync(user, request, cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> ExecutePromqlAsync(
        PromqlQueryRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PromqlQueryService promql,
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

        var result = await promql.ExecuteAsync(user, request, cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> ListQueryHistoryAsync(
        Guid? tenantId,
        int? limit,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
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

        var tenant = await tenantAccess.ResolveAsync(user, tenantId, cancellationToken);
        if (!tenant.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<object>(
                tenant.Code,
                tenant.Message,
                null));
        }

        var take = Math.Clamp(limit ?? 50, 1, 200);
        var history = await db.QueryExecutionHistory
            .AsNoTracking()
            .Where(item =>
                item.TenantId == tenant.Value!.Tenant.Id &&
                item.UserId == user.UserId)
            .OrderByDescending(item => item.ExecutedAt)
            .Take(take)
            .Select(item => new QueryHistorySummary(
                item.Id,
                item.SqlText,
                item.RowLimit,
                item.RowCount,
                item.Truncated,
                item.DurationMs,
                item.Outcome,
                item.ErrorMessage,
                item.ExecutedAt))
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<QueryHistorySummary>>(
            BusinessCodes.Ok,
            "ok",
            history));
    }

    private static async Task<IResult> ClearQueryHistoryAsync(
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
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

        var tenant = await tenantAccess.ResolveAsync(user, tenantId, cancellationToken);
        if (!tenant.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<object>(
                tenant.Code,
                tenant.Message,
                null));
        }

        var rows = await db.QueryExecutionHistory
            .Where(item => item.TenantId == tenantId && item.UserId == user.UserId)
            .ToListAsync(cancellationToken);
        db.QueryExecutionHistory.RemoveRange(rows);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { removed = rows.Count }));
    }
}

