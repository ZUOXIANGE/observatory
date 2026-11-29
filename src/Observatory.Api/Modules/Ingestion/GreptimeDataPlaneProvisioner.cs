using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Observatory.Api.Contracts;
using Observatory.Api.Modules.Query;

namespace Observatory.Api.Modules.Ingestion;

public sealed record DataPlaneCheckStep(string Step, bool Passed, string Message);

public sealed record DataPlaneStatus(
    bool Ready,
    IReadOnlyList<DataPlaneCheckStep> Steps);

public interface ITelemetryDataPlaneProvisioner
{
    Task<OperationResult<DataPlaneStatus>> ProvisionAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default);

    Task<OperationResult<DataPlaneStatus>> CheckAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default);
}

public sealed partial class GreptimeDataPlaneProvisioner(
    HttpClient client,
    TelemetryOptions options,
    ILogger<GreptimeDataPlaneProvisioner> logger) : ITelemetryDataPlaneProvisioner
{
    private const string LogsTableSql = """
        CREATE TABLE IF NOT EXISTS "opentelemetry_logs" (
          "timestamp" TIMESTAMP(9) NOT NULL,
          "trace_id" STRING NULL SKIPPING INDEX WITH(false_positive_rate = '0.01', granularity = '10240', type = 'BLOOM'),
          "span_id" STRING NULL,
          "severity_text" STRING NULL INVERTED INDEX,
          "severity_number" INT NULL,
          "body" STRING NULL FULLTEXT INDEX WITH(analyzer = 'English', backend = 'bloom', case_sensitive = 'false', false_positive_rate = '0.01', granularity = '10240'),
          "log_attributes" JSON NULL,
          "trace_flags" INT NULL,
          "service_name" STRING NULL,
          "scope_name" STRING NULL,
          "scope_version" STRING NULL,
          "scope_attributes" JSON NULL,
          "scope_schema_url" STRING NULL,
          "resource_attributes" JSON NULL,
          "resource_schema_url" STRING NULL,
          "event_name" STRING NULL,
          "observed_timestamp" TIMESTAMP(9) NULL,
          TIME INDEX ("timestamp"),
          PRIMARY KEY ("service_name", "scope_name")
        )
        ENGINE=mito
        WITH(
          append_mode = 'true',
          'greptime.semantic.pipeline' = 'greptime_log_v1',
          'greptime.semantic.signal_type' = 'log',
          'greptime.semantic.source' = 'opentelemetry',
          table_data_model = 'greptime_log_v1',
          ttl = '30days'
        )
        """;

    private const string TracesTableSql = """
        CREATE TABLE IF NOT EXISTS "opentelemetry_traces" (
          "timestamp" TIMESTAMP(9) NOT NULL,
          "timestamp_end" TIMESTAMP(9) NULL,
          "duration_nano" BIGINT NULL,
          "parent_span_id" STRING NULL SKIPPING INDEX WITH(false_positive_rate = '0.01', granularity = '10240', type = 'BLOOM'),
          "trace_id" STRING NULL SKIPPING INDEX WITH(false_positive_rate = '0.01', granularity = '10240', type = 'BLOOM'),
          "span_id" STRING NULL,
          "span_kind" STRING NULL,
          "span_name" STRING NULL,
          "span_status_code" STRING NULL INVERTED INDEX,
          "span_status_message" STRING NULL,
          "trace_state" STRING NULL,
          "scope_name" STRING NULL,
          "scope_version" STRING NULL,
          "service_name" STRING NULL SKIPPING INDEX WITH(false_positive_rate = '0.01', granularity = '10240', type = 'BLOOM'),
          "span_attributes" JSON2(max_auto_expanded_paths = 100) NULL,
          "scope_attributes" JSON2(max_auto_expanded_paths = 100) NULL,
          "resource_attributes" JSON2(max_auto_expanded_paths = 100) NULL,
          "span_events" JSON NULL,
          "span_links" JSON NULL,
          TIME INDEX ("timestamp"),
          PRIMARY KEY ("service_name")
        )
        ENGINE=mito
        WITH(
          append_mode = 'true',
          'greptime.semantic.entity.service.id' = 'service_name',
          'greptime.semantic.pipeline' = 'greptime_trace_v2',
          'greptime.semantic.signal_type' = 'trace',
          'greptime.semantic.source' = 'opentelemetry',
          'greptime.semantic.trace.conventions' = 'unknown',
          table_data_model = 'greptime_trace_v2',
          ttl = '7days'
        )
        """;

    public async Task<OperationResult<DataPlaneStatus>> ProvisionAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default)
    {
        if (!DatabasePattern().IsMatch(storageDatabase))
        {
            return OperationResult<DataPlaneStatus>.Failure(
                BusinessCodes.InvalidRequest,
                "租户数据库名称不安全。");
        }

        var database = await ExecuteAsync(
            "public",
            $"CREATE DATABASE IF NOT EXISTS {storageDatabase}",
            cancellationToken);
        if (!database.IsSuccess)
        {
            return OperationResult<DataPlaneStatus>.Failure(
                database.Code,
                $"创建租户数据库失败：{database.Message}");
        }

        var logs = await ExecuteAsync(
            storageDatabase,
            LogsTableSql,
            cancellationToken);
        if (!logs.IsSuccess)
        {
            return OperationResult<DataPlaneStatus>.Failure(
                logs.Code,
                $"创建日志表失败：{logs.Message}");
        }

        var traces = await ExecuteAsync(
            storageDatabase,
            TracesTableSql,
            cancellationToken);
        if (!traces.IsSuccess)
        {
            return OperationResult<DataPlaneStatus>.Failure(
                traces.Code,
                $"创建 Trace 表失败：{traces.Message}");
        }

        return await CheckAsync(storageDatabase, cancellationToken);
    }

    public async Task<OperationResult<DataPlaneStatus>> CheckAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default)
    {
        if (!DatabasePattern().IsMatch(storageDatabase))
        {
            return OperationResult<DataPlaneStatus>.Failure(
                BusinessCodes.InvalidRequest,
                "租户数据库名称不安全。");
        }

        var steps = new List<DataPlaneCheckStep>();
        var logs = await ExecuteAsync(
            storageDatabase,
            "SELECT 1 FROM opentelemetry_logs LIMIT 0",
            cancellationToken);
        steps.Add(new DataPlaneCheckStep(
            "logs_table",
            logs.IsSuccess,
            logs.IsSuccess ? "日志表可访问。" : logs.Message));

        var traces = await ExecuteAsync(
            storageDatabase,
            "SELECT 1 FROM opentelemetry_traces LIMIT 0",
            cancellationToken);
        steps.Add(new DataPlaneCheckStep(
            "traces_table",
            traces.IsSuccess,
            traces.IsSuccess ? "Trace 表可访问。" : traces.Message));

        var ready = steps.All(item => item.Passed);
        var status = new DataPlaneStatus(ready, steps);
        return ready
            ? OperationResult<DataPlaneStatus>.Success(status)
            : OperationResult<DataPlaneStatus>.Failure(
                BusinessCodes.QueryRejected,
                "租户数据面尚未就绪。",
                status);
    }

    private async Task<OperationResult<bool>> ExecuteAsync(
        string database,
        string sql,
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
                    new KeyValuePair<string, string>("sql", sql),
                ]),
            };
            request.Headers.Add(
                "X-Greptime-Timeout",
                $"{Math.Max(options.CommandTimeoutSeconds, 1)}s");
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
                Math.Max(options.CommandTimeoutSeconds + 2, 3)));
            using var response = await client.SendAsync(request, timeout.Token);
            var content = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                return OperationResult<bool>.Failure(
                    BusinessCodes.QueryRejected,
                    ReadError(content) ?? $"GreptimeDB 返回 HTTP {(int)response.StatusCode}。");
            }

            using var document = JsonDocument.Parse(content);
            return document.RootElement.TryGetProperty("output", out _)
                ? OperationResult<bool>.Success(true)
                : OperationResult<bool>.Failure(
                    BusinessCodes.QueryRejected,
                    ReadError(content) ?? "GreptimeDB 响应缺少 output。");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult<bool>.Failure(
                BusinessCodes.QueryRejected,
                "数据面操作超过执行时限。");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException)
        {
            logger.LogWarning(
                exception,
                "Greptime data-plane operation failed for database {Database}.",
                database);
            return OperationResult<bool>.Failure(
                BusinessCodes.QueryRejected,
                "GreptimeDB 数据面不可用。");
        }
    }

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

    [GeneratedRegex("^t_[a-z0-9_]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex DatabasePattern();
}

public sealed class AcceptingDataPlaneProvisioner : ITelemetryDataPlaneProvisioner
{
    public Task<OperationResult<DataPlaneStatus>> ProvisionAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default) =>
        CheckAsync(storageDatabase, cancellationToken);

    public Task<OperationResult<DataPlaneStatus>> CheckAsync(
        string storageDatabase,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<DataPlaneStatus>.Success(
            new DataPlaneStatus(
                true,
                [
                    new DataPlaneCheckStep("logs_table", true, "测试环境日志表可用。"),
                    new DataPlaneCheckStep("traces_table", true, "测试环境 Trace 表可用。"),
                ])));
}
