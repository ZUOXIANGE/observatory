using System.Text.Json;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.DependencyInjection;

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
    string? SortDirection = null,
    IReadOnlyList<LogAttributeFilter>? AttributeFilters = null,
    IReadOnlyList<string>? AttributeKeys = null,
    string? ValueSearch = null,
    string? Cursor = null);

public sealed record QueryTimeRange(DateTimeOffset? From, DateTimeOffset? To);

public sealed record RenderedQuery(
    string TemplateId,
    string Sql,
    IReadOnlyDictionary<string, object?> Parameters,
    IReadOnlySet<string> AllowedTables);

[RegisterSingleton]
public sealed class TelemetryTemplateCatalog
{
    private static readonly HashSet<string> LogTables =
        new(StringComparer.OrdinalIgnoreCase) { "opentelemetry_logs", "opentelemetry_traces" };

    private const string LogSeverityPredicate =
        "AND (@Severity IS NULL OR lower(severity_text) = lower(@Severity) "
        + "OR (lower(@Severity) IN ('warn', 'warning') AND lower(severity_text) IN ('warn', 'warning')))";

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
        var filterValidation = ValidateLogAttributeFilters(variables.AttributeFilters);
        if (!filterValidation.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(
                filterValidation.Code,
                filterValidation.Message);
        }

