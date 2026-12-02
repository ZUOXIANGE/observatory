using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Audit;

public sealed record AuditEntry(
    Guid EventId,
    Guid? UserId,
    Guid? TenantId,
    string Action,
    string ResourceType,
    string Outcome,
    string? Detail,
    DateTimeOffset CreatedAt);

[RegisterSingleton]
public sealed class AuditBuffer(AuditSpool spool, TimeProvider clock)
{
    private long _pendingCount = spool.Count();

    public long PendingCount => Interlocked.Read(ref _pendingCount);

    public void Record(
        Guid userId,
        Guid? tenantId,
        string action,
        string resourceType,
        string outcome,
        string? detail)
    {
        spool.Append(new AuditEntry(
            Guid.NewGuid(),
            userId,
            tenantId,
            action,
            resourceType,
            outcome,
            detail,
            clock.GetUtcNow()));
        Interlocked.Increment(ref _pendingCount);
    }

    public IReadOnlyList<AuditSpoolItem> ReadBatch(int maximum) =>
        spool.ReadBatch(maximum);

    public void Acknowledge(IReadOnlyList<AuditSpoolItem> items)
    {
        spool.Delete(items);
        Interlocked.Add(ref _pendingCount, -items.Count);
    }
}

