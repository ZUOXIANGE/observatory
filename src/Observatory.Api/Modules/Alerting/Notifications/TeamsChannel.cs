using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Alerting.Notifications;

[RegisterScoped]
public sealed class TeamsChannel(IHttpClientFactory httpClientFactory)
    : WebhookChannelBase(httpClientFactory), INotificationChannel
{
    public override string Type => "teams";

    protected override Dictionary<string, object?> BuildPayload(
        NotificationMessage message,
        JsonElement config) =>
        new()
        {
            ["@type"] = "MessageCard",
            ["@context"] = "https://schema.org/extensions",
            ["summary"] = message.Summary,
            ["themeColor"] = message.Recovery ? "2f7565" : "ba4b3c",
            ["sections"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["activityTitle"] = message.RuleName,
                    ["activitySubtitle"] = $"Severity: {message.Severity}",
                    ["text"] = message.Summary,
                },
            },
        };
}
