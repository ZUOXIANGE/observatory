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

    public bool CanEditTenant(Guid tenantId) =>
        IsPlatformAdmin ||
        (TenantRoles?.TryGetValue(tenantId, out var role) == true &&
         (string.Equals(role, "TenantAdmin", StringComparison.OrdinalIgnoreCase) ||
          string.Equals(role, "TenantEditor", StringComparison.OrdinalIgnoreCase)));
}

public static class TenantRoleNames
{
    public const string Admin = "TenantAdmin";
    public const string Editor = "TenantEditor";
    public const string Viewer = "TenantViewer";

    public static readonly IReadOnlySet<string> Allowed =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Admin,
            Editor,
            Viewer,
        };

    public static string Normalize(string role) =>
        role switch
        {
            _ when string.Equals(role, Admin, StringComparison.OrdinalIgnoreCase) => Admin,
            _ when string.Equals(role, Editor, StringComparison.OrdinalIgnoreCase) => Editor,
            _ when string.Equals(role, Viewer, StringComparison.OrdinalIgnoreCase) => Viewer,
            _ => role.Trim(),
        };
}

public static class TenantAccessPolicy
{
    public static bool CanAccess(AuthenticatedUser user, Guid tenantId) =>
        user.IsPlatformAdmin || user.TenantIds.Contains(tenantId);
}
