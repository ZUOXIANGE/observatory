namespace ObservePlatform.Api.Modules.Identity;

public sealed record AuthSession(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset AccessTokenExpiresAt,
    DateTimeOffset RefreshTokenExpiresAt);

public sealed record LoginRequest(string UserName, string Password);

public sealed record RefreshRequest(string RefreshToken);

public sealed record SessionUserResponse(
    Guid UserId,
    string UserName,
    bool IsPlatformAdmin,
    IReadOnlyList<Guid> TenantIds);

