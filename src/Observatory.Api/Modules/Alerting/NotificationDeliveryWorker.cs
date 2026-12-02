using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;

namespace Observatory.Api.Modules.Alerting;

public sealed class NotificationDeliveryWorker(
    IServiceScopeFactory scopeFactory,
    PlatformMetrics metrics,
    TimeProvider clock,
    ILogger<NotificationDeliveryWorker> logger) : BackgroundService
{
    private const int MaximumAttempts = 5;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Alert notification delivery batch failed.");
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken))
            {
                break;
            }
        }
    }

    private async Task ProcessBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<AlertEvaluationService>();
        var now = clock.GetUtcNow();
        var staleBefore = now.AddMinutes(-5);
        await db.NotificationDeliveries
            .Where(item =>
                item.Status == "sending" &&
                item.AttemptedAt < staleBefore)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.Status, "pending")
                    .SetProperty(item => item.NextAttemptAt, now),
                cancellationToken);

        var dueCandidates = await db.NotificationDeliveries
            .AsNoTracking()
            .Where(item =>
                item.Status == "pending" &&
                item.NextAttemptAt != null &&
                item.NextAttemptAt <= now)
            .OrderBy(item => item.NextAttemptAt)
            .ThenBy(item => item.AttemptedAt)
            .Take(400)
            .Select(item => new
            {
                item.GroupKey,
                item.ChannelId,
            })
            .ToListAsync(cancellationToken);
        if (dueCandidates.Count == 0)
        {
            return;
        }

        foreach (var group in dueCandidates.GroupBy(item => new
        {
            item.GroupKey,
            item.ChannelId,
        }))
        {
            var claimed = await db.NotificationDeliveries
                .Where(item =>
                    item.Status == "pending" &&
                    item.NextAttemptAt != null &&
                    item.NextAttemptAt <= now &&
                    item.GroupKey == group.Key.GroupKey &&
                    item.ChannelId == group.Key.ChannelId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(item => item.Status, "sending")
                        .SetProperty(item => item.AttemptedAt, now)
                        .SetProperty(item => item.NextAttemptAt, (DateTimeOffset?)null),
                    cancellationToken);
            if (claimed == 0)
            {
                continue;
            }

            var deliveries = await db.NotificationDeliveries
                .Where(item =>
                    item.Status == "sending" &&
                    item.AttemptedAt == now &&
                    item.GroupKey == group.Key.GroupKey &&
                    item.ChannelId == group.Key.ChannelId)
                .OrderBy(item => item.NextAttemptAt)
                .ThenBy(item => item.AttemptedAt)
                .ThenBy(item => item.Id)
                .ToListAsync(cancellationToken);
            if (deliveries.Count == 0)
            {
                continue;
            }

            var primary = deliveries[0];
            var channel = primary.ChannelId is null
                ? null
                : await db.NotificationChannels
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        item => item.Id == primary.ChannelId,
                        cancellationToken);
            if (channel is null || !channel.Enabled)
            {
                foreach (var delivery in deliveries)
                {
                    delivery.Status = "dead_letter";
                    delivery.Error = "通知渠道已停用或不存在。";
                    delivery.DeadLetteredAt = now;
                    delivery.NextAttemptAt = null;
                }
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            var throttle = ReadThrottle(channel.ConfigJson);
            if (throttle > TimeSpan.Zero)
            {
                var threshold = now - throttle;
                var recentlySent = await db.NotificationDeliveries
                    .AnyAsync(
                        item =>
                            item.ChannelId == channel.Id &&
                            item.Status == "sent" &&
                            item.DeliveredAt != null &&
                            item.DeliveredAt > threshold,
                        cancellationToken);
                if (recentlySent)
                {
                    foreach (var delivery in deliveries)
                    {
                        delivery.Status = "pending";
                        delivery.NextAttemptAt = now.Add(throttle);
                    }
                    await db.SaveChangesAsync(cancellationToken);
                    continue;
                }
            }

            foreach (var grouped in deliveries.Skip(1))
            {
                grouped.Status = "grouped";
                grouped.GroupedIntoDeliveryId = primary.Id;
                grouped.NextAttemptAt = null;
            }
            await db.SaveChangesAsync(cancellationToken);
            using var activity = PlatformActivitySource.Start(
                "notification.deliver",
                "notification.deliver",
                primary.TenantId.ToString());
            activity?.SetTag("notification.channel", channel.Type);
            activity?.SetTag("notification.delivery_id", primary.Id);
            try
            {
                await dispatcher.SendDeliveryAsync(primary.Id, cancellationToken);
                primary.Status = "sent";
                primary.Error = null;
                primary.DeliveredAt = clock.GetUtcNow();
                foreach (var grouped in deliveries.Skip(1))
                {
                    grouped.GroupedIntoDeliveryId = primary.Id;
                }
                metrics.NotificationDelivered(channel.Type, "sent");
                PlatformActivitySource.Complete(activity, "succeeded");
            }
            catch (Exception exception) when (
                exception is HttpRequestException or
                JsonException or
                InvalidOperationException or
                System.Net.Mail.SmtpException)
            {
                primary.AttemptCount++;
                primary.Error = exception.Message.Length > 1000
                    ? exception.Message[..1000]
                    : exception.Message;
                if (primary.AttemptCount >= MaximumAttempts)
                {
                    primary.Status = "dead_letter";
                    primary.DeadLetteredAt = clock.GetUtcNow();
                    primary.NextAttemptAt = null;
                }
                else
                {
                    primary.Status = "pending";
                    var delaySeconds = Math.Min(
                        300,
                        5 * (int)Math.Pow(2, primary.AttemptCount - 1));
                    primary.NextAttemptAt = clock.GetUtcNow().AddSeconds(delaySeconds);
                }
                logger.LogWarning(
                    exception,
                    "Notification delivery {DeliveryId} failed on attempt {Attempt}.",
                    primary.Id,
                    primary.AttemptCount);
                metrics.NotificationDelivered(channel.Type, primary.Status);
                PlatformActivitySource.Fail(activity, exception);
            }
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static TimeSpan ReadThrottle(string configJson)
    {
        try
        {
            using var document = JsonDocument.Parse(configJson);
            if (document.RootElement.TryGetProperty("minIntervalSeconds", out var value) &&
                value.TryGetInt32(out var seconds))
            {
                return TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 3600));
            }
        }
        catch (JsonException)
        {
        }
        return TimeSpan.Zero;
    }
}
