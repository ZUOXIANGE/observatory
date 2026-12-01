using Observatory.Api.Contracts;

namespace Observatory.Api.Modules.Query;

public sealed class DemoTelemetryQueryDriver(TimeProvider clock) : ITelemetryQueryDriver
{
    public Task<OperationResult<TelemetryQueryResult>> ExecuteAsync(
        string storageDatabase,
        string templateId,
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        int rowLimit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow();
        var traceId = parameters.TryGetValue("TraceId", out var requestedTraceId) &&
                      requestedTraceId is not null
            ? requestedTraceId.ToString()!
            : "demo-trace-01";

        var result = templateId switch
        {
            "logs.search" => Logs(now, rowLimit, traceId),
            "logs.by_trace" => Logs(now, rowLimit, traceId),
            "logs.stats" => LogStats(),
            "logs.attributes" => LogAttributes(),
            "logs.attribute_keys" => LogAttributeKeys(),
            "logs.context" => Logs(now, rowLimit, traceId),
            "traces.by_trace" => Trace(traceId, now, rowLimit),
            "traces.search" => TraceSearch(now, rowLimit, traceId),
            "overview.summary" => Overview(),
            "tenant.query.sql" => Logs(now, rowLimit, traceId),
            "alert.evaluate" => AlertMetric(),
            "alert.dry_run" => AlertMetric(),
            "token.query.sql" => Logs(now, rowLimit, traceId),
            _ => new TelemetryQueryResult(
                templateId,
                ["message"],
                [new Dictionary<string, object?> { ["message"] = "Demo driver cannot execute this SQL." }],
                false,
                "当前使用 Demo 遥测驱动。"),
        };

        return Task.FromResult(OperationResult<TelemetryQueryResult>.Success(result));
    }

    private static TelemetryQueryResult Logs(DateTimeOffset now, int rowLimit, string traceId)
    {
        var services = new[] { "checkout", "payment", "inventory" };
        var severities = new[] { "info", "warn", "error" };
        var messages = new[]
        {
            "order accepted and queued for fulfillment",
            "payment authorization completed",
            "inventory reservation took longer than expected",
            "downstream payment provider returned timeout",
            "request completed",
            "cache miss, loading product catalog",
            "retry budget remaining: 2",
            "trace export accepted by collector",
        };

        var rows = Enumerable.Range(0, Math.Min(12, rowLimit))
            .Select(index => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            {
                ["ts"] = now.AddMinutes(-index * 3),
                ["service_name"] = services[index % services.Length],
                ["severity"] = severities[index % severities.Length],
                ["message"] = messages[index % messages.Length],
                ["trace_id"] = index == 3 ? "demo-trace-error" : traceId,
                ["span_id"] = $"span-log-{index:00}",
                ["attributes"] = """{"deployment.environment":"dev","host.name":"demo-node-01"}""",
            })
            .ToList();

        return new TelemetryQueryResult(
            "logs.search",
            ["ts", "service_name", "severity", "message", "trace_id", "span_id", "attributes"],
            rows,
            false,
            "Demo 数据；日志计数为近似值。");
    }

    private static TelemetryQueryResult Trace(string traceId, DateTimeOffset now, int rowLimit)
    {
        var spanRows = new[]
        {
            Span(traceId, "span-root", null, "POST /orders", "gateway", "server", 0, 284_000_000, "OK", now),
            Span(traceId, "span-auth", "span-root", "auth.validate", "identity", "internal", 12_000_000, 18_000_000, "OK", now),
            Span(traceId, "span-inventory", "span-root", "inventory.reserve", "inventory", "client", 42_000_000, 120_000_000, "ERROR", now),
            Span(traceId, "span-db", "span-inventory", "SELECT inventory", "inventory", "client", 54_000_000, 92_000_000, "OK", now),
            Span(traceId, "span-retry", "span-root", "inventory.reserve.retry", "inventory", "internal", 168_000_000, 36_000_000, "OK", now),
            Span(traceId, "span-orphan", "missing-parent", "async.audit.persist", "audit", "producer", 210_000_000, 14_000_000, "OK", now),
        };

        var rows = spanRows
            .Take(rowLimit)
            .Select(item => (IReadOnlyDictionary<string, object?>)item)
            .ToList();
        return new TelemetryQueryResult(
            "traces.by_trace",
            [
                "timestamp", "trace_id", "span_id", "parent_span_id", "span_name",
                "service_name", "span_kind", "duration_nano", "status_code",
                "status_message", "span_attributes", "span_events", "span_links",
                "resource_attributes", "http_status_code", "db_system", "rpc_method", "error_type",
            ],
            rows,
            spanRows.Length > rowLimit,
            "Demo trace data.");
    }

