using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Alerting.Notifications;

[RegisterScoped]
public sealed class SlackChannel(IHttpClientFactory httpClientFactory)
    : WebhookChannelBase(httpClientFactory), INotificationChannel
{
    public override string Type => "slack";

    protected override Dictionary<string, object?> BuildPayload(
        NotificationMessage message,
        JsonElement config) =>
        new()
        {
            ["text"] = $"[{message.Severity.ToUpperInvariant()}] {message.Summary}",
        };
}
