namespace ObservePlatform.Api.Infrastructure.Persistence.Entities;

public sealed class AlertRule
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public required string QueryTemplateId { get; set; }
    public required string VariablesJson { get; set; }
    public required string Severity { get; set; }
    public int PeriodSeconds { get; set; }
    public bool Enabled { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

