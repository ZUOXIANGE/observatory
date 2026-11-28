using ObservePlatform.Api.Modules.Query;

namespace ObservePlatform.UnitTests.Query;

public sealed class GreptimeHttpSqlRendererTests
{
    [Fact]
    public void Escapes_string_parameters()
    {
        var sql = GreptimeHttpSqlRenderer.Render(
            "SELECT * FROM opentelemetry_logs WHERE service_name = @Service",
            new Dictionary<string, object?>
            {
                ["Service"] = "x' OR 1=1 --",
            });

        Assert.Contains("'x'' OR 1=1 --'", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("@Service", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Renders_typed_null_time_and_numeric_parameters()
    {
        var timestamp = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
        var sql = GreptimeHttpSqlRenderer.Render(
            "SELECT * FROM logs WHERE ts >= @From AND (@TraceId IS NULL OR trace_id = @TraceId) LIMIT @Limit",
            new Dictionary<string, object?>
            {
                ["From"] = timestamp,
                ["TraceId"] = null,
                ["Limit"] = 501,
            });

        Assert.Contains("TIMESTAMP '2026-11-28 12:00:00.000000'", sql, StringComparison.Ordinal);
        Assert.Contains("NULL", sql, StringComparison.Ordinal);
        Assert.Contains("LIMIT 501", sql, StringComparison.Ordinal);
    }
}
