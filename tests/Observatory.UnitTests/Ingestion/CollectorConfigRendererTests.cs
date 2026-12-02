using Observatory.Api.Modules.Ingestion;

namespace Observatory.UnitTests.Ingestion;

public sealed class CollectorConfigRendererTests
{
    private readonly CollectorConfigRenderer _renderer = new();

    [Fact]
    public void Renders_three_exporters_per_tenant_and_a_quarantine_path()
    {
        var yaml = _renderer.Render(
        [
            new CollectorTenant("11111111-1111-1111-1111-111111111111", "t_tenant_a", 15),
            new CollectorTenant("22222222-2222-2222-2222-222222222222", "t_tenant_b", 30),
        ]);

        Assert.Equal(2, CountOccurrences(yaml, "  otlp_http/metrics/"));
        Assert.Equal(2, CountOccurrences(yaml, "  otlp_http/logs/"));
        Assert.Equal(2, CountOccurrences(yaml, "  otlp_http/traces/"));
        Assert.Contains("routing/metrics", yaml, StringComparison.Ordinal);
        Assert.Contains("routing/logs", yaml, StringComparison.Ordinal);
        Assert.Contains("routing/traces", yaml, StringComparison.Ordinal);
        Assert.Contains("x-greptime-db-name: t_tenant_a", yaml, StringComparison.Ordinal);
        Assert.Contains("x-greptime-trace-table-name: opentelemetry_traces", yaml, StringComparison.Ordinal);
        Assert.Contains("x-greptime-pipeline-name: greptime_trace_v2", yaml, StringComparison.Ordinal);
        Assert.Contains("default_pipelines: [metrics/quarantine]", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("${env:TENANT_DB}", yaml, StringComparison.Ordinal);
        Assert.Contains("file_storage:", yaml, StringComparison.Ordinal);
        Assert.Contains("sending_queue:", yaml, StringComparison.Ordinal);
        Assert.Contains("retry_on_failure:", yaml, StringComparison.Ordinal);
        Assert.Contains("allowed_origins: [\"*\"]", yaml, StringComparison.Ordinal);
        Assert.Contains("tail_sampling/t_tenant_a:", yaml, StringComparison.Ordinal);
        Assert.Contains("tail_sampling/t_tenant_b:", yaml, StringComparison.Ordinal);
        Assert.Contains("sampling_percentage: 15", yaml, StringComparison.Ordinal);
        Assert.Contains("sampling_percentage: 30", yaml, StringComparison.Ordinal);
        Assert.Contains("processors: [tail_sampling/t_tenant_a, batch]", yaml, StringComparison.Ordinal);
        Assert.Contains("  batch:", yaml, StringComparison.Ordinal);
        Assert.Contains("send_batch_size: 8192", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_an_unsafe_storage_database_name()
    {
        Assert.Throws<ArgumentException>(() =>
            _renderer.Render(
            [
                new CollectorTenant(
                    "11111111-1111-1111-1111-111111111111",
                    "t_bad;drop",
                    15),
            ]));
    }

    [Fact]
    public void Renders_internal_collector_self_monitoring_into_the_platform_tenant()
    {
        var yaml = _renderer.Render(
        [
            new CollectorTenant(
                "10000000-0000-0000-0000-000000000002",
                "t_platform",
                100),
        ]);

        Assert.Contains("  prometheus/self:", yaml, StringComparison.Ordinal);
        Assert.Contains("targets: [\"127.0.0.1:8888\"]", yaml, StringComparison.Ordinal);
        Assert.Contains("  resource/self:", yaml, StringComparison.Ordinal);
        Assert.Contains(
            "value: \"10000000-0000-0000-0000-000000000002\"",
            yaml,
            StringComparison.Ordinal);
        Assert.Contains("    metrics/self:", yaml, StringComparison.Ordinal);
        Assert.Contains(
            "processors: [memory_limiter, resource/self, batch]",
            yaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "exporters: [otlp_http/metrics/t_platform]",
            yaml,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Routes_an_exceeded_tenant_to_the_quarantine_pipeline()
    {
        var yaml = _renderer.Render(
        [
            new CollectorTenant(
                "11111111-1111-1111-1111-111111111111",
                "t_tenant_a",
                15,
                QuotaExceeded: true),
        ]);

        Assert.Contains(
            "pipelines: [metrics/quarantine]",
            yaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "pipelines: [logs/quarantine]",
            yaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "pipelines: [traces/quarantine]",
            yaml,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "    metrics/t_tenant_a:",
            yaml,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "    logs/t_tenant_a:",
            yaml,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "    traces/t_tenant_a:",
            yaml,
            StringComparison.Ordinal);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var offset = 0;
        while ((offset = text.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += value.Length;
        }

        return count;
    }
}
