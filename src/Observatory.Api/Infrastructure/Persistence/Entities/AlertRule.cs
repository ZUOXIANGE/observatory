namespace Observatory.Api.Infrastructure.Persistence.Entities;

public sealed class AlertRule
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public required string QueryTemplateId { get; set; }
    public required string VariablesJson { get; set; }
    public required string Severity { get; set; }
    public int PeriodSeconds { get; set; }
    public string? QuerySql { get; set; }
    public string Comparison { get; set; } = "gt";
    public double Threshold { get; set; }
    public int ForSeconds { get; set; }
    public int RepeatIntervalSeconds { get; set; } = 300;
    public bool NotifyOnResolve { get; set; } = true;
    public string NoDataPolicy { get; set; } = "notify";
    public string State { get; set; } = "ok";
    public DateTimeOffset? StateChangedAt { get; set; }
    public DateTimeOffset? LastEvaluatedAt { get; set; }
    public double? LastValue { get; set; }
    public string? LastError { get; set; }
    public string NotificationChannelsJson { get; set; } = "[]";
    public string LabelsJson { get; set; } = "{}";
    public bool Enabled { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