    private static Dictionary<string, object?> Span(
        string traceId,
        string spanId,
        string? parentSpanId,
        string name,
        string service,
        string kind,
        long offsetNano,
        long durationNano,
        string status,
        DateTimeOffset now) =>
        new()
        {
            ["timestamp"] = now.AddTicks(offsetNano / 100),
            ["trace_id"] = traceId,
            ["span_id"] = spanId,
            ["parent_span_id"] = parentSpanId,
            ["span_name"] = name,
            ["service_name"] = service,
            ["span_kind"] = kind,
            ["duration_nano"] = durationNano,
            ["status_code"] = status,
            ["status_message"] = status == "ERROR" ? "inventory unavailable" : null,
            ["span_attributes"] = """{"http.route":"/orders","http.status_code":500}""",
            ["span_events"] = status == "ERROR" ? """[{"name":"exception","message":"timeout"}]""" : "[]",
            ["span_links"] = "[]",
            ["resource_attributes"] = """{"service.version":"1.4.2","deployment.environment":"dev"}""",
            ["http_status_code"] = status == "ERROR" ? 500 : 200,
            ["db_system"] = name.Contains("SELECT", StringComparison.Ordinal) ? "postgresql" : null,
            ["rpc_method"] = null,
            ["error_type"] = status == "ERROR" ? "TimeoutException" : null,
        };

    private static TelemetryQueryResult TraceSearch(DateTimeOffset now, int rowLimit, string traceId)
    {
        var rows = Enumerable.Range(0, Math.Min(6, rowLimit))
            .Select(index => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            {
                ["timestamp"] = now.AddMinutes(-index * 4),
                ["trace_id"] = index == 0 ? traceId : $"demo-trace-{index + 1:00}",
                ["span_id"] = $"span-root-{index + 1:00}",
                ["parent_span_id"] = null,
                ["span_name"] = index == 2 ? "POST /checkout" : "GET /catalog",
                ["service_name"] = index % 2 == 0 ? "gateway" : "checkout",
                ["span_kind"] = "server",
                ["duration_nano"] = (180 + index * 47) * 1_000_000L,
                ["status_code"] = index == 2 ? "ERROR" : "OK",
                ["status_message"] = index == 2 ? "payment timeout" : null,
            })
            .ToList();
        return new TelemetryQueryResult(
            "traces.search",
            [
                "timestamp", "trace_id", "span_id", "parent_span_id", "span_name",
                "service_name", "span_kind", "duration_nano", "status_code", "status_message",
            ],
            rows,
            false,
            "Demo trace search data.");
    }

    private static TelemetryQueryResult Overview()
    {
        IReadOnlyDictionary<string, object?>[] rows =
        [
            new Dictionary<string, object?> { ["signal"] = "logs", ["dimension"] = "info", ["value"] = 18420 },
            new Dictionary<string, object?> { ["signal"] = "logs", ["dimension"] = "warn", ["value"] = 680 },
            new Dictionary<string, object?> { ["signal"] = "logs", ["dimension"] = "error", ["value"] = 214 },
            new Dictionary<string, object?> { ["signal"] = "traces", ["dimension"] = "OK", ["value"] = 9214 },
            new Dictionary<string, object?> { ["signal"] = "traces", ["dimension"] = "ERROR", ["value"] = 173 },
        ];
        return new TelemetryQueryResult(
            "overview.summary",
            ["signal", "dimension", "value"],
            rows,
            false,
            "Demo overview data.");
    }

    private static TelemetryQueryResult AlertMetric() =>
        new(
            "alert.evaluate",
            ["value"],
            [new Dictionary<string, object?> { ["value"] = 2 }],
            false,
            "Demo alert metric.");

    private static TelemetryQueryResult LogStats() =>
        new(
            "logs.stats",
            ["total", "errors", "warnings", "services"],
            [
                new Dictionary<string, object?>
                {
                    ["total"] = 12,
                    ["errors"] = 4,
                    ["warnings"] = 4,
                    ["services"] = 3,
                },
            ],
            false,
            "Demo log statistics.");

    private static TelemetryQueryResult LogAttributes() =>
        new(
            "logs.attributes",
            ["attributes"],
            [
                new Dictionary<string, object?>
                {
                    ["attributes"] =
                        """{"deployment.environment":"dev","host.name":"demo-node-01"}""",
                },
            ],
            false,
            "Demo log attributes.");

    private static TelemetryQueryResult LogAttributeKeys() =>
        new(
            "logs.attribute_keys",
            ["key", "total"],
            [
                new Dictionary<string, object?>
                {
                    ["key"] = "deployment.environment",
                    ["total"] = 12,
                },
                new Dictionary<string, object?>
                {
                    ["key"] = "host.name",
                    ["total"] = 12,
                },
            ],
            false,
            "Demo log attribute keys.");
}

