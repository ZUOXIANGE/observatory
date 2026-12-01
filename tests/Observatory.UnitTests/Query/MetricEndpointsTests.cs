using System.Reflection;
using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

public sealed class MetricEndpointsTests
{
    [Fact]
    public void Suggested_sql_contains_a_guard_valid_time_window()
    {
        var method = typeof(MetricEndpoints).GetMethod(
            "BuildSuggestions",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var metric = new MetricCatalogItem(
            "http_server_requests_total",
            "HTTP server requests total",
            "http",
            "counter",
            "count",
            "sum(rate(http_server_requests_total[5m]))");
        var suggestions = (IReadOnlyList<string>)method.Invoke(
            null,
            [
                metric,
                new[] { "greptime_timestamp", "service" },
                new[] { "service" },
            ])!;

        var sqlSuggestions = suggestions.Skip(1).ToArray();
        Assert.NotEmpty(sqlSuggestions);
        Assert.All(
            sqlSuggestions,
            sql => Assert.Contains(
                ">= now() - INTERVAL '24 hour'",
                sql,
                StringComparison.Ordinal));
        var guard = new SqlGuard();
        foreach (var sql in sqlSuggestions)
        {
            var validation = guard.Validate(
                sql,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    metric.Table,
                },
                requireTimeConstraint: true);
            Assert.True(validation.IsAllowed, validation.Reason);
        }
    }
}
