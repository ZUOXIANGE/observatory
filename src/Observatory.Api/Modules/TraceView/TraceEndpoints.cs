using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Query;

namespace Observatory.Api.Modules.TraceView;

public sealed class TraceEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapTelemetryEndpoints(app.MapGroup("/api/v1"));

    private static RouteGroupBuilder MapTelemetryEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/logs/facets", LogFacetsAsync).RequireAuthorization();
        group.MapGet("/logs/stats", LogStatsAsync).RequireAuthorization();
        group.MapGet("/logs/attributes", LogAttributesAsync).RequireAuthorization();
        group.MapGet("/logs/attributes/values", LogAttributeValuesAsync).RequireAuthorization();
        group.MapGet("/logs/context", LogContextAsync).RequireAuthorization();
        group.MapGet("/logs/histogram", LogHistogramAsync).RequireAuthorization();
        group.MapGet("/logs", LogsAsync).RequireAuthorization();
        group.MapGet("/traces/facets", TraceFacetsAsync).RequireAuthorization();
        group.MapGet("/traces", SearchTracesAsync).RequireAuthorization();
        group.MapGet("/traces/{traceId}", TraceDetailAsync).RequireAuthorization();
        group.MapGet("/service-graph", ServiceGraphAsync).RequireAuthorization();
        group.MapGet("/service-operations", ServiceOperationsAsync).RequireAuthorization();
        group.MapGet("/overview", OverviewAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> LogFacetsAsync(
        Guid? tenantId,
        string? service,
        string? severity,
        string? traceId,
        string? search,
        string? attributeKey,
        string? attributeValue,
        string? attributeFilters,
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
        var parsedFilters = LogAttributeFilterParser.Parse(
            attributeFilters,
            attributeKey,
            attributeValue);
        if (!parsedFilters.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                parsedFilters.Code,
                parsedFilters.Message,
                null));
        }

        var result = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "logs.facets",
                tenantId,
                new QueryVariables(
                    Service: service,
                    Severity: severity,
                    TraceId: traceId,
                    Search: search,
                    AttributeKey: attributeKey,
                    AttributeValue: attributeValue,
                    AttributeFilters: parsedFilters.Value),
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
        string? attributeFilters,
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
        var parsedFilters = LogAttributeFilterParser.Parse(
            attributeFilters,
            attributeKey,
            attributeValue);
        if (!parsedFilters.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                parsedFilters.Code,
                parsedFilters.Message,
                null));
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
                    AttributeFilters: parsedFilters.Value,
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
        string? attributeFilters,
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
        var parsedFilters = LogAttributeFilterParser.Parse(
            attributeFilters,
            attributeKey,
            attributeValue);
        if (!parsedFilters.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                parsedFilters.Code,
                parsedFilters.Message,
                null));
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
                    AttributeValue: attributeValue,
                    AttributeFilters: parsedFilters.Value),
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
        string? attributeKey,
        string? attributeValue,
        string? attributeFilters,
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
        var parsedFilters = LogAttributeFilterParser.Parse(
            attributeFilters,
            attributeKey,
            attributeValue);
        if (!parsedFilters.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<IReadOnlyList<LogAttributeFacet>>(
                parsedFilters.Code,
                parsedFilters.Message,
                null));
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
                    Search: search,
                    AttributeKey: attributeKey,
                    AttributeValue: attributeValue,
                    AttributeFilters: parsedFilters.Value),
                new QueryTimeRange(from, to),
                1000),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<IReadOnlyList<LogAttributeFacet>>(
                result.Code,
                result.Message,
                null));
        }

        var keyResult = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "logs.attribute_keys",
                tenantId,
                new QueryVariables(
                    Service: service,
                    Severity: severity,
                    TraceId: traceId,
                    Search: search,
                    AttributeKey: attributeKey,
                    AttributeValue: attributeValue,
                    AttributeFilters: parsedFilters.Value),
                new QueryTimeRange(from, to),
                160),
            cancellationToken);
        var facets = BuildAttributeFacets(result.Value!.Rows);
        if (keyResult.IsSuccess)
        {
            facets = MergeDiscoveredAttributeKeys(
                facets,
                keyResult.Value!.Rows);
        }
        if (facets.Count == 0)
        {
            return Results.Ok(new ApiEnvelope<IReadOnlyList<LogAttributeFacet>>(
                BusinessCodes.Ok,
                "ok",
                facets));
        }

        var enriched = new List<LogAttributeFacet>(facets.Count);
        foreach (var batch in facets.Chunk(40))
        {
            var counts = await queryService.ExecuteTemplateAsync(
                user,
                new TelemetryQueryRequest(
                    "logs.attribute_counts",
                    tenantId,
                    new QueryVariables(
                        Service: service,
                        Severity: severity,
                        TraceId: traceId,
                        Search: search,
                        AttributeKey: attributeKey,
                        AttributeValue: attributeValue,
                        AttributeFilters: parsedFilters.Value,
                        AttributeKeys: batch.Select(item => item.Key).ToList()),
                    new QueryTimeRange(from, to),
                    1),
                cancellationToken);
            if (!counts.IsSuccess)
            {
                return Results.Ok(new ApiEnvelope<IReadOnlyList<LogAttributeFacet>>(
                    counts.Code,
                    counts.Message,
                    null));
            }

            var countRow = counts.Value!.Rows.FirstOrDefault();
            for (var index = 0; index < batch.Length; index++)
            {
                var facet = batch[index];
                enriched.Add(countRow is null
                    ? facet
                    : facet with
                    {
                        Count = ReadLong(countRow, $"c{index}"),
                        DistinctValueCount = ReadLong(countRow, $"d{index}"),
                    });
            }
        }
        facets = enriched;
        return Results.Ok(new ApiEnvelope<IReadOnlyList<LogAttributeFacet>>(
            BusinessCodes.Ok,
            "ok",
            facets));
    }

    private static async Task<IResult> LogAttributeValuesAsync(
        Guid? tenantId,
        string? service,
        string? severity,
        string? traceId,
        string? search,
        string? attributeKey,
        string? attributeValue,
        string? attributeFilters,
        string? valueSearch,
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
        var parsedFilters = LogAttributeFilterParser.Parse(
            attributeFilters,
            attributeKey,
            attributeValue);
        if (!parsedFilters.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                parsedFilters.Code,
                parsedFilters.Message,
                null));
        }

        var result = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "logs.attribute_values",
                tenantId,
                new QueryVariables(
                    Service: service,
                    Severity: severity,
                    TraceId: traceId,
                    Search: search,
                    AttributeKey: attributeKey,
                    AttributeValue: attributeValue,
                    AttributeFilters: parsedFilters.Value,
                    ValueSearch: valueSearch),
                new QueryTimeRange(from, to),
                limit ?? 200),
            cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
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
        string? attributeFilters,
        string? cursor,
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
        var parsedFilters = LogAttributeFilterParser.Parse(
            attributeFilters,
            attributeKey,
            attributeValue);
        if (!parsedFilters.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                parsedFilters.Code,
                parsedFilters.Message,
                null));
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
                    AttributeFilters: parsedFilters.Value,
                    Cursor: cursor,
                    BeforeTimestamp: before,
                    SortBy: sortBy,
                    SortDirection: sortDirection),
                new QueryTimeRange(from, to),
                limit ?? 100),
            cancellationToken);
        if (result.IsSuccess &&
            result.Value!.Truncated &&
            result.Value.Rows.Count > 0)
        {
            var nextCursor = LogCursorCodec.EncodeFromRow(
                LogCursorCodec.NormalizeSortBy(sortBy),
                LogCursorCodec.NormalizeDirection(sortDirection),
                result.Value.Rows[^1]);
            if (nextCursor is not null)
            {
                result = OperationResult<TelemetryQueryResult>.Success(
                    result.Value with { NextCursor = nextCursor });
            }
        }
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

    private static async Task<IResult> ServiceGraphAsync(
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

        var timeRange = new QueryTimeRange(from, to);
        var edgesResult = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "traces.service_graph",
                tenantId,
                new QueryVariables(),
                timeRange,
                500),
            cancellationToken);
        if (!edgesResult.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<ServiceGraphResponse>(
                edgesResult.Code,
                edgesResult.Message,
                null));
        }

        var nodesResult = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "traces.service_nodes",
                tenantId,
                new QueryVariables(),
                timeRange,
                500),
            cancellationToken);
        if (!nodesResult.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<ServiceGraphResponse>(
                nodesResult.Code,
                nodesResult.Message,
                null));
        }

        var edges = edgesResult.Value!.Rows
            .Select(row =>
            {
                var calls = ReadLong(row, "call_count");
                var errors = ReadLong(row, "error_count");
                return new ServiceGraphEdgeDto(
                    ReadString(row, "source_service"),
                    ReadString(row, "target_service"),
                    calls,
                    errors,
                    calls == 0 ? 0 : (double)errors / calls,
                    ReadDouble(row, "avg_duration_ms"),
                    ReadDouble(row, "p95_duration_ms"));
            })
            .Where(edge => edge.Source.Length > 0 && edge.Target.Length > 0)
            .ToList();

        var windowSeconds = from is not null && to is not null && to > from
            ? (to.Value - from.Value).TotalSeconds
            : 0;
        var inbound = new Dictionary<string, long>(StringComparer.Ordinal);
        var outbound = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            inbound[edge.Target] = inbound.GetValueOrDefault(edge.Target) + edge.Calls;
            outbound[edge.Source] = outbound.GetValueOrDefault(edge.Source) + edge.Calls;
        }

        var nodes = nodesResult.Value!.Rows
            .Select(row =>
            {
                var name = ReadString(row, "service_name");
                var errors = ReadLong(row, "error_count");
                var spans = ReadLong(row, "span_count");
                return new ServiceGraphNodeDto(
                    name,
                    spans,
                    errors,
                    spans == 0 ? 0 : (double)errors / spans,
                    ReadDouble(row, "avg_duration_ms"),
                    ReadDouble(row, "p95_duration_ms"),
                    inbound.GetValueOrDefault(name),
                    outbound.GetValueOrDefault(name));
            })
            .Where(node => node.Name.Length > 0)
            .ToList();

        var edgeDtos = edges
            .Select(edge => edge with
            {
                Throughput = windowSeconds > 0 ? edge.Calls / windowSeconds : 0,
            })
            .ToList();

        return Results.Ok(new ApiEnvelope<ServiceGraphResponse>(
            BusinessCodes.Ok,
            "ok",
            new ServiceGraphResponse(nodes, edgeDtos)));
    }

    private static async Task<IResult> ServiceOperationsAsync(
        Guid? tenantId,
        string? service,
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
        if (string.IsNullOrWhiteSpace(service))
        {
            return Results.Ok(new ApiEnvelope<TelemetryQueryResult>(
                BusinessCodes.QueryShapeRequired,
                "必须提供 service。",
                null));
        }

        var result = await queryService.ExecuteTemplateAsync(
            user,
            new TelemetryQueryRequest(
                "traces.service_operations",
                tenantId,
                new QueryVariables(Service: service.Trim()),
                new QueryTimeRange(from, to),
                limit ?? 20),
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
        var values = new Dictionary<string, Dictionary<string, long>>(
            StringComparer.OrdinalIgnoreCase);
        var types = new Dictionary<string, HashSet<string>>(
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
                        counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                        values[property.Name] = counts;
                    }
                    if (!types.TryGetValue(property.Name, out var detectedTypes))
                    {
                        detectedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        types[property.Name] = detectedTypes;
                    }
                    detectedTypes.Add(InferJsonType(property.Value));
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
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => new LogAttributeFacet(
                item.Key,
                0,
                0,
                ResolveAttributeType(types.GetValueOrDefault(item.Key)),
                item.Value
                    .OrderByDescending(value => value.Value)
                    .ThenBy(value => value.Key, StringComparer.Ordinal)
                    .Take(20)
                    .Select(value => new LogAttributeValue(value.Key, value.Value))
                    .ToList()))
            .ToList();
    }

    private static IReadOnlyList<LogAttributeFacet> MergeDiscoveredAttributeKeys(
        IReadOnlyList<LogAttributeFacet> facets,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> keyRows)
    {
        var byKey = facets.ToDictionary(item => item.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var row in keyRows)
        {
            var key = Convert.ToString(
                row.GetValueOrDefault("key") ??
                row.Values.FirstOrDefault())?.Trim();
            if (string.IsNullOrWhiteSpace(key) ||
                key.Length > LogAttributeFilterParser.MaximumKeyLength ||
                byKey.ContainsKey(key))
            {
                continue;
            }

            byKey[key] = new LogAttributeFacet(
                key,
                0,
                0,
                "string",
                []);
        }

        return byKey.Values
            .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string InferJsonType(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.Number => "number",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            JsonValueKind.Object or JsonValueKind.Array => "json",
            JsonValueKind.Null or JsonValueKind.Undefined => "null",
            _ => "string",
        };

    private static string ResolveAttributeType(HashSet<string>? types)
    {
        var concrete = types?
            .Where(type => !string.Equals(type, "null", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];
        return concrete.Count switch
        {
            0 => "string",
            1 => concrete[0],
            _ => "mixed",
        };
    }

    private static long ReadLong(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var value) && value is not null && value is not DBNull
            ? Convert.ToInt64(value, CultureInfo.InvariantCulture)
            : 0;

    private static double ReadDouble(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var value) && value is not null && value is not DBNull
            ? Convert.ToDouble(value, CultureInfo.InvariantCulture)
            : 0;

    private static string ReadString(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var value) && value is not null && value is not DBNull
            ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
            : "";
}

public sealed record ServiceGraphEdgeDto(
    string Source,
    string Target,
    long Calls,
    long Errors,
    double ErrorRate,
    double AverageDurationMs,
    double P95DurationMs)
{
    public double Throughput { get; init; }
}

public sealed record ServiceGraphNodeDto(
    string Name,
    long SpanCount,
    long Errors,
    double ErrorRate,
    double AverageDurationMs,
    double P95DurationMs,
    long InboundCalls,
    long OutboundCalls);

public sealed record ServiceGraphResponse(
    IReadOnlyList<ServiceGraphNodeDto> Nodes,
    IReadOnlyList<ServiceGraphEdgeDto> Edges);

public sealed record LogAttributeValue(string Value, long Count);

public sealed record LogAttributeFacet(
    string Key,
    long Count,
    long DistinctValueCount,
    string Type,
    IReadOnlyList<LogAttributeValue> Values);
