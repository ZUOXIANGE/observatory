using ObservePlatform.Api.Modules.TraceView;

namespace ObservePlatform.UnitTests.Traces;

public sealed class TraceAssemblerTests
{
    [Fact]
    public void Deduplicates_spans_sorts_by_time_and_marks_orphans()
    {
        var now = DateTimeOffset.UtcNow;
        var spans = new[]
        {
            Span("child", "root", now.AddMilliseconds(10), 20_000_000),
            Span("root", null, now, 50_000_000),
            Span("child", "root", now.AddMilliseconds(10), 20_000_000),
            Span("orphan", "missing-parent", now.AddMilliseconds(5), 5_000_000),
        };

        var response = new TraceAssembler().Assemble("trace-1", spans, 2000);

        Assert.Equal(3, response.Spans.Count);
        Assert.Equal("root", response.Spans[0].SpanId);
        Assert.Contains(response.Spans, span => span.SpanId == "orphan" && span.IsOrphan);
        Assert.Equal(1, response.Summary.ServiceCount);
    }

    [Fact]
    public void Normalizes_greptime_nanosecond_timestamps_and_span_kinds()
    {
        var timestamp = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        var row = Span(
            "root",
            null,
            timestamp,
            50_000_000);
        row = new Dictionary<string, object?>(row)
        {
            ["timestamp"] = timestamp.ToUnixTimeMilliseconds() * 1_000_000,
            ["span_kind"] = "SPAN_KIND_SERVER",
        };

        var response = new TraceAssembler().Assemble("trace-1", [row], 2000);

        Assert.Equal(2026, response.Spans[0].Timestamp.Year);
        Assert.Equal("server", response.Spans[0].SpanKind);
    }

    private static IReadOnlyDictionary<string, object?> Span(
        string spanId,
        string? parentSpanId,
        DateTimeOffset timestamp,
        long durationNano) =>
        new Dictionary<string, object?>
        {
            ["timestamp"] = timestamp,
            ["trace_id"] = "trace-1",
            ["span_id"] = spanId,
            ["parent_span_id"] = parentSpanId,
            ["span_name"] = spanId,
            ["service_name"] = "checkout",
            ["span_kind"] = "server",
            ["duration_nano"] = durationNano,
            ["status_code"] = "OK",
            ["status_message"] = null,
            ["span_attributes"] = "{}",
            ["span_events"] = "[]",
            ["span_links"] = "[]",
            ["resource_attributes"] = "{}",
        };
}
