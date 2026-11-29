using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Ingestion;

namespace Observatory.IntegrationTests.Api;

public sealed class IngestionConfigFlowTests
{
    [Fact]
    public async Task Publishing_and_activating_a_previous_version_creates_a_new_active_version()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        await SeedAsync(factory);
        await AuthenticateAsync(client);

        var first = await PublishAsync(client);
        var second = await PublishAsync(client);

        Assert.Equal(1, first.Version);
        Assert.Equal(2, second.Version);
        Assert.Equal("active", second.Status);

        var rollbackResponse = await client.PostAsync(
            $"/api/v1/ingestion/config-versions/{first.Id}/activate",
            null,
            TestContext.Current.CancellationToken);
        var rollback = await rollbackResponse.Content
            .ReadFromJsonAsync<ApiEnvelope<CollectorConfigVersionSummary>>(
                TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, rollback!.Code);
        Assert.Equal(3, rollback.Data!.Version);
        Assert.Equal("active", rollback.Data.Status);
        Assert.Equal(first.Checksum, rollback.Data.Checksum);

        var versions = await client.GetFromJsonAsync<
            ApiEnvelope<IReadOnlyList<CollectorConfigVersionSummary>>>(
                "/api/v1/ingestion/config-versions?limit=10",
                TestContext.Current.CancellationToken);
        Assert.Equal(3, versions!.Data!.Count);
        Assert.Single(versions.Data, item => item.Status == "active");
    }

    private static async Task<CollectorConfigVersionSummary> PublishAsync(HttpClient client)
    {
        var response = await client.PostAsync(
            "/api/v1/ingestion/config-versions",
            null,
            TestContext.Current.CancellationToken);
        var body = await response.Content
            .ReadFromJsonAsync<ApiEnvelope<CollectorConfigVersionSummary>>(
                TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, body!.Code);
        return body.Data!;
    }

    private static async Task SeedAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Config Tenant",
            Slug = "config-tenant",
            StorageDatabase = "t_config_tenant",
            ProvisioningStatus = "ready",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var admin = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "config-admin",
            NormalizedUserName = "CONFIG-ADMIN",
            PasswordHash = new Argon2PasswordHasher()
                .Hash(ApiWebApplicationFactory.AdminPassword),
            IsPlatformAdmin = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Tenants.Add(tenant);
        db.Users.Add(admin);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task AuthenticateAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("config-admin", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!.Data!.AccessToken);
    }
}
