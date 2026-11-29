using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Observatory.Api.Contracts;

namespace Observatory.Api.Modules.Query;

public sealed class GreptimeHttpTelemetryQueryDriver(
    HttpClient client,
    TelemetryOptions options,
    ILogger<GreptimeHttpTelemetryQueryDriver> logger) : ITelemetryQueryDriver
{
    private static readonly HashSet<string> TelemetryTableTemplates =
        new(StringComparer.Ordinal)
        {
            "logs.search",
            "logs.facets",
            "logs.histogram",
            "logs.by_trace",
            "traces.facets",
            "traces.search",
            "traces.by_trace",
            "overview.summary",
        };

    public async Task<OperationResult<TelemetryQueryResult>> ExecuteAsync(
        string storageDatabase,
        string templateId,
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        int rowLimit,
        CancellationToken cancellationToken)
    {
        try
        {
            var renderedSql = GreptimeHttpSqlRenderer.Render(sql, parameters);
            var endpoint = options.Endpoint.TrimEnd('/') +
                           "/v1/sql?db=" +
                           Uri.EscapeDataString(storageDatabase);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new FormUrlEncodedContent(
                [
                    new KeyValuePair<string, string>("sql", renderedSql),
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
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(
                Math.Max(options.CommandTimeoutSeconds + 1, 2)));
            using var response = await client.SendAsync(request, timeout.Token);
            var content = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                var error = ReadError(content);
                logger.LogWarning(
                    "GreptimeDB HTTP query failed with {StatusCode}: {Body}",
                    (int)response.StatusCode,
                    content);
                if (TelemetryTableTemplates.Contains(templateId) &&
                    error?.Contains("Table not found", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return OperationResult<TelemetryQueryResult>.Success(
                        new TelemetryQueryResult(templateId, [], [], false, null));
                }
                return OperationResult<TelemetryQueryResult>.Failure(
                    BusinessCodes.QueryRejected,
                    error ?? "遥测数据库拒绝查询。");
            }

            using var document = JsonDocument.Parse(content);
            var result = ParseResult(document.RootElement, templateId, rowLimit);
            return OperationResult<TelemetryQueryResult>.Success(result);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "查询超过执行时限。");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or InvalidOperationException)
        {
            logger.LogWarning(
                exception,
                "GreptimeDB HTTP query failed for template {TemplateId}.",
                templateId);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "遥测查询服务不可用。");
        }
    }

    private static TelemetryQueryResult ParseResult(
        JsonElement root,
        string templateId,
        int rowLimit)
    {
        if (!root.TryGetProperty("output", out var output) ||
            output.ValueKind != JsonValueKind.Array ||
            output.GetArrayLength() == 0)
        {
            return new TelemetryQueryResult(
                templateId,
                [],
                [],
                false,
                ReadError(root.ToString()));
        }

        var records = output[0].GetProperty("records");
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
        var truncated = sourceRows.Count > rowLimit;
        var rows = sourceRows
            .Take(rowLimit)
            .Select(row => MapRow(columns, row))
            .ToList();

        return new TelemetryQueryResult(
            templateId,
            columns,
            rows,
            truncated,
            truncated ? "结果已按行数上限截断。" : null);
    }

    private static IReadOnlyDictionary<string, object?> MapRow(
        IReadOnlyList<string> columns,
        JsonElement row)
    {
        var values = row.EnumerateArray().ToArray();
        var mapped = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < columns.Count && index < values.Length; index++)
        {
            mapped[columns[index]] = ToValue(values[index]);
        }

        return mapped;
    }

    private static object? ToValue(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number when value.TryGetInt64(out var integer) => integer,
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => value.GetRawText(),
        };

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
}

