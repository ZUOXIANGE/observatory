using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Modules.Query;

namespace Observatory.Api.Infrastructure.Observability;

public sealed record ReadinessCheck(string Name, bool Ready, string Message);

public sealed record ReadinessReport(
    bool Ready,
    IReadOnlyList<ReadinessCheck> Checks);

[RegisterScoped]
public sealed class PlatformReadinessService(
    PlatformDbContext db,
    IHttpClientFactory httpClientFactory,
    TelemetryOptions telemetry,
    PlatformMetrics metrics)
{
    public async Task<ReadinessReport> CheckAsync(CancellationToken cancellationToken)
    {
        var checks = new List<ReadinessCheck>();
        try
        {
            var platformReady = await db.Database.CanConnectAsync(cancellationToken);
            checks.Add(new ReadinessCheck(
                "postgres",
                platformReady,
                platformReady ? "平台元数据数据库可连接。" : "平台元数据数据库不可连接。"));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            checks.Add(new ReadinessCheck(
                "postgres",
                false,
                "平台元数据数据库不可连接。"));
        }

        metrics.SetDependencyHealth("postgres", checks[^1].Ready);

        if (string.Equals(telemetry.Driver, "Demo", StringComparison.OrdinalIgnoreCase))
        {
            checks.Add(new ReadinessCheck(
                "greptimedb",
                true,
                "Demo 查询驱动不需要遥测数据库。"));
        }
        else
        {
            try
            {
                var client = httpClientFactory.CreateClient("platform-readiness");
                using var timeout =
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                using var response = await client.GetAsync(
                    telemetry.Endpoint.TrimEnd('/') + "/health",
                    timeout.Token);
                checks.Add(new ReadinessCheck(
                    "greptimedb",
                    response.IsSuccessStatusCode,
                    response.IsSuccessStatusCode
                        ? "GreptimeDB 健康检查通过。"
                        : $"GreptimeDB 返回 HTTP {(int)response.StatusCode}。"));
            }
            catch (Exception exception) when (
                exception is HttpRequestException or OperationCanceledException)
            {
                checks.Add(new ReadinessCheck(
                    "greptimedb",
                    false,
                    "GreptimeDB 健康检查失败。"));
            }
        }

        metrics.SetDependencyHealth("greptimedb", checks[^1].Ready);

        return new ReadinessReport(
            checks.All(item => item.Ready),
            checks);
    }
}
