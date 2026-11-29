namespace Observatory.Api.Infrastructure.Persistence.Entities;

public sealed class Tenant
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public required string StorageDatabase { get; set; }
    public bool IsActive { get; set; } = true;
    public int TraceSamplePercent { get; set; } = 15;
    public string ProvisioningStatus { get; set; } = "provisioning";
    public string? ProvisioningError { get; set; }
    public int QueryRequestsPerSecond { get; set; } = 20;
    public int MaxConcurrentQueries { get; set; } = 4;
    public int IngestRowsPerSecondLimit { get; set; } = 10_000;
    public long DailyIngestRowsLimit { get; set; } = 50_000_000;
    public long StorageBytesLimit { get; set; } = 100L * 1024 * 1024 * 1024;
    public long MetricSeriesLimit { get; set; } = 2_000_000;
    public bool QuotaEnforcementEnabled { get; set; } = true;
    public string QuotaStatus { get; set; } = "normal";
    public string? QuotaMessage { get; set; }
    public DateTimeOffset? UsageUpdatedAt { get; set; }
    public double ObservedIngestRowsPerSecond { get; set; }
    public long ObservedDailyIngestRows { get; set; }
    public long ObservedStorageBytes { get; set; }
    public long ObservedMetricSeries { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

