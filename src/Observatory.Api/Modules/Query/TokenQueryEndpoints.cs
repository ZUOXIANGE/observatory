using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Modules.Audit;

namespace Observatory.Api.Modules.Query;

public sealed record TokenSqlRequest(string Sql, int Limit = 100);

public sealed class TokenQueryEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapTokenQueryEndpoints(app.MapGroup("/api/v1"));

    private static RouteGroupBuilder MapTokenQueryEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/query/token", ExecuteAsync).AllowAnonymous();
        return group;
    }

    private static async Task<IResult> ExecuteAsync(
        TokenSqlRequest request,
        HttpRequest httpRequest,
        PlatformDbContext db,
        SqlGuard sqlGuard,
        TenantTableCatalogCache tableCatalog,
        TenantQueryGate queryGate,
        ITelemetryQueryDriver driver,
        AuditBuffer audit,
        PlatformMetrics metrics,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var rawToken = httpRequest.Headers["X-Observatory-Token"].ToString();
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            rawToken = httpRequest.Headers["X-Observe-Token"].ToString();
        }
        if (string.IsNullOrWhiteSpace(rawToken) ||
            (!rawToken.StartsWith("obsy_", StringComparison.Ordinal) &&
             !rawToken.StartsWith("obs_", StringComparison.Ordinal)))
        {
            return Unauthorized();
        }

        var hash = HashToken(rawToken);
        var now = clock.GetUtcNow();
        var token = await db.ApiTokens.SingleOrDefaultAsync(
            item =>
                item.TokenHash == hash &&
                item.RevokedAt == null &&
                (item.ExpiresAt == null || item.ExpiresAt > now),
            cancellationToken);
        if (token is null)
        {
            return Unauthorized();
        }
        var tenant = await db.Tenants.SingleOrDefaultAsync(
            item => item.Id == token.TenantId && item.IsActive,
            cancellationToken);
        if (tenant is null)
        {
            return Unauthorized();
        }

        var tables = await tableCatalog.GetTablesAsync(
            tenant.StorageDatabase,
            cancellationToken);
        if (!tables.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                tables.Code,
                tables.Message,
                null));
        }

        var validation = sqlGuard.Validate(
            request.Sql,
            tables.Value!,
            requireTimeConstraint: true);
        if (!validation.IsAllowed)
        {
            audit.Record(token.CreatedByUserId, token.TenantId, "token.query.sql", "telemetry",
                "rejected", token.Id.ToString());
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                BusinessCodes.QueryRejected,
                validation.Reason,
                null));
        }

        token.LastUsedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        var queryDecision = await queryGate.TryAcquireAsync(
            token.TenantId,
            tenant.MaxConcurrentQueries,
            tenant.QueryRequestsPerSecond);
        if (queryDecision.Lease is null)
        {
            metrics.QueryCompleted("token.sql", "rate_limited", 0);
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                BusinessCodes.RateLimited,
                queryDecision.Message!,
                null));
        }
        using var lease = queryDecision.Lease;

        var rowLimit = request.Limit <= 0 ? 100 : Math.Min(request.Limit, 1000);
        var executableSql = validation.IsSelect
            ? SqlGuard.WrapWithRowLimit(request.Sql, rowLimit)
            : request.Sql;
        var started = clock.GetTimestamp();
        var result = await driver.ExecuteAsync(
            tenant.StorageDatabase,
            "token.query.sql",
            executableSql,
            new Dictionary<string, object?>(),
            rowLimit,
            cancellationToken);
        metrics.QueryCompleted(
            "token.sql",
            result.IsSuccess ? "succeeded" : "failed",
            clock.GetElapsedTime(started).TotalMilliseconds);
        audit.Record(token.CreatedByUserId, token.TenantId, "token.query.sql", "telemetry",
            result.IsSuccess ? "allowed" : "rejected", token.Id.ToString());
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static IResult Unauthorized() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Unauthorized,
            "Token 无效、已撤销或已过期。",
            null));

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
