using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.UnitTests.Identity;

public sealed class TenantAccessPolicyTests
{
    private static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Tenant_user_can_access_an_assigned_tenant()
    {
        var user = new AuthenticatedUser(Guid.NewGuid(), false, new HashSet<Guid> { TenantA });

        Assert.True(TenantAccessPolicy.CanAccess(user, TenantA));
    }

    [Fact]
    public void Tenant_user_cannot_access_another_tenant()
    {
        var user = new AuthenticatedUser(Guid.NewGuid(), false, new HashSet<Guid> { TenantA });

        Assert.False(TenantAccessPolicy.CanAccess(user, TenantB));
    }

    [Fact]
    public void Platform_admin_can_switch_to_any_tenant()
    {
        var admin = new AuthenticatedUser(Guid.NewGuid(), true, new HashSet<Guid>());

        Assert.True(TenantAccessPolicy.CanAccess(admin, TenantB));
    }
}
