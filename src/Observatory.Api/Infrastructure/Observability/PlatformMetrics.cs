using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Infrastructure.Observability;

[RegisterSingleton]
public sealed class PlatformMetrics
{
    public const string MeterName = "Observatory.Platform";

    private readonly object _lock = new();
    private readonly Meter _meter = new(MeterName, "0.1.0");
    private readonly Counter<long> _queryCounter;
    private readonly Histogram<double> _queryDuration;
    private readonly Counter<long> _tenantProvisionCounter;
    private readonly Counter<long> _configPublishCounter;
    private readonly Counter<long> _quotaEvaluationCounter;
    private readonly Counter<long> _auditFlushFailureCounter;
    private readonly Counter<long> _httpRequestCounter;
    private readonly Counter<long> _httpErrorCounter;
    private readonly Dictionary<(string Kind, string Outcome), long> _queries = [];
    private readonly Dictionary<(string Kind, string Outcome), double> _querySeconds = [];
    private readonly Dictionary<string, long> _tenantProvision = [];
    private readonly Dictionary<string, long> _configPublish = [];
    private readonly Dictionary<string, long> _quotaEvaluation = [];
    private long _auditFlushFailures;
    private long _httpRequests;
    private long _httpErrors;

    public PlatformMetrics()
    {
        _queryCounter = _meter.CreateCounter<long>(
            "observatory_query_total",
            description: "Completed platform queries.");
        _queryDuration = _meter.CreateHistogram<double>(
            "observatory_query_duration_seconds",
            unit: "s",
            description: "Platform query duration.");
        _tenantProvisionCounter = _meter.CreateCounter<long>(
            "observatory_tenant_provision_total",
            description: "Tenant provisioning outcomes.");
        _configPublishCounter = _meter.CreateCounter<long>(
            "observatory_config_publish_total",
            description: "Collector configuration publication outcomes.");
        _quotaEvaluationCounter = _meter.CreateCounter<long>(
            "observatory_tenant_quota_evaluation_total",
            description: "Tenant quota evaluation outcomes.");
        _auditFlushFailureCounter = _meter.CreateCounter<long>(
            "observatory_audit_flush_failures_total",
            description: "Durable audit flush failures.");
        _httpRequestCounter = _meter.CreateCounter<long>(
            "observatory_http_requests_total",
            description: "Control-plane HTTP requests.");
        _httpErrorCounter = _meter.CreateCounter<long>(
            "observatory_http_errors_total",
            description: "Control-plane HTTP responses with status 5xx.");
        _meter.CreateObservableGauge(
            "observatory_build_info",
            () => new Measurement<long>(
                1,
                new KeyValuePair<string, object?>("version", "0.1.0")),
            description: "Observatory control-plane build information.");
    }

    public void QueryCompleted(string kind, string outcome, double durationMs)
    {
        var seconds = Math.Max(0, durationMs) / 1000d;
        var tags = new TagList
        {
            { "kind", kind },
            { "outcome", outcome },
        };
        _queryCounter.Add(1, tags);
        _queryDuration.Record(seconds, tags);

        lock (_lock)
        {
            Increment(_queries, (kind, outcome));
            _querySeconds[(kind, outcome)] =
                _querySeconds.GetValueOrDefault((kind, outcome)) +
                seconds;
        }
    }

