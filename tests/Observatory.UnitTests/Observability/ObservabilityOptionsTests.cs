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

    [Theory]
    [InlineData("Grpc")]
    [InlineData("HttpProtobuf")]
    [InlineData("http/protobuf")]
    public void Accepts_supported_otlp_protocols(string protocol)
    {
        var options = new ObservabilityOptions { OtlpProtocol = protocol };

        options.Validate();
    }

    [Fact]
    public void Rejects_unknown_protocol_and_compression()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new ObservabilityOptions { OtlpProtocol = "grpc-web" }.Validate());
        Assert.Throws<InvalidOperationException>(() =>
            new ObservabilityOptions { OtlpCompression = "br" }.Validate());
    }

    [Fact]
    public void Rejects_a_batch_size_larger_than_the_queue()
    {
        var options = new ObservabilityOptions
        {
            BatchMaxQueueSize = 128,
            BatchMaxExportBatchSize = 256,
        };

        Assert.Throws<InvalidOperationException>(options.Validate);
    }
}
