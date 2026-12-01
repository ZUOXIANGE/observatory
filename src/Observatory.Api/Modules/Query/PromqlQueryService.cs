using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Query;

public sealed record PromqlQueryRequest(
    Guid TenantId,
    string Query,
    DateTimeOffset From,
    DateTimeOffset To,
    int StepSeconds = 60,
    int Limit = 1000);

public sealed class PromqlQueryService(
    HttpClient client,
    TelemetryOptions options,
    TenantAccessService tenantAccess,
    TenantQueryGate queryGate,
    AuditBuffer audit,
    PlatformMetrics metrics,
    TimeProvider clock,
    ILogger<PromqlQueryService> logger)
{
    public async Task<OperationResult<TelemetryQueryResult>> ExecuteAsync(
        AuthenticatedUser user,
        PromqlQueryRequest request,
        CancellationToken cancellationToken)
    {
        var tenant = await tenantAccess.ResolveAsync(user, request.TenantId, cancellationToken);
        if (!tenant.IsSuccess)
        {
            audit.Record(user.UserId, request.TenantId, "query.promql", "telemetry", "denied",
                Truncate(request.Query));
            return OperationResult<TelemetryQueryResult>.Failure(tenant.Code, tenant.Message);
        }

        var validation = Validate(request);
        if (!validation.IsSuccess)
        {
            audit.Record(user.UserId, request.TenantId, "query.promql", "telemetry", "rejected",
                Truncate(request.Query));
            return OperationResult<TelemetryQueryResult>.Failure(
                validation.Code,
                validation.Message);
        }

        var queryDecision = await queryGate.TryAcquireAsync(
            tenant.Value!.Tenant.Id,
            tenant.Value.Tenant.MaxConcurrentQueries,
            tenant.Value.Tenant.QueryRequestsPerSecond);
        if (queryDecision.Lease is null)
        {
            metrics.QueryCompleted("promql", "rate_limited", 0);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.RateLimited,
                queryDecision.Message!);
        }
        using var lease = queryDecision.Lease;

        var started = clock.GetTimestamp();
        var result = string.Equals(options.Driver, "Demo", StringComparison.OrdinalIgnoreCase)
            ? OperationResult<TelemetryQueryResult>.Success(DemoResult(request.Limit))
            : await QueryGreptimeAsync(
                tenant.Value!.Tenant.StorageDatabase,
                request,
                cancellationToken);
        metrics.QueryCompleted(
            "promql",
            result.IsSuccess ? "succeeded" : "failed",
            clock.GetElapsedTime(started).TotalMilliseconds);
        audit.Record(user.UserId, request.TenantId, "query.promql", "telemetry",
            result.IsSuccess ? "allowed" : "rejected", Truncate(request.Query));
        return result;
    }

    private async Task<OperationResult<TelemetryQueryResult>> QueryGreptimeAsync(
        string database,
        PromqlQueryRequest request,
        CancellationToken cancellationToken)
    {
        var step = Math.Max(15, Math.Min(request.StepSeconds, 3600));
        var endpoint = options.Endpoint.TrimEnd('/') +
                       "/v1/prometheus/api/v1/query_range" +
                       $"?db={Uri.EscapeDataString(database)}" +
                       $"&query={Uri.EscapeDataString(request.Query)}" +
                       $"&start={request.From.ToUnixTimeSeconds()}" +
                       $"&end={request.To.ToUnixTimeSeconds()}" +
                       $"&step={step}";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(options.CommandTimeoutSeconds, 3)));
            using var httpRequest = new HttpRequestMessage(HttpMethod.Get, endpoint);
            if (!string.IsNullOrWhiteSpace(options.Username))
            {
                var credentials = Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(
                        $"{options.Username}:{options.Password ?? string.Empty}"));
                httpRequest.Headers.Authorization =
                    new AuthenticationHeaderValue("Basic", credentials);
            }
            using var response = await client.SendAsync(httpRequest, timeout.Token);
            var content = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "GreptimeDB PromQL query failed with {StatusCode}: {Body}",
                    (int)response.StatusCode,
                    content);
                return OperationResult<TelemetryQueryResult>.Failure(
                    BusinessCodes.QueryRejected,
                    "PromQL 查询被遥测数据库拒绝。");
            }

            using var document = JsonDocument.Parse(content);
            var result = ParsePromql(
                document.RootElement,
                Math.Clamp(request.Limit, 1, 10_000));
            return OperationResult<TelemetryQueryResult>.Success(result);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "PromQL 查询超过执行时限。");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or InvalidOperationException)
        {
            logger.LogWarning(exception, "GreptimeDB PromQL query failed.");
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "PromQL 查询失败。");
        }
    }

    private static OperationResult<object> Validate(PromqlQueryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query) || request.Query.Length > 5000)
        {
            return OperationResult<object>.Failure(
                BusinessCodes.QueryShapeRequired,
                "PromQL 为空或超过长度限制。");
        }
        if (request.From >= request.To ||
            request.To - request.From > TimeSpan.FromDays(7))
        {
            return OperationResult<object>.Failure(
                BusinessCodes.QueryShapeRequired,
                "PromQL 时间范围必须有效且不能超过 7 天。");
        }
        if (request.From > DateTimeOffset.UtcNow.AddMinutes(5))
        {
            return OperationResult<object>.Failure(
                BusinessCodes.QueryShapeRequired,
                "PromQL 开始时间不能位于未来。");
        }
        return OperationResult<object>.Success(new object());
    }

    private static TelemetryQueryResult ParsePromql(JsonElement root, int limit)
    {
        if (!root.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("result", out var resultElement) ||
            resultElement.ValueKind != JsonValueKind.Array)
        {
            return new TelemetryQueryResult(
                "promql.query",
                ["timestamp", "value", "series"],
                [],
                false,
                root.TryGetProperty("error", out var error)
                    ? error.GetString()
                    : "PromQL 没有返回结果集。");
        }

        var rows = new List<IReadOnlyDictionary<string, object?>>();
        var hasNonFiniteValues = false;
        foreach (var series in resultElement.EnumerateArray())
        {
            var labels = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            if (series.TryGetProperty("metric", out var metric))
            {
                foreach (var label in metric.EnumerateObject())
                {
                    labels[label.Name] = label.Value.ValueKind == JsonValueKind.String
                        ? label.Value.GetString()
                        : label.Value.GetRawText();
                }
            }

            var values = ReadValues(series, "values");
            foreach (var (timestamp, value) in values)
            {
                var finiteValue = double.IsFinite(value);
                hasNonFiniteValues |= !finiteValue;
                var row = new Dictionary<string, object?>(labels, StringComparer.OrdinalIgnoreCase)
                {
                    ["timestamp"] = DateTimeOffset
                        .FromUnixTimeMilliseconds((long)(timestamp * 1000))
                        .UtcDateTime,
                    ["value"] = finiteValue ? value : null,
                    ["series"] = string.Join(",",
                        labels.Select(item => $"{item.Key}={item.Value}")),
                };
                rows.Add(row);
                if (rows.Count >= limit)
                {
                    return new TelemetryQueryResult(
                        "promql.query",
                        ["timestamp", "value", "series"],
                        rows,
                        true,
                        hasNonFiniteValues
                            ? "PromQL 结果已按行数上限截断，非有限数值已置空。"
                            : "PromQL 结果已按行数上限截断。");
                }
            }
        }

        return new TelemetryQueryResult(
            "promql.query",
            ["timestamp", "value", "series"],
            rows,
            false,
            hasNonFiniteValues ? "PromQL 非有限数值已置空。" : null);
    }

    private static IReadOnlyList<(double Timestamp, double Value)> ReadValues(
        JsonElement series,
        string property)
    {
        if (series.TryGetProperty(property, out var values) &&
            values.ValueKind == JsonValueKind.Array)
        {
            return values.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 2)
                .Select(item => (
                    item[0].GetDouble(),
                    ParseDouble(item[1])))
                .ToList();
        }
        if (series.TryGetProperty("value", out var value) &&
            value.ValueKind == JsonValueKind.Array &&
            value.GetArrayLength() >= 2)
        {
            return [(value[0].GetDouble(), ParseDouble(value[1]))];
        }
        return [];
    }

    private static double ParseDouble(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : double.TryParse(
                value.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed)
                ? parsed
                : double.NaN;

    private static TelemetryQueryResult DemoResult(int limit)
    {
        var now = DateTimeOffset.UtcNow;
        var count = Math.Min(24, Math.Max(1, limit));
        var rows = Enumerable.Range(0, count)
            .Select(index => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            {
                ["timestamp"] = now.AddMinutes(-(count - index) * 5).UtcDateTime,
                ["value"] = 18 + Math.Sin(index / 3.0) * 4,
                ["series"] = "__name__=demo_requests_total",
                ["__name__"] = "demo_requests_total",
            })
            .ToList();
        return new TelemetryQueryResult(
            "promql.query",
            ["timestamp", "value", "series", "__name__"],
            rows,
            false,
            "Demo PromQL data.");
    }

    private static string Truncate(string value) =>
        value.Length <= 200 ? value : value[..200];
}
