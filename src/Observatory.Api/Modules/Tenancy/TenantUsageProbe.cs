using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Observatory.Api.Contracts;
using Observatory.Api.Modules.Query;

namespace Observatory.Api.Modules.Tenancy;

public sealed record TenantUsageSnapshot(
    double IngestRowsPerSecond,
    long DailyIngestRows,
    long StorageBytes,
    long MetricSeries,
    bool MetricSeriesComplete);

public interface ITenantUsageProbe
{
    Task<OperationResult<TenantUsageSnapshot>> ProbeAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default);
}

public sealed partial class GreptimeTenantUsageProbe(
    HttpClient client,
    TelemetryOptions options,
    ILogger<GreptimeTenantUsageProbe> logger) : ITenantUsageProbe
{
    private const int SeriesBatchSize = 20;

    public async Task<OperationResult<TenantUsageSnapshot>> ProbeAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default)
    {
        if (!DatabasePattern().IsMatch(storageDatabase))
        {
            return OperationResult<TenantUsageSnapshot>.Failure(
                BusinessCodes.InvalidRequest,
                "租户数据库名称不安全。");
        }

        var tables = await ExecuteAsync(
            storageDatabase,
            ["SHOW TABLE STATUS"],
            cancellationToken);
        if (!tables.IsSuccess)
        {
            return OperationResult<TenantUsageSnapshot>.Failure(
                tables.Code,
                tables.Message);
        }

        var statusRows = ReadRows(tables.Value![0]);
        var tableNames = statusRows
            .Select(row => ReadString(row, "Name"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var metricTables = statusRows
            .Where(row => ReadString(row, "Engine") == "metric")
            .Select(row => new MetricTable(
                ReadString(row, "Name"),
                ReadInt64(row, "Rows")))
            .Where(table => !string.IsNullOrWhiteSpace(table.Name))
            .OrderByDescending(table => table.Rows)
            .ToList();
        var storageBytes = statusRows.Sum(row =>
            ReadInt64(row, "Data_length") + ReadInt64(row, "Index_length"));
        var tableLimit = Math.Max(1, options.UsageProbeMetricTableLimit);
        var metricSeriesComplete = metricTables.Count <= tableLimit;
        metricTables = metricTables.Take(tableLimit).ToList();

        var rateStatements = new List<string>();
        if (tableNames.Contains("opentelemetry_logs"))
        {
            rateStatements.Add(
                "SELECT COUNT(*) FROM opentelemetry_logs WHERE timestamp >= now() - INTERVAL '24 hours'");
        }
        if (tableNames.Contains("opentelemetry_traces"))
        {
            rateStatements.Add(
                "SELECT COUNT(*) FROM opentelemetry_traces WHERE timestamp >= now() - INTERVAL '24 hours'");
        }
        if (tableNames.Contains("opentelemetry_logs"))
        {
            rateStatements.Add(
                "SELECT COUNT(*) FROM opentelemetry_logs WHERE timestamp >= now() - INTERVAL '5 minutes'");
        }
        if (tableNames.Contains("opentelemetry_traces"))
        {
            rateStatements.Add(
                "SELECT COUNT(*) FROM opentelemetry_traces WHERE timestamp >= now() - INTERVAL '5 minutes'");
        }

        long dailyLogs = 0;
        long dailyTraces = 0;
        long recentRows = 0;
        if (rateStatements.Count > 0)
        {
            var rates = await ExecuteAsync(
                storageDatabase,
                rateStatements,
                cancellationToken);
            if (!rates.IsSuccess)
            {
                return OperationResult<TenantUsageSnapshot>.Failure(
                    rates.Code,
                    rates.Message);
            }

            var outputIndex = 0;
            if (tableNames.Contains("opentelemetry_logs"))
            {
                dailyLogs = ReadScalarInt64(rates.Value![outputIndex++]);
            }
            if (tableNames.Contains("opentelemetry_traces"))
            {
                dailyTraces = ReadScalarInt64(rates.Value![outputIndex++]);
            }
            if (tableNames.Contains("opentelemetry_logs"))
            {
                recentRows += ReadScalarInt64(rates.Value![outputIndex++]);
            }
            if (tableNames.Contains("opentelemetry_traces"))
            {
                recentRows += ReadScalarInt64(rates.Value![outputIndex]);
            }
        }

        var series = await CountMetricSeriesAsync(
            storageDatabase,
            metricTables,
            cancellationToken);
        if (!series.IsSuccess)
        {
            return OperationResult<TenantUsageSnapshot>.Failure(
                series.Code,
                series.Message);
        }

        return OperationResult<TenantUsageSnapshot>.Success(
            new TenantUsageSnapshot(
                recentRows / 300d,
                dailyLogs + dailyTraces,
                storageBytes,
                series.Value,
                metricSeriesComplete));
    }

    private async Task<OperationResult<long>> CountMetricSeriesAsync(
        string storageDatabase,
        IReadOnlyList<MetricTable> metricTables,
        CancellationToken cancellationToken)
    {
        if (metricTables.Count == 0)
        {
            return OperationResult<long>.Success(0);
        }

        var columns = await ExecuteAsync(
            storageDatabase,
            [
                "SELECT table_name, column_name " +
                "FROM information_schema.columns " +
                $"WHERE table_schema = '{EscapeSqlString(storageDatabase)}' " +
                "AND semantic_type = 'TAG' " +
                "ORDER BY table_name, ordinal_position",
            ],
            cancellationToken);
        if (!columns.IsSuccess)
        {
            return OperationResult<long>.Failure(columns.Code, columns.Message);
        }

        var tagsByTable = ReadRows(columns.Value![0])
            .GroupBy(row => ReadString(row, "table_name"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(row => ReadString(row, "column_name"))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        long total = 0;
        foreach (var batch in metricTables.Chunk(SeriesBatchSize))
        {
            var statements = batch
                .Where(table => tagsByTable.ContainsKey(table.Name))
                .Select(table =>
                {
                    var tags = string.Join(
                        ", ",
                        tagsByTable[table.Name].Select(QuoteIdentifier));
                    return "SELECT COUNT(*) AS series FROM (" +
                           $"SELECT {tags} FROM {QuoteIdentifier(table.Name)} " +
                           $"GROUP BY {tags}) AS series_group";
                })
                .ToList();
            if (statements.Count == 0)
            {
                continue;
            }

            var result = await ExecuteAsync(
                storageDatabase,
                statements,
                cancellationToken);
            if (!result.IsSuccess)
            {
                return OperationResult<long>.Failure(result.Code, result.Message);
            }

            total += result.Value!.Sum(ReadScalarInt64);
        }

        return OperationResult<long>.Success(total);
    }

    private async Task<OperationResult<IReadOnlyList<JsonElement>>> ExecuteAsync(
        string database,
        IReadOnlyList<string> statements,
        CancellationToken cancellationToken)
    {
        try
        {
            var endpoint = options.AdminEndpoint.TrimEnd('/') +
                           "/v1/sql?db=" +
                           Uri.EscapeDataString(database);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new FormUrlEncodedContent(
                [
                    new KeyValuePair<string, string>(
                        "sql",
                        string.Join(";\n", statements)),
                ]),
            };
            request.Headers.Add(
                "X-Greptime-Timeout",
                $"{Math.Max(options.UsageProbeTimeoutSeconds, 5)}s");
            if (!string.IsNullOrWhiteSpace(options.AdminUsername))
            {
                var credentials = Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(
                        $"{options.AdminUsername}:{options.AdminPassword ?? string.Empty}"));
                request.Headers.Authorization =
                    new AuthenticationHeaderValue("Basic", credentials);
            }

            using var timeout =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(
                Math.Max(options.UsageProbeTimeoutSeconds + 5, 10)));
            using var response = await client.SendAsync(request, timeout.Token);
            var content = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                return OperationResult<IReadOnlyList<JsonElement>>.Failure(
                    BusinessCodes.QueryRejected,
                    ReadError(content) ?? $"GreptimeDB 返回 HTTP {(int)response.StatusCode}。");
            }

            using var document = JsonDocument.Parse(content);
            if (!document.RootElement.TryGetProperty("output", out var output) ||
                output.ValueKind != JsonValueKind.Array)
            {
                return OperationResult<IReadOnlyList<JsonElement>>.Failure(
                    BusinessCodes.QueryRejected,
                    ReadError(content) ?? "GreptimeDB 响应缺少 output。");
            }

            var values = output.EnumerateArray()
                .Select(item => item.Clone())
                .ToList();
            return values.Count == statements.Count
                ? OperationResult<IReadOnlyList<JsonElement>>.Success(values)
                : OperationResult<IReadOnlyList<JsonElement>>.Failure(
                    BusinessCodes.QueryRejected,
                    "GreptimeDB 返回的结果数量与探测语句不一致。");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult<IReadOnlyList<JsonElement>>.Failure(
                BusinessCodes.QueryRejected,
                "租户用量探测超过执行时限。");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or InvalidOperationException)
        {
            logger.LogWarning(
                exception,
                "Greptime usage probe failed for database {Database}.",
                database);
            return OperationResult<IReadOnlyList<JsonElement>>.Failure(
                BusinessCodes.QueryRejected,
                "GreptimeDB 用量探测不可用。");
        }
    }

    private static IReadOnlyList<IReadOnlyDictionary<string, JsonElement>> ReadRows(
        JsonElement output)
    {
        if (!output.TryGetProperty("records", out var records) ||
            !records.TryGetProperty("schema", out var schema) ||
            !schema.TryGetProperty("column_schemas", out var columnSchemas) ||
            !records.TryGetProperty("rows", out var rows))
        {
            return [];
        }

        var columns = columnSchemas.EnumerateArray()
            .Select(item => item.GetProperty("name").GetString() ?? string.Empty)
            .ToArray();
        return rows.EnumerateArray()
            .Select(row =>
            {
                var values = row.EnumerateArray().ToArray();
                var result =
                    new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
                for (var index = 0; index < columns.Length && index < values.Length; index++)
                {
                    result[columns[index]] = values[index];
                }

                return (IReadOnlyDictionary<string, JsonElement>)result;
            })
            .ToList();
    }

    private static long ReadScalarInt64(JsonElement output)
    {
        var rows = ReadRows(output);
        if (rows.Count == 0 || rows[0].Count == 0)
        {
            return 0;
        }

        return ReadInt64(rows[0], rows[0].Keys.First());
    }

    private static long ReadInt64(
        IReadOnlyDictionary<string, JsonElement> row,
        string name) =>
        row.TryGetValue(name, out var value) && value.TryGetInt64(out var parsed)
            ? parsed
            : 0;

    private static string ReadString(
        IReadOnlyDictionary<string, JsonElement> row,
        string name) =>
        row.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string QuoteIdentifier(string value) =>
        $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static string EscapeSqlString(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);

    private static string? ReadError(string content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            foreach (var property in new[] { "error", "message", "msg" })
            {
                if (document.RootElement.TryGetProperty(property, out var value) &&
                    value.ValueKind == JsonValueKind.String)
                {
                    return value.GetString();
                }
            }
        }
        catch (JsonException)
        {
            return content.Length <= 300 ? content : content[..300];
        }

        return null;
    }

    private sealed record MetricTable(string Name, long Rows);

    [GeneratedRegex("^t_[a-z0-9_]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex DatabasePattern();
}

public sealed class ZeroTenantUsageProbe : ITenantUsageProbe
{
    public Task<OperationResult<TenantUsageSnapshot>> ProbeAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<TenantUsageSnapshot>.Success(
            new TenantUsageSnapshot(0, 0, 0, 0, true)));
}
