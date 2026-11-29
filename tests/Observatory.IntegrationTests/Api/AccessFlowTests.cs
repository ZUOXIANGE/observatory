using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Access;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Incidents;
using Observatory.Api.Modules.Query;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.IntegrationTests.Api;

public sealed class AccessFlowTests
{
    [Fact]
    public async Task Group_role_grants_tenant_access_and_admin_capability()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client, "admin");

        var user = await PostAsync<AccessUserSummary>(
            client,
            "/api/v1/access/users",
            new CreateAccessUserRequest(
                tenantId,
                "group-admin",
                "GroupAdmin!12345",
                TenantRoleNames.Viewer));
        Assert.Equal(BusinessCodes.Ok, user.Code);

        var group = await PostAsync<AccessGroupSummary>(
            client,
            "/api/v1/access/groups",
            new CreateAccessGroupRequest(
                tenantId,
                "Incident commanders",
                "Tenant administrators inherited through group membership.",
                TenantRoleNames.Admin));
        Assert.Equal(BusinessCodes.Ok, group.Code);

        var member = await PostAsync<object>(
            client,
            $"/api/v1/access/groups/{group.Data!.Id}/members",
            new AddGroupMemberRequest(tenantId, user.Data!.Id));
        Assert.Equal(BusinessCodes.Ok, member.Code);

        await AuthenticateAsync(client, "group-admin", "GroupAdmin!12345");
        var tenants = await client.GetFromJsonAsync<ApiEnvelope<TenantSummary[]>>(
            "/api/v1/tenants",
            TestContext.Current.CancellationToken);
        Assert.Contains(tenants!.Data!, item => item.Id == tenantId);

        var incident = await PostAsync<IncidentDetail>(
            client,
            "/api/v1/incidents",
            new CreateIncidentRequest(
                tenantId,
                "Group inherited admin permissions",
                null,
                "warning"));
        Assert.Equal(BusinessCodes.Ok, incident.Code);
    }

    [Fact]
    public async Task Tenant_admin_can_list_users_groups_and_audit()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client, "admin");

        var users = await client.GetFromJsonAsync<ApiEnvelope<AccessUserSummary[]>>(
            $"/api/v1/access/users?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        var groups = await client.GetFromJsonAsync<ApiEnvelope<AccessGroupSummary[]>>(
            $"/api/v1/access/groups?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        var audit = await client.GetFromJsonAsync<ApiEnvelope<AuditLogSummary[]>>(
            $"/api/v1/access/audit?tenantId={tenantId}&limit=50",
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, users!.Code);
        Assert.Equal(BusinessCodes.Ok, groups!.Code);
        Assert.Equal(BusinessCodes.Ok, audit!.Code);
        var platformAdmins = users.Data!
            .Where(item => item.IsPlatformAdmin)
            .ToList();
        var platformAdmin = Assert.Single(platformAdmins);
        Assert.Equal(TenantRoleNames.Admin, platformAdmin.Role);
    }

    [Fact]
    public async Task Read_only_api_token_can_execute_tenant_sql_until_revoked()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client, "admin");

        var created = await PostAsync<ApiTokenCreated>(
            client,
            "/api/v1/access/tokens",
            new CreateApiTokenRequest(tenantId, "CI query token", 30));
        Assert.Equal(BusinessCodes.Ok, created.Code);

        using var tokenClient = factory.CreateClient();
        tokenClient.DefaultRequestHeaders.Add("X-Observatory-Token", created.Data!.Token);
        var query = await tokenClient.PostAsJsonAsync(
            "/api/v1/query/token",
            new TokenSqlRequest(
                """
                SELECT service_name
                FROM opentelemetry_logs
                WHERE timestamp >= now() - INTERVAL '1 hour'
                LIMIT 10
                """,
                10),
            TestContext.Current.CancellationToken);
        var queryBody = await query.Content.ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, queryBody!.Code);

        var revoke = await client.DeleteAsync(
            $"/api/v1/access/tokens/{created.Data.Id}?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        var revokeBody = await revoke.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, revokeBody!.Code);

        var rejected = await tokenClient.PostAsJsonAsync(
            "/api/v1/query/token",
            new TokenSqlRequest(
                """
                SELECT service_name
                FROM opentelemetry_logs
                WHERE timestamp >= now() - INTERVAL '1 hour'
                LIMIT 10
                """,
                10),
            TestContext.Current.CancellationToken);
        var rejectedBody = await rejected.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Unauthorized, rejectedBody!.Code);
    }

    private static async Task<ApiEnvelope<T>> PostAsync<T>(
        HttpClient client,
        string path,
        object payload)
    {
        var response = await client.PostAsJsonAsync(
            path,
            payload,
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<T>>(
            TestContext.Current.CancellationToken);
        return body!;
    }

    private static async Task AuthenticateAsync(
        HttpClient client,
        string userName,
        string password = ApiWebApplicationFactory.AdminPassword)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, password),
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
                item => item.Slug == "tenant-a",
                TestContext.Current.CancellationToken)).Id;
        }

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Tenant A",
            Slug = "tenant-a",
            StorageDatabase = "t_tenant_a",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var admin = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "admin",
            NormalizedUserName = "ADMIN",
            PasswordHash = new Argon2PasswordHasher().Hash(ApiWebApplicationFactory.AdminPassword),
            IsPlatformAdmin = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Tenants.Add(tenant);
        db.Users.Add(admin);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return tenant.Id;
    }
}
