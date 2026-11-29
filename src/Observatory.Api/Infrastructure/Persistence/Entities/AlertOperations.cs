namespace Observatory.Api.Infrastructure.Persistence.Entities;

public sealed class AlertInstance
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RuleId { get; set; }
    public required string Status { get; set; }
    public double Value { get; set; }
    public required string Summary { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AlertSilence
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? RuleId { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class NotificationChannel
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public required string Type { get; set; }
    public required string ConfigJson { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class NotificationDelivery
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid AlertInstanceId { get; set; }
    public Guid? RuleId { get; set; }
    public Guid? ChannelId { get; set; }
    public required string Status { get; set; }
    public string? Error { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public string? GroupKey { get; set; }
    public Guid? GroupedIntoDeliveryId { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset AttemptedAt { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public DateTimeOffset? DeadLetteredAt { get; set; }
}
