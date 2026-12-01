using Observatory.Api.Infrastructure.Observability;

namespace Observatory.UnitTests.Observability;

public sealed class ObservabilityOptionsTests
{
    [Fact]
    public void Accepts_the_platform_self_monitoring_defaults()
    {
        var options = new ObservabilityOptions();

        options.Validate();

        Assert.Equal(
            new Uri("http://localhost:4317"),
            options.GetEndpointUri());
        Assert.Equal(
            Guid.Parse("10000000-0000-0000-0000-000000000002"),
            Guid.Parse(options.TenantId));
    }

    [Theory]
    [InlineData(0, "http://collector:4317")]
    [InlineData(300_001, "http://collector:4317")]
    public void Rejects_invalid_export_intervals(
        int intervalMilliseconds,
        string endpoint)
    {
        var options = new ObservabilityOptions
        {
            MetricExportIntervalMilliseconds = intervalMilliseconds,
            OtlpEndpoint = endpoint,
        };

        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    [Fact]
    public void Allows_disabling_export_without_an_endpoint()
    {
        var options = new ObservabilityOptions
        {
            Enabled = false,
            OtlpEndpoint = "not-a-uri",
        };

        options.Validate();
    }
}
