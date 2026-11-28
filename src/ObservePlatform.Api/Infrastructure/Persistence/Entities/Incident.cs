namespace ObservePlatform.Api.Infrastructure.Persistence.Entities;

public sealed class Incident
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public required string Severity { get; set; }
    public required string Status { get; set; }
    public required string Source { get; set; }
    public required string LabelsJson { get; set; }
    public Guid CreatedByUserId { get; set; }
    public Guid? AcknowledgedByUserId { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public List<IncidentEvent> Events { get; set; } = [];
}

public sealed class IncidentEvent
{
    public long Id { get; set; }
    public Guid IncidentId { get; set; }
    public required string EventType { get; set; }
    public required string Message { get; set; }
    public Guid ActorUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
