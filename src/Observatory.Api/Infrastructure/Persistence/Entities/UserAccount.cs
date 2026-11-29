namespace Observatory.Api.Infrastructure.Persistence.Entities;

public sealed class UserAccount
{
    public Guid Id { get; set; }
    public required string UserName { get; set; }
    public required string NormalizedUserName { get; set; }
    public string? DisplayName { get; set; }
    public string? Email { get; set; }
    public required string PasswordHash { get; set; }
    public bool IsPlatformAdmin { get; set; }
    public int AccessFailedCount { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public int SecurityStamp { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

