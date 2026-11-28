namespace ObservePlatform.Api.Infrastructure.Persistence.Entities;

public sealed class Tenant
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public required string StorageDatabase { get; set; }
    public bool IsActive { get; set; } = true;
    public int TraceSamplePercent { get; set; } = 15;
    public DateTimeOffset CreatedAt { get; set; }
}

