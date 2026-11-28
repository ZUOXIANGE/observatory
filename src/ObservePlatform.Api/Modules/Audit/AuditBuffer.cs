using System.Threading.Channels;

namespace ObservePlatform.Api.Modules.Audit;

public sealed record AuditEntry(
    Guid? UserId,
    Guid? TenantId,
    string Action,
    string ResourceType,
    string Outcome,
    string? Detail,
    DateTimeOffset CreatedAt);

public sealed class AuditBuffer(TimeProvider clock)
{
    private readonly Channel<AuditEntry> _channel = Channel.CreateBounded<AuditEntry>(
        new BoundedChannelOptions(10_000)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false,
        });

    public ChannelReader<AuditEntry> Reader => _channel.Reader;

    public void Record(
        Guid userId,
        Guid? tenantId,
        string action,
        string resourceType,
        string outcome,
        string? detail) =>
        _channel.Writer.TryWrite(new AuditEntry(
            userId,
            tenantId,
            action,
            resourceType,
            outcome,
            detail,
            clock.GetUtcNow()));
}

