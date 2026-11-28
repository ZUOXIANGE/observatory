using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Modules.Query;

namespace ObservePlatform.Api.Modules.Streams;

public sealed partial class GreptimeStreamCatalogDriver(
    HttpClient client,
    TelemetryOptions options,
    ILogger<GreptimeStreamCatalogDriver> logger) : IStreamCatalogDriver
{
    private const int CatalogRowLimit = 10_000;

    public async Task<OperationResult<IReadOnlyList<StreamCatalogEntry>>> ListAsync(
        string storageDatabase,
        CancellationToken cancellationToken)
    {
        var schema = EscapeLiteral(storageDatabase);
        var tablesTask = QueryAsync(
            storageDatabase,
            $$"""
              SELECT table_name, table_type, engine, table_rows, data_length,
                     create_options, update_time
              FROM information_schema.tables
              WHERE table_schema = '{{schema}}'
              """,
            cancellationToken);
        var columnsTask = QueryAsync(
            storageDatabase,
            $$"""
              SELECT table_name, column_name, data_type, semantic_type,
                     column_key, is_nullable
              FROM information_schema.columns
              WHERE table_schema = '{{schema}}'
              """,
            cancellationToken);
        await Task.WhenAll(tablesTask, columnsTask);

        var tables = await tablesTask;
        if (!tables.IsSuccess)
        {
            return OperationResult<IReadOnlyList<StreamCatalogEntry>>.Failure(
                tables.Code,
                tables.Message);
        }

        var columns = await columnsTask;
        if (!columns.IsSuccess)
        {
            return OperationResult<IReadOnlyList<StreamCatalogEntry>>.Failure(
                columns.Code,
                columns.Message);
        }

        var fieldsByTable = columns.Value!.Rows
            .GroupBy(row => ReadString(row, "table_name"))
            .Where(group => !string.IsNullOrWhiteSpace(group.Key))
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<StreamField>)group
                    .Select(row => new StreamField(
                        ReadString(row, "column_name"),
                        ReadString(row, "data_type"),
                        ReadString(row, "column_key"),
                        string.Equals(
                            ReadString(row, "is_nullable"),
                            "YES",
                            StringComparison.OrdinalIgnoreCase),
                        ReadString(row, "semantic_type")))
                    .Where(field => !string.IsNullOrWhiteSpace(field.Name))
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        var result = tables.Value!.Rows
            .Select(row => ReadString(row, "table_name"))
            .Where(name =>
                !string.IsNullOrWhiteSpace(name) &&
                !name.StartsWith("greptime_", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name =>
            {
                var table = tables.Value.Rows.First(row =>
                    string.Equals(
                        ReadString(row, "table_name"),
                        name,
                        StringComparison.OrdinalIgnoreCase));
                var createOptions = ReadString(table, "create_options");
                return new StreamCatalogEntry(
                    name,
                    InferSignal(name, createOptions),
                    ParseRetentionDays(createOptions),
                    ReadNullableLong(table, "table_rows"),
                    ReadNullableLong(table, "data_length"),
                    fieldsByTable.GetValueOrDefault(name) ?? []);
            })
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return OperationResult<IReadOnlyList<StreamCatalogEntry>>.Success(result);
    }

    public async Task<OperationResult<StreamCatalogEntry>> DescribeAsync(
        string storageDatabase,
        string streamName,
        CancellationToken cancellationToken)
    {
        if (!IsSafeIdentifier(streamName))
        {
            return OperationResult<StreamCatalogEntry>.Failure(
                BusinessCodes.InvalidRequest,
                "数据流名称无效。");
        }

        var catalog = await ListAsync(storageDatabase, cancellationToken);
        if (!catalog.IsSuccess)
        {
            return OperationResult<StreamCatalogEntry>.Failure(catalog.Code, catalog.Message);
        }

        var stream = catalog.Value!.FirstOrDefault(item =>
            string.Equals(item.Name, streamName, StringComparison.OrdinalIgnoreCase));
        return stream is null
            ? OperationResult<StreamCatalogEntry>.Failure(
                BusinessCodes.NotFound,
                "数据流不存在。")
            : OperationResult<StreamCatalogEntry>.Success(stream);
    }

    public async Task<OperationResult<bool>> SetRetentionAsync(
        string storageDatabase,
        string streamName,
        int retentionDays,
        CancellationToken cancellationToken)
    {
        if (!IsSafeIdentifier(streamName) || retentionDays is < 1 or > 3650)
        {
            return OperationResult<bool>.Failure(
                BusinessCodes.InvalidRequest,
                "保留策略参数无效。");
        }

        var stream = await DescribeAsync(storageDatabase, streamName, cancellationToken);
        if (!stream.IsSuccess)
        {
            return OperationResult<bool>.Failure(stream.Code, stream.Message);
        }

        var sql =
            $"ALTER TABLE \"{stream.Value!.Name}\" SET 'ttl' = '{retentionDays}d'";
        var result = await QueryAsync(storageDatabase, sql, cancellationToken);
        if (!result.IsSuccess)
        {
            return OperationResult<bool>.Failure(result.Code, result.Message);
        }

        return OperationResult<bool>.Success(true);
    }

    private async Task<OperationResult<TelemetryQueryResult>> QueryAsync(
        string storageDatabase,
        string sql,
        CancellationToken cancellationToken)
    {
        try
        {
            var endpoint = options.Endpoint.TrimEnd('/') +
                           "/v1/sql?db=" +
                           Uri.EscapeDataString(storageDatabase);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new FormUrlEncodedContent(
                [
                    new KeyValuePair<string, string>("sql", sql),
                ]),
            };
            request.Headers.Add(
                "X-Greptime-Timeout",
                $"{Math.Max(options.CommandTimeoutSeconds, 1)}s");
            if (!string.IsNullOrWhiteSpace(options.Username))
            {
                var credentials = Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(
                        $"{options.Username}:{options.Password ?? string.Empty}"));
                request.Headers.Authorization =
                    new AuthenticationHeaderValue("Basic", credentials);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(
                Math.Max(options.CommandTimeoutSeconds + 1, 2)));
            using var response = await client.SendAsync(request, timeout.Token);
            var content = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "GreptimeDB stream catalog query failed with {StatusCode}: {Body}",
                    (int)response.StatusCode,
                    content);
                return OperationResult<TelemetryQueryResult>.Failure(
                    BusinessCodes.QueryRejected,
                    ReadError(content) ?? "遥测数据库拒绝数据流管理请求。");
            }

            using var document = JsonDocument.Parse(content);
            return OperationResult<TelemetryQueryResult>.Success(
                ParseQueryResult(document.RootElement));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "数据流管理请求超过执行时限。");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or InvalidOperationException)
        {
            logger.LogWarning(exception, "GreptimeDB stream catalog query failed.");
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "遥测查询服务不可用。");
        }
    }

    private static TelemetryQueryResult ParseQueryResult(JsonElement root)
    {
        if (!root.TryGetProperty("output", out var output) ||
            output.ValueKind != JsonValueKind.Array ||
            output.GetArrayLength() == 0)
        {
            return new TelemetryQueryResult(
                "stream.catalog",
                [],
                [],
                false,
                ReadError(root.ToString()));
        }

        var first = output[0];
        if (!first.TryGetProperty("records", out var records))
        {
            return new TelemetryQueryResult("stream.catalog", [], [], false);
        }

        var columns = records
            .GetProperty("schema")
            .GetProperty("column_schemas")
            .EnumerateArray()
            .Select(item => item.GetProperty("name").GetString() ?? string.Empty)
            .ToArray();
        var sourceRows = records
            .GetProperty("rows")
            .EnumerateArray()
            .ToList();
        var rows = sourceRows
            .Take(CatalogRowLimit)
            .Select(row => MapRow(columns, row))
            .ToList();
        return new TelemetryQueryResult(
            "stream.catalog",
            columns,
            rows,
            sourceRows.Count > CatalogRowLimit,
            sourceRows.Count > CatalogRowLimit ? "数据流目录超过处理上限，结果已截断。" : null);
    }

    private static IReadOnlyDictionary<string, object?> MapRow(
        IReadOnlyList<string> columns,
        JsonElement row)
    {
        var values = row.EnumerateArray().ToArray();
        var mapped = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < columns.Count && index < values.Length; index++)
        {
            mapped[columns[index]] = values[index].ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.String => values[index].GetString(),
                JsonValueKind.Number when values[index].TryGetInt64(out var integer) => integer,
                JsonValueKind.Number => values[index].GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => values[index].GetRawText(),
            };
        }

        return mapped;
    }

    private static string InferSignal(string tableName, string createOptions)
    {
        var match = SignalTypePattern().Match(createOptions);
        if (match.Success)
        {
            return match.Groups["signal"].Value.ToLowerInvariant() switch
            {
                "log" or "logs" => "logs",
                "trace" or "traces" => "traces",
                _ => "metrics",
            };
        }

        if (tableName.Contains("log", StringComparison.OrdinalIgnoreCase))
        {
            return "logs";
        }

        if (tableName.Contains("trace", StringComparison.OrdinalIgnoreCase))
        {
            return "traces";
        }

        return "metrics";
    }

    private static int? ParseRetentionDays(string createOptions)
    {
        var ttl = TtlPattern().Match(createOptions);
        if (!ttl.Success)
        {
            return null;
        }

        double totalSeconds = 0;
        foreach (Match part in DurationPartPattern().Matches(ttl.Groups["value"].Value))
        {
            if (!double.TryParse(
                    part.Groups["value"].Value,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var value))
            {
                continue;
            }

            var unit = part.Groups["unit"].Value.ToLowerInvariant();
            totalSeconds += unit switch
            {
                "y" or "year" or "years" => value * 365 * 86_400,
                "month" or "months" => value * 30 * 86_400,
                "d" or "day" or "days" => value * 86_400,
                "h" or "hour" or "hours" => value * 3_600,
                "m" or "minute" or "minutes" => value * 60,
                "s" or "second" or "seconds" => value,
                _ => 0,
            };
        }

        return totalSeconds <= 0
            ? null
            : Math.Max(1, (int)Math.Ceiling(totalSeconds / 86_400));
    }

    private static string ReadString(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var value) && value is not null
            ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            : string.Empty;

    private static long? ReadNullableLong(
        IReadOnlyDictionary<string, object?> row,
        string key)
    {
        if (!row.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            long number => number,
            int number => number,
            double number when number <= long.MaxValue => (long)number,
            _ when long.TryParse(
                Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsed) => parsed,
            _ => null,
        };
    }

    private static string EscapeLiteral(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);

    private static bool IsSafeIdentifier(string value) =>
        value.Length is > 0 and <= 160 && IdentifierPattern().IsMatch(value);

    private static string? ReadError(string content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            var root = document.RootElement;
            foreach (var property in new[] { "error", "message", "msg" })
            {
                if (root.TryGetProperty(property, out var value) &&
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

    [GeneratedRegex(@"greptime\.semantic\.signal_type=(?<signal>[a-z]+)", RegexOptions.IgnoreCase)]
    private static partial Regex SignalTypePattern();

    [GeneratedRegex(@"ttl=(?<value>[^\s]+(?:\s+[^\s]+)*?)(?=\s+[a-z_.-]+=|$)", RegexOptions.IgnoreCase)]
    private static partial Regex TtlPattern();

    [GeneratedRegex(@"(?<value>\d+(?:\.\d+)?)\s*(?<unit>years?|months?|days?|hours?|minutes?|seconds?|y|mo|d|h|m|s)", RegexOptions.IgnoreCase)]
    private static partial Regex DurationPartPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_]+$")]
    private static partial Regex IdentifierPattern();
}
