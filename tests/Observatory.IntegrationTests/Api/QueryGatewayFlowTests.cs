using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Query;
using Observatory.Api.Modules.TraceView;

namespace Observatory.IntegrationTests.Api;

public sealed class QueryGatewayFlowTests
{
    [Fact]
    public async Task Tenant_user_can_execute_a_registered_template_for_an_assigned_tenant()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");

        var response = await client.PostAsJsonAsync(
            "/api/v1/query",
            new TelemetryQueryRequest(
                "logs.search",
                seeded.TenantA,
                new QueryVariables(Service: "checkout"),
                new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
                50),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.NotEmpty(body.Data!.Rows);
    }

    [Fact]
    public async Task Tenant_user_cannot_query_another_tenant()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");

        var response = await client.PostAsJsonAsync(
            "/api/v1/query",
            new TelemetryQueryRequest(
                "logs.search",
                seeded.TenantB,
                new QueryVariables(Service: "checkout"),
                new QueryTimeRange(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow),
                50),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.TenantForbidden, body!.Code);
        Assert.Null(body.Data);
    }

    [Fact]
    public async Task Tenant_user_can_execute_guarded_sql_for_an_assigned_tenant()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");

        var response = await client.PostAsJsonAsync(
            "/api/v1/query/sql",
            new TenantSqlRequest(
                seeded.TenantA,
                """
                SELECT service_name, severity
                FROM opentelemetry_logs
                WHERE timestamp >= now() - INTERVAL '1 hour'
                LIMIT 10
                """,
                10),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.NotNull(body.Data);
    }

    [Fact]
    public async Task Log_attribute_explorer_merges_discovered_keys()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(-1).ToString("O"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"));

        var body = await client.GetFromJsonAsync<ApiEnvelope<LogAttributeFacet[]>>(
            $"/api/v1/logs/attributes?tenantId={seeded.TenantA}&from={from}&to={to}",
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.Contains(body.Data!, item => item.Key == "deployment.environment");
        Assert.Contains(body.Data!, item => item.Key == "host.name");
    }

    [Fact]
    public async Task Tenant_user_can_execute_promql_for_an_assigned_tenant()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");

        var response = await client.PostAsJsonAsync(
            "/api/v1/query/promql",
            new PromqlQueryRequest(
                seeded.TenantA,
                "sum(http_server_request_duration_milliseconds_count)",
                DateTimeOffset.UtcNow.AddHours(-1),
                DateTimeOffset.UtcNow,
                60,
                100),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.NotEmpty(body.Data!.Rows);
        Assert.Contains("value", body.Data.Columns);
    }

    [Fact]
    public async Task Tenant_free_sql_rejects_another_tenant_and_mutating_statements()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");

        var crossTenant = await client.PostAsJsonAsync(
            "/api/v1/query/sql",
            new TenantSqlRequest(
                seeded.TenantB,
                """
                SELECT service_name
                FROM opentelemetry_logs
                WHERE timestamp >= now() - INTERVAL '1 hour'
                LIMIT 10
                """,
                10),
            TestContext.Current.CancellationToken);
        var crossTenantBody = await crossTenant.Content
            .ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
                TestContext.Current.CancellationToken);

        var mutation = await client.PostAsJsonAsync(
            "/api/v1/query/sql",
            new TenantSqlRequest(
                seeded.TenantA,
                "DELETE FROM opentelemetry_logs",
                10),
            TestContext.Current.CancellationToken);
        var mutationBody = await mutation.Content
            .ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
                TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.TenantForbidden, crossTenantBody!.Code);
        Assert.Equal(BusinessCodes.QueryRejected, mutationBody!.Code);
    }

    [Fact]
    public async Task Tenant_sql_execution_is_recorded_in_personal_history()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");

        var sql = """
            SELECT service_name
            FROM opentelemetry_logs
            WHERE timestamp >= now() - INTERVAL '1 hour'
            LIMIT 5
            """;
        var execute = await client.PostAsJsonAsync(
            "/api/v1/query/sql",
            new TenantSqlRequest(seeded.TenantA, sql, 5),
            TestContext.Current.CancellationToken);
        var executeBody = await execute.Content
            .ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
                TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, executeBody!.Code);

        var history = await client.GetFromJsonAsync<
            ApiEnvelope<IReadOnlyList<QueryHistorySummary>>>(
            $"/api/v1/query/history?tenantId={seeded.TenantA}&limit=10",
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, history!.Code);
        var entry = Assert.Single(history.Data!);
        Assert.Equal(sql, entry.Sql);
        Assert.Equal("succeeded", entry.Outcome);
        Assert.True(entry.DurationMs >= 0);

        var clear = await client.DeleteAsync(
            $"/api/v1/query/history?tenantId={seeded.TenantA}",
            TestContext.Current.CancellationToken);
        var clearBody = await clear.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, clearBody!.Code);
    }

    [Fact]
    public async Task Admin_free_sql_still_rejects_delete()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "admin");

        var response = await client.PostAsJsonAsync(
            "/api/v1/admin/query/sql",
            new AdminSqlRequest(seeded.TenantA, "DELETE FROM logs", 100),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.QueryRejected, body!.Code);
        Assert.Null(body.Data);
    }

    [Fact]
    public async Task Logs_endpoint_requires_time_range_and_tag_filter()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(-1).ToString("O"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"));

        var response = await client.GetAsync(
            $"/api/v1/logs?tenantId={seeded.TenantA}&service=checkout&from={from}&to={to}",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<TelemetryQueryResult>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.NotEmpty(body.Data!.Rows);
    }

    [Fact]
    public async Task Trace_endpoint_returns_flattened_spans_and_marks_orphans()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeded = await SeedTenantsAndUsersAsync(factory);
        await AuthenticateAsync(client, "tenant-user");

        var response = await client.GetAsync(
            $"/api/v1/traces/demo-trace-01?tenantId={seeded.TenantA}",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<TraceResponse>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.Equal(6, body.Data!.Spans.Count);
        Assert.Contains(body.Data.Spans, span => span.IsOrphan);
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

    private static async Task<SeededTenants> SeedTenantsAndUsersAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        if (await db.Tenants.AnyAsync(TestContext.Current.CancellationToken))
        {
            var existing = await db.Tenants.ToListAsync(TestContext.Current.CancellationToken);
            return new SeededTenants(
                existing.Single(item => item.Slug == "tenant-a").Id,
                existing.Single(item => item.Slug == "tenant-b").Id);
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
