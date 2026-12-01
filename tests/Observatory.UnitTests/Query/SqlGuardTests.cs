using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

public sealed class SqlGuardTests
{
    private static readonly HashSet<string> AllowedTables =
        new(StringComparer.OrdinalIgnoreCase) { "logs", "traces" };

    private readonly SqlGuard _guard = new();

    [Theory]
    [InlineData("DELETE FROM logs")]
    [InlineData("UPDATE logs SET severity = 'info'")]
    [InlineData("DROP TABLE logs")]
    [InlineData("SELECT * FROM information_schema.tables")]
    [InlineData("SELECT * FROM other_db.logs")]
    [InlineData("SELECT * FROM unknown_table")]
    [InlineData("SELECT * FROM logs; DROP TABLE logs")]
    [InlineData("SELECT * FROM logs WHERE message LIKE '%secret%'")]
    [InlineData("SHOW DATABASES")]
    public void Rejects_unsafe_sql(string sql)
    {
        var result = _guard.Validate(sql, AllowedTables);

        Assert.False(result.IsAllowed);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Theory]
    [InlineData("SELECT * FROM logs")]
    [InlineData("SELECT * FROM logs WHERE service_name = 'checkout'")]
    [InlineData("SELECT * FROM logs WHERE ts >= now() - INTERVAL '1 hour' OR true")]
    [InlineData("SELECT * FROM logs WHERE ts = ts")]
    [InlineData("SELECT * FROM logs WHERE ts >= 0")]
    [InlineData("SELECT * FROM logs WHERE ts < now()")]
    [InlineData("SELECT * FROM logs WHERE ts != now()")]
    [InlineData("SELECT * FROM logs WHERE ts >= now() - INTERVAL '8 day'")]
    [InlineData("SELECT * FROM logs WHERE ts >= TIMESTAMP '2020-01-01 00:00:00'")]
    public void Requires_time_constraint_for_tenant_queries(string sql)
    {
        var result = _guard.Validate(
            sql,
            AllowedTables,
            requireTimeConstraint: true);

        Assert.False(result.IsAllowed);
        Assert.Contains("时间", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SELECT * FROM logs WHERE ts >= now() - INTERVAL '1 hour'")]
    [InlineData("SELECT * FROM logs WHERE timestamp >= $1 AND timestamp < $2")]
    [InlineData("SELECT * FROM traces WHERE greptime_timestamp > now() - INTERVAL '15 minute'")]
    public void Allows_tenant_queries_with_a_safe_time_constraint(string sql)
    {
        var result = _guard.Validate(
            sql,
            AllowedTables,
            requireTimeConstraint: true);

        Assert.True(result.IsAllowed, result.Reason);
    }

    [Theory]
    [InlineData("SELECT service_name, severity FROM logs WHERE ts >= $1 ORDER BY ts DESC LIMIT 100")]
    [InlineData("SELECT * FROM traces WHERE trace_id = $1")]
    [InlineData("SHOW TABLES")]
    public void Allows_read_only_queries_on_registered_tables(string sql)
    {
        var result = _guard.Validate(sql, AllowedTables);

        Assert.True(result.IsAllowed, result.Reason);
        Assert.Equal(sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase), result.IsSelect);
    }

    [Fact]
    public void Allows_metric_tables_only_when_present_in_the_catalog()
    {
        var result = _guard.Validate(
            "SELECT greptime_value FROM traces_span_metrics_calls_total LIMIT 10",
            new HashSet<string>
            {
                "opentelemetry_logs",
                "opentelemetry_traces",
                "traces_span_metrics_calls_total",
            });

        Assert.True(result.IsAllowed, result.Reason);
    }

    [Fact]
    public void Rejects_internal_greptime_tables_even_when_present_in_the_catalog()
    {
        var result = _guard.Validate(
            "SELECT * FROM greptime_physical_table",
            new HashSet<string>
            {
                "opentelemetry_logs",
                "opentelemetry_traces",
                "greptime_physical_table",
            });

        Assert.False(result.IsAllowed);
        Assert.Contains("greptime_physical_table", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "SELECT * INTO copied_logs FROM logs WHERE ts >= now() - INTERVAL '1 hour'")]
    [InlineData(
        "SELECT * FROM logs WHERE ts >= now() - INTERVAL '1 hour' FOR UPDATE")]
    public void Rejects_select_into_and_locking_queries(string sql)
    {
        var result = _guard.Validate(
            sql,
            AllowedTables,
            requireTimeConstraint: true);

        Assert.False(result.IsAllowed);
    }
}
