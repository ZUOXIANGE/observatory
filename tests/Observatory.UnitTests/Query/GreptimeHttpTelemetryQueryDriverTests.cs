using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

public sealed class GreptimeHttpTelemetryQueryDriverTests
{
    private const string MissingTableResponse =
        """{"code":4001,"error":"Failed to plan SQL: Table not found: greptime.t_platform.opentelemetry_logs"}""";

    [Fact]
    public async Task Missing_telemetry_table_is_an_empty_result_for_built_in_templates()
    {
        var driver = CreateDriver();

        var result = await driver.ExecuteAsync(
            "t_platform",
            "logs.search",
            "SELECT * FROM opentelemetry_logs LIMIT 10",
            new Dictionary<string, object?>(),
            10,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Empty(result.Value!.Rows);
    }

    [Fact]
    public async Task Missing_table_stays_an_error_for_explicit_sql()
    {
        var driver = CreateDriver();

        var result = await driver.ExecuteAsync(
            "t_platform",
            "tenant.query.sql",
            "SELECT * FROM opentelemetry_logs LIMIT 10",
            new Dictionary<string, object?>(),
            10,
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Contains("Table not found", result.Message, StringComparison.Ordinal);
    }

    private static GreptimeHttpTelemetryQueryDriver CreateDriver() =>
        new(
            new HttpClient(new MissingTableHandler()),
            new TelemetryOptions { Endpoint = "http://greptime.test" },
            NullLogger<GreptimeHttpTelemetryQueryDriver>.Instance);

    private sealed class MissingTableHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(MissingTableResponse),
            });
    }
}
