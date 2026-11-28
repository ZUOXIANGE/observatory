namespace ObservePlatform.Api.Modules.Identity;

public sealed record AuthenticatedUser(
    Guid UserId,
    bool IsPlatformAdmin,
    IReadOnlySet<Guid> TenantIds,
    IReadOnlyDictionary<Guid, string>? TenantRoles = null)
{
    public bool CanWriteTenant(Guid tenantId) =>
        IsPlatformAdmin ||
        (TenantRoles?.TryGetValue(tenantId, out var role) == true &&
         string.Equals(role, "TenantAdmin", StringComparison.OrdinalIgnoreCase));
}

public static class TenantAccessPolicy
{
    public static bool CanAccess(AuthenticatedUser user, Guid tenantId) =>
        user.IsPlatformAdmin || user.TenantIds.Contains(tenantId);
}
