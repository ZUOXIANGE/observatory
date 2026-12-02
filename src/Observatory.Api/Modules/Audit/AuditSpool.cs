using System.Text.Json;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Audit;

[Option(AuditOptions.SectionName)]
public sealed class AuditOptions
{
    public const string SectionName = "Audit";

    public string SpoolDirectory { get; set; } =
        Path.Combine(Path.GetTempPath(), "observatory-audit");
    public int FlushBatchSize { get; set; } = 100;
    public int RetryDelayMilliseconds { get; set; } = 2_000;
}

public sealed record AuditSpoolItem(string Path, AuditEntry Entry);

[RegisterSingleton]
public sealed class AuditSpool(AuditOptions options)
{
    private readonly object _appendLock = new();
    private readonly string _directory = Path.GetFullPath(options.SpoolDirectory);

    public void Append(AuditEntry entry)
    {
        Directory.CreateDirectory(_directory);
        var name = $"{entry.CreatedAt.UtcTicks:D19}-{entry.EventId:N}.json";
        var finalPath = Path.Combine(_directory, name);
        var temporaryPath = finalPath + ".tmp";
        var payload = JsonSerializer.SerializeToUtf8Bytes(entry);

        lock (_appendLock)
        {
            File.WriteAllBytes(temporaryPath, payload);
            File.Move(temporaryPath, finalPath, overwrite: false);
        }
    }

    public long Count()
    {
        Directory.CreateDirectory(_directory);
        return Directory.EnumerateFiles(_directory, "*.json").LongCount();
    }

    public IReadOnlyList<AuditSpoolItem> ReadBatch(int maximum)
    {
        Directory.CreateDirectory(_directory);
        var result = new List<AuditSpoolItem>();
        foreach (var path in Directory
                     .EnumerateFiles(_directory, "*.json")
                     .OrderBy(item => item, StringComparer.Ordinal)
                     .Take(Math.Max(1, maximum)))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<AuditEntry>(
                    File.ReadAllBytes(path));
                if (entry is not null)
                {
                    result.Add(new AuditSpoolItem(path, entry));
                }
            }
            catch (JsonException)
            {
                var invalidPath = Path.ChangeExtension(path, ".invalid");
                File.Move(path, invalidPath, overwrite: true);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return result;
    }

    public void Delete(IReadOnlyList<AuditSpoolItem> items)
    {
        foreach (var item in items)
        {
            try
            {
                File.Delete(item.Path);
            }
            catch (IOException)
            {
            }
        }
    }
}
