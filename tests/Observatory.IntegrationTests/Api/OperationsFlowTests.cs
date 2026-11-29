using System.Net;

namespace Observatory.IntegrationTests.Api;

public sealed class OperationsFlowTests
{
    [Fact]
    public async Task Readiness_and_prometheus_metrics_are_available_without_idp()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();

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
    }
}
