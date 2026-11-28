namespace ObservePlatform.Api.Infrastructure.Persistence.Entities;

public sealed class IngestionConfigVersion
{
    public Guid Id { get; set; }
    public int Version { get; set; }
    public required string Content { get; set; }
    public required string Checksum { get; set; }
    public required string Status { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

