using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Dashboard;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.IntegrationTests.Api;

public sealed class DashboardFlowTests
{
    [Fact]
    public async Task Tenant_admin_can_create_and_list_a_dashboard()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedTenantAdminAsync(factory);
        await AuthenticateAsync(client);

        var create = await client.PostAsJsonAsync(
            "/api/v1/dashboards",
            new CreateDashboardRequest(
                tenantId,
                "Service overview",
                """{"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"labels":{"observe.folder":"SRE"}},"spec":{"panels":[]}}"""),
            TestContext.Current.CancellationToken);
        var created = await create.Content.ReadFromJsonAsync<ApiEnvelope<DashboardSummary>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, created!.Code);
        var list = await client.GetAsync(
            $"/api/v1/dashboards?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        var listBody = await list.Content.ReadFromJsonAsync<ApiEnvelope<DashboardSummary[]>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, listBody!.Code);
        Assert.Single(listBody.Data!);
        Assert.Equal("Service overview", listBody.Data![0].Name);
        Assert.Equal("SRE", listBody.Data![0].Folder);
    }

    private static async Task<Guid> SeedTenantAdminAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Dashboard Tenant",
            Slug = $"dashboard-{Guid.NewGuid():N}"[..20],
            StorageDatabase = $"t_{Guid.NewGuid():N}"[..14],
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "dashboard-admin",
            NormalizedUserName = "DASHBOARD-ADMIN",
            PasswordHash = new Argon2PasswordHasher().Hash(ApiWebApplicationFactory.AdminPassword),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Tenants.Add(tenant);
        db.Users.Add(user);
        db.RoleBindings.Add(new RoleBinding
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TenantId = tenant.Id,
            Role = "TenantAdmin",
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return tenant.Id;
    }

    private static async Task AuthenticateAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("dashboard-admin", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!.Data!.AccessToken);
    }
}
