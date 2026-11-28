using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Modules.Query;

namespace ObservePlatform.UnitTests.Query;

public sealed class TelemetryTemplateCatalogTests
{
    private readonly TelemetryTemplateCatalog _catalog = new();

    [Fact]
    public void Log_search_requires_a_time_range()
    {
        var result = _catalog.Render(
            "logs.search",
            new QueryVariables(Service: "checkout"),
            new QueryTimeRange(null, null),
            100);

        Assert.False(result.IsSuccess);
        Assert.Equal(BusinessCodes.QueryShapeRequired, result.Code);
    }

    [Fact]
    public void Log_search_requires_at_least_one_tag_filter()
    {
        var result = _catalog.Render(
            "logs.search",
            new QueryVariables(),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            100);

        Assert.False(result.IsSuccess);
        Assert.Equal(BusinessCodes.QueryShapeRequired, result.Code);
    }

    [Fact]
    public void Log_search_renders_named_parameters_and_caps_limit()
    {
        var result = _catalog.Render(
            "logs.search",
            new QueryVariables(Service: "checkout", Severity: "error"),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            5000);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Contains("@Service", result.Value!.Sql);
        Assert.Contains("lower(severity_text) = lower(@Severity)", result.Value.Sql, StringComparison.Ordinal);
        Assert.Equal(501, result.Value.Parameters["Limit"]);
    }

    [Fact]
    public void Trace_lookup_requires_trace_id()
    {
        var result = _catalog.Render(
            "traces.by_trace",
            new QueryVariables(),
            new QueryTimeRange(null, null),
            2000);

        Assert.False(result.IsSuccess);
        Assert.Equal(BusinessCodes.QueryShapeRequired, result.Code);
    }
}
