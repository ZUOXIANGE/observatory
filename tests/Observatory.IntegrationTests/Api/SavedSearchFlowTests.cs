using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Query;

namespace Observatory.IntegrationTests.Api;

public sealed class SavedSearchFlowTests
{
    [Fact]
    public async Task Tenant_editor_can_create_list_and_delete_a_saved_log_query()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client, "saved-editor");

        var create = await client.PostAsJsonAsync(
            "/api/v1/saved-searches",
            new SaveSavedSearchRequest(
                tenantId,
                "Checkout errors",
                "logs",
                JsonSerializer.SerializeToElement(new
                {
                    service = "checkout",
                    severity = "error",
                    searchText = "timeout",
                    hours = 6,
                    traceId = "4bf92f3577b34da6a3ce929d0e0e4736",
                }),
                "shared"),
            TestContext.Current.CancellationToken);
        var created = await create.Content.ReadFromJsonAsync<ApiEnvelope<SavedSearchSummary>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, created!.Code);
        Assert.Equal("shared", created.Data!.Visibility);
        Assert.True(created.Data.CanEdit);
        Assert.Equal(
            "checkout",
            created.Data.Definition.GetProperty("service").GetString());
        Assert.Equal(6, created.Data.Definition.GetProperty("hours").GetInt32());

        var list = await client.GetFromJsonAsync<ApiEnvelope<IReadOnlyList<SavedSearchSummary>>>(
            $"/api/v1/saved-searches?tenantId={tenantId}&signal=logs",
            TestContext.Current.CancellationToken);
        Assert.Single(list!.Data!);

        var delete = await client.DeleteAsync(
            $"/api/v1/saved-searches/{created.Data.Id}?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        var deleted = await delete.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, deleted!.Code);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.False(await db.SavedSearches.AnyAsync(
            item => item.TenantId == tenantId,
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Viewer_can_create_private_but_not_shared_saved_query()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client, "saved-viewer");

        var privateResponse = await client.PostAsJsonAsync(
            "/api/v1/saved-searches",
            new SaveSavedSearchRequest(
                tenantId,
                "Viewer query",
                "logs",
                JsonSerializer.SerializeToElement(new
                {
                    service = "",
                    severity = "",
                    searchText = "",
                    hours = 1,
                }),
                "private"),
            TestContext.Current.CancellationToken);
        var privateBody = await privateResponse.Content
            .ReadFromJsonAsync<ApiEnvelope<SavedSearchSummary>>(
                TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, privateBody!.Code);
        Assert.Equal("private", privateBody.Data!.Visibility);

        var sharedResponse = await client.PostAsJsonAsync(
            "/api/v1/saved-searches",
            new SaveSavedSearchRequest(
                tenantId,
                "Viewer shared query",
                "logs",
                JsonSerializer.SerializeToElement(new { hours = 1 }),
                "shared"),
            TestContext.Current.CancellationToken);
        var sharedBody = await sharedResponse.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Forbidden, sharedBody!.Code);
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

    private static async Task<Guid> SeedAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        if (await db.Tenants.AnyAsync(TestContext.Current.CancellationToken))
        {
            return (await db.Tenants.SingleAsync(
                item => item.Slug == "saved-search-tests",
                TestContext.Current.CancellationToken)).Id;
        }

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Saved Search Tests",
            Slug = "saved-search-tests",
            StorageDatabase = "t_saved_search_tests",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var editor = NewUser("saved-editor");
        var viewer = NewUser("saved-viewer");
        db.Tenants.Add(tenant);
        db.Users.AddRange(editor, viewer);
        db.RoleBindings.AddRange(
            new RoleBinding
            {
                Id = Guid.NewGuid(),
                UserId = editor.Id,
                TenantId = tenant.Id,
                Role = TenantRoleNames.Editor,
            },
            new RoleBinding
            {
                Id = Guid.NewGuid(),
                UserId = viewer.Id,
                TenantId = tenant.Id,
                Role = TenantRoleNames.Viewer,
            });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return tenant.Id;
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
}
