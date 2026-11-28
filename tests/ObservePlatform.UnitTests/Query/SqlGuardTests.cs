using ObservePlatform.Api.Modules.Query;

namespace ObservePlatform.UnitTests.Query;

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
    public void Rejects_unsafe_sql(string sql)
    {
        var result = _guard.Validate(sql, AllowedTables);

        Assert.False(result.IsAllowed);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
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
}
