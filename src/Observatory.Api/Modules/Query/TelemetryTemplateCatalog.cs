using Observatory.Api.Contracts;

namespace Observatory.Api.Modules.Query;

public sealed record QueryVariables(
    string? Service = null,
    string? Severity = null,
    string? TraceId = null,
    string? SpanKind = null,
    long? MinDurationMs = null,
    string? Interval = null,
    string? Search = null,
    string? SpanName = null,
    bool? ErrorOnly = null,
    bool? OrderByDuration = null,
    string? AttributeKey = null,
    string? AttributeValue = null,
    string? ResourceKey = null,
    string? ResourceValue = null,
    DateTimeOffset? BeforeTimestamp = null,
    string? SortBy = null,
    string? SortDirection = null);

public sealed record QueryTimeRange(DateTimeOffset? From, DateTimeOffset? To);

public sealed record RenderedQuery(
    string TemplateId,
    string Sql,
    IReadOnlyDictionary<string, object?> Parameters,
    IReadOnlySet<string> AllowedTables);

public sealed class TelemetryTemplateCatalog
{
    private static readonly HashSet<string> LogTables =
        new(StringComparer.OrdinalIgnoreCase) { "opentelemetry_logs", "opentelemetry_traces" };

    private static readonly HashSet<string> TraceTables =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "opentelemetry_traces",
            "matching_traces",
            "root_spans",
        };

    public OperationResult<RenderedQuery> Render(
        string templateId,
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        return templateId switch
        {
            "logs.search" => RenderLogSearch(variables, timeRange, requestedLimit),
            "logs.facets" => RenderLogFacets(timeRange, requestedLimit),
            "logs.stats" => RenderLogStats(variables, timeRange),
            "logs.attributes" => RenderLogAttributes(variables, timeRange, requestedLimit),
            "logs.context" => RenderLogContext(variables, timeRange, requestedLimit),
            "logs.histogram" => RenderLogHistogram(variables, timeRange, requestedLimit),
            "logs.by_trace" => RenderLogsByTrace(variables, timeRange, requestedLimit),
            "traces.facets" => RenderTraceFacets(timeRange, requestedLimit),
            "traces.by_trace" => RenderTraceByTraceId(variables, requestedLimit),
            "traces.search" => RenderTraceSearch(variables, timeRange, requestedLimit),
            "overview.summary" => RenderOverview(timeRange),
            _ => OperationResult<RenderedQuery>.Failure(
                BusinessCodes.InvalidRequest,
                "未知查询模板。"),
        };
    }

    private static OperationResult<RenderedQuery> RenderLogSearch(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 100, 500);
        var sortColumn = variables.SortBy?.Trim().ToLowerInvariant() switch
        {
            "service" or "service_name" => "service_name",
            "severity" => "severity_text",
            _ => "timestamp",
        };
        var sortDirection = string.Equals(
            variables.SortDirection,
            "asc",
            StringComparison.OrdinalIgnoreCase)
            ? "ASC"
            : "DESC";
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = EmptyToNull(variables.Service),
            ["Severity"] = EmptyToNull(variables.Severity),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Search"] = EmptyToNull(variables.Search),
            ["AttributeKey"] = EmptyToNull(variables.AttributeKey),
            ["AttributeValue"] = EmptyToNull(variables.AttributeValue),
            ["BeforeTimestamp"] = variables.BeforeTimestamp?.UtcDateTime ??
                DateTime.UtcNow.AddYears(100),
            ["Limit"] = limit + 1,
        };
        var sql = $"""
            SELECT timestamp AS ts, service_name, severity_text AS severity,
                   body AS message, trace_id, span_id, log_attributes AS attributes
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              AND (@Severity IS NULL OR lower(severity_text) = lower(@Severity))
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              AND (@AttributeKey IS NULL OR json_get_string(log_attributes, @AttributeKey) = @AttributeValue)
              AND timestamp < @BeforeTimestamp
            ORDER BY {sortColumn} {sortDirection}
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.search", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogStats(
        QueryVariables variables,
        QueryTimeRange timeRange)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = EmptyToNull(variables.Service),
            ["Severity"] = EmptyToNull(variables.Severity),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Search"] = EmptyToNull(variables.Search),
            ["AttributeKey"] = EmptyToNull(variables.AttributeKey),
            ["AttributeValue"] = EmptyToNull(variables.AttributeValue),
        };
        const string sql = """
            SELECT COUNT(*) AS total,
                   SUM(CASE WHEN lower(severity_text) = 'error' THEN 1 ELSE 0 END) AS errors,
                   SUM(CASE WHEN lower(severity_text) IN ('warn', 'warning') THEN 1 ELSE 0 END) AS warnings,
                   COUNT(DISTINCT service_name) AS services
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              AND (@Severity IS NULL OR lower(severity_text) = lower(@Severity))
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              AND (@AttributeKey IS NULL OR json_get_string(log_attributes, @AttributeKey) = @AttributeValue)
            """;
        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.stats", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogAttributes(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 300, 1000);
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = EmptyToNull(variables.Service),
            ["Severity"] = EmptyToNull(variables.Severity),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Search"] = EmptyToNull(variables.Search),
            ["Limit"] = limit,
        };
        const string sql = """
            SELECT log_attributes AS attributes
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              AND (@Severity IS NULL OR lower(severity_text) = lower(@Severity))
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
            ORDER BY timestamp DESC
            LIMIT @Limit
            """;
        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.attributes", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogContext(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromHours(24));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 50, 200);
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = EmptyToNull(variables.Service),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Limit"] = limit + 1,
        };
        const string sql = """
            SELECT timestamp AS ts, service_name, severity_text AS severity,
                   body AS message, trace_id, span_id, log_attributes AS attributes
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              AND (@TraceId IS NULL OR trace_id = @TraceId)
            ORDER BY timestamp
            LIMIT @Limit
            """;
        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.context", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogFacets(
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 500, 500);
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Limit"] = limit + 1,
        };
        const string sql = """
            SELECT service_name, lower(severity_text) AS severity, COUNT(*) AS total
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND service_name IS NOT NULL
              AND service_name <> ''
            GROUP BY service_name, lower(severity_text)
            ORDER BY total DESC
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.facets", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogHistogram(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        if (!int.TryParse(variables.Interval, out var intervalMinutes) ||
            intervalMinutes is < 1 or > 1440)
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "日志直方图时间桶必须为 1 到 1440 分钟。");
        }

        var limit = ClampLimit(requestedLimit, 100, 500);
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = EmptyToNull(variables.Service),
            ["Severity"] = EmptyToNull(variables.Severity),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Search"] = EmptyToNull(variables.Search),
            ["AttributeKey"] = EmptyToNull(variables.AttributeKey),
            ["AttributeValue"] = EmptyToNull(variables.AttributeValue),
            ["Limit"] = limit + 1,
        };
        var sql = $"""
            SELECT date_bin(
                       INTERVAL '{intervalMinutes} minute',
                       timestamp,
                       @From
                   ) AS bucket,
                   COUNT(*) AS total,
                   SUM(CASE WHEN lower(severity_text) = 'error' THEN 1 ELSE 0 END) AS errors,
                   SUM(CASE WHEN lower(severity_text) IN ('warn', 'warning') THEN 1 ELSE 0 END) AS warnings
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              AND (@Severity IS NULL OR lower(severity_text) = lower(@Severity))
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              AND (@AttributeKey IS NULL OR json_get_string(log_attributes, @AttributeKey) = @AttributeValue)
            GROUP BY bucket
            ORDER BY bucket
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.histogram", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogsByTrace(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        if (string.IsNullOrWhiteSpace(variables.TraceId))
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "必须提供 trace_id。");
        }

        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 100, 500);
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["TraceId"] = variables.TraceId.Trim(),
            ["Limit"] = limit + 1,
        };
        const string sql = """
            SELECT timestamp AS ts, service_name, severity_text AS severity,
                   body AS message, trace_id, span_id, log_attributes AS attributes
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND trace_id = @TraceId
            ORDER BY timestamp
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.by_trace", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderTraceFacets(
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 500, 500);
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Limit"] = limit + 1,
        };
        const string sql = """
            SELECT service_name, COUNT(*) AS total
            FROM opentelemetry_traces
            WHERE timestamp >= @From
              AND timestamp < @To
              AND service_name IS NOT NULL
              AND service_name <> ''
            GROUP BY service_name
            ORDER BY total DESC
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("traces.facets", sql, parameters, TraceTables));
    }

    private static OperationResult<RenderedQuery> RenderTraceByTraceId(
        QueryVariables variables,
        int requestedLimit)
    {
        if (string.IsNullOrWhiteSpace(variables.TraceId))
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "必须提供 trace_id。");
        }

        var limit = ClampLimit(requestedLimit, 2000, 2000);
        var parameters = new Dictionary<string, object?>
        {
            ["TraceId"] = variables.TraceId.Trim(),
            ["Limit"] = limit + 1,
        };
        const string sql = """
            SELECT timestamp, trace_id, span_id, parent_span_id, span_name,
                   service_name, span_kind, duration_nano,
                   CASE
                     WHEN span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 'ERROR'
                     ELSE span_status_code
                   END AS status_code,
                   span_status_message AS status_message,
                   span_attributes, span_events, span_links, resource_attributes
            FROM opentelemetry_traces
            WHERE trace_id = @TraceId
            ORDER BY timestamp
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("traces.by_trace", sql, parameters, TraceTables));
    }

    private static OperationResult<RenderedQuery> RenderTraceSearch(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 100, 500);
        var orderBy = variables.OrderByDuration == true
            ? "root.duration_nano DESC"
            : "root.timestamp DESC";
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = EmptyToNull(variables.Service),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Search"] = EmptyToNull(variables.Search),
            ["SpanKind"] = EmptyToNull(variables.SpanKind),
            ["SpanName"] = EmptyToNull(variables.SpanName),
            ["ErrorOnly"] = variables.ErrorOnly == true,
            ["MinDurationNano"] = (variables.MinDurationMs ?? 0) * 1_000_000,
            ["AttributeKey"] = EmptyToNull(variables.AttributeKey),
            ["AttributeValue"] = EmptyToNull(variables.AttributeValue),
            ["ResourceKey"] = EmptyToNull(variables.ResourceKey),
            ["ResourceValue"] = EmptyToNull(variables.ResourceValue),
            ["Limit"] = limit + 1,
        };
        var sql = $"""
            WITH matching_traces AS (
                SELECT trace_id,
                       COUNT(*) AS span_count,
                       COUNT(DISTINCT service_name) AS service_count,
                       SUM(CASE
                             WHEN span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 1
                             ELSE 0
                           END) AS error_count
                FROM opentelemetry_traces
                WHERE timestamp >= @From
                  AND timestamp < @To
                  AND (@TraceId IS NULL OR trace_id = @TraceId)
                  AND (@Service IS NULL OR service_name = @Service)
                  AND (@SpanKind IS NULL OR span_kind = @SpanKind)
                  AND (@SpanName IS NULL OR lower(span_name) LIKE '%' || lower(@SpanName) || '%')
                  AND (@Search IS NULL OR
                       lower(span_name) LIKE '%' || lower(@Search) || '%' OR
                       json_get_string(span_attributes, 'http.route') LIKE '%' || @Search || '%')
                  AND (@AttributeKey IS NULL OR
                       json_get_string(span_attributes, @AttributeKey) = @AttributeValue)
                  AND (@ResourceKey IS NULL OR
                       json_get_string(resource_attributes, @ResourceKey) = @ResourceValue)
                GROUP BY trace_id
            ),
            root_spans AS (
                SELECT timestamp, trace_id, span_id, span_name,
                       service_name, span_kind, duration_nano,
                       CASE
                         WHEN span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 'ERROR'
                         ELSE span_status_code
                       END AS status_code,
                       span_status_message AS status_message,
                       ROW_NUMBER() OVER (PARTITION BY trace_id ORDER BY timestamp) AS root_rank
                FROM opentelemetry_traces
                WHERE timestamp >= @From
                  AND timestamp < @To
                  AND (parent_span_id IS NULL OR parent_span_id = '')
            )
            SELECT root.timestamp, root.trace_id, root.span_id, root.span_name,
                   root.service_name, root.span_kind, root.duration_nano,
                   root.status_code, root.status_message,
                   matches.span_count, matches.service_count, matches.error_count
            FROM root_spans root
            JOIN matching_traces matches ON matches.trace_id = root.trace_id
            WHERE root.root_rank = 1
              AND (@ErrorOnly = false OR matches.error_count > 0)
              AND root.duration_nano >= @MinDurationNano
            ORDER BY {orderBy}
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("traces.search", sql, parameters, TraceTables));
    }

    private static OperationResult<RenderedQuery> RenderOverview(QueryTimeRange timeRange)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
        };
        const string sql = """
            SELECT 'logs' AS signal, severity_text AS dimension, COUNT(*) AS value
            FROM opentelemetry_logs
            WHERE timestamp >= @From AND timestamp < @To
            GROUP BY severity_text
            UNION ALL
            SELECT 'traces' AS signal,
                   CASE
                     WHEN span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 'ERROR'
                     ELSE span_status_code
                   END AS dimension,
                   COUNT(*) AS value
            FROM opentelemetry_traces
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (parent_span_id IS NULL OR parent_span_id = '')
            GROUP BY span_status_code
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("overview.summary", sql, parameters, LogTables));
    }

    private static OperationResult<QueryTimeRange> ValidateRange(
        QueryTimeRange range,
        TimeSpan maximum)
    {
        if (range.From is null || range.To is null || range.From >= range.To)
        {
            return OperationResult<QueryTimeRange>.Failure(
                BusinessCodes.QueryShapeRequired,
                "必须提供有效的开始和结束时间。");
        }

        if (range.To - range.From > maximum)
        {
            return OperationResult<QueryTimeRange>.Failure(
                BusinessCodes.QueryShapeRequired,
                $"查询时间范围不能超过 {maximum.TotalDays:0} 天。");
        }

        return OperationResult<QueryTimeRange>.Success(range);
    }

    private static int ClampLimit(int requested, int defaultValue, int maximum) =>
        requested <= 0 ? defaultValue : Math.Min(requested, maximum);

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
