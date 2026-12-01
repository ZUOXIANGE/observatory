using System.Text.Json;

namespace Observatory.Api.Modules.Alerting.Notifications;

public sealed record NotificationMessage(
    Guid ChannelId,
    Guid RuleId,
    Guid TenantId,
    string RuleName,
    string Severity,
    string Summary,
    Guid InstanceId,
    double Value,
    double Threshold,
    string Comparison,
    DateTimeOffset StartedAt,
    DateTimeOffset? ResolvedAt,
    string LabelsJson,
    bool Recovery,
    bool Test,
    string Timestamp)
{
    public string EventName =>
        Test ? "alert.test" : Recovery ? "alert.recovered" : "alert.firing";
}

public interface INotificationChannel
{
    string Type { get; }

    bool ValidateConfig(JsonElement config);

    Task SendAsync(
        NotificationMessage message,
        JsonElement config,
        CancellationToken cancellationToken);
}

internal static class NotificationChannelConfig
{
    public static string? ReadString(JsonElement config, string property) =>
        config.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static string ReadRequiredString(JsonElement config, string property) =>
        ReadString(config, property) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"通知渠道缺少 {property}。");

    public static Dictionary<string, object?> ParseLabels(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, object?>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
