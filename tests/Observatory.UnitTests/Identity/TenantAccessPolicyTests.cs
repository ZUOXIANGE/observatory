using Observatory.Api.Modules.Identity;

namespace Observatory.UnitTests.Identity;

public sealed class TenantAccessPolicyTests
{
    private static readonly int TenantA = 1;
    private static readonly int TenantB = 2;

    [Fact]
    public void Tenant_user_can_access_an_assigned_tenant()
    {
        var user = new AuthenticatedUser(Guid.NewGuid(), false, new HashSet<int> { TenantA });

        Assert.True(TenantAccessPolicy.CanAccess(user, TenantA));
    }

    [Fact]
    public void Tenant_user_cannot_access_another_tenant()
    {
        var user = new AuthenticatedUser(Guid.NewGuid(), false, new HashSet<int> { TenantA });

        Assert.False(TenantAccessPolicy.CanAccess(user, TenantB));
    }

    [Fact]
    public void Platform_admin_can_switch_to_any_tenant()
    {
        var admin = new AuthenticatedUser(Guid.NewGuid(), true, new HashSet<int>());

        Assert.True(TenantAccessPolicy.CanAccess(admin, TenantB));
    }
}
