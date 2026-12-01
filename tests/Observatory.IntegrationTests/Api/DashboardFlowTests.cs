using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Dashboard;
using Observatory.Api.Modules.Identity;

namespace Observatory.IntegrationTests.Api;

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
                """{"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"name":"service-overview","labels":{"observatory.folder":"SRE"}},"spec":{"panels":[]}}"""),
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

    [Fact]
    public async Task Dashboard_versions_can_be_compared_and_rolled_back()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedTenantAdminAsync(factory);
        await AuthenticateAsync(client);

        var create = await client.PostAsJsonAsync(
            "/api/v1/dashboards",
            new CreateDashboardRequest(
                tenantId,
                "Versioned dashboard",
                """{"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"name":"versioned-dashboard"},"spec":{"panels":[]}}"""),
            TestContext.Current.CancellationToken);
        var created = await create.Content.ReadFromJsonAsync<ApiEnvelope<DashboardSummary>>(
            TestContext.Current.CancellationToken);

        var updated = await client.PutAsJsonAsync(
            $"/api/v1/dashboards/{created!.Data!.Id}",
            new UpdateDashboardRequest(
                tenantId,
                "Versioned dashboard",
                """{"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"name":"versioned-dashboard"},"spec":{"panels":[{"id":"p1","title":"Errors","type":"stat","sql":"SELECT 1","queries":[],"formula":"","layout":{"x":0,"y":0,"w":6,"h":4}}]}}""",
                1),
            TestContext.Current.CancellationToken);
        var updatedBody = await updated.Content.ReadFromJsonAsync<ApiEnvelope<DashboardSummary>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(2, updatedBody!.Data!.Version);

        var versions = await client.GetFromJsonAsync<ApiEnvelope<DashboardVersionSummary[]>>(
            $"/api/v1/dashboards/{created.Data.Id}/versions?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        Assert.Equal(
            new[] { 2, 1 },
            versions!.Data!.Select(item => item.Version).ToArray());

        var diff = await client.GetFromJsonAsync<ApiEnvelope<DashboardDiffLine[]>>(
            $"/api/v1/dashboards/{created.Data.Id}/diff?tenantId={tenantId}&from=1&to=2",
            TestContext.Current.CancellationToken);
        Assert.Contains(diff!.Data!, line => line.Kind == "added" && line.Text.Contains("Errors"));

        var rollback = await client.PostAsync(
            $"/api/v1/dashboards/{created.Data.Id}/rollback/1?tenantId={tenantId}",
            null,
            TestContext.Current.CancellationToken);
        var rolledBack = await rollback.Content.ReadFromJsonAsync<ApiEnvelope<DashboardDetail>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(3, rolledBack!.Data!.Version);
        Assert.DoesNotContain("Errors", rolledBack.Data.DefinitionJson);
    }

    [Fact]
    public async Task Dashboard_update_rejects_invalid_name()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedTenantAdminAsync(factory);
        await AuthenticateAsync(client);

        var create = await client.PostAsJsonAsync(
            "/api/v1/dashboards",
            new CreateDashboardRequest(
                tenantId,
                "Valid dashboard",
                """{"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"name":"valid-dashboard"},"spec":{"panels":[]}}"""),
            TestContext.Current.CancellationToken);
        var created = await create.Content.ReadFromJsonAsync<ApiEnvelope<DashboardSummary>>(
            TestContext.Current.CancellationToken);

        var update = await client.PutAsJsonAsync(
            $"/api/v1/dashboards/{created!.Data!.Id}",
            new UpdateDashboardRequest(
                tenantId,
                " ",
                """{"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"name":"valid-dashboard"},"spec":{"panels":[]}}""",
                1),
            TestContext.Current.CancellationToken);
        var body = await update.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.InvalidRequest, body!.Code);
    }

    [Fact]
    public async Task Concurrent_dashboard_updates_only_commit_once()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedTenantAdminAsync(factory);
        await AuthenticateAsync(client);

        var create = await client.PostAsJsonAsync(
            "/api/v1/dashboards",
            new CreateDashboardRequest(
                tenantId,
                "Concurrent dashboard",
                """{"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"name":"concurrent-dashboard"},"spec":{"panels":[]}}"""),
            TestContext.Current.CancellationToken);
        var created = await create.Content.ReadFromJsonAsync<ApiEnvelope<DashboardSummary>>(
            TestContext.Current.CancellationToken);
        var request = new UpdateDashboardRequest(
            tenantId,
            "Concurrent dashboard",
            """{"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"name":"concurrent-dashboard"},"spec":{"panels":[]}}""",
            1);

        var responses = await Task.WhenAll(
            client.PutAsJsonAsync(
                $"/api/v1/dashboards/{created!.Data!.Id}",
                request,
                TestContext.Current.CancellationToken),
            client.PutAsJsonAsync(
                $"/api/v1/dashboards/{created.Data.Id}",
                request,
                TestContext.Current.CancellationToken));
        var bodies = await Task.WhenAll(responses.Select(async response =>
            (await response.Content.ReadFromJsonAsync<ApiEnvelope<DashboardSummary>>(
                TestContext.Current.CancellationToken))!));

        Assert.Single(bodies, body => body.Code == BusinessCodes.Ok);
        Assert.Single(bodies, body => body.Code == BusinessCodes.Conflict);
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
