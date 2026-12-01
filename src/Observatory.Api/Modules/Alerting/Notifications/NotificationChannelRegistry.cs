using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Alerting.Notifications;

[RegisterScoped]
public sealed class NotificationChannelRegistry
{
    private readonly IReadOnlyDictionary<string, INotificationChannel> _channels;

    public NotificationChannelRegistry(IEnumerable<INotificationChannel> channels)
    {
        _channels = channels.ToDictionary(
            item => item.Type,
            StringComparer.OrdinalIgnoreCase);
    }

    public bool TryResolve(string type, out INotificationChannel channel) =>
        _channels.TryGetValue(type, out channel!);

    public bool Validate(string type, string configJson)
    {
        if (!_channels.TryGetValue(type, out var channel))
        {
            return false;
        }
        try
        {
            using var document = JsonDocument.Parse(configJson);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   channel.ValidateConfig(document.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
