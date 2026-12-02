using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Ingestion;
using Observatory.Api.Modules.Query;

namespace Observatory.Api.Modules.Tenancy;

public sealed record TenantQuotaEvaluation(string Status, string? Message);

public static class TenantQuotaEvaluator
{
    public static TenantQuotaEvaluation Evaluate(
        Infrastructure.Persistence.Entities.Tenant tenant,
        TenantUsageSnapshot usage)
    {
        if (!tenant.QuotaEnforcementEnabled)
        {
            return new TenantQuotaEvaluation("disabled", "配额治理已关闭。");
        }

        var checks = new[]
        {
            Check(
                "写入速率",
                usage.IngestRowsPerSecond,
                tenant.IngestRowsPerSecondLimit,
                "rows/s"),
            Check(
                "24 小时写入量",
                usage.DailyIngestRows,
                tenant.DailyIngestRowsLimit,
                "rows"),
            Check(
                "存储占用",
                usage.StorageBytes,
                tenant.StorageBytesLimit,
                "bytes"),
            Check(
                "指标 series",
                usage.MetricSeries,
                tenant.MetricSeriesLimit,
                "series"),
        };
        var highest = checks.MaxBy(item => item.Ratio)!;
        if (!usage.MetricSeriesComplete)
        {
            return new TenantQuotaEvaluation(
                "exceeded",
                "指标表数量超过自动探测上限，无法证明 series 用量仍在预算内。");
        }

        if (highest.Ratio > 1)
        {
            return new TenantQuotaEvaluation(
                "exceeded",
                $"{highest.Label}已使用 {FormatPercent(highest.Ratio)}（{highest.Value} / {highest.Limit} {highest.Unit}），写入将进入隔离队列。");
        }

        if (highest.Ratio >= 0.8)
        {
            return new TenantQuotaEvaluation(
                "warning",
                $"{highest.Label}已使用 {FormatPercent(highest.Ratio)}（{highest.Value} / {highest.Limit} {highest.Unit}）。");
        }

        return new TenantQuotaEvaluation(
            "normal",
            $"最高用量为 {highest.Label} {FormatPercent(highest.Ratio)}。");
    }

    private static QuotaCheck Check(
        string label,
        double value,
        double limit,
        string unit) =>
        new(
            label,
            Math.Max(0, limit) <= 0 ? double.PositiveInfinity : value / limit,
            Math.Round(value, 2).ToString(CultureInfo.InvariantCulture),
            Math.Round(limit, 2).ToString(CultureInfo.InvariantCulture),
            unit);

