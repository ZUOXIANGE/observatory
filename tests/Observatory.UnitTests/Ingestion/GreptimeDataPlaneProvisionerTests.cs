using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Observatory.Api.Modules.Ingestion;
using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Ingestion;

public sealed class GreptimeDataPlaneProvisionerTests
{
    [Fact]
    public async Task Provisions_database_and_signal_tables_idempotently()
    {
        var requests = new List<(string Url, string Body)>();
        var handler = new RecordingHandler(requests);
        var provisioner = new GreptimeDataPlaneProvisioner(
            new HttpClient(handler),
            new TelemetryOptions
            {
                AdminEndpoint = "http://greptime:4000",
            },
            NullLogger<GreptimeDataPlaneProvisioner>.Instance);

        var result = await provisioner.ProvisionAsync(
            "t_provision_test",
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Contains(
            requests,
            request => request.Body.Contains(
                "CREATE DATABASE IF NOT EXISTS t_provision_test",
                StringComparison.Ordinal));
        Assert.Contains(
            requests,
            request => request.Body.Contains(
                "CREATE TABLE IF NOT EXISTS \"opentelemetry_logs\"",
                StringComparison.Ordinal));
        Assert.Contains(
            requests,
            request => request.Body.Contains(
                "CREATE TABLE IF NOT EXISTS \"opentelemetry_traces\"",
                StringComparison.Ordinal));
        Assert.Contains(
            requests,
            request => request.Body.Contains(
                "\"severity_text\" STRING NULL INVERTED INDEX",
                StringComparison.Ordinal));
        Assert.All(
            requests.Where(request => request.Body.Contains("CREATE TABLE", StringComparison.Ordinal)),
            request => Assert.Contains("db=t_provision_test", request.Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rejects_an_unsafe_database_name()
    {
        var provisioner = new GreptimeDataPlaneProvisioner(
            new HttpClient(new RecordingHandler([])),
            new TelemetryOptions(),
            NullLogger<GreptimeDataPlaneProvisioner>.Instance);

        var result = await provisioner.ProvisionAsync(
            "t_bad;drop",
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
    }

    private sealed class RecordingHandler(List<(string Url, string Body)> requests)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            requests.Add((
                request.RequestUri!.ToString(),
                Uri.UnescapeDataString(body.Replace('+', ' '))));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"output":[{"affectedrows":0}]}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        }
    }
}
