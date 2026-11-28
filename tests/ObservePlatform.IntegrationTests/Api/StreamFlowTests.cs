using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Identity;
using ObservePlatform.Api.Modules.Streams;

namespace ObservePlatform.IntegrationTests.Api;

public sealed class StreamFlowTests
{
    [Fact]
    public async Task Tenant_admin_can_list_and_update_stream_metadata()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedAsync(factory);
        await AuthenticateAsync(client, "tenant-admin");

        var list = await client.GetFromJsonAsync<ApiEnvelope<IReadOnlyList<StreamSummary>>>(
            $"/api/v1/streams?tenantId={seeded.TenantId}",
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, list!.Code);
        Assert.Equal(3, list.Data!.Count);
        var logs = Assert.Single(list.Data, item => item.Name == "opentelemetry_logs");
        Assert.True(logs.FieldCount >= 10);
        Assert.Equal(30, logs.RetentionDays);

        var response = await client.PutAsJsonAsync(
            "/api/v1/streams/opentelemetry_logs",
            new UpdateStreamRequest(
                seeded.TenantId,
                "应用日志",
                "Checkout and platform logs",
                "logs",
                14),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<StreamSummary>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.Equal("应用日志", body.Data!.DisplayName);
        Assert.Equal("Checkout and platform logs", body.Data.Description);
        Assert.Equal(14, body.Data.RetentionDays);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var definition = await db.StreamDefinitions.SingleAsync(
            item => item.TenantId == seeded.TenantId,
            TestContext.Current.CancellationToken);
        Assert.Equal("应用日志", definition.DisplayName);
        Assert.Equal("logs", definition.Signal);
    }

    [Fact]
    public async Task Viewer_cannot_update_stream_metadata()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedAsync(factory);
        await AuthenticateAsync(client, "tenant-viewer");

        var response = await client.PutAsJsonAsync(
            "/api/v1/streams/opentelemetry_logs",
            new UpdateStreamRequest(
                seeded.TenantId,
                "Viewer cannot edit",
                null,
                "logs",
                7),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Forbidden, body!.Code);
    }

    [Fact]
    public async Task Unknown_stream_is_not_found()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedAsync(factory);
        await AuthenticateAsync(client, "tenant-admin");

        var response = await client.GetAsync(
            $"/api/v1/streams/not_a_stream?tenantId={seeded.TenantId}",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.NotFound, body!.Code);
    }

    private static async Task AuthenticateAsync(HttpClient client, string userName)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!.Data!.AccessToken);
    }

    private static async Task<SeededTenant> SeedAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        if (await db.Tenants.AnyAsync(TestContext.Current.CancellationToken))
        {
            var existing = await db.Tenants.SingleAsync(
                item => item.Slug == "stream-tests",
                TestContext.Current.CancellationToken);
            return new SeededTenant(existing.Id);
        }

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Stream Tests",
            Slug = "stream-tests",
            StorageDatabase = "t_stream_tests",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var admin = NewUser("tenant-admin");
        var viewer = NewUser("tenant-viewer");
        db.Tenants.Add(tenant);
        db.Users.AddRange(admin, viewer);
        db.RoleBindings.AddRange(
            new RoleBinding
            {
                Id = Guid.NewGuid(),
                UserId = admin.Id,
                TenantId = tenant.Id,
                Role = TenantRoleNames.Admin,
            },
            new RoleBinding
            {
                Id = Guid.NewGuid(),
                UserId = viewer.Id,
                TenantId = tenant.Id,
                Role = TenantRoleNames.Viewer,
            });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new SeededTenant(tenant.Id);
    }

    private static UserAccount NewUser(string userName) =>
        new()
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            NormalizedUserName = userName.ToUpperInvariant(),
            PasswordHash = new Argon2PasswordHasher()
                .Hash(ApiWebApplicationFactory.AdminPassword),
            CreatedAt = DateTimeOffset.UtcNow,
        };

    private sealed record SeededTenant(Guid TenantId);
}