    public void TenantProvisioned(string outcome)
    {
        _tenantProvisionCounter.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome));
        lock (_lock)
        {
            Increment(_tenantProvision, outcome);
        }
    }

    public void ConfigPublished(string outcome)
    {
        _configPublishCounter.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome));
        lock (_lock)
        {
            Increment(_configPublish, outcome);
        }
    }

    public void TenantQuotaEvaluated(string outcome)
    {
        _quotaEvaluationCounter.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome));
        lock (_lock)
        {
            Increment(_quotaEvaluation, outcome);
        }
    }

    public void AuditFlushFailed()
    {
        _auditFlushFailureCounter.Add(1);
        Interlocked.Increment(ref _auditFlushFailures);
    }

    public void HttpRequestCompleted(int statusCode)
    {
        var tags = new TagList
        {
            { "http.response.status_code", statusCode },
        };
        _httpRequestCounter.Add(1, tags);
        Interlocked.Increment(ref _httpRequests);
        if (statusCode >= 500)
        {
            _httpErrorCounter.Add(1, tags);
            Interlocked.Increment(ref _httpErrors);
        }
    }

    public string RenderPrometheus()
    {
        var text = new StringBuilder();
        text.AppendLine("# HELP observatory_build_info Observatory build information.");
        text.AppendLine("# TYPE observatory_build_info gauge");
        text.AppendLine("observatory_build_info{version=\"0.1.0\"} 1");

        lock (_lock)
        {
            text.AppendLine("# TYPE observatory_query_total counter");
            foreach (var item in _queries
                         .OrderBy(item => item.Key.Kind, StringComparer.Ordinal)
                         .ThenBy(item => item.Key.Outcome, StringComparer.Ordinal))
            {
                text.Append("observatory_query_total{kind=\"")
                    .Append(Escape(item.Key.Kind))
                    .Append("\",outcome=\"")
                    .Append(Escape(item.Key.Outcome))
                    .Append("\"} ")
                    .AppendLine(item.Value.ToString(CultureInfo.InvariantCulture));
            }

            text.AppendLine("# TYPE observatory_query_duration_seconds summary");
            foreach (var item in _querySeconds
                         .OrderBy(item => item.Key.Kind, StringComparer.Ordinal)
                         .ThenBy(item => item.Key.Outcome, StringComparer.Ordinal))
            {
                var labels =
                    $"kind=\"{Escape(item.Key.Kind)}\",outcome=\"{Escape(item.Key.Outcome)}\"";
                text.Append("observatory_query_duration_seconds_sum{")
                    .Append(labels)
                    .Append("} ")
                    .AppendLine(item.Value.ToString(CultureInfo.InvariantCulture));
                text.Append("observatory_query_duration_seconds_count{")
                    .Append(labels)
                    .Append("} ")
                    .AppendLine(
                        _queries.GetValueOrDefault(item.Key)
                            .ToString(CultureInfo.InvariantCulture));
            }

            AppendCounter(
                text,
                "observatory_tenant_provision_total",
                _tenantProvision);
            AppendCounter(
                text,
                "observatory_config_publish_total",
                _configPublish);
            AppendCounter(
                text,
                "observatory_tenant_quota_evaluation_total",
                _quotaEvaluation);
        }

        text.AppendLine("# TYPE observatory_audit_flush_failures_total counter");
        text.Append("observatory_audit_flush_failures_total ")
            .AppendLine(Interlocked.Read(ref _auditFlushFailures)
                .ToString(CultureInfo.InvariantCulture));
        text.AppendLine("# TYPE observatory_http_requests_total counter");
        text.Append("observatory_http_requests_total ")
            .AppendLine(Interlocked.Read(ref _httpRequests)
                .ToString(CultureInfo.InvariantCulture));
        text.AppendLine("# TYPE observatory_http_errors_total counter");
        text.Append("observatory_http_errors_total ")
            .AppendLine(Interlocked.Read(ref _httpErrors)
                .ToString(CultureInfo.InvariantCulture));
        return text.ToString();
    }

    private static void AppendCounter(
        StringBuilder text,
        string name,
        IReadOnlyDictionary<string, long> values)
    {
        text.Append("# TYPE ").Append(name).AppendLine(" counter");
        foreach (var item in values.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            text.Append(name)
                .Append("{outcome=\"")
                .Append(Escape(item.Key))
                .Append("\"} ")
                .AppendLine(item.Value.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void Increment(
        IDictionary<(string Kind, string Outcome), long> dictionary,
        (string Kind, string Outcome) key)
    {
        dictionary.TryGetValue(key, out var value);
        dictionary[key] = value + 1;
    }

    private static void Increment(IDictionary<string, long> dictionary, string key)
    {
        dictionary.TryGetValue(key, out var value);
        dictionary[key] = value + 1;
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
}
