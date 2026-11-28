using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

var endpoint = args.Length > 0 ? args[0] : "http://localhost:4318";
var tenantId = args.Length > 1
    ? args[1]
    : "10000000-0000-0000-0000-000000000001";

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
var jsonOptions = new JsonSerializerOptions
{
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
};
var now = DateTimeOffset.UtcNow;
var traceId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
var rootSpanId = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
var childSpanId = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
var orphanSpanId = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

var logs = new
{
    resourceLogs = new[]
    {
        new
        {
            resource = Resource(tenantId, "checkout"),
            scopeLogs = new[]
            {
                new
                {
                    scope = new { name = "observatory.demo", version = "0.1.0" },
                    logRecords = new[]
                    {
                        LogRecord(
                            now.AddSeconds(-4),
                            "info",
                            9,
                            "order accepted and queued for fulfillment",
                            traceId,
                            rootSpanId),
                        LogRecord(
                            now.AddSeconds(-2),
                            "ERROR",
                            17,
                            "downstream payment provider returned timeout",
                            traceId,
                            childSpanId),
                        LogRecord(
                            now.AddSeconds(-1),
                            "warn",
                            13,
                            "retry budget remaining: 2",
                            traceId,
                            childSpanId),
                    },
                },
            },
        },
    },
};

var traces = new
{
    resourceSpans = new[]
    {
        new
        {
            resource = Resource(tenantId, "checkout"),
            scopeSpans = new[]
            {
                new
                {
                    scope = new { name = "observatory.demo", version = "0.1.0" },
                    spans = new object[]
                    {
                        Span(
                            traceId,
                            rootSpanId,
                            null,
                            "POST /orders",
                            "SPAN_KIND_SERVER",
                            now.AddSeconds(-5),
                            4_000_000_000,
                            "STATUS_CODE_OK",
                            null),
                        Span(
                            traceId,
                            childSpanId,
                            rootSpanId,
                            "payment.authorize",
                            "SPAN_KIND_CLIENT",
                            now.AddSeconds(-4),
                            2_000_000_000,
                            "STATUS_CODE_ERROR",
                            "payment timeout"),
                        Span(
                            traceId,
                            orphanSpanId,
                            "aaaaaaaaaaaaaaaa",
                            "async.audit.persist",
                            "SPAN_KIND_PRODUCER",
                            now.AddSeconds(-3),
                            300_000_000,
                            "STATUS_CODE_OK",
                            null),
                    },
                },
            },
        },
    },
};

var metrics = new
{
    resourceMetrics = new[]
    {
        new
        {
            resource = Resource(tenantId, "checkout"),
            scopeMetrics = new[]
            {
                new
                {
                    scope = new { name = "observatory.demo", version = "0.1.0" },
                    metrics = new object[]
                    {
                        new
                        {
                            name = "http.server.request.duration",
                            unit = "ms",
                            histogram = new
                            {
                                aggregationTemporality = "AGGREGATION_TEMPORALITY_CUMULATIVE",
                                dataPoints = new[]
                                {
                                    new
                                    {
                                        timeUnixNano = ToNano(now),
                                        count = "4",
                                        sum = 812.4,
                                        bucketCounts = new[] { "1", "2", "1", "0" },
                                        explicitBounds = new[] { 100.0, 250.0, 500.0 },
                                        attributes = new[]
                                        {
                                            Attribute("http.response.status_code", 500),
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
            },
        },
    },
};

await SendAsync("/v1/logs", logs);
await SendAsync("/v1/traces", traces);
await SendAsync("/v1/metrics", metrics);

Console.WriteLine(
    "Seeded tenant {0}, trace {1} through {2}.",
    tenantId,
    traceId,
    endpoint);

async Task SendAsync(string path, object payload)
{
    var json = JsonSerializer.Serialize(payload, jsonOptions);
    using var content = new StringContent(
        json,
        System.Text.Encoding.UTF8,
        "application/json");
    using var response = await http.PostAsync(endpoint.TrimEnd('/') + path, content);
    if (!response.IsSuccessStatusCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        throw new InvalidOperationException(
            $"OTLP send failed for {path}: {(int)response.StatusCode} {body}");
    }
}

static object Resource(string tenantId, string serviceName) =>
    new
    {
        attributes = new[]
        {
            Attribute("tenant_id", tenantId),
            Attribute("service.name", serviceName),
            Attribute("service.version", "1.4.2"),
            Attribute("deployment.environment", "local"),
        },
    };

static object Attribute(string key, object value)
{
    object encoded = value is int integer
        ? new { intValue = integer }
        : new { stringValue = value.ToString() };
    return new { key, value = encoded };
}

static object LogRecord(
    DateTimeOffset time,
    string severityText,
    int severityNumber,
    string body,
    string traceId,
    string spanId) =>
    new
    {
        timeUnixNano = ToNano(time),
        observedTimeUnixNano = ToNano(time),
        severityText,
        severityNumber,
        body = new { stringValue = body },
        traceId,
        spanId,
        attributes = new[]
        {
            Attribute("code.namespace", "Observe.Demo"),
        },
    };

static object Span(
    string traceId,
    string spanId,
    string? parentSpanId,
    string name,
    string kind,
    DateTimeOffset start,
    long durationNano,
    string statusCode,
    string? statusMessage) =>
    new
    {
        traceId,
        spanId,
        parentSpanId,
        name,
        kind,
        startTimeUnixNano = ToNano(start),
        endTimeUnixNano = checked(ToNano(start) + (ulong)durationNano),
        attributes = new[]
        {
            Attribute("http.request.method", "POST"),
            Attribute("http.response.status_code", statusCode == "STATUS_CODE_ERROR" ? 500 : 200),
        },
        status = new { code = statusCode, message = statusMessage },
    };

static ulong ToNano(DateTimeOffset value) =>
    checked((ulong)value.ToUnixTimeMilliseconds() * 1_000_000UL);

