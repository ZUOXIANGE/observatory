using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Observatory.Api.Contracts;
using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

public sealed class PromqlQueryServiceTests
{
    [Fact]
    public async Task Promql_sends_database_credentials_and_nulls_non_finite_values()
    {
        var handler = new CapturingHandler();
        var options = new TelemetryOptions
        {
            Endpoint = "http://greptime.test",
            Username = "query-user",
            Password = "query-password",
            CommandTimeoutSeconds = 3,
        };
        var service = new PromqlQueryService(
            new HttpClient(handler),
            options,
            null!,
            new TenantQueryGate(options),
            null!,
            null!,
            TimeProvider.System,
            NullLogger<PromqlQueryService>.Instance);
        var method = typeof(PromqlQueryService).GetMethod(
            "QueryGreptimeAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var request = new PromqlQueryRequest(
            Guid.NewGuid(),
            "sum(test_metric)",
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow,
            15,
            100);

        var operation = await (Task<OperationResult<TelemetryQueryResult>>)method.Invoke(
            service,
            ["t_demo", request, TestContext.Current.CancellationToken])!;

        Assert.True(operation.IsSuccess, operation.Message);
        Assert.Equal(
            "Basic " + Convert.ToBase64String(
                Encoding.UTF8.GetBytes("query-user:query-password")),
            handler.Authorization);
        Assert.Null(operation.Value!.Rows[0]["value"]);
        Assert.Equal(1.5, Convert.ToDouble(
            operation.Value.Rows[1]["value"],
            CultureInfo.InvariantCulture));
        Assert.Contains("非有限", operation.Value.Notice, StringComparison.Ordinal);
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {"data":{"result":[{"metric":{"__name__":"test_metric"},"values":[[1764460800,"NaN"],[1764460860,"1.5"]]}]}}
                    """,
                    Encoding.UTF8,
                    "application/json"),
            });
        }
    }
}
