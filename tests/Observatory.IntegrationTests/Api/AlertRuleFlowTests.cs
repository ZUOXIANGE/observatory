using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Alerting;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Incidents;

namespace Observatory.IntegrationTests.Api;

public sealed class AlertRuleFlowTests
{
    [Fact]
    public async Task Tenant_admin_can_create_and_list_an_alert_rule()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var response = await client.PostAsJsonAsync(
            "/api/v1/alerts/rules",
            new CreateAlertRuleRequest(
                tenantId,
                "Checkout error rate",
                "logs.search",
                """{"service":"checkout","severity":"error"}""",
                "critical",
                60),
            TestContext.Current.CancellationToken);
        var created = await response.Content.ReadFromJsonAsync<ApiEnvelope<AlertRuleSummary>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, created!.Code);
        var list = await client.GetAsync(
            $"/api/v1/alerts/rules?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        var body = await list.Content.ReadFromJsonAsync<ApiEnvelope<AlertRuleSummary[]>>(
            TestContext.Current.CancellationToken);
        Assert.Single(body!.Data!);
        Assert.Equal("critical", body.Data![0].Severity);
        Assert.Equal(300, body.Data![0].RepeatIntervalSeconds);
        Assert.True(body.Data![0].NotifyOnResolve);
    }

    [Fact]
    public async Task Alert_rule_evaluation_transitions_to_firing_and_records_an_instance()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var createResponse = await client.PostAsJsonAsync(
            "/api/v1/alerts/rules",
            new CreateAlertRuleRequest(
                tenantId,
                "Custom SQL alert",
                "custom.sql",
                "{}",
                "warning",
                60,
                """
                SELECT 2 AS value
                FROM opentelemetry_traces
                WHERE timestamp >= now() - INTERVAL '10 minute'
                LIMIT 1
                """,
                "gt",
                0,
                0),
            TestContext.Current.CancellationToken);
        var created = await createResponse.Content.ReadFromJsonAsync<ApiEnvelope<AlertRuleSummary>>(
            TestContext.Current.CancellationToken);

        var evaluateResponse = await client.PostAsync(
            $"/api/v1/alerts/rules/{created!.Data!.Id}/evaluate?tenantId={tenantId}",
            null,
            TestContext.Current.CancellationToken);
        var evaluation = await evaluateResponse.Content
            .ReadFromJsonAsync<ApiEnvelope<AlertEvaluationResult>>(
                TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, evaluation!.Code);
        Assert.Equal("firing", evaluation.Data!.State);
        Assert.Equal(2, evaluation.Data.Value);

        var instances = await client.GetFromJsonAsync<ApiEnvelope<AlertInstanceSummary[]>>(
            $"/api/v1/alerts/instances?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, instances!.Code);
        Assert.Single(instances.Data!);
        Assert.Equal("firing", instances.Data![0].Status);

        var incidents = await client.GetFromJsonAsync<ApiEnvelope<IncidentSummary[]>>(
            $"/api/v1/incidents?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, incidents!.Code);
        Assert.Contains(
            incidents.Data!,
            item => item.Source == "alert" && item.Title == "Custom SQL alert");

        var deleted = await client.DeleteAsync(
            $"/api/v1/alerts/rules/{created.Data.Id}?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        var deletedBody = await deleted.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, deletedBody!.Code);
    }

    [Fact]
    public async Task Alert_rule_can_be_updated_and_dry_run()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var create = await client.PostAsJsonAsync(
            "/api/v1/alerts/rules",
            new CreateAlertRuleRequest(
                tenantId,
                "Editable rule",
                "custom.sql",
                "{}",
                "warning",
                60,
                """
                SELECT 2 AS value
                FROM opentelemetry_logs
                WHERE timestamp >= now() - INTERVAL '10 minute'
                LIMIT 1
                """,
                "gt",
                1,
                0,
                null,
                null,
                300,
                true,
                "ignore"),
            TestContext.Current.CancellationToken);
        var created = await create.Content.ReadFromJsonAsync<ApiEnvelope<AlertRuleSummary>>(
            TestContext.Current.CancellationToken);

        var dryRun = await client.PostAsync(
            $"/api/v1/alerts/rules/{created!.Data!.Id}/dry-run?tenantId={tenantId}",
            null,
            TestContext.Current.CancellationToken);
        var dryRunBody = await dryRun.Content.ReadFromJsonAsync<ApiEnvelope<AlertDryRunResult>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, dryRunBody!.Code);
        Assert.Equal(2, dryRunBody.Data!.Value);
        Assert.True(dryRunBody.Data.Condition);

        var update = await client.PutAsJsonAsync(
            $"/api/v1/alerts/rules/{created.Data.Id}",
            new CreateAlertRuleRequest(
                tenantId,
                "Editable rule updated",
                "custom.sql",
                "{}",
                "critical",
                30,
                """
                SELECT 2 AS value
                FROM opentelemetry_logs
                WHERE timestamp >= now() - INTERVAL '10 minute'
                LIMIT 1
                """,
                "gte",
                2,
                0,
                null,
                null,
                120,
                false,
                "resolve"),
            TestContext.Current.CancellationToken);
        var updated = await update.Content.ReadFromJsonAsync<ApiEnvelope<AlertRuleSummary>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, updated!.Code);
        Assert.Equal("Editable rule updated", updated.Data!.Name);
        Assert.Equal("resolve", updated.Data.NoDataPolicy);
        Assert.False(updated.Data.NotifyOnResolve);
    }

    [Fact]
    public async Task Email_notification_channel_returns_smtp_configuration()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var created = await client.PostAsJsonAsync(
            "/api/v1/alerts/channels",
            new CreateNotificationChannelRequest(
                tenantId,
                "Primary email",
                "email",
                """
                {
                  "host": "smtp.example.com",
                  "port": 587,
                  "from": "alerts@example.com",
                  "to": ["oncall@example.com"],
                  "username": "smtp-user",
                  "password": "super-secret",
                  "enableSsl": true
                }
                """),
            TestContext.Current.CancellationToken);
        var createdBody = await created.Content
            .ReadFromJsonAsync<ApiEnvelope<NotificationChannelSummary>>(
                TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, createdBody!.Code);
        Assert.Contains("super-secret", createdBody.Data!.ConfigJson);
        Assert.Contains("smtp-user", createdBody.Data.ConfigJson);

        var disabled = await client.PatchAsync(
            $"/api/v1/alerts/channels/{createdBody.Data.Id}/enabled?tenantId={tenantId}&enabled=false",
            null,
            TestContext.Current.CancellationToken);
        var disabledBody = await disabled.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, disabledBody!.Code);

        var list = await client.GetFromJsonAsync<ApiEnvelope<NotificationChannelSummary[]>>(
            $"/api/v1/alerts/channels?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, list!.Code);
        Assert.Contains("super-secret", list.Data![0].ConfigJson);
        Assert.False(list.Data[0].Enabled);
    }

    [Fact]
    public async Task Webhook_channel_returns_signing_secrets()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var created = await client.PostAsJsonAsync(
            "/api/v1/alerts/channels",
            new CreateNotificationChannelRequest(
                tenantId,
                "Signed webhook",
                "webhook",
                """
                {
                  "url": "https://example.com/alerts",
                  "signingSecret": "hmac-secret",
                  "secret": "robot-secret"
                }
                """),
            TestContext.Current.CancellationToken);
        var body = await created.Content.ReadFromJsonAsync<ApiEnvelope<NotificationChannelSummary>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.Ok, body!.Code);
        Assert.Contains("hmac-secret", body.Data!.ConfigJson);
        Assert.Contains("robot-secret", body.Data.ConfigJson);
    }

    [Fact]
    public async Task Firing_rule_enqueues_a_persistent_delivery_instead_of_sending_inline()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var channelResponse = await client.PostAsJsonAsync(
            "/api/v1/alerts/channels",
            new CreateNotificationChannelRequest(
                tenantId,
                "Outbox webhook",
                "webhook",
                """{"url":"https://example.invalid/alerts"}"""),
            TestContext.Current.CancellationToken);
        var channel = await channelResponse.Content
            .ReadFromJsonAsync<ApiEnvelope<NotificationChannelSummary>>(
                TestContext.Current.CancellationToken);
        var create = await client.PostAsJsonAsync(
            "/api/v1/alerts/rules",
            new CreateAlertRuleRequest(
                tenantId,
                "Persistent notification",
                "custom.sql",
                "{}",
                "critical",
                60,
                """
                SELECT 2 AS value
                FROM opentelemetry_logs
                WHERE timestamp >= now() - INTERVAL '10 minute'
                LIMIT 1
                """,
                "gt",
                0,
                0,
                JsonSerializer.Serialize(new[] { channel!.Data!.Id }),
                "{\"service\":\"checkout\"}",
                300,
                true,
                "notify"),
            TestContext.Current.CancellationToken);
        var rule = await create.Content.ReadFromJsonAsync<ApiEnvelope<AlertRuleSummary>>(
            TestContext.Current.CancellationToken);

        await client.PostAsync(
            $"/api/v1/alerts/rules/{rule!.Data!.Id}/evaluate?tenantId={tenantId}",
            null,
            TestContext.Current.CancellationToken);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var delivery = await db.NotificationDeliveries.SingleAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal("pending", delivery.Status);
        Assert.Equal(0, delivery.AttemptCount);
        Assert.NotNull(delivery.GroupKey);
        Assert.Contains(rule.Data.Id.ToString(), delivery.PayloadJson);
    }

    [Fact]
    public async Task Test_endpoint_rejects_a_disabled_channel()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var created = await client.PostAsJsonAsync(
            "/api/v1/alerts/channels",
            new CreateNotificationChannelRequest(
                tenantId,
                "Disabled webhook",
                "webhook",
                """{"url":"https://example.invalid/alerts"}"""),
            TestContext.Current.CancellationToken);
        var channel = await created.Content
            .ReadFromJsonAsync<ApiEnvelope<NotificationChannelSummary>>(
                TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, channel!.Code);

        await client.PatchAsync(
            $"/api/v1/alerts/channels/{channel.Data!.Id}/enabled?tenantId={tenantId}&enabled=false",
            null,
            TestContext.Current.CancellationToken);
        var response = await client.PostAsync(
            $"/api/v1/alerts/channels/{channel.Data.Id}/test?tenantId={tenantId}",
            null,
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.InvalidRequest, body!.Code);
        Assert.Contains("已停用", body.Msg);
    }

    [Fact]
    public async Task Channel_detail_and_update_preserve_secrets()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var created = await client.PostAsJsonAsync(
            "/api/v1/alerts/channels",
            new CreateNotificationChannelRequest(
                tenantId,
                "Editable webhook",
                "webhook",
                """{"url":"https://example.com/alerts","signingSecret":"hmac-secret"}"""),
            TestContext.Current.CancellationToken);
        var channel = await created.Content
            .ReadFromJsonAsync<ApiEnvelope<NotificationChannelSummary>>(
                TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, channel!.Code);

        var detail = await client.GetFromJsonAsync<ApiEnvelope<NotificationChannelSummary>>(
            $"/api/v1/alerts/channels/{channel.Data!.Id}?tenantId={tenantId}",
            TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, detail!.Code);
        Assert.Contains("hmac-secret", detail.Data!.ConfigJson);

        var updated = await client.PutAsJsonAsync(
            $"/api/v1/alerts/channels/{channel.Data.Id}",
            new UpdateNotificationChannelRequest(
                tenantId,
                "Renamed webhook",
                "webhook",
                """{"url":"https://example.com/renamed","signingSecret":""}"""),
            TestContext.Current.CancellationToken);
        var updatedBody = await updated.Content
            .ReadFromJsonAsync<ApiEnvelope<NotificationChannelSummary>>(
                TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, updatedBody!.Code);
        Assert.Equal("Renamed webhook", updatedBody.Data!.Name);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var stored = await db.NotificationChannels.SingleAsync(
            item => item.Id == channel.Data.Id,
            TestContext.Current.CancellationToken);
        Assert.Equal("Renamed webhook", stored.Name);
        Assert.Contains("https://example.com/renamed", stored.ConfigJson);
        Assert.Contains("hmac-secret", stored.ConfigJson);
    }

    [Fact]
    public async Task Test_endpoint_rejects_overlong_custom_message()
    {
        await using var factory = new ApiWebApplicationFactory();
        using var client = factory.CreateClient();
        var tenantId = await SeedAsync(factory);
        await AuthenticateAsync(client);

        var created = await client.PostAsJsonAsync(
            "/api/v1/alerts/channels",
            new CreateNotificationChannelRequest(
                tenantId,
                "Message length webhook",
                "webhook",
                """{"url":"https://example.invalid/alerts"}"""),
            TestContext.Current.CancellationToken);
        var channel = await created.Content
            .ReadFromJsonAsync<ApiEnvelope<NotificationChannelSummary>>(
                TestContext.Current.CancellationToken);
        Assert.Equal(BusinessCodes.Ok, channel!.Code);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/alerts/channels/{channel.Data!.Id}/test?tenantId={tenantId}",
            new TestNotificationChannelRequest(new string('a', 501)),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<object>>(
            TestContext.Current.CancellationToken);

        Assert.Equal(BusinessCodes.InvalidRequest, body!.Code);
        Assert.Contains("500", body.Msg);
    }

    private static async Task<Guid> SeedAsync(ApiWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Alert Tenant",
            Slug = $"alert-{Guid.NewGuid():N}"[..18],
            StorageDatabase = $"t_{Guid.NewGuid():N}"[..14],
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = "alert-admin",
            NormalizedUserName = "ALERT-ADMIN",
            PasswordHash = new Argon2PasswordHasher().Hash(ApiWebApplicationFactory.AdminPassword),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Tenants.Add(tenant);
        db.Users.Add(user);
        db.RoleBindings.Add(new RoleBinding
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TenantId = tenant.Id,
            Role = "TenantAdmin",
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return tenant.Id;
    }

    private static async Task AuthenticateAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("alert-admin", ApiWebApplicationFactory.AdminPassword),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ApiEnvelope<AuthSession>>(
            TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!.Data!.AccessToken);
    }
}
