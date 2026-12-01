using System.Globalization;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.TraceView;

[RegisterSingleton]
public sealed class TraceAssembler
{
    public TraceResponse Assemble(
        string traceId,
        IEnumerable<IReadOnlyDictionary<string, object?>> source,
        int maxSpans)
    {
        var deduplicated = source
            .GroupBy(item => StringValue(item, "span_id"))
            .Where(group => !string.IsNullOrWhiteSpace(group.Key))
            .Select(group => group.Last())
            .OrderBy(item => Timestamp(item))
            .ToList();

        var truncated = deduplicated.Count > maxSpans;
        var selected = deduplicated.Take(maxSpans).ToList();
        var identifiers = selected
            .Select(item => StringValue(item, "span_id"))
            .ToHashSet(StringComparer.Ordinal);

        var spans = selected.Select(item =>
        {
            var spanId = StringValue(item, "span_id");
            var parentSpanId = NullIfWhiteSpace(StringValue(item, "parent_span_id"));
            var timestamp = Timestamp(item);
            var durationNano = LongValue(item, "duration_nano");
            var isOrphan = parentSpanId is not null && !identifiers.Contains(parentSpanId);

            return new TraceSpan(
                NullIfWhiteSpace(StringValue(item, "trace_id")) ?? traceId,
                spanId,
                parentSpanId,
                NullIfWhiteSpace(StringValue(item, "span_name")) ?? spanId,
                NullIfWhiteSpace(StringValue(item, "service_name")) ?? "unknown",
                NormalizeSpanKind(StringValue(item, "span_kind")),
                timestamp,
                durationNano,
                timestamp.AddTicks(durationNano / 100),
                NullIfWhiteSpace(StringValue(item, "status_code")) ?? "UNSET",
                StringValue(item, "status_message"),
                StringValue(item, "span_attributes"),
                StringValue(item, "span_events"),
                StringValue(item, "span_links"),
                StringValue(item, "resource_attributes"),
                isOrphan);
        }).ToList();

        DateTimeOffset? startTime = spans.Count == 0 ? null : spans.Min(item => item.Timestamp);
        var endTime = spans.Count == 0 ? startTime : spans.Max(item => item.TimestampEnd);
        var durationMs = startTime is null || endTime is null
            ? 0
            : Math.Max(0, (endTime.Value - startTime.Value).TotalMilliseconds);
        var summary = new TraceSummary(
            spans.Count,
            spans.Select(item => item.ServiceName).Distinct(StringComparer.Ordinal).Count(),
            spans.Count(item => string.Equals(item.StatusCode, "ERROR", StringComparison.OrdinalIgnoreCase)),
            startTime,
            durationMs);
        var warnings = new List<string>();
        if (truncated)
        {
            warnings.Add($"Span 数超过 {maxSpans} 条，结果已截断。");
        }

        if (spans.Any(item => item.IsOrphan))
        {
            warnings.Add("存在父 Span 不在结果集中的孤儿 Span。");
        }

        return new TraceResponse(traceId, spans, summary, truncated, warnings);
    }

    private static DateTimeOffset Timestamp(IReadOnlyDictionary<string, object?> row) =>
        row.TryGetValue("timestamp", out var value)
            ? value switch
            {
                DateTimeOffset dateTimeOffset => dateTimeOffset,
                DateTime dateTime => new DateTimeOffset(dateTime.ToUniversalTime()),
                long nanoseconds => DateTimeOffset.UnixEpoch.AddTicks(
                    nanoseconds / 100),
                int milliseconds => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds),
                string text when DateTimeOffset.TryParse(
                    text,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out var parsed) => parsed,
                _ => DateTimeOffset.MinValue,
            }
            : DateTimeOffset.MinValue;

    private static string StringValue(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var value) ? value?.ToString() ?? string.Empty : string.Empty;

    private static string? NullIfWhiteSpace(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static long LongValue(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var value) &&
        long.TryParse(value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;

    private static string NormalizeSpanKind(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? "internal"
            : value.StartsWith("SPAN_KIND_", StringComparison.OrdinalIgnoreCase)
                ? value["SPAN_KIND_".Length..].ToLowerInvariant()
                : value.ToLowerInvariant();
}
