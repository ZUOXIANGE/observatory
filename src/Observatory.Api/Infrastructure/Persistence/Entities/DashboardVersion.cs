namespace Observatory.Api.Infrastructure.Persistence.Entities;

public sealed class DashboardVersion
{
    public Guid Id { get; set; }
    public Guid DashboardId { get; set; }
    public int Version { get; set; }
    public required string Name { get; set; }
    public required string DefinitionJson { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string? ChangeSummary { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
