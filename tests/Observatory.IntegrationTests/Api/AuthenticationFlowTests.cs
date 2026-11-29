using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;

namespace Observatory.IntegrationTests.Api;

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

    [Fact]
    public async Task User_can_read_and_update_their_profile()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        await SeedAdminAsync(factory);
        var session = await LoginAsync(client, ApiWebApplicationFactory.AdminPassword);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.AccessToken);

        var before = await client.GetFromJsonAsync<ApiEnvelope<UserProfileResponse>>(
            "/api/v1/profile",
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, before!.Code);
        Assert.Equal("admin", before.Data!.UserName);
        Assert.Null(before.Data.DisplayName);

        using var update = new HttpRequestMessage(HttpMethod.Patch, "/api/v1/profile")
        {
            Content = JsonContent.Create(new UpdateProfileRequest(
                "Observatory Admin",
                "admin@example.com"))
        };
        var updateResponse = await client.SendAsync(
            update,
            TestContext.Current.CancellationToken);
        var updated = await updateResponse.Content
            .ReadFromJsonAsync<ApiEnvelope<UserProfileResponse>>(
                TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, updated!.Code);
        Assert.Equal("Observatory Admin", updated.Data!.DisplayName);
        Assert.Equal("admin@example.com", updated.Data.Email);

        var me = await client.GetFromJsonAsync<ApiEnvelope<SessionUserResponse>>(
            "/api/v1/auth/me",
            TestContext.Current.CancellationToken);
        Assert.Equal("Observatory Admin", me!.Data!.DisplayName);
        Assert.Equal("admin@example.com", me.Data.Email);
    }

    [Fact]
    public async Task Password_change_revokes_other_sessions_and_updates_login()
    {
        const string newPassword = "New-Admin-Password!123";
        await using var factory = new ApiWebApplicationFactory();
        using var first = factory.CreateClient();
        using var second = factory.CreateClient();
        await SeedAdminAsync(factory);
        var firstSession = await LoginAsync(first, ApiWebApplicationFactory.AdminPassword);
        var secondSession = await LoginAsync(second, ApiWebApplicationFactory.AdminPassword);
        first.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", firstSession.AccessToken);

        var change = await first.PostAsJsonAsync(
            "/api/v1/profile/password",
            new ChangePasswordRequest(
                ApiWebApplicationFactory.AdminPassword,
                newPassword),
            TestContext.Current.CancellationToken);
        var changed = await change.Content.ReadFromJsonAsync<ApiEnvelope<ChangePasswordResponse>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, changed!.Code);
        Assert.Equal(1, changed.Data!.RevokedSessions);

        var refresh = await second.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(secondSession.RefreshToken),
            TestContext.Current.CancellationToken);
        var refreshed = await refresh.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Unauthorized, refreshed!.Code);

        var oldLogin = await first.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("admin", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var oldLoginBody = await oldLogin.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Unauthorized, oldLoginBody!.Code);

        var newSession = await LoginAsync(first, newPassword);
        Assert.NotEmpty(newSession.AccessToken);
    }

    [Fact]
    public async Task Login_attempts_are_rate_limited_per_client()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        await SeedAdminAsync(factory);

        ApiEnvelope<object>? last = null;
        for (var attempt = 0; attempt < 11; attempt++)
        {
            var response = await client.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginRequest("admin", "wrong-password"),
                TestContext.Current.CancellationToken);
            last = await response.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
                TestContext.Current.CancellationToken);
        }

        Assert.Equal(BusinessCodes.RateLimited, last!.Code);
    }

    private static async Task<AuthSession> LoginAsync(HttpClient client, string password)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("admin", password),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        return body!.Data!;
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
