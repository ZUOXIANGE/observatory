namespace ObservePlatform.Api.Infrastructure.Persistence.Entities;

public sealed class RoleBinding
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid TenantId { get; set; }
    public required string Role { get; set; }
}

