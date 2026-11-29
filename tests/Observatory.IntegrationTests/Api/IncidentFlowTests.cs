using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Incidents;

namespace Observatory.IntegrationTests.Api;

public sealed class IncidentFlowTests
{
    [Fact]
    public async Task Incident_supports_acknowledge_comment_resolve_and_timeline()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedAsync(factory);
        await AuthenticateAsync(client, "admin");

        var created = await PostAsync<IncidentDetail>(
            client,
            "/api/v1/incidents",
            new CreateIncidentRequest(
                seeded.TenantA,
                "Checkout error budget exhausted",
                "Error rate exceeded the page threshold.",
                "critical",
                """{"service":"checkout"}"""));
        Assert.Equal(BusinessCodes.Ok, created.Code);
        Assert.Equal("open", created.Data!.Status);

        var incidentId = created.Data.Id;
        var acknowledged = await PatchAsync<IncidentDetail>(
            client,
            $"/api/v1/incidents/{incidentId}/status",
            new ChangeIncidentStatusRequest(seeded.TenantA, "acknowledged"));
        Assert.Equal("acknowledged", acknowledged.Data!.Status);

        var commented = await PostAsync<IncidentDetail>(
            client,
            $"/api/v1/incidents/{incidentId}/comments",
            new AddIncidentCommentRequest(seeded.TenantA, "Rollback started."));
        Assert.Contains(commented.Data!.Events, item => item.EventType == "comment");

        var resolved = await PatchAsync<IncidentDetail>(
            client,
            $"/api/v1/incidents/{incidentId}/status",
            new ChangeIncidentStatusRequest(seeded.TenantA, "resolved", "Stable after rollback."));
        Assert.Equal("resolved", resolved.Data!.Status);
        Assert.NotNull(resolved.Data.ResolvedAt);
        Assert.Contains(resolved.Data.Events, item => item.EventType == "status.resolved");
    }

    [Fact]
    public async Task Incident_list_applies_status_and_severity_filters()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedAsync(factory);
        await AuthenticateAsync(client, "admin");

        var warning = await PostAsync<IncidentDetail>(
            client,
            "/api/v1/incidents",
            new CreateIncidentRequest(
                seeded.TenantA,
                "Warning incident",
                null,
                "warning",
                "{}"));
        var critical = await PostAsync<IncidentDetail>(
            client,
            "/api/v1/incidents",
            new CreateIncidentRequest(
                seeded.TenantA,
                "Critical incident",
                null,
                "critical",
                "{}"));

        var filtered =
            await client.GetFromJsonAsync<ApiEnvelope<IncidentSummary[]>>(
                $"/api/v1/incidents?tenantId={seeded.TenantA}&status=open&severity=warning",
                TestContext.Current.CancellationToken);

        Assert.Contains(filtered!.Data!, item => item.Id == warning.Data!.Id);
        Assert.DoesNotContain(filtered.Data!, item => item.Id == critical.Data!.Id);
        Assert.All(
            filtered.Data!,
            item =>
            {
                Assert.Equal("open", item.Status);
                Assert.Equal("warning", item.Severity);
            });
    }

    [Fact]
    public async Task Incident_supports_assignment_watchers_postmortem_and_merge()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedAsync(factory);
        await AuthenticateAsync(client, "admin");

        var primary = await PostAsync<IncidentDetail>(
            client,
            "/api/v1/incidents",
            new CreateIncidentRequest(
                seeded.TenantA,
                "Primary incident",
                null,
                "critical",
                "{}",
                "P2"));
        var duplicate = await PostAsync<IncidentDetail>(
            client,
            "/api/v1/incidents",
            new CreateIncidentRequest(
                seeded.TenantA,
                "Duplicate incident",
                null,
                "warning",
                "{}",
                "P3"));
        var members = await client.GetFromJsonAsync<ApiEnvelope<IncidentMemberSummary[]>>(
            $"/api/v1/incidents/members?tenantId={seeded.TenantA}",
            TestContext.Current.CancellationToken);
        var member = Assert.Single(members!.Data!);

        var collaboration = await PatchAsync<IncidentDetail>(
            client,
            $"/api/v1/incidents/{primary.Data!.Id}/collaboration",
            new UpdateIncidentCollaborationRequest(
                seeded.TenantA,
                member.UserId,
                "P1",
                [member.UserId],
                "Latency returned to baseline after rollback.",
                "Rollback completed"));
        Assert.Equal("P1", collaboration.Data!.Priority);
        Assert.Equal(member.UserId, collaboration.Data.AssigneeUserId);
        Assert.Single(collaboration.Data.Watchers);
        Assert.Contains("rollback", collaboration.Data.Postmortem!, StringComparison.OrdinalIgnoreCase);

        var merged = await PostAsync<IncidentDetail>(
            client,
            $"/api/v1/incidents/{duplicate.Data!.Id}/merge",
            new MergeIncidentRequest(
                seeded.TenantA,
                primary.Data.Id,
                "Same checkout failure"));
        Assert.Equal(primary.Data.Id, merged.Data!.Id);

        var duplicateAfter = await client.GetFromJsonAsync<ApiEnvelope<IncidentDetail>>(
            $"/api/v1/incidents/{duplicate.Data.Id}?tenantId={seeded.TenantA}",
            TestContext.Current.CancellationToken);
        Assert.Equal(primary.Data.Id, duplicateAfter!.Data!.MergedIntoIncidentId);
        Assert.Contains(
            duplicateAfter.Data.Events,
            item => item.EventType == "merged");
    }

    [Fact]
    public async Task Tenant_cannot_access_another_tenants_incidents()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedAsync(factory);
        await AuthenticateAsync(client, "tenant-user");

        var response = await client.GetAsync(
            $"/api/v1/incidents?tenantId={seeded.TenantB}",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.TenantForbidden, body!.Code);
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

    private static async Task<ApiEnvelope<T>> PatchAsync<T>(
        HttpClient client,
        string path,
        object payload)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, path)
        {
            Content = JsonContent.Create(payload)
        };
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<T>>(
            TestContext.Current.CancellationToken);
        return body!;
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

    private static async Task<SeededTenants> SeedAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        if (await db.Tenants.AnyAsync(TestContext.Current.CancellationToken))
        {
            var tenants = await db.Tenants.ToListAsync(TestContext.Current.CancellationToken);
            return new SeededTenants(
                tenants.Single(item => item.Slug == "tenant-a").Id,
                tenants.Single(item => item.Slug == "tenant-b").Id);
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
        var tenantUser = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "tenant-user",
            NormalizedUserName = "TENANT-USER",
            PasswordHash = new Argon2PasswordHasher().Hash(ApiWebApplicationFactory.AdminPassword),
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
        db.Tenants.AddRange(tenantA, tenantB);
        db.Users.AddRange(tenantUser, admin);
        db.RoleBindings.Add(new RoleBinding
        {
            Id = Guid.NewGuid(),
            UserId = tenantUser.Id,
            TenantId = tenantA.Id,
            Role = "TenantViewer",
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new SeededTenants(tenantA.Id, tenantB.Id);
    }

    private sealed record SeededTenants(Guid TenantA, Guid TenantB);
}
