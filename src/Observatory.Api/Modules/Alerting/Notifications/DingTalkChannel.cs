using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Alerting.Notifications;

[RegisterScoped]
public sealed class DingTalkChannel(IHttpClientFactory httpClientFactory)
    : WebhookChannelBase(httpClientFactory), INotificationChannel
{
    public override string Type => "dingtalk";

    protected override Dictionary<string, object?> BuildPayload(
        NotificationMessage message,
        JsonElement config) =>
        new()
        {
            ["msgtype"] = "markdown",
            ["markdown"] = new Dictionary<string, object?>
            {
                ["title"] = message.RuleName,
                ["text"] =
                    $"### [{message.Severity.ToUpperInvariant()}] {message.RuleName}\n\n{message.Summary}",
            },
        };

    protected override Uri PrepareUrl(
        Uri url,
        NotificationMessage message,
        JsonElement config)
    {
        var secret = NotificationChannelConfig.ReadString(config, "secret");
        return string.IsNullOrWhiteSpace(secret)
            ? url
            : NotificationSignatures.WithDingTalkSignature(
                url.AbsoluteUri,
                message.Timestamp,
                secret);
    }
}
