using Observatory.Api.Modules.Audit;

namespace Observatory.UnitTests.Audit;

public sealed class AuditSpoolTests
{
    [Fact]
    public void Persists_entries_until_they_are_acknowledged()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"observatory-audit-{Guid.NewGuid():N}");
        try
        {
            var options = new AuditOptions { SpoolDirectory = directory };
            var first = new AuditSpool(options);
            var entry = new AuditEntry(
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                "profile.update",
                "user",
                "allowed",
                "user-1",
                DateTimeOffset.UtcNow);
            first.Append(entry);

            var restarted = new AuditSpool(options);
            var pending = restarted.ReadBatch(10);

            var item = Assert.Single(pending);
            Assert.Equal(entry.EventId, item.Entry.EventId);
            restarted.Delete(pending);
            Assert.Empty(restarted.ReadBatch(10));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
