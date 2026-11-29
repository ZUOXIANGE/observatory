using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.IntegrationTests.Api;

public sealed class TenantProvisioningFlowTests
{
    [Fact]
    public async Task Creating_a_tenant_provisions_the_data_plane_and_passes_ingest_check()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        await SeedPlatformAdminAsync(factory);
        await AuthenticateAsync(client);

        var create = await client.PostAsJsonAsync(
            "/api/v1/tenants",
            new CreateTenantRequest("Provisioned Tenant", "provisioned-tenant"),
            TestContext.Current.CancellationToken);
        var created = await create.Content.ReadFromJsonAsync<
            ApiEnvelope<Observatory.Api.Modules.Tenancy.TenantSummary>>(
                TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, created!.Code);
        Assert.NotNull(created.Data);
        Assert.Equal("ready", created.Data!.ProvisioningStatus);

        var check = await client.GetFromJsonAsync<ApiEnvelope<IngestCheckResponse>>(
            $"/api/v1/tenants/{created.Data.Id}/ingest-check",
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, check!.Code);
        Assert.All(check.Data!.Steps, step => Assert.True(step.Passed, step.Message));
    }

    [Fact]
    public async Task Platform_admin_can_update_query_and_ingest_quota()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        await SeedPlatformAdminAsync(factory);
        await AuthenticateAsync(client);

        var create = await client.PostAsJsonAsync(
            "/api/v1/tenants",
            new CreateTenantRequest("Quota Tenant", "quota-tenant"),
            TestContext.Current.CancellationToken);
        var created = await create.Content.ReadFromJsonAsync<
            ApiEnvelope<Observatory.Api.Modules.Tenancy.TenantSummary>>(
                TestContext.Current.CancellationToken);

        var response = await client.PatchAsJsonAsync(
            $"/api/v1/tenants/{created!.Data!.Id}/quota",
            new UpdateTenantQuotaRequest(
                QueryRequestsPerSecond: 7,
                MaxConcurrentQueries: 2,
                IngestRowsPerSecondLimit: 500,
                DailyIngestRowsLimit: 10_000,
                StorageBytesLimit: 16L * 1024 * 1024,
                MetricSeriesLimit: 50_000,
                QuotaEnforcementEnabled: true),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<
            ApiEnvelope<Observatory.Api.Modules.Tenancy.TenantSummary>>(
                TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.Equal(7, body.Data!.QueryRequestsPerSecond);
        Assert.Equal(2, body.Data.MaxConcurrentQueries);
        Assert.Equal(10_000, body.Data.DailyIngestRowsLimit);
        Assert.Equal("normal", body.Data.QuotaStatus);
    }

    private static async Task SeedPlatformAdminAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.Users.Add(new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "tenant-admin-root",
            NormalizedUserName = "TENANT-ADMIN-ROOT",
            PasswordHash = new Argon2PasswordHasher()
                .Hash(ApiWebApplicationFactory.AdminPassword),
            IsPlatformAdmin = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task AuthenticateAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("tenant-admin-root", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!.Data!.AccessToken);
    }
}
