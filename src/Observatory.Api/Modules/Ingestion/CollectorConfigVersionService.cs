using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Audit;

namespace Observatory.Api.Modules.Ingestion;

[Option(IngestionOptions.SectionName)]
public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    public string PublishedConfigPath { get; set; } = string.Empty;
    public string PullToken { get; set; } = string.Empty;
}

public sealed record CollectorConfigVersionSummary(
    Guid Id,
    int Version,
    string Checksum,
    string Status,
    DateTimeOffset CreatedAt);

[RegisterScoped]
public sealed class CollectorConfigVersionService(
    PlatformDbContext db,
    CollectorConfigRenderer renderer,
    TimeProvider clock,
    IOptions<IngestionOptions> settings,
    AuditBuffer audit,
    PlatformMetrics metrics,
    ILogger<CollectorConfigVersionService> logger)
{
    private readonly IngestionOptions _settings = settings.Value;

    public async Task<OperationResult<CollectorConfigVersionSummary>> PublishCurrentAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var tenants = await db.Tenants
            .AsNoTracking()
            .Where(item =>
                item.IsActive &&
                item.ProvisioningStatus == "ready")
            .Select(item => new CollectorTenant(
                item.Id.ToString(CultureInfo.InvariantCulture),
                item.StorageDatabase,
                item.TraceSamplePercent,
                item.QuotaEnforcementEnabled && item.QuotaStatus == "exceeded"))
            .ToListAsync(cancellationToken);
        if (tenants.Count == 0)
        {
            return OperationResult<CollectorConfigVersionSummary>.Failure(
                BusinessCodes.QueryShapeRequired,
                "至少需要一个已就绪租户才能发布 Collector 配置。");
        }

        return await PublishContentAsync(
            renderer.Render(tenants),
            userId,
            "publish",
            cancellationToken);
    }

    public async Task<OperationResult<CollectorConfigVersionSummary>> ActivateAsync(
        Guid versionId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var source = await db.IngestionConfigVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == versionId, cancellationToken);
        if (source is null)
        {
            return OperationResult<CollectorConfigVersionSummary>.Failure(
                BusinessCodes.NotFound,
                "Collector 配置版本不存在。");
        }

        return await PublishContentAsync(
            source.Content,
            userId,
            "rollback",
            cancellationToken);
    }

    public async Task<CollectorConfigVersionSummary?> GetActiveAsync(
        CancellationToken cancellationToken)
    {
        var active = await db.IngestionConfigVersions
            .AsNoTracking()
            .Where(item => item.Status == "active")
            .OrderByDescending(item => item.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return active is null ? null : ToSummary(active);
    }

    public async Task<(CollectorConfigVersionSummary Summary, string Content)?>
        GetActiveContentAsync(CancellationToken cancellationToken)
    {
        var active = await db.IngestionConfigVersions
            .AsNoTracking()
            .Where(item => item.Status == "active")
            .OrderByDescending(item => item.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return active is null
            ? null
            : (ToSummary(active), active.Content);
    }

    public async Task<IReadOnlyList<CollectorConfigVersionSummary>> ListAsync(
        int limit,
        CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit, 1, 200);
        var rows = await db.IngestionConfigVersions
            .AsNoTracking()
            .OrderByDescending(item => item.Version)
            .Take(take)
            .ToListAsync(cancellationToken);
        return rows.Select(ToSummary).ToList();
    }

    private async Task<OperationResult<CollectorConfigVersionSummary>> PublishContentAsync(
        string content,
        Guid userId,
        string action,
        CancellationToken cancellationToken)
    {
        using var activity = PlatformActivitySource.Start(
            "config.publish",
            "config.publish");
        activity?.SetTag("config.action", action);
        var checksum = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
        var activeRows = await db.IngestionConfigVersions
            .Where(item => item.Status == "active")
            .ToListAsync(cancellationToken);
        foreach (var item in activeRows)
        {
            item.Status = "superseded";
        }

        var currentVersions = await db.IngestionConfigVersions
            .AsNoTracking()
            .Select(item => item.Version)
            .ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var entity = new IngestionConfigVersion
        {
            Id = Guid.NewGuid(),
            Version = currentVersions.Count == 0 ? 1 : currentVersions.Max() + 1,
            Content = content,
            Checksum = checksum,
            Status = "active",
            CreatedBy = userId,
            CreatedAt = now,
        };
        db.IngestionConfigVersions.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(_settings.PublishedConfigPath))
        {
            try
            {
                PublishAtomically(_settings.PublishedConfigPath, content);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                logger.LogError(
                    exception,
                    "Collector config version {Version} was stored but file publication failed.",
                    entity.Version);
                PlatformActivitySource.Complete(activity, "failed");
                return OperationResult<CollectorConfigVersionSummary>.Failure(
                    BusinessCodes.InternalError,
                    "配置版本已保存，但写入运行目录失败。",
                    ToSummary(entity));
            }
        }

        audit.Record(
            userId,
            null,
            $"ingestion.config.{action}",
            "collector_config",
            "allowed",
            $"version={entity.Version};checksum={entity.Checksum}");
        metrics.ConfigPublished(action);
        activity?.SetTag("config.version", entity.Version);
        PlatformActivitySource.Complete(activity, "succeeded");
        return OperationResult<CollectorConfigVersionSummary>.Success(ToSummary(entity));
    }

    private static void PublishAtomically(string path, string content)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("Collector 配置路径没有父目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = fullPath + ".tmp";
        File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
        File.Move(temporaryPath, fullPath, overwrite: true);
    }

    private static CollectorConfigVersionSummary ToSummary(
        IngestionConfigVersion entity) =>
        new(
            entity.Id,
            entity.Version,
            entity.Checksum,
            entity.Status,
            entity.CreatedAt);
}
