namespace Observatory.Api.Infrastructure.Persistence.Entities;

public sealed class Incident
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public required string Severity { get; set; }
    public string Priority { get; set; } = "P3";
    public required string Status { get; set; }
    public required string Source { get; set; }
    public required string LabelsJson { get; set; }
    public Guid? AssigneeUserId { get; set; }
    public Guid? MergedIntoIncidentId { get; set; }
    public string? ClosedReason { get; set; }
    public string? Postmortem { get; set; }
    public Guid CreatedByUserId { get; set; }
    public Guid? AcknowledgedByUserId { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public List<IncidentEvent> Events { get; set; } = [];
    public List<IncidentWatcher> Watchers { get; set; } = [];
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

public sealed class IncidentWatcher
{
    public Guid IncidentId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
