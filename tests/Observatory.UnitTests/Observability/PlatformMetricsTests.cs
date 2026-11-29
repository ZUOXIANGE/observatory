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
}
