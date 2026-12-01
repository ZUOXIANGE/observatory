using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Alerting.Notifications;

[RegisterScoped]
public sealed class FeishuChannel(IHttpClientFactory httpClientFactory)
    : WebhookChannelBase(httpClientFactory), INotificationChannel
{
    public override string Type => "feishu";

    protected override Dictionary<string, object?> BuildPayload(
        NotificationMessage message,
        JsonElement config)
    {
        var payload = new Dictionary<string, object?>
        {
            ["msg_type"] = "text",
            ["content"] = new Dictionary<string, object?>
            {
                ["text"] = $"[{message.Severity.ToUpperInvariant()}] {message.Summary}",
            },
        };
        var secret = NotificationChannelConfig.ReadString(config, "secret");
        if (!string.IsNullOrWhiteSpace(secret))
        {
            payload["timestamp"] = message.Timestamp;
            payload["sign"] = NotificationSignatures.Feishu(message.Timestamp, secret);
        }
        return payload;
    }
}
