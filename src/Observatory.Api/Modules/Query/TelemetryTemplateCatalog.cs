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
    bool? OrderByDuration = null);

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
        new(StringComparer.OrdinalIgnoreCase) { "opentelemetry_traces" };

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

        if (string.IsNullOrWhiteSpace(variables.Service) &&
            string.IsNullOrWhiteSpace(variables.Severity) &&
            string.IsNullOrWhiteSpace(variables.TraceId) &&
            string.IsNullOrWhiteSpace(variables.Search))
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "日志查询至少需要一个 service、severity、trace_id 或全文搜索条件。");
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
            ["Limit"] = limit + 1,
        };
        const string sql = """
            SELECT timestamp AS ts, service_name, severity_text AS severity,
                   body AS message, trace_id, span_id, log_attributes AS attributes
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              AND (@Severity IS NULL OR lower(severity_text) = lower(@Severity))
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR lower(body) LIKE '%' || lower(@Search) || '%')
            ORDER BY timestamp DESC
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.search", sql, parameters, LogTables));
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

        if (string.IsNullOrWhiteSpace(variables.Service) &&
            string.IsNullOrWhiteSpace(variables.Severity) &&
            string.IsNullOrWhiteSpace(variables.TraceId) &&
            string.IsNullOrWhiteSpace(variables.Search))
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "日志直方图至少需要一个 service、severity、trace_id 或全文搜索条件。");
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
              AND (@Search IS NULL OR lower(body) LIKE '%' || lower(@Search) || '%')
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

        if (string.IsNullOrWhiteSpace(variables.Service))
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "链路检索必须指定 service。");
        }

        var limit = ClampLimit(requestedLimit, 100, 500);
        var orderBy = variables.OrderByDuration == true
            ? "duration_nano DESC"
            : "timestamp DESC";
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = variables.Service.Trim(),
            ["SpanKind"] = EmptyToNull(variables.SpanKind),
            ["SpanName"] = EmptyToNull(variables.SpanName),
            ["ErrorOnly"] = variables.ErrorOnly == true,
            ["MinDurationNano"] = (variables.MinDurationMs ?? 0) * 1_000_000,
            ["Limit"] = limit + 1,
        };
        var sql = $"""
            SELECT timestamp, trace_id, span_id, parent_span_id, span_name,
                   service_name, span_kind, duration_nano,
                   CASE
                     WHEN span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 'ERROR'
                     ELSE span_status_code
                   END AS status_code,
                   span_status_message AS status_message
            FROM opentelemetry_traces
            WHERE timestamp >= @From
              AND timestamp < @To
              AND service_name = @Service
              AND (@SpanKind IS NULL OR span_kind = @SpanKind)
              AND (@SpanName IS NULL OR lower(span_name) LIKE '%' || lower(@SpanName) || '%')
              AND (@ErrorOnly = false OR span_status_code IN ('ERROR', 'STATUS_CODE_ERROR'))
              AND duration_nano >= @MinDurationNano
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
