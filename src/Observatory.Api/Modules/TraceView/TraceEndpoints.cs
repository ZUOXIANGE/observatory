using System.Security.Claims;
using System.Text.Json;
using Observatory.Api.Contracts;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Query;

namespace Observatory.Api.Modules.TraceView;

public static class TraceEndpoints
{
    public static RouteGroupBuilder MapTelemetryEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/logs/facets", LogFacetsAsync).RequireAuthorization();
        group.MapGet("/logs/stats", LogStatsAsync).RequireAuthorization();
        group.MapGet("/logs/attributes", LogAttributesAsync).RequireAuthorization();
        group.MapGet("/logs/context", LogContextAsync).RequireAuthorization();
        group.MapGet("/logs/histogram", LogHistogramAsync).RequireAuthorization();
        group.MapGet("/logs", LogsAsync).RequireAuthorization();
        group.MapGet("/traces/facets", TraceFacetsAsync).RequireAuthorization();
        group.MapGet("/traces", SearchTracesAsync).RequireAuthorization();
        group.MapGet("/traces/{traceId}", TraceDetailAsync).RequireAuthorization();
        group.MapGet("/overview", OverviewAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> LogFacetsAsync(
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
                "logs.facets",
                tenantId,
                new QueryVariables(),
                new QueryTimeRange(from, to),
                500),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> TraceFacetsAsync(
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
                "traces.facets",
                tenantId,
                new QueryVariables(),
                new QueryTimeRange(from, to),
                500),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> LogHistogramAsync(
        Guid? tenantId,
        string? service,
        string? severity,
        string? traceId,
        string? search,
        string? attributeKey,
        string? attributeValue,
        int? intervalMinutes,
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
                "logs.histogram",
                tenantId,
                new QueryVariables(
                    Service: service,
                    Severity: severity,
                    TraceId: traceId,
                    Search: search,
                    AttributeKey: attributeKey,
                    AttributeValue: attributeValue,
                    Interval: intervalMinutes?.ToString()),
                new QueryTimeRange(from, to),
                200),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> LogStatsAsync(
        Guid? tenantId,
        string? service,
        string? severity,
        string? traceId,
        string? search,
        string? attributeKey,
        string? attributeValue,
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
                "logs.stats",
                tenantId,
                new QueryVariables(
                    Service: service,
                    Severity: severity,
                    TraceId: traceId,
                    Search: search,
                    AttributeKey: attributeKey,
                    AttributeValue: attributeValue),
                new QueryTimeRange(from, to)),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> LogAttributesAsync(
        Guid? tenantId,
        string? service,
        string? severity,
        string? traceId,
        string? search,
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
                "logs.attributes",
                tenantId,
                new QueryVariables(
                    Service: service,
                    Severity: severity,
                    TraceId: traceId,
                    Search: search),
                new QueryTimeRange(from, to),
                500),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<IReadOnlyList<LogAttributeFacet>>(
                result.Code,
                result.Message,
                null));
        }

        var facets = BuildAttributeFacets(result.Value!.Rows);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<LogAttributeFacet>>(
            BusinessCodes.Ok,
            "ok",
            facets));
    }

    private static async Task<IResult> LogContextAsync(
        DateTimeOffset timestamp,
        Guid? tenantId,
        string? service,
        string? traceId,
        int? windowSeconds,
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

        var window = Math.Clamp(windowSeconds ?? 60, 5, 300);
        var result = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "logs.context",
                tenantId,
                new QueryVariables(Service: service, TraceId: traceId),
                new QueryTimeRange(
                    timestamp.AddSeconds(-window),
                    timestamp.AddSeconds(window)),
                200),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> LogsAsync(
        Guid? tenantId,
        string? service,
        string? severity,
        string? traceId,
        string? search,
        string? attributeKey,
        string? attributeValue,
        DateTimeOffset? before,
        string? sortBy,
        string? sortDirection,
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
                    Search: search,
                    AttributeKey: attributeKey,
                    AttributeValue: attributeValue,
                    BeforeTimestamp: before,
                    SortBy: sortBy,
                    SortDirection: sortDirection),
                new QueryTimeRange(from, to),
                limit ?? 100),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> SearchTracesAsync(
        Guid? tenantId,
        string? service,
        string? traceId,
        string? search,
        string? spanKind,
        string? spanName,
        string? attributeKey,
        string? attributeValue,
        string? resourceKey,
        string? resourceValue,
        bool? errorOnly,
        bool? orderByDuration,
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
                    TraceId: traceId,
                    Search: search,
                    SpanKind: spanKind,
                    MinDurationMs: minDurationMs,
                    SpanName: spanName,
                    AttributeKey: attributeKey,
                    AttributeValue: attributeValue,
                    ResourceKey: resourceKey,
                    ResourceValue: resourceValue,
                    ErrorOnly: errorOnly,
                    OrderByDuration: orderByDuration),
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

    private static IReadOnlyList<LogAttributeFacet> BuildAttributeFacets(
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rows)
    {
        var values = new Dictionary<string, Dictionary<string, int>>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (!row.TryGetValue("attributes", out var raw) ||
                raw is null ||
                raw is DBNull)
            {
                continue;
            }

            JsonDocument? document = null;
            try
            {
                if (raw is JsonElement element)
                {
                    document = JsonDocument.Parse(element.GetRawText());
                }
                else if (raw is string text && !string.IsNullOrWhiteSpace(text))
                {
                    document = JsonDocument.Parse(text);
                }
                else
                {
                    document = JsonDocument.Parse(JsonSerializer.Serialize(raw));
                }

                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var property in document.RootElement.EnumerateObject())
                {
                    var value = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString() ?? ""
                        : property.Value.GetRawText();
                    if (value.Length == 0 || value.Length > 240)
                    {
                        continue;
                    }
                    if (!values.TryGetValue(property.Name, out var counts))
                    {
                        counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        values[property.Name] = counts;
                    }
                    counts[value] = counts.GetValueOrDefault(value) + 1;
                }
            }
            catch (JsonException)
            {
            }
            finally
            {
                document?.Dispose();
            }
        }

        return values
            .OrderBy(item => item.Key)
            .Select(item => new LogAttributeFacet(
                item.Key,
                item.Value
                    .OrderByDescending(value => value.Value)
                    .ThenBy(value => value.Key)
                    .Take(20)
                    .Select(value => new LogAttributeValue(value.Key, value.Value))
                    .ToList()))
            .ToList();
    }
}

public sealed record LogAttributeValue(string Value, int Count);

public sealed record LogAttributeFacet(
    string Key,
    IReadOnlyList<LogAttributeValue> Values);
