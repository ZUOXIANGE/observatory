using Observatory.Api.Contracts;
using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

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
    public void Log_search_can_scan_the_tenant_time_window_without_a_tag_filter()
    {
        var result = _catalog.Render(
            "logs.search",
            new QueryVariables(),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            100);

        var validation = new SqlGuard().Validate(
            result.Value!.Sql,
            result.Value.AllowedTables);
        Assert.True(result.IsSuccess, result.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("@Service IS NULL", result.Value.Sql, StringComparison.Ordinal);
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
    public void Log_full_text_search_is_parseable_by_the_query_guard()
    {
        var rendered = _catalog.Render(
            "logs.search",
            new QueryVariables(Search: "payment timeout"),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            100);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("body @@ @Search", rendered.Value.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("lower(body) LIKE", rendered.Value.Sql, StringComparison.Ordinal);
        Assert.Equal("payment timeout", rendered.Value.Parameters["Search"]);
    }

    [Fact]
    public void Log_histogram_is_aggregated_in_the_tenant_database()
    {
        var rendered = _catalog.Render(
            "logs.histogram",
            new QueryVariables(Service: "frontend", Severity: "info", Interval: "5"),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            200);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("date_bin(", rendered.Value.Sql, StringComparison.Ordinal);
        Assert.Contains("INTERVAL '5 minute'", rendered.Value.Sql, StringComparison.Ordinal);
        Assert.Contains("GROUP BY bucket", rendered.Value.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Log_facets_are_scoped_to_the_current_tenant_and_time_window()
    {
        var rendered = _catalog.Render(
            "logs.facets",
            new QueryVariables(),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            500);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("GROUP BY service_name", rendered.Value.Sql, StringComparison.Ordinal);
        Assert.Contains("lower(severity_text)", rendered.Value.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Log_attribute_stats_and_context_templates_are_parameterized()
    {
        var range = new QueryTimeRange(
            DateTimeOffset.UtcNow.AddHours(-1),
            DateTimeOffset.UtcNow);
        var variables = new QueryVariables(
            Service: "checkout",
            AttributeKey: "http.method",
            AttributeValue: "POST");
        var stats = _catalog.Render("logs.stats", variables, range, 100);
        var attributes = _catalog.Render("logs.attributes", variables, range, 500);
        var context = _catalog.Render(
            "logs.context",
            new QueryVariables(Service: "checkout", TraceId: "trace-1"),
            range,
            200);

        Assert.True(stats.IsSuccess, stats.Message);
        Assert.Contains("COUNT(DISTINCT service_name)", stats.Value!.Sql);
        Assert.Equal("$[\"http.method\"]", stats.Value.Parameters["LegacyAttributePath"]);
        Assert.Equal("POST", stats.Value.Parameters["LegacyAttributeValue"]);
        Assert.True(attributes.IsSuccess, attributes.Message);
        Assert.Contains("log_attributes AS attributes", attributes.Value!.Sql);
        Assert.True(context.IsSuccess, context.Message);
        Assert.Contains("ORDER BY timestamp", context.Value!.Sql);
    }

    [Fact]
    public void Log_attribute_filters_support_multiple_fields_and_operators()
    {
        var range = new QueryTimeRange(
            DateTimeOffset.UtcNow.AddHours(-1),
            DateTimeOffset.UtcNow);
        var variables = new QueryVariables(
            AttributeFilters:
            [
                new LogAttributeFilter(
                    "http.request.method",
                    "eq",
                    ["GET", "POST"]),
                new LogAttributeFilter(
                    "http.response.status_code",
                    "gte",
                    ["400"]),
                new LogAttributeFilter(
                    "url.path",
                    "contains",
                    ["checkout"]),
            ]);

        var rendered = _catalog.Render("logs.search", variables, range, 100);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.Equal(
            "$[\"http.request.method\"]",
            rendered.Value!.Parameters["AttributePath0"]);
        Assert.Contains("IN (@AttributeValue0_0, @AttributeValue0_1)", rendered.Value.Sql);
        Assert.Contains("TRY_CAST", rendered.Value.Sql);
        Assert.Contains("LIKE '%' || @AttributeValue2_0 || '%'", rendered.Value.Sql);
        Assert.Contains(
            rendered.Value.Parameters,
            item => Equals(item.Value, "$[\"url.path\"]"));
    }

    [Fact]
    public void Log_attribute_counts_and_values_are_parameterized()
    {
        var range = new QueryTimeRange(
            DateTimeOffset.UtcNow.AddHours(-1),
            DateTimeOffset.UtcNow);
        var counts = _catalog.Render(
            "logs.attribute_counts",
            new QueryVariables(AttributeKeys: ["url.path", "http.request.method"]),
            range,
            1);
        var values = _catalog.Render(
            "logs.attribute_values",
            new QueryVariables(
                AttributeKey: "url.path",
                ValueSearch: "checkout",
                AttributeFilters:
                [
                    new LogAttributeFilter("url.path", "contains", ["cart"]),
                    new LogAttributeFilter("http.request.method", "eq", ["GET"]),
                ]),
            range,
            200);

        Assert.True(counts.IsSuccess, counts.Message);
        Assert.Contains("COUNT(DISTINCT json_get_string", counts.Value!.Sql);
        Assert.Equal("$[\"url.path\"]", counts.Value.Parameters["AttributeCountPath0"]);
        Assert.True(values.IsSuccess, values.Message);
        Assert.Contains("GROUP BY value", values.Value!.Sql);
        Assert.Equal(
            "$[\"http.request.method\"]",
            values.Value.Parameters["AttributePath0"]);
        Assert.False(values.Value.Parameters.ContainsKey("AttributePath1"));
        Assert.Equal("checkout", values.Value.Parameters["ValueSearch"]);
    }

    [Fact]
    public void Batched_attribute_counts_stay_within_the_sql_guard()
    {
        var range = new QueryTimeRange(
            DateTimeOffset.UtcNow.AddHours(-1),
            DateTimeOffset.UtcNow);
        var keys = Enumerable.Range(0, 40)
            .Select(index => $"browser.metric.field_{index}%")
            .ToList();
        var rendered = _catalog.Render(
            "logs.attribute_counts",
            new QueryVariables(AttributeKeys: keys),
            range,
            1);

        Assert.True(rendered.IsSuccess, rendered.Message);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("ESCAPE '\\'", rendered.Value.Sql);
        Assert.Contains(
            "\"browser.metric.field\\\\_0\\\\%\":",
            Assert.IsType<string>(rendered.Value.Parameters["AttributeCountNeedle0"]));
    }

    [Fact]
    public void Attribute_key_discovery_is_bounded_and_guard_valid()
    {
        var rendered = _catalog.Render(
            "logs.attribute_keys",
            new QueryVariables(),
            new QueryTimeRange(
                DateTimeOffset.UtcNow.AddHours(-1),
                DateTimeOffset.UtcNow),
            1000);

        Assert.True(rendered.IsSuccess, rendered.Message);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("UNNEST(json_keys(log_attributes))", rendered.Value.Sql);
        Assert.Equal(160, rendered.Value.Parameters["Limit"]);
    }

    [Fact]
    public void Log_cursor_pagination_is_stable_and_sort_aware()
    {
        var timestamp = DateTimeOffset.UtcNow.AddMinutes(-5);
        var cursor = LogCursorCodec.EncodeFromRow(
            "service_name",
            "ASC",
            new Dictionary<string, object?>
            {
                ["ts"] = timestamp,
                ["service_name"] = "checkout",
                ["span_id"] = "span-10",
                ["trace_id"] = "trace-10",
            });
        Assert.NotNull(cursor);

        var rendered = _catalog.Render(
            "logs.search",
            new QueryVariables(
                SortBy: "service_name",
                SortDirection: "asc",
                Cursor: cursor),
            new QueryTimeRange(timestamp.AddHours(-1), DateTimeOffset.UtcNow),
            100);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.Contains(
            "COALESCE(service_name, '') > @CursorSortValue",
            rendered.Value!.Sql);
        Assert.Contains(
            "ORDER BY COALESCE(service_name, '') ASC, timestamp ASC",
            rendered.Value.Sql);
        var validation = new SqlGuard().Validate(
            rendered.Value.Sql,
            rendered.Value.AllowedTables);
        Assert.True(validation.IsAllowed, validation.Reason);
    }

    [Fact]
    public void Log_cursor_rejects_a_different_sort()
    {
        var cursor = LogCursorCodec.EncodeFromRow(
            "service_name",
            "DESC",
            new Dictionary<string, object?>
            {
                ["ts"] = DateTimeOffset.UtcNow,
                ["service_name"] = "checkout",
            });
        var rendered = _catalog.Render(
            "logs.search",
            new QueryVariables(SortBy: "timestamp", Cursor: cursor),
            new QueryTimeRange(
                DateTimeOffset.UtcNow.AddHours(-1),
                DateTimeOffset.UtcNow),
            100);

        Assert.False(rendered.IsSuccess);
        Assert.Equal(BusinessCodes.QueryShapeRequired, rendered.Code);
    }

    [Fact]
    public void Log_cursor_supports_unix_nanosecond_timestamps()
    {
        var cursor = LogCursorCodec.EncodeFromRow(
            "timestamp",
            "DESC",
            new Dictionary<string, object?>
            {
                ["ts"] = 1_796_034_620_854_500_049L,
                ["span_id"] = "span-10",
                ["trace_id"] = "trace-10",
            });

        Assert.NotNull(cursor);
        Assert.True(LogCursorCodec.TryDecode(cursor, out var decoded));
        Assert.Equal(2026, decoded.Timestamp.Year);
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

    [Fact]
    public void Trace_search_renders_span_name_and_error_filters()
    {
        var rendered = _catalog.Render(
            "traces.search",
            new QueryVariables(
                Service: "checkout",
                SpanName: "payment",
                ErrorOnly: true,
                MinDurationMs: 50),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            100);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Equal("payment", rendered.Value.Parameters["SpanName"]);
        Assert.Equal(true, rendered.Value.Parameters["ErrorOnly"]);
    }

    [Fact]
    public void Trace_search_can_order_by_duration_for_slow_trace_panels()
    {
        var rendered = _catalog.Render(
            "traces.search",
            new QueryVariables(Service: "checkout", OrderByDuration: true),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            100);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.Contains("ORDER BY root.duration_nano DESC", rendered.Value!.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Trace_search_supports_trace_id_and_attribute_filters()
    {
        var rendered = _catalog.Render(
            "traces.search",
            new QueryVariables(
                TraceId: "4bf92f3577b34da6a3ce929d0e0e4736",
                AttributeKey: "http.route",
                AttributeValue: "/orders",
                ResourceKey: "deployment.environment",
                ResourceValue: "prod"),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            100);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.Equal(
            "4bf92f3577b34da6a3ce929d0e0e4736",
            rendered.Value!.Parameters["TraceId"]);
        Assert.Contains(
            "json_get_string(span_attributes, @AttributeKey)",
            rendered.Value.Sql);
        Assert.Contains(
            "json_get_string(resource_attributes, @ResourceKey)",
            rendered.Value.Sql);
    }

    [Fact]
    public void Trace_facets_are_scoped_to_the_current_time_window()
    {
        var rendered = _catalog.Render(
            "traces.facets",
            new QueryVariables(),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            500);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("GROUP BY service_name", rendered.Value.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_graph_renders_cross_service_edges_with_latency_percentiles()
    {
        var rendered = _catalog.Render(
            "traces.service_graph",
            new QueryVariables(),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            500);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("approx_percentile_cont", rendered.Value.Sql, StringComparison.Ordinal);
        Assert.Contains(
            "child.service_name <> parent.service_name",
            rendered.Value.Sql,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Service_nodes_render_service_level_aggregates()
    {
        var rendered = _catalog.Render(
            "traces.service_nodes",
            new QueryVariables(),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            500);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Contains("GROUP BY service_name", rendered.Value.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_operations_require_service_and_scope_to_it()
    {
        var missing = _catalog.Render(
            "traces.service_operations",
            new QueryVariables(),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            20);
        Assert.False(missing.IsSuccess);
        Assert.Equal(BusinessCodes.QueryShapeRequired, missing.Code);

        var rendered = _catalog.Render(
            "traces.service_operations",
            new QueryVariables(Service: "checkout"),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            20);
        var validation = new SqlGuard().Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.True(validation.IsAllowed, validation.Reason);
        Assert.Equal("checkout", rendered.Value.Parameters["Service"]);
        Assert.Contains("service_name = @Service", rendered.Value.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Overview_counts_root_spans()
    {
        var rendered = _catalog.Render(
            "overview.summary",
            new QueryVariables(),
            new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
            100);

        Assert.True(rendered.IsSuccess, rendered.Message);
        Assert.Contains(
            "(parent_span_id IS NULL OR parent_span_id = '')",
            rendered.Value!.Sql,
            StringComparison.Ordinal);
    }
}
