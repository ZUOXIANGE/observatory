using System.Security.Claims;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Modules.Identity;
using ObservePlatform.Api.Modules.Query;

namespace ObservePlatform.Api.Modules.TraceView;

public static class TraceEndpoints
{
    public static RouteGroupBuilder MapTelemetryEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/logs", LogsAsync).RequireAuthorization();
        group.MapGet("/traces", SearchTracesAsync).RequireAuthorization();
        group.MapGet("/traces/{traceId}", TraceDetailAsync).RequireAuthorization();
        group.MapGet("/overview", OverviewAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> LogsAsync(
        Guid? tenantId,
        string? service,
        string? severity,
        string? traceId,
        string? search,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int? limit,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var result = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "logs.search",
                tenantId,
                new QueryVariables(
                    Service: service,
                    Severity: severity,
                    TraceId: traceId,
                    Search: search),
                new QueryTimeRange(from, to),
                limit ?? 100),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> SearchTracesAsync(
        Guid? tenantId,
        string? service,
        string? spanKind,
        string? spanName,
        bool? errorOnly,
        long? minDurationMs,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int? limit,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var result = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "traces.search",
                tenantId,
                new QueryVariables(
                    Service: service,
                    SpanKind: spanKind,
                    MinDurationMs: minDurationMs,
                    SpanName: spanName,
                    ErrorOnly: errorOnly),
                new QueryTimeRange(from, to),
                limit ?? 100),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> TraceDetailAsync(
        string traceId,
        Guid? tenantId,
        int? limit,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
        TraceAssembler assembler,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var result = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "traces.by_trace",
                tenantId,
                new QueryVariables(TraceId: traceId),
                new QueryTimeRange(null, null),
                limit ?? 2000),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<TraceResponse>(
                result.Code,
                result.Message,
                null));
        }

        var trace = assembler.Assemble(
            traceId,
            result.Value!.Rows,
            limit is > 0 and <= 2000 ? limit.Value : 2000);
        return Results.Ok(new ApiEnvelope<TraceResponse>(BusinessCodes.Ok, "ok", trace));
    }

    private static async Task<IResult> OverviewAsync(
        Guid? tenantId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var result = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "overview.summary",
                tenantId,
                new QueryVariables(),
                new QueryTimeRange(from, to),
                100),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static IResult Unauthorized() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Unauthorized,
            "会话已失效。",
            null));
}