    private static string FormatPercent(double ratio) =>
        (ratio * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private sealed record QuotaCheck(
        string Label,
        double Ratio,
        string Value,
        string Limit,
        string Unit);
}

[RegisterScoped]
public sealed class TenantQuotaService(
    PlatformDbContext db,
    ITenantUsageProbe usageProbe,
    CollectorConfigVersionService configVersions,
    AuditBuffer audit,
    PlatformMetrics metrics,
    TimeProvider clock,
    ILogger<TenantQuotaService> logger)
{
    public async Task<OperationResult<Infrastructure.Persistence.Entities.Tenant>>
        RefreshAsync(
            Guid tenantId,
            Guid actorUserId,
            bool publishCollectorConfig,
            CancellationToken cancellationToken)
    {
        using var activity = PlatformActivitySource.Start(
            "tenant.quota.evaluate",
            "tenant.quota.evaluate",
            tenantId.ToString());
        var tenant = await db.Tenants.SingleOrDefaultAsync(
            item => item.Id == tenantId,
            cancellationToken);
        if (tenant is null)
        {
            PlatformActivitySource.Complete(activity, "not_found");
            return OperationResult<Infrastructure.Persistence.Entities.Tenant>.Failure(
                BusinessCodes.NotFound,
                "租户不存在。");
        }

        var before = tenant.QuotaStatus;
        var result = await usageProbe.ProbeAsync(
            tenant.StorageDatabase,
            cancellationToken);
        if (!result.IsSuccess)
        {
            PlatformActivitySource.Complete(activity, "unknown");
            tenant.QuotaStatus = "unknown";
            tenant.QuotaMessage = result.Message;
            tenant.UsageUpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            metrics.TenantQuotaEvaluated("unknown");
            logger.LogWarning(
                "Tenant quota probe failed for {TenantId}: {Message}",
                tenant.Id,
                result.Message);
            return OperationResult<Infrastructure.Persistence.Entities.Tenant>.Failure(
                result.Code,
                result.Message,
                tenant);
        }

        var usage = result.Value!;
        tenant.ObservedIngestRowsPerSecond = usage.IngestRowsPerSecond;
        tenant.ObservedDailyIngestRows = usage.DailyIngestRows;
        tenant.ObservedStorageBytes = usage.StorageBytes;
        tenant.ObservedMetricSeries = usage.MetricSeries;
        tenant.UsageUpdatedAt = clock.GetUtcNow();
        var evaluation = TenantQuotaEvaluator.Evaluate(tenant, usage);
        tenant.QuotaStatus = evaluation.Status;
        tenant.QuotaMessage = evaluation.Message;
        await db.SaveChangesAsync(cancellationToken);
        metrics.TenantQuotaEvaluated(evaluation.Status);
        activity?.SetTag("quota.status", evaluation.Status);
        PlatformActivitySource.Complete(activity, evaluation.Status);

        if (before != evaluation.Status)
        {
            audit.Record(
                actorUserId,
                tenant.Id,
                "tenant.quota.evaluate",
                "tenant",
                evaluation.Status == "exceeded" ? "throttled" : "allowed",
                evaluation.Message);
        }

        if (publishCollectorConfig && before != evaluation.Status)
        {
            var published = await configVersions.PublishCurrentAsync(
                actorUserId,
                cancellationToken);
            if (!published.IsSuccess)
            {
                PlatformActivitySource.Complete(activity, "partially_succeeded");
                return OperationResult<Infrastructure.Persistence.Entities.Tenant>.Failure(
                    published.Code,
                    $"用量已更新，但 Collector 配置发布失败：{published.Message}",
                    tenant);
            }
        }

        return OperationResult<Infrastructure.Persistence.Entities.Tenant>.Success(tenant);
    }

    public async Task RefreshAllAsync(CancellationToken cancellationToken)
    {
        var tenantIds = await db.Tenants
            .AsNoTracking()
            .Where(item =>
                item.IsActive &&
                item.ProvisioningStatus == "ready" &&
                item.QuotaEnforcementEnabled)
            .OrderBy(item => item.Id)
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);
        var changed = false;
        foreach (var tenantId in tenantIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var before = await db.Tenants
                .AsNoTracking()
                .Where(item => item.Id == tenantId)
                .Select(item => item.QuotaStatus)
                .SingleAsync(cancellationToken);
            try
            {
                var result = await RefreshAsync(
                    tenantId,
                    Guid.Empty,
                    publishCollectorConfig: false,
                    cancellationToken);
                if (!result.IsSuccess)
                {
                    continue;
                }

                changed |= before != result.Value!.QuotaStatus;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(
                    exception,
                    "Tenant quota reconciliation failed for {TenantId}.",
                    tenantId);
            }
        }

        if (!changed)
        {
            return;
        }

        var published = await configVersions.PublishCurrentAsync(
            Guid.Empty,
            cancellationToken);
        if (!published.IsSuccess)
        {
            logger.LogError(
                "Collector config publication after quota reconciliation failed: {Message}",
                published.Message);
        }
    }
}

public sealed class TenantQuotaReconcilerHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<TelemetryOptions> telemetryOptions,
    ILogger<TenantQuotaReconcilerHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(
            Math.Max(5, telemetryOptions.Value.UsageProbeIntervalMinutes));
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var quota = scope.ServiceProvider.GetRequiredService<TenantQuotaService>();
                await quota.RefreshAllAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Tenant quota reconciliation cycle failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
