using System.Diagnostics.Metrics;
using Observatory.Api.Infrastructure.Observability;

namespace Observatory.UnitTests.Observability;

public sealed class PlatformMetricsTests
{
    [Fact]
    public void Emits_semantic_convention_instruments_through_the_shared_meter()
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
        metrics.QueryCacheAccessed("hit", "tenant_tables");
        metrics.QueryRejected("rate_limited");
        metrics.TenantProvisioned("ready");
        metrics.ConfigPublished("publish");
        metrics.TenantQuotaEvaluated("ok");
        metrics.AuditFlushFailed();
        metrics.AuditFlushCompleted(10, 50);
        metrics.AlertEvaluated("firing", 30);
        metrics.NotificationDelivered("slack", "sent");

        Assert.Contains(
            measurements,
            item => item.Name == "observatory.query" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.query.duration" && Equals(item.Value, 0.025));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.query.cache" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.query.rejected" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.tenant.provision" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.config.publish" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.tenant.quota.evaluation" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.audit.flush.failures" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.audit.flush.duration" && Equals(item.Value, 0.05));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.audit.flush.batch.size" && Equals(item.Value, 10L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.alert.evaluation" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.alert.evaluation.duration" && Equals(item.Value, 0.03));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.notification.delivery" && Equals(item.Value, 1L));
    }

    [Fact]
    public void Emits_dependency_and_build_info_observable_gauges()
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
        listener.SetMeasurementEventCallback<int>((instrument, value, _, _) =>
            measurements.Add((instrument.Name, value)));
        listener.Start();

        var metrics = new PlatformMetrics();
        metrics.SetDependencyHealth("postgres", true);
        listener.RecordObservableInstruments();

        Assert.Contains(
            measurements,
            item => item.Name == "observatory.build.info" && Equals(item.Value, 1L));
        Assert.Contains(
            measurements,
            item => item.Name == "observatory.dependency.up" && Equals(item.Value, 1));
    }
}
