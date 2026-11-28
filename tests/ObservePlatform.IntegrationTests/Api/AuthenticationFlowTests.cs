using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.IntegrationTests.Api;

public sealed class AuthenticationFlowTests
{
    [Fact]
    public async Task Login_returns_access_and_refresh_tokens_in_the_standard_envelope()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        await SeedAdminAsync(factory);

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("admin", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);

        Assert.NotNull(body);
        Assert.Equal(BusinessCodes.Ok, body.Code);
        Assert.NotNull(body.Data);
        Assert.NotEmpty(body.Data.AccessToken);
        Assert.NotEmpty(body.Data.RefreshToken);
    }

    [Fact]
    public async Task Access_token_resolves_the_current_user_and_tenant_bindings()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        await SeedAdminAsync(factory);

        var loginResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("admin", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var login = await loginResponse.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login!.Data!.AccessToken);
        var response = await client.GetAsync(
            "/api/v1/auth/me",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<SessionUserResponse>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.True(body.Data!.IsPlatformAdmin);
    }

    private static async Task SeedAdminAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        if (await db.Users.AnyAsync(TestContext.Current.CancellationToken))
        {
            return;
        }

        db.Users.Add(new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "admin",
            NormalizedUserName = "ADMIN",
            PasswordHash = new Argon2PasswordHasher().Hash(ApiWebApplicationFactory.AdminPassword),
            IsPlatformAdmin = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
