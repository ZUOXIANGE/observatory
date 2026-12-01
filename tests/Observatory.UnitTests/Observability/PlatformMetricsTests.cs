using System.Diagnostics.Metrics;
using Observatory.Api.Infrastructure.Observability;

namespace Observatory.UnitTests.Observability;

public sealed class PlatformMetricsTests
{
    [Fact]
    public void Renders_query_and_provisioning_counters_in_prometheus_format()
    {
        var metrics = new PlatformMetrics();
        metrics.QueryCompleted("tenant.sql", "succeeded", 125);
        metrics.QueryCompleted("tenant.sql", "rate_limited", 0);
        metrics.TenantProvisioned("ready");
        metrics.ConfigPublished("publish");
        metrics.AuditFlushFailed();

        var text = metrics.RenderPrometheus();

        Assert.Contains("observatory_query_total", text, StringComparison.Ordinal);
        Assert.Contains("outcome=\"succeeded\"", text, StringComparison.Ordinal);
        Assert.Contains("observatory_query_duration_seconds_count", text, StringComparison.Ordinal);
        Assert.Contains("observatory_tenant_provision_total", text, StringComparison.Ordinal);
        Assert.Contains("observatory_config_publish_total", text, StringComparison.Ordinal);
        Assert.Contains("observatory_audit_flush_failures_total", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Emits_platform_metrics_through_the_shared_meter()
    {
        using var listener = new MeterListener();
        var measurements = new List<(string Name, object Value)>();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == PlatformMetrics.MeterName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
            measurements.Add((instrument.Name, value)));
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
            measurements.Add((instrument.Name, value)));
        listener.Start();

        var metrics = new PlatformMetrics();
        metrics.QueryCompleted("tenant.sql", "succeeded", 25);
        metrics.HttpRequestCompleted(503);

        Assert.Contains(
            measurements,
            item =>
                item.Name == "observatory_query_total" &&
                Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item =>
                item.Name == "observatory_query_duration_seconds" &&
                Equals(item.Value, 0.025));
        Assert.Contains(
            measurements,
            item =>
                item.Name == "observatory_http_requests_total" &&
                Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item =>
                item.Name == "observatory_http_errors_total" &&
                Equals(item.Value, 1L));
    }
}
