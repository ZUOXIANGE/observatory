using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;

namespace Observatory.Api.Modules.Audit;

public sealed class AuditFlushService(
    AuditBuffer buffer,
    IServiceScopeFactory scopeFactory,
    AuditOptions options,
    PlatformMetrics metrics,
    ILogger<AuditFlushService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var batch = buffer.ReadBatch(Math.Clamp(options.FlushBatchSize, 1, 500));
            if (batch.Count == 0)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(
                        Math.Clamp(options.RetryDelayMilliseconds, 100, 60_000)),
                    stoppingToken);
                continue;
            }

            using var activity = PlatformActivitySource.Start(
                "audit.flush",
                "audit.flush");
            activity?.SetTag("audit.batch_size", batch.Count);
            var started = Stopwatch.GetTimestamp();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
                var eventIds = batch.Select(item => item.Entry.EventId).ToArray();
                var existing = (await db.AuditLogs
                    .Where(item => eventIds.Contains(item.EventId))
                    .Select(item => item.EventId)
                    .ToListAsync(stoppingToken))
                    .ToHashSet();
                db.AuditLogs.AddRange(batch
                    .Where(item => !existing.Contains(item.Entry.EventId))
                    .Select(item => new AuditLog
                    {
                        EventId = item.Entry.EventId,
                        UserId = item.Entry.UserId,
                        TenantId = item.Entry.TenantId,
                        Action = item.Entry.Action,
                        ResourceType = item.Entry.ResourceType,
                        Outcome = item.Entry.Outcome,
                        DetailJson = item.Entry.Detail is null
                        ? null
                        : System.Text.Json.JsonSerializer.Serialize(
                            new { detail = item.Entry.Detail }),
                        CreatedAt = item.Entry.CreatedAt,
                    }));
                await db.SaveChangesAsync(stoppingToken);
                buffer.Acknowledge(batch);
                metrics.AuditFlushCompleted(
                    batch.Count,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                PlatformActivitySource.Complete(activity, "succeeded");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                PlatformActivitySource.Complete(activity, "failed");
                metrics.AuditFlushFailed();
                logger.LogWarning(
                    exception,
                    "审计日志批量写入失败，保留 {Count} 条记录等待重试。",
                    batch.Count);
                await Task.Delay(
                    TimeSpan.FromMilliseconds(
                        Math.Clamp(options.RetryDelayMilliseconds, 100, 60_000)),
                    stoppingToken);
            }
        }
    }
}
