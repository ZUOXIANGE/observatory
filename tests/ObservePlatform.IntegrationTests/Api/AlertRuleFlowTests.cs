using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Alerting;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.IntegrationTests.Api;

public sealed class AlertRuleFlowTests
{
    [Fact]
    public async Task Tenant_admin_can_create_and_list_an_alert_rule()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var response = await client.PostAsJsonAsync(
            "/api/v1/alerts/rules",
            new CreateAlertRuleRequest(
                tenantId,
                "Checkout error rate",
                "logs.search",
                """{"service":"checkout","severity":"error"}""",
                "critical",
                60),
            TestContext.Current.CancellationToken);
        var created = await response.Content.ReadFromJsonAsync<ApiEnvelope<AlertRuleSummary>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, created!.Code);
        var list = await client.GetAsync(
            $"/api/v1/alerts/rules?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        var body = await list.Content.ReadFromJsonAsync<ApiEnvelope<AlertRuleSummary[]>>(
            TestContext.Current.CancellationToken);
        Assert.Single(body!.Data!);
        Assert.Equal("critical", body.Data![0].Severity);
    }

    private static async Task<Guid> SeedAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Alert Tenant",
            Slug = $"alert-{Guid.NewGuid():N}"[..18],
            StorageDatabase = $"t_{Guid.NewGuid():N}"[..14],
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "alert-admin",
            NormalizedUserName = "ALERT-ADMIN",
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
            new LoginRequest("alert-admin", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!.Data!.AccessToken);
    }
}
