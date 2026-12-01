using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Alerting.Notifications;

[RegisterScoped]
public sealed class EmailChannel : INotificationChannel
{
    public string Type => "email";

    public bool ValidateConfig(JsonElement config) =>
        config.TryGetProperty("host", out var host) &&
        !string.IsNullOrWhiteSpace(host.GetString()) &&
        config.TryGetProperty("port", out var port) &&
        port.TryGetInt32(out var portNumber) &&
        portNumber is >= 1 and <= 65535 &&
        config.TryGetProperty("from", out var from) &&
        !string.IsNullOrWhiteSpace(from.GetString()) &&
        config.TryGetProperty("to", out var to) &&
        to.ValueKind == JsonValueKind.Array &&
        to.GetArrayLength() > 0;

    public async Task SendAsync(
        NotificationMessage message,
        JsonElement config,
        CancellationToken cancellationToken)
    {
        var host = NotificationChannelConfig.ReadRequiredString(config, "host");
        var port = config.TryGetProperty("port", out var portElement) &&
                   portElement.TryGetInt32(out var configuredPort)
            ? configuredPort
            : 587;
        var from = NotificationChannelConfig.ReadRequiredString(config, "from");
        var recipients = config.TryGetProperty("to", out var toElement) &&
                         toElement.ValueKind == JsonValueKind.Array
            ? toElement.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList()
            : [];
        if (recipients.Count == 0)
        {
            throw new InvalidOperationException("邮件通知渠道没有有效收件人。");
        }

        using var mail = new MailMessage();
        mail.From = new MailAddress(from);
        mail.Subject = message.Test
            ? $"[测试] {message.Summary}"
            : $"[{message.Severity.ToUpperInvariant()}] {message.Summary}";
        mail.Body = message.Test
            ? $"""
               <p>{WebUtility.HtmlEncode(message.Summary)}</p>
               <p>这是一条来自 Observatory 的测试通知。</p>
               """
            : message.Recovery
                ? $"<p>告警 <strong>{WebUtility.HtmlEncode(message.RuleName)}</strong> 已恢复。</p>"
                : $"""
                   <p><strong>{WebUtility.HtmlEncode(message.RuleName)}</strong> 已触发。</p>
                   <p>{WebUtility.HtmlEncode(message.Summary)}</p>
                   <p>规则 ID：{message.RuleId}</p>
                   """;
        mail.IsBodyHtml = true;
        foreach (var recipient in recipients)
        {
            mail.To.Add(recipient!);
        }

        using var smtp = new SmtpClient(host, port);
        smtp.EnableSsl = !config.TryGetProperty("enableSsl", out var ssl) ||
                         ssl.ValueKind != JsonValueKind.False;
        smtp.DeliveryMethod = SmtpDeliveryMethod.Network;
        var username = NotificationChannelConfig.ReadString(config, "username");
        if (!string.IsNullOrWhiteSpace(username))
        {
            smtp.Credentials = new NetworkCredential(
                username,
                NotificationChannelConfig.ReadString(config, "password") ?? string.Empty);
        }
        await smtp.SendMailAsync(mail, cancellationToken);
    }
}
