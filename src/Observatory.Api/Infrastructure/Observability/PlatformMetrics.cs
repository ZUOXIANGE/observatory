using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Modules.Audit;

namespace Observatory.Api.Infrastructure.Observability;

[RegisterSingleton]
public sealed class PlatformMetrics
{
    public const string MeterName = "Observatory.Platform";

    private static readonly string Version =
        typeof(PlatformMetrics).Assembly.GetName().Version?.ToString() ?? "0.0.0";

    private readonly Meter _meter = new(MeterName, "0.1.0");
    private readonly Counter<long> _queryCounter;
    private readonly Histogram<double> _queryDuration;
    private readonly Counter<long> _queryCacheCounter;
    private readonly Counter<long> _queryRejectedCounter;
    private readonly Counter<long> _tenantProvisionCounter;
    private readonly Counter<long> _configPublishCounter;
    private readonly Counter<long> _quotaEvaluationCounter;
    private readonly Counter<long> _auditFlushFailureCounter;
    private readonly Histogram<double> _auditFlushDuration;
    private readonly Histogram<long> _auditFlushBatchSize;
    private readonly Counter<long> _alertEvaluationCounter;
    private readonly Histogram<double> _alertEvaluationDuration;
    private readonly Counter<long> _notificationDeliveryCounter;
    private readonly ConcurrentDictionary<string, int> _dependencies = new();
    private readonly Func<long>? _auditBacklog;
    private readonly string _version;
    private readonly string _commitSha;

    public PlatformMetrics(
        ObservabilityOptions? options = null,
        AuditBuffer? auditBuffer = null)
    {
        _version = string.IsNullOrWhiteSpace(options?.ServiceVersion)
            ? Version
            : options.ServiceVersion;
        _commitSha = options?.CommitSha ?? string.Empty;
        _auditBacklog = auditBuffer is null
            ? null
            : () => auditBuffer.PendingCount;

        _queryCounter = _meter.CreateCounter<long>(
            "observatory.query",
            unit: "{query}",
            description: "Completed platform queries.");
        _queryDuration = _meter.CreateHistogram<double>(
            "observatory.query.duration",
            unit: "s",
            description: "Platform query duration.");
        _queryCacheCounter = _meter.CreateCounter<long>(
            "observatory.query.cache",
            unit: "{lookup}",
            description: "Tenant table catalog cache lookups.");
        _queryRejectedCounter = _meter.CreateCounter<long>(
            "observatory.query.rejected",
            unit: "{query}",
            description: "Platform queries rejected before execution.");
        _tenantProvisionCounter = _meter.CreateCounter<long>(
            "observatory.tenant.provision",
            unit: "{provision}",
            description: "Tenant provisioning outcomes.");
        _configPublishCounter = _meter.CreateCounter<long>(
            "observatory.config.publish",
            unit: "{publish}",
            description: "Collector configuration publication outcomes.");
        _quotaEvaluationCounter = _meter.CreateCounter<long>(
            "observatory.tenant.quota.evaluation",
            unit: "{evaluation}",
            description: "Tenant quota evaluation outcomes.");
        _auditFlushFailureCounter = _meter.CreateCounter<long>(
            "observatory.audit.flush.failures",
            unit: "{failure}",
            description: "Durable audit flush failures.");
        _auditFlushDuration = _meter.CreateHistogram<double>(
            "observatory.audit.flush.duration",
            unit: "s",
            description: "Durable audit flush duration.");
        _auditFlushBatchSize = _meter.CreateHistogram<long>(
            "observatory.audit.flush.batch.size",
            unit: "{entry}",
            description: "Durable audit flush batch size.");
        _alertEvaluationCounter = _meter.CreateCounter<long>(
            "observatory.alert.evaluation",
            unit: "{evaluation}",
            description: "Alert rule evaluation outcomes.");
        _alertEvaluationDuration = _meter.CreateHistogram<double>(
            "observatory.alert.evaluation.duration",
            unit: "s",
            description: "Alert rule evaluation duration.");
        _notificationDeliveryCounter = _meter.CreateCounter<long>(
            "observatory.notification.delivery",
            unit: "{delivery}",
            description: "Alert notification delivery outcomes.");

        _meter.CreateObservableGauge(
            "observatory.build.info",
            () => new Measurement<long>(
                1,
                new KeyValuePair<string, object?>("version", _version),
                new KeyValuePair<string, object?>("commit_sha", _commitSha)),
            description: "Observatory control-plane build information.");
        _meter.CreateObservableGauge(
            "observatory.dependency.up",
            ObserveDependencies,
            description: "Platform dependency readiness (1 = up).");
        if (_auditBacklog is not null)
        {
            _meter.CreateObservableGauge(
                "observatory.audit.spool.messages",
                () => new Measurement<long>(_auditBacklog()),
                unit: "{message}",
                description: "Audit spool messages waiting to be flushed.");
        }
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
    }

    public void QueryCacheAccessed(string result, string cache)
    {
        _queryCacheCounter.Add(
            1,
            new KeyValuePair<string, object?>("result", result),
            new KeyValuePair<string, object?>("cache", cache));
    }

    public void QueryRejected(string reason)
    {
        _queryRejectedCounter.Add(
            1,
            new KeyValuePair<string, object?>("reason", reason));
    }

    public void TenantProvisioned(string outcome)
    {
        _tenantProvisionCounter.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome));
    }

    public void ConfigPublished(string outcome)
    {
        _configPublishCounter.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome));
    }

    public void TenantQuotaEvaluated(string outcome)
    {
        _quotaEvaluationCounter.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome));
    }

    public void AuditFlushFailed()
    {
        _auditFlushFailureCounter.Add(1);
    }

    public void AuditFlushCompleted(int batchSize, double durationMs)
    {
        _auditFlushDuration.Record(Math.Max(0, durationMs) / 1000d);
        _auditFlushBatchSize.Record(Math.Max(0, batchSize));
    }

    public void AlertEvaluated(string outcome, double durationMs)
    {
        var tags = new TagList { { "outcome", outcome } };
        _alertEvaluationCounter.Add(1, tags);
        _alertEvaluationDuration.Record(Math.Max(0, durationMs) / 1000d, tags);
    }

    public void NotificationDelivered(string channel, string outcome)
    {
        _notificationDeliveryCounter.Add(
            1,
            new KeyValuePair<string, object?>("channel", channel),
            new KeyValuePair<string, object?>("outcome", outcome));
    }

    public void SetDependencyHealth(string dependency, bool up)
    {
        _dependencies[dependency] = up ? 1 : 0;
    }

    private IEnumerable<Measurement<int>> ObserveDependencies()
    {
        foreach (var item in _dependencies)
        {
            yield return new Measurement<int>(
                item.Value,
                new KeyValuePair<string, object?>("dependency", item.Key));
        }
    }
}
