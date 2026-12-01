using System.Net.Http.Headers;
using System.Text.Json;

namespace Observatory.Api.Modules.Alerting.Notifications;

/// <summary>
/// Webhook 类渠道的公共发送模板：负责报文构造、签名与请求发送。
/// 重试、超时与熔断由 "alert-notifications" 命名 HttpClient 的标准弹性策略处理。
/// </summary>
public abstract class WebhookChannelBase(IHttpClientFactory httpClientFactory)
{
    public abstract string Type { get; }

    public virtual bool ValidateConfig(JsonElement config) => TryGetUrl(config, out _);

    public async Task SendAsync(
        NotificationMessage message,
        JsonElement config,
        CancellationToken cancellationToken)
    {
        if (!TryGetUrl(config, out var url))
        {
            throw new InvalidOperationException("通知渠道缺少有效的 HTTP(S) Webhook 地址。");
        }

        url = PrepareUrl(url, message, config);
        var payload = BuildPayload(message, config);
        var body = JsonSerializer.SerializeToUtf8Bytes(payload);
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType =
            new MediaTypeHeaderValue("application/json")
            {
                CharSet = "utf-8",
            };
        request.Headers.Add("X-Observatory-Event", message.EventName);
        AddConfiguredHeaders(request, config);
        SignRequest(request, body, message, config);

        var client = httpClientFactory.CreateClient("alert-notifications");
        using var response = await client.SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.IsSuccessStatusCode && IsSuccessfulResponse(responseBody))
        {
            return;
        }

        var detail = responseBody.Length > 400
            ? responseBody[..400]
            : responseBody;
        if (response.IsSuccessStatusCode)
        {
            // 部分渠道（如企业微信机器人）即使业务失败也返回 HTTP 200。
            throw new InvalidOperationException(BusinessErrorMessage(detail));
        }
        throw new InvalidOperationException(
            $"Webhook 返回 HTTP {(int)response.StatusCode}：{detail}");
    }

    protected abstract Dictionary<string, object?> BuildPayload(
        NotificationMessage message,
        JsonElement config);

    protected virtual Uri PrepareUrl(
        Uri url,
        NotificationMessage message,
        JsonElement config) => url;

    protected virtual void SignRequest(
        HttpRequestMessage request,
        byte[] body,
        NotificationMessage message,
        JsonElement config)
    {
    }

    protected virtual bool IsSuccessfulResponse(string responseBody) => true;

    protected virtual string BusinessErrorMessage(string detail) =>
        $"{Type} 机器人返回错误：{detail}";

    private static bool TryGetUrl(JsonElement config, out Uri url)
    {
        if (config.TryGetProperty("url", out var urlElement) &&
            Uri.TryCreate(urlElement.GetString(), UriKind.Absolute, out var parsed) &&
            (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
        {
            url = parsed;
            return true;
        }
        url = null!;
        return false;
    }

    private static void AddConfiguredHeaders(HttpRequestMessage request, JsonElement config)
    {
        if (!config.TryGetProperty("headers", out var headers) ||
            headers.ValueKind != JsonValueKind.Object)
        {
            return;
        }
        foreach (var header in headers.EnumerateObject())
        {
            if (header.Value.ValueKind == JsonValueKind.String &&
                !IsReservedHeader(header.Name))
            {
                request.Headers.TryAddWithoutValidation(
                    header.Name,
                    header.Value.GetString());
            }
        }
    }

    private static bool IsReservedHeader(string name) =>
        string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "X-Observatory-Timestamp", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "X-Observatory-Signature", StringComparison.OrdinalIgnoreCase);
}
