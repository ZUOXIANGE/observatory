using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Modules.Ingestion;
using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

public sealed class TenantTableCatalogCacheTests
{
    [Fact]
    public async Task Caches_the_table_allowlist_per_database()
    {
        var driver = new FakeCatalogDriver(
            new StreamCatalogEntry(
                "opentelemetry_logs",
                "logs",
                30,
                1,
                1,
                []),
            new StreamCatalogEntry(
                "traces_span_metrics_calls_total",
                "metrics",
                30,
                1,
                1,
                []));
        var cache = new TenantTableCatalogCache(
            driver,
            new TelemetryOptions { TableCatalogCacheSeconds = 30 },
            new PlatformMetrics(),
            TimeProvider.System);

        var first = await cache.GetTablesAsync(
            "t_demo",
            TestContext.Current.CancellationToken);
        var second = await cache.GetTablesAsync(
            "t_demo",
            TestContext.Current.CancellationToken);

        Assert.True(first.IsSuccess, first.Message);
        Assert.Equal(first.Value, second.Value);
        Assert.Equal(1, driver.ListCalls);
        Assert.Contains("opentelemetry_logs", first.Value!);
        Assert.Contains("traces_span_metrics_calls_total", first.Value!);
    }

    private sealed class FakeCatalogDriver(params StreamCatalogEntry[] entries)
        : IStreamCatalogDriver
    {
        public int ListCalls { get; private set; }

        public Task<OperationResult<IReadOnlyList<StreamCatalogEntry>>> ListAsync(
            string storageDatabase,
            CancellationToken cancellationToken)
        {
            ListCalls++;
            return Task.FromResult(
                OperationResult<IReadOnlyList<StreamCatalogEntry>>.Success(entries));
        }

        public Task<OperationResult<StreamCatalogEntry>> DescribeAsync(
            string storageDatabase,
            string streamName,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<OperationResult<bool>> SetRetentionAsync(
            string storageDatabase,
            string streamName,
            int retentionDays,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
