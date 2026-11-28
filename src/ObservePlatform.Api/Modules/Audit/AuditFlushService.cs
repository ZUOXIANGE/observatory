using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;

namespace ObservePlatform.Api.Modules.Audit;

public sealed class AuditFlushService(
    AuditBuffer buffer,
    IServiceScopeFactory scopeFactory,
    ILogger<AuditFlushService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var entry in buffer.Reader.ReadAllAsync(stoppingToken))
        {
            var batch = new List<AuditEntry> { entry };
            while (batch.Count < 100 && buffer.Reader.TryRead(out var next))
            {
                batch.Add(next);
            }

            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
                db.AuditLogs.AddRange(batch.Select(item => new AuditLog
                {
                    UserId = item.UserId,
                    TenantId = item.TenantId,
                    Action = item.Action,
                    ResourceType = item.ResourceType,
                    Outcome = item.Outcome,
                    DetailJson = item.Detail is null
                        ? null
                        : System.Text.Json.JsonSerializer.Serialize(new { detail = item.Detail }),
                    CreatedAt = item.CreatedAt,
                }));
                await db.SaveChangesAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "审计日志批量写入失败，丢弃 {Count} 条记录。", batch.Count);
            }
        }
    }
}
