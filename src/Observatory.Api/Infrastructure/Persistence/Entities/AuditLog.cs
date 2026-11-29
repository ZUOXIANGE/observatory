namespace Observatory.Api.Infrastructure.Persistence.Entities;

public sealed class AuditLog
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? UserId { get; set; }
    public required string Action { get; set; }
    public required string ResourceType { get; set; }
    public string? ResourceId { get; set; }
    public required string Outcome { get; set; }
    public string? TraceId { get; set; }
    public string? DetailJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

