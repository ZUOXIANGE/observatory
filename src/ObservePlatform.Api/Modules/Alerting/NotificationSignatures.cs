using System.Security.Cryptography;
using System.Text;

namespace ObservePlatform.Api.Modules.Alerting;

public static class NotificationSignatures
{
    public static string DingTalk(string timestamp, string secret)
    {
        var data = Encoding.UTF8.GetBytes($"{timestamp}\n{secret}");
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToBase64String(hmac.ComputeHash(data));
    }

    public static string Feishu(string timestamp, string secret)
    {
        var key = Encoding.UTF8.GetBytes($"{timestamp}\n{secret}");
        using var hmac = new HMACSHA256(key);
        return Convert.ToBase64String(hmac.ComputeHash([]));
    }

    public static string Webhook(string timestamp, string secret, ReadOnlySpan<byte> body)
    {
        var prefix = Encoding.UTF8.GetBytes($"{timestamp}.");
        var payload = new byte[prefix.Length + body.Length];
        prefix.CopyTo(payload, 0);
        body.CopyTo(payload.AsSpan(prefix.Length));
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" +
               Convert.ToHexString(hmac.ComputeHash(payload)).ToLowerInvariant();
    }

    public static Uri WithDingTalkSignature(string webhookUrl, string timestamp, string secret)
    {
        var builder = new UriBuilder(webhookUrl);
        var existing = builder.Query.TrimStart('?');
        var signature = Uri.EscapeDataString(DingTalk(timestamp, secret));
        builder.Query = string.Join(
            "&",
            new[]
            {
                existing,
                $"timestamp={Uri.EscapeDataString(timestamp)}",
                $"sign={signature}",
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
        return builder.Uri;
    }
}
