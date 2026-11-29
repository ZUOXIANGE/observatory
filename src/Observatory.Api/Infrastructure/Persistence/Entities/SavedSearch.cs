namespace Observatory.Api.Infrastructure.Persistence.Entities;

public sealed class SavedSearch
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public required string Signal { get; set; }
    public required string DefinitionJson { get; set; }
    public string Visibility { get; set; } = "private";
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
