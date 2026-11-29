using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Observatory.Api.Modules.Query;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.UnitTests.Tenancy;

public sealed class GreptimeTenantUsageProbeTests
{
    [Fact]
    public async Task Reads_storage_traffic_and_metric_series_usage()
    {
        var probe = new GreptimeTenantUsageProbe(
            new HttpClient(new UsageHandler()),
            new TelemetryOptions
            {
                AdminEndpoint = "http://greptime:4000",
                UsageProbeTimeoutSeconds = 10,
                UsageProbeMetricTableLimit = 10,
            },
            NullLogger<GreptimeTenantUsageProbe>.Instance);

        var result = await probe.ProbeAsync(
            "t_tenant_a",
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(700, result.Value!.StorageBytes);
        Assert.Equal(25, result.Value.DailyIngestRows);
        Assert.Equal(1, result.Value.IngestRowsPerSecond);
        Assert.Equal(3, result.Value.MetricSeries);
        Assert.True(result.Value.MetricSeriesComplete);
    }

    [Fact]
    public async Task Treats_a_tenant_without_signal_tables_as_zero_usage()
    {
        var requests = 0;
        var probe = new GreptimeTenantUsageProbe(
            new HttpClient(new EmptyHandler(() => requests++)),
            new TelemetryOptions
            {
                AdminEndpoint = "http://greptime:4000",
                UsageProbeTimeoutSeconds = 10,
            },
            NullLogger<GreptimeTenantUsageProbe>.Instance);

        var result = await probe.ProbeAsync(
            "t_empty",
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(0, result.Value!.DailyIngestRows);
        Assert.Equal(0, result.Value.MetricSeries);
        Assert.Equal(1, requests);
    }

    private sealed class UsageHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : Uri.UnescapeDataString(
                    (await request.Content.ReadAsStringAsync(cancellationToken))
                    .Replace('+', ' '));
            if (body.Contains("SHOW TABLE STATUS", StringComparison.Ordinal))
            {
                return Json(new
                {
                    output = new[]
                    {
                        Records(
                            ["Name", "Engine", "Rows", "Data_length", "Index_length"],
                            new object?[][]
                            {
                                ["opentelemetry_logs", "mito", 100L, 100L, 20L],
                                ["opentelemetry_traces", "mito", 50L, 200L, 30L],
                                ["up", "metric", 10L, 300L, 50L],
                            }),
                    },
                });
            }

            if (body.Contains("24 hours", StringComparison.Ordinal))
            {
                return Json(new
                {
                    output = new[]
                    {
                        Records(["count"], [[20L]]),
                        Records(["count"], [[5L]]),
                        Records(["count"], [[120L]]),
                        Records(["count"], [[180L]]),
                    },
                });
            }

            if (body.Contains("information_schema.columns", StringComparison.Ordinal))
            {
                return Json(new
                {
                    output = new[]
                    {
                        Records(
                            ["table_name", "column_name"],
                            new object?[][]
                            {
                                ["up", "instance"],
                                ["up", "service_name"],
                            }),
                    },
                });
            }

            return Json(new
            {
                output = new[]
                {
                    Records(["series"], [[3L]]),
                },
            });
        }

        private static object Records(
            IReadOnlyList<string> columns,
            IReadOnlyList<object?[]> rows) =>
            new
            {
                records = new
                {
                    schema = new
                    {
                        column_schemas = columns.Select(name => new { name }).ToArray(),
                    },
                    rows,
                },
            };

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(value),
                    Encoding.UTF8,
                    "application/json"),
            };
    }

    private sealed class EmptyHandler(Action onRequest) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            onRequest();
            return Task.FromResult(Json(new
            {
                output = new[]
                {
                    Records(
                        ["Name", "Engine", "Rows", "Data_length", "Index_length"],
                        Array.Empty<object?[]>()),
                },
            }));
        }

        private static object Records(
            IReadOnlyList<string> columns,
            IReadOnlyList<object?[]> rows) =>
            new
            {
                records = new
                {
                    schema = new
                    {
                        column_schemas = columns.Select(name => new { name }).ToArray(),
                    },
                    rows,
                },
            };

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(value),
                    Encoding.UTF8,
                    "application/json"),
            };
    }
}
