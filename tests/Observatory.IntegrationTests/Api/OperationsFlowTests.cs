using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Infrastructure.Observability;

namespace Observatory.IntegrationTests.Api;

public sealed class OperationsFlowTests
{
    [Fact]
    public async Task Readiness_and_prometheus_metrics_are_available_without_idp()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();

        var platformMetrics = factory.Services.GetRequiredService<PlatformMetrics>();
        platformMetrics.QueryCompleted("tenant.sql", "succeeded", 25);
        platformMetrics.AuditFlushFailed();
        platformMetrics.TenantQuotaEvaluated("ok");

        var ready = await client.GetAsync(
            "/health/ready",
            TestContext.Current.CancellationToken);
        var metrics = await client.GetAsync(
            "/metrics",
            TestContext.Current.CancellationToken);
        var metricsText = await metrics.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        Assert.Contains("observatory_build_info", metricsText, StringComparison.Ordinal);
        Assert.Contains("observatory_query_total", metricsText, StringComparison.Ordinal);
        Assert.Contains(
            "observatory_audit_flush_failures_total",
            metricsText,
            StringComparison.Ordinal);
        Assert.Contains(
            "observatory_tenant_quota_evaluation_total",
            metricsText,
            StringComparison.Ordinal);
    }
}
