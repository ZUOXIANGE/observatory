using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.IntegrationTests.Api;

public sealed class TenantAuthorizationFlowTests
{
    [Fact]
    public async Task Tenant_user_only_receives_assigned_tenants()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantA = await SeedTenantUserAsync(factory);

        var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("tenant-user", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var auth = await login.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth!.Data!.AccessToken);

        var response = await client.GetAsync(
            "/api/v1/tenants",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<TenantSummary[]>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.Single(body.Data!);
        Assert.Equal(tenantA, body.Data![0].Id);
    }

    [Fact]
    public async Task Tenant_user_cannot_open_another_tenants_ingest_check()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantA = await SeedTenantUserAsync(factory);
        Guid tenantB;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            tenantB = (await db.Tenants.SingleAsync(
                item => item.Id != tenantA,
                TestContext.Current.CancellationToken)).Id;
        }

        var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("tenant-user", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var auth = await login.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth!.Data!.AccessToken);

        var response = await client.GetAsync(
            $"/api/v1/tenants/{tenantB}/ingest-check",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.TenantForbidden, body!.Code);
    }

    private static async Task<Guid> SeedTenantUserAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        if (await db.Tenants.AnyAsync(TestContext.Current.CancellationToken))
        {
            return (await db.Tenants
                .Where(item => item.Slug == "tenant-a")
                .Select(item => item.Id)
                .SingleAsync(TestContext.Current.CancellationToken));
        }

        var tenantA = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Tenant A",
            Slug = "tenant-a",
            StorageDatabase = "t_tenant_a",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var tenantB = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Tenant B",
            Slug = "tenant-b",
            StorageDatabase = "t_tenant_b",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "tenant-user",
            NormalizedUserName = "TENANT-USER",
            PasswordHash = new Argon2PasswordHasher().Hash(ApiWebApplicationFactory.AdminPassword),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Tenants.AddRange(tenantA, tenantB);
        db.Users.Add(user);
        db.RoleBindings.Add(new RoleBinding
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TenantId = tenantA.Id,
            Role = "TenantViewer",
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return tenantA.Id;
    }
}

public sealed record TenantSummary(
    Guid Id,
    string Name,
    string Slug,
    bool IsActive,
    int TraceSamplePercent);
