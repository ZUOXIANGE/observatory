using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Alerting.Notifications;

[RegisterScoped]
public sealed class WeComChannel(IHttpClientFactory httpClientFactory)
    : WebhookChannelBase(httpClientFactory), INotificationChannel
{
    public override string Type => "wecom";

    protected override Dictionary<string, object?> BuildPayload(
        NotificationMessage message,
        JsonElement config) =>
        WeComNotification.BuildPayload(
            message.Severity,
            message.RuleName,
            message.Summary);

    protected override bool IsSuccessfulResponse(string responseBody) =>
        WeComNotification.IsSuccessfulResponse(responseBody);

    protected override string BusinessErrorMessage(string detail) =>
        $"企业微信机器人返回错误：{detail}";
}
