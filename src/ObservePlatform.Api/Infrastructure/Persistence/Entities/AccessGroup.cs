namespace ObservePlatform.Api.Infrastructure.Persistence.Entities;

public sealed class AccessGroup
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public required string Role { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<AccessGroupMember> Members { get; set; } = [];
}

public sealed class AccessGroupMember
{
    public Guid GroupId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
