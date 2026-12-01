using System.Text.Json;

namespace Observatory.Api.Modules.Alerting;

public static class WeComNotification
{
    public static Dictionary<string, object?> BuildPayload(
        string severity,
        string ruleName,
        string summary) =>
        new()
        {
            ["msgtype"] = "markdown",
            ["markdown"] = new Dictionary<string, object?>
            {
                ["content"] =
                    $"**[{severity.ToUpperInvariant()}] {ruleName}**\n{summary}",
            },
        };

    public static bool IsSuccessfulResponse(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            return !document.RootElement.TryGetProperty("errcode", out var errcode) ||
                   (errcode.ValueKind == JsonValueKind.Number &&
                    errcode.TryGetInt32(out var code) &&
                    code == 0);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