        return templateId switch
        {
            "logs.search" => RenderLogSearch(variables, timeRange, requestedLimit),
            "logs.facets" => RenderLogFacets(variables, timeRange, requestedLimit),
            "logs.stats" => RenderLogStats(variables, timeRange),
            "logs.attributes" => RenderLogAttributes(variables, timeRange, requestedLimit),
            "logs.attribute_keys" => RenderLogAttributeKeys(variables, timeRange, requestedLimit),
            "logs.attribute_counts" => RenderLogAttributeCounts(variables, timeRange),
            "logs.attribute_values" => RenderLogAttributeValues(variables, timeRange, requestedLimit),
            "logs.context" => RenderLogContext(variables, timeRange, requestedLimit),
            "logs.histogram" => RenderLogHistogram(variables, timeRange, requestedLimit),
            "logs.by_trace" => RenderLogsByTrace(variables, timeRange, requestedLimit),
            "traces.facets" => RenderTraceFacets(timeRange, requestedLimit),
            "traces.by_trace" => RenderTraceByTraceId(variables, requestedLimit),
            "traces.search" => RenderTraceSearch(variables, timeRange, requestedLimit),
            "traces.service_graph" => RenderServiceGraph(timeRange, requestedLimit),
            "traces.service_nodes" => RenderServiceNodes(timeRange, requestedLimit),
            "traces.service_operations" => RenderServiceOperations(variables, timeRange, requestedLimit),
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
        var sortColumn = LogCursorCodec.NormalizeSortBy(variables.SortBy);
        var sortDirection = LogCursorCodec.NormalizeDirection(variables.SortDirection);
        var sortExpression = sortColumn switch
        {
            "service_name" => "COALESCE(service_name, '')",
            "severity_text" => "COALESCE(severity_text, '')",
            _ => "timestamp",
        };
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
        var cursorPredicate = string.Empty;
        if (!string.IsNullOrWhiteSpace(variables.Cursor))
        {
            if (!LogCursorCodec.TryDecode(variables.Cursor, out var cursor) ||
                cursor.SortBy != sortColumn ||
                cursor.SortDirection != sortDirection)
            {
                return OperationResult<RenderedQuery>.Failure(
                    BusinessCodes.QueryShapeRequired,
                    "日志分页游标无效或与当前排序不一致。");
            }
            cursorPredicate = LogCursorCodec.BuildPredicate(
                cursor,
                sortExpression,
                parameters);
        }
        else if (variables.BeforeTimestamp is not null)
        {
            parameters["BeforeTimestamp"] = variables.BeforeTimestamp.Value.UtcDateTime;
            cursorPredicate = "AND timestamp < @BeforeTimestamp";
        }
        var attributePredicate = BuildLogAttributePredicate(parameters, variables);
        var sql = $"""
            SELECT timestamp AS ts, service_name, severity_text AS severity,
                   body AS message, trace_id, span_id, log_attributes AS attributes
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              {LogSeverityPredicate}
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              {attributePredicate}
              {cursorPredicate}
            ORDER BY {LogCursorCodec.OrderBy(sortExpression, sortDirection)}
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
        };
        var attributePredicate = BuildLogAttributePredicate(parameters, variables);
        var sql = $"""
            SELECT COUNT(*) AS total,
                   SUM(CASE WHEN lower(severity_text) = 'error' THEN 1 ELSE 0 END) AS errors,
                   SUM(CASE WHEN lower(severity_text) IN ('warn', 'warning') THEN 1 ELSE 0 END) AS warnings,
                   SUM(CASE WHEN lower(severity_text) = 'info' THEN 1 ELSE 0 END) AS infos,
                   SUM(CASE WHEN lower(severity_text) = 'debug' THEN 1 ELSE 0 END) AS debugs,
                   SUM(CASE WHEN lower(severity_text) = 'trace' THEN 1 ELSE 0 END) AS traces,
                   SUM(CASE WHEN lower(severity_text) = 'fatal' THEN 1 ELSE 0 END) AS fatals,
                   SUM(CASE WHEN lower(severity_text) NOT IN ('error', 'warn', 'warning', 'info', 'debug', 'trace', 'fatal')
                            OR severity_text IS NULL THEN 1 ELSE 0 END) AS others,
                   COUNT(DISTINCT service_name) AS services
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              {LogSeverityPredicate}
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              {attributePredicate}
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
        var attributePredicate = BuildLogAttributePredicate(parameters, variables);
        var sql = $"""
            SELECT log_attributes AS attributes
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              {LogSeverityPredicate}
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              {attributePredicate}
            ORDER BY timestamp DESC
            LIMIT @Limit
            """;
        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.attributes", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogAttributeCounts(
        QueryVariables variables,
        QueryTimeRange timeRange)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var keys = variables.AttributeKeys?
            .Select(key => key.Trim())
            .Where(key => key.Length is > 0 and <= LogAttributeFilterParser.MaximumKeyLength)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(160)
            .ToList() ?? [];
        if (keys.Count == 0)
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "至少需要一个属性字段。");
        }

        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = EmptyToNull(variables.Service),
            ["Severity"] = EmptyToNull(variables.Severity),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Search"] = EmptyToNull(variables.Search),
        };
        var attributePredicate = BuildLogAttributePredicate(parameters, variables);
        var projections = new List<string>(keys.Count * 2);
        for (var index = 0; index < keys.Count; index++)
        {
            var pathParameter = $"AttributeCountPath{index}";
            parameters[pathParameter] = JsonPathForFlatKey(keys[index]);
            var needleParameter = $"AttributeCountNeedle{index}";
            parameters[needleParameter] =
                $"{JsonSerializer.Serialize(EscapeLikePattern(keys[index]))}:";
            projections.Add(
                $"SUM(CASE WHEN json_to_string(log_attributes) LIKE '%' || @{needleParameter} || '%' ESCAPE '\\' THEN 1 ELSE 0 END) AS c{index}");
            projections.Add(
                $"COUNT(DISTINCT json_get_string(log_attributes, @{pathParameter})) AS d{index}");
        }

        var sql = $"""
            SELECT {string.Join(", ", projections)}
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              {LogSeverityPredicate}
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              {attributePredicate}
            """;
        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.attribute_counts", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogAttributeKeys(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 160, 160);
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
        var attributePredicate = BuildLogAttributePredicate(parameters, variables);
        var sql = $"""
            SELECT key, COUNT(*) AS total
            FROM opentelemetry_logs
            CROSS JOIN UNNEST(json_keys(log_attributes)) AS attribute_keys(key)
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              {LogSeverityPredicate}
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              {attributePredicate}
              AND key IS NOT NULL
              AND key <> ''
            GROUP BY key
            ORDER BY total DESC, key ASC
            LIMIT @Limit
            """;
        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.attribute_keys", sql, parameters, LogTables));
    }

    private static OperationResult<RenderedQuery> RenderLogAttributeValues(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var key = variables.AttributeKey?.Trim();
        if (string.IsNullOrEmpty(key) ||
            key.Length > LogAttributeFilterParser.MaximumKeyLength ||
            key.Any(char.IsControl))
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "属性字段无效。");
        }

        var valueSearch = EmptyToNull(variables.ValueSearch);
        if (valueSearch?.Length > LogAttributeFilterParser.MaximumValueLength)
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.InvalidRequest,
                "属性值搜索内容过长。");
        }

        var limit = ClampLimit(requestedLimit, 50, 500);
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = EmptyToNull(variables.Service),
            ["Severity"] = EmptyToNull(variables.Severity),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Search"] = EmptyToNull(variables.Search),
            ["AttributeValuePath"] = JsonPathForFlatKey(key),
            ["ValueSearch"] = valueSearch,
            ["Limit"] = limit + 1,
        };
        var attributePredicate = BuildLogAttributePredicate(
            parameters,
            variables,
            excludedKey: key);
        var sql = $"""
            SELECT json_get_string(log_attributes, @AttributeValuePath) AS value,
                   COUNT(*) AS total
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              {LogSeverityPredicate}
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              AND json_get_string(log_attributes, @AttributeValuePath) IS NOT NULL
              AND (
                @ValueSearch IS NULL OR
                json_get_string(log_attributes, @AttributeValuePath)
                  LIKE '%' || @ValueSearch || '%'
              )
              {attributePredicate}
            GROUP BY value
            ORDER BY total DESC, value ASC
            LIMIT @Limit
            """;
        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("logs.attribute_values", sql, parameters, LogTables));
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
        QueryVariables variables,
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
            ["Service"] = EmptyToNull(variables.Service),
            ["Severity"] = EmptyToNull(variables.Severity),
            ["TraceId"] = EmptyToNull(variables.TraceId),
            ["Search"] = EmptyToNull(variables.Search),
            ["Limit"] = limit + 1,
        };
        var attributePredicate = BuildLogAttributePredicate(parameters, variables);
        var sql = $"""
            SELECT service_name, lower(severity_text) AS severity, COUNT(*) AS total
            FROM opentelemetry_logs
            WHERE timestamp >= @From
              AND timestamp < @To
              AND (@Service IS NULL OR service_name = @Service)
              {LogSeverityPredicate}
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              {attributePredicate}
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
            ["Limit"] = limit + 1,
        };
        var attributePredicate = BuildLogAttributePredicate(parameters, variables);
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
              {LogSeverityPredicate}
              AND (@TraceId IS NULL OR trace_id = @TraceId)
              AND (@Search IS NULL OR body @@ @Search)
              {attributePredicate}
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

    private static OperationResult<RenderedQuery> RenderServiceGraph(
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
            SELECT parent.service_name AS source_service,
                   child.service_name AS target_service,
                   COUNT(*) AS call_count,
                   SUM(CASE
                         WHEN child.span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 1
                         ELSE 0
                       END) AS error_count,
                   ROUND(AVG(child.duration_nano) / 1000000.0, 2) AS avg_duration_ms,
                   ROUND(approx_percentile_cont(child.duration_nano, 0.95) / 1000000.0, 2) AS p95_duration_ms
            FROM opentelemetry_traces child
            JOIN opentelemetry_traces parent
              ON child.trace_id = parent.trace_id
             AND child.parent_span_id = parent.span_id
            WHERE child.timestamp >= @From
              AND child.timestamp < @To
              AND child.service_name IS NOT NULL
              AND parent.service_name IS NOT NULL
              AND child.service_name <> parent.service_name
            GROUP BY child.service_name, parent.service_name
            ORDER BY call_count DESC
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("traces.service_graph", sql, parameters, TraceTables));
    }

    private static OperationResult<RenderedQuery> RenderServiceNodes(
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
            SELECT service_name,
                   COUNT(*) AS span_count,
                   SUM(CASE
                         WHEN span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 1
                         ELSE 0
                       END) AS error_count,
                   ROUND(AVG(duration_nano) / 1000000.0, 2) AS avg_duration_ms,
                   ROUND(approx_percentile_cont(duration_nano, 0.95) / 1000000.0, 2) AS p95_duration_ms
            FROM opentelemetry_traces
            WHERE timestamp >= @From
              AND timestamp < @To
              AND service_name IS NOT NULL
              AND service_name <> ''
            GROUP BY service_name
            ORDER BY span_count DESC
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("traces.service_nodes", sql, parameters, TraceTables));
    }

    private static OperationResult<RenderedQuery> RenderServiceOperations(
        QueryVariables variables,
        QueryTimeRange timeRange,
        int requestedLimit)
    {
        if (string.IsNullOrWhiteSpace(variables.Service))
        {
            return OperationResult<RenderedQuery>.Failure(
                BusinessCodes.QueryShapeRequired,
                "必须提供 service。");
        }

        var range = ValidateRange(timeRange, TimeSpan.FromDays(7));
        if (!range.IsSuccess)
        {
            return OperationResult<RenderedQuery>.Failure(range.Code, range.Message);
        }

        var limit = ClampLimit(requestedLimit, 20, 50);
        var parameters = new Dictionary<string, object?>
        {
            ["From"] = range.Value!.From!.Value.UtcDateTime,
            ["To"] = range.Value.To!.Value.UtcDateTime,
            ["Service"] = variables.Service.Trim(),
            ["Limit"] = limit + 1,
        };
        const string sql = """
            SELECT span_name,
                   COUNT(*) AS call_count,
                   SUM(CASE
                         WHEN span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 1
                         ELSE 0
                       END) AS error_count,
                   ROUND(AVG(duration_nano) / 1000000.0, 2) AS avg_duration_ms,
                   ROUND(approx_percentile_cont(duration_nano, 0.95) / 1000000.0, 2) AS p95_duration_ms
            FROM opentelemetry_traces
            WHERE timestamp >= @From
              AND timestamp < @To
              AND service_name = @Service
            GROUP BY span_name
            ORDER BY call_count DESC
            LIMIT @Limit
            """;

        return OperationResult<RenderedQuery>.Success(
            new RenderedQuery("traces.service_operations", sql, parameters, TraceTables));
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

    private static string BuildLogAttributePredicate(
        Dictionary<string, object?> parameters,
        QueryVariables variables,
        string? excludedKey = null)
    {
        var clauses = new List<string>();
        var legacyKey = EmptyToNull(variables.AttributeKey);
        var legacyValue = EmptyToNull(variables.AttributeValue);
        if (legacyKey is not null &&
            legacyValue is not null &&
            !string.Equals(legacyKey, excludedKey, StringComparison.OrdinalIgnoreCase))
        {
            parameters["LegacyAttributePath"] = JsonPathForFlatKey(legacyKey);
            parameters["LegacyAttributeValue"] = legacyValue;
            clauses.Add(
                "json_get_string(log_attributes, @LegacyAttributePath) = @LegacyAttributeValue");
        }

        foreach (var filter in variables.AttributeFilters ?? [])
        {
            if (string.Equals(filter.Key, excludedKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var index = clauses.Count;
            var pathParameter = $"AttributePath{index}";
            parameters[pathParameter] = JsonPathForFlatKey(filter.Key);
            var valueParameters = new List<string>(filter.Values.Count);
            for (var valueIndex = 0; valueIndex < filter.Values.Count; valueIndex++)
            {
                var parameterName = $"AttributeValue{index}_{valueIndex}";
                parameters[parameterName] = filter.Values[valueIndex];
                valueParameters.Add($"@{parameterName}");
            }

            var expression = $"json_get_string(log_attributes, @{pathParameter})";
            var clause = filter.Operator switch
            {
                "eq" =>
                    $"{expression} IN ({string.Join(", ", valueParameters)})",
                "ne" =>
                    $"({expression} IS NOT NULL AND {expression} NOT IN ({string.Join(", ", valueParameters)}))",
                "contains" =>
                    $"({expression} IS NOT NULL AND ({string.Join(" OR ", valueParameters.Select(value => $"{expression} LIKE '%' || {value} || '%'"))}))",
                "gt" or "gte" or "lt" or "lte" =>
                    $"TRY_CAST({expression} AS DOUBLE) {ComparisonOperatorSql(filter.Operator)} {valueParameters[0]}",
                _ => "1 = 0",
            };
            clauses.Add(clause);
        }

        return clauses.Count == 0
            ? ""
            : $"AND ({string.Join(") AND (", clauses)})";
    }

    private static OperationResult<bool> ValidateLogAttributeFilters(
        IReadOnlyList<LogAttributeFilter>? filters)
    {
        if (filters is null || filters.Count == 0)
        {
            return OperationResult<bool>.Success(true);
        }
        if (filters.Count > LogAttributeFilterParser.MaximumFilters)
        {
            return OperationResult<bool>.Failure(
                BusinessCodes.InvalidRequest,
                $"最多支持 {LogAttributeFilterParser.MaximumFilters} 个属性字段条件。");
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var filter in filters)
        {
            if (string.IsNullOrWhiteSpace(filter.Key) ||
                filter.Key.Length > LogAttributeFilterParser.MaximumKeyLength ||
                filter.Key.Any(char.IsControl) ||
                !keys.Add(filter.Key) ||
                filter.Values.Count is < 1 or > LogAttributeFilterParser.MaximumValuesPerFilter ||
                filter.Values.Any(value =>
                    string.IsNullOrEmpty(value) ||
                    value.Length > LogAttributeFilterParser.MaximumValueLength) ||
                filter.Operator is not ("eq" or "ne" or "contains" or "gt" or "gte" or "lt" or "lte"))
            {
                return OperationResult<bool>.Failure(
                    BusinessCodes.InvalidRequest,
                    "属性筛选条件无效。");
            }
        }

        return OperationResult<bool>.Success(true);
    }

    private static string ComparisonOperatorSql(string value) =>
        value switch
        {
            "gt" => ">",
            "gte" => ">=",
            "lt" => "<",
            "lte" => "<=",
            _ => "=",
        };

    private static string JsonPathForFlatKey(string key) =>
        $"$[{JsonSerializer.Serialize(key)}]";

    private static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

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
