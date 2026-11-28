namespace ObservePlatform.Api.Modules.TraceView;

public sealed record TraceSpan(
    string TraceId,
    string SpanId,
    string? ParentSpanId,
    string SpanName,
    string ServiceName,
    string SpanKind,
    DateTimeOffset Timestamp,
    long DurationNano,
    DateTimeOffset TimestampEnd,
    string StatusCode,
    string? StatusMessage,
    string? SpanAttributes,
    string? SpanEvents,
    string? SpanLinks,
    string? ResourceAttributes,
    bool IsOrphan);

public sealed record TraceSummary(
    int SpanCount,
    int ServiceCount,
    int ErrorCount,
    DateTimeOffset? StartTime,
    double DurationMs);

public sealed record TraceResponse(
    string TraceId,
    IReadOnlyList<TraceSpan> Spans,
    TraceSummary Summary,
    bool Truncated,
    IReadOnlyList<string> Warnings);

