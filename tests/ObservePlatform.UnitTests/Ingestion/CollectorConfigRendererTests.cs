using ObservePlatform.Api.Modules.Ingestion;

namespace ObservePlatform.UnitTests.Ingestion;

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

        Assert.Equal(2, CountOccurrences(yaml, "  otlphttp/metrics/"));
        Assert.Equal(2, CountOccurrences(yaml, "  otlphttp/logs/"));
        Assert.Equal(2, CountOccurrences(yaml, "  otlphttp/traces/"));
        Assert.Contains("routing/metrics", yaml, StringComparison.Ordinal);
        Assert.Contains("routing/logs", yaml, StringComparison.Ordinal);
        Assert.Contains("routing/traces", yaml, StringComparison.Ordinal);
        Assert.Contains("x-greptime-db-name: t_tenant_a", yaml, StringComparison.Ordinal);
        Assert.Contains("x-greptime-trace-table-name: opentelemetry_traces", yaml, StringComparison.Ordinal);
        Assert.Contains("x-greptime-pipeline-name: greptime_trace_v2", yaml, StringComparison.Ordinal);
        Assert.Contains("default_pipelines: [metrics/quarantine]", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("${env:TENANT_DB}", yaml, StringComparison.Ordinal);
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
