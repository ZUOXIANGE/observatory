using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Alerting.Notifications;

[RegisterScoped]
public sealed class WebhookChannel(IHttpClientFactory httpClientFactory)
    : WebhookChannelBase(httpClientFactory), INotificationChannel
{
    public override string Type => "webhook";

    protected override Dictionary<string, object?> BuildPayload(
        NotificationMessage message,
        JsonElement config) =>
        new()
        {
            ["type"] = message.EventName,
            ["ruleId"] = message.RuleId,
            ["ruleName"] = message.RuleName,
            ["severity"] = message.Severity,
            ["tenantId"] = message.TenantId,
            ["alertInstanceId"] = message.InstanceId,
            ["value"] = message.Value,
            ["threshold"] = message.Threshold,
            ["comparison"] = message.Comparison,
            ["summary"] = message.Summary,
            ["startedAt"] = message.StartedAt,
            ["resolvedAt"] = message.ResolvedAt,
            ["labels"] = NotificationChannelConfig.ParseLabels(message.LabelsJson),
        };

    protected override void SignRequest(
        HttpRequestMessage request,
        byte[] body,
        NotificationMessage message,
        JsonElement config)
    {
        var signingSecret = NotificationChannelConfig.ReadString(config, "signingSecret");
        if (string.IsNullOrWhiteSpace(signingSecret))
        {
            return;
        }
        request.Headers.Add("X-Observatory-Timestamp", message.Timestamp);
        request.Headers.Add(
            "X-Observatory-Signature",
            NotificationSignatures.Webhook(message.Timestamp, signingSecret, body));
    }
}
