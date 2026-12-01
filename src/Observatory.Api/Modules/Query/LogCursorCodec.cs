using System.Globalization;
using System.Text.Json;

namespace Observatory.Api.Modules.Query;

public sealed record LogCursor(
    string SortBy,
    string SortDirection,
    DateTimeOffset Timestamp,
    string SortValue,
    string SpanId,
    string TraceId);

public static class LogCursorCodec
{
    public static string NormalizeSortBy(string? sortBy) =>
        sortBy?.Trim().ToLowerInvariant() switch
        {
            "service" or "service_name" => "service_name",
            "severity" => "severity_text",
            _ => "timestamp",
        };

    public static string NormalizeDirection(string? direction) =>
        string.Equals(direction, "asc", StringComparison.OrdinalIgnoreCase)
            ? "ASC"
            : "DESC";

    public static string? EncodeFromRow(
        string sortBy,
        string direction,
        IReadOnlyDictionary<string, object?> row)
    {
        if (!TryReadTimestamp(row.GetValueOrDefault("ts"), out var timestamp))
        {
            return null;
        }

        var sortValue = sortBy switch
        {
            "service_name" => Text(row.GetValueOrDefault("service_name")),
            "severity_text" => Text(row.GetValueOrDefault("severity")),
            _ => string.Empty,
        };
        var cursor = new LogCursor(
            sortBy,
            direction,
            timestamp,
            sortValue,
            Text(row.GetValueOrDefault("span_id")),
            Text(row.GetValueOrDefault("trace_id")));
        var payload = JsonSerializer.SerializeToUtf8Bytes(cursor);
        return Convert.ToBase64String(payload)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool TryDecode(string? value, out LogCursor cursor)
    {
        cursor = default!;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096)
        {
            return false;
        }

        try
        {
            var normalized = value.Replace('-', '+').Replace('_', '/');
            normalized = normalized.PadRight(
                normalized.Length + (4 - normalized.Length % 4) % 4,
                '=');
            var payload = Convert.FromBase64String(normalized);
            var decoded = JsonSerializer.Deserialize<LogCursor>(payload);
            if (decoded is null)
            {
                return false;
            }

            cursor = decoded;
            return decoded.SortBy is "timestamp" or "service_name" or "severity_text" &&
                   decoded.SortDirection is "ASC" or "DESC";
        }
        catch (Exception exception) when (
            exception is FormatException or JsonException or NotSupportedException)
        {
            return false;
        }
    }

    public static string BuildPredicate(
        LogCursor cursor,
        string sortExpression,
        IDictionary<string, object?> parameters)
    {
        parameters["CursorTimestamp"] = cursor.Timestamp.UtcDateTime;
        parameters["CursorSortValue"] = cursor.SortValue;
        parameters["CursorSpanId"] = cursor.SpanId;
        parameters["CursorTraceId"] = cursor.TraceId;

        var comparison = cursor.SortDirection == "ASC" ? ">" : "<";
        var timestampTie =
            $"(timestamp {comparison} @CursorTimestamp OR " +
            $"(timestamp = @CursorTimestamp AND " +
            $"(COALESCE(span_id, '') {comparison} @CursorSpanId OR " +
            $"(COALESCE(span_id, '') = @CursorSpanId AND " +
            $"COALESCE(trace_id, '') {comparison} @CursorTraceId))))";
        if (sortExpression == "timestamp")
        {
            return $"AND ({timestampTie})";
        }

        return
            $"AND ({sortExpression} {comparison} @CursorSortValue OR " +
            $"({sortExpression} = @CursorSortValue AND {timestampTie}))";
    }

    public static string OrderBy(string sortExpression, string direction)
    {
        var columns = sortExpression == "timestamp"
            ? new[] { "timestamp" }
            : new[] { sortExpression, "timestamp" };
        return string.Join(
            ", ",
            columns
                .Append("COALESCE(span_id, '')")
                .Append("COALESCE(trace_id, '')")
                .Select(column => $"{column} {direction}"));
    }

    private static bool TryReadTimestamp(object? value, out DateTimeOffset timestamp)
    {
        timestamp = default;
        if (value is DateTimeOffset offset)
        {
            timestamp = offset;
            return true;
        }
        if (value is DateTime dateTime)
        {
            timestamp = new DateTimeOffset(
                dateTime.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(dateTime, DateTimeKind.Utc)
                    : dateTime.ToUniversalTime());
            return true;
        }
        if (value is long ticks)
        {
            var milliseconds = ticks switch
            {
                > 100_000_000_000_000_000 => ticks / 1_000_000,
                > 1_000_000_000_000_000 => ticks / 1_000,
                > 1_000_000_000_000 => ticks,
                _ => ticks * 1_000,
            };
            return TryFromUnixMilliseconds(milliseconds, out timestamp);
        }
        if (value is double numeric && double.IsFinite(numeric))
        {
            var milliseconds = numeric switch
            {
                > 100_000_000_000_000_000 => (long)(numeric / 1_000_000),
                > 1_000_000_000_000_000 => (long)(numeric / 1_000),
                > 1_000_000_000_000 => (long)numeric,
                _ => (long)(numeric * 1_000),
            };
            return TryFromUnixMilliseconds(milliseconds, out timestamp);
        }
        return DateTimeOffset.TryParse(
            Text(value),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out timestamp);
    }

    private static bool TryFromUnixMilliseconds(
        long milliseconds,
        out DateTimeOffset timestamp)
    {
        try
        {
            timestamp = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            timestamp = default;
            return false;
        }
    }

    private static string Text(object? value) =>
        value is null or DBNull
            ? string.Empty
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
}
